"""How many questions a Revit request leaves the architect, before and after the labelling work (the labelling
decision, docs/decisions/2026-12-05_labelling.md). Plain code: counts what the checker and the measuring say.

    python apps/revit_addin/tools/evals/question_count.py             the element marks, every building below
    python apps/revit_addin/tools/evals/question_count.py --check     and the checker's own distinct asks (slow)

Two counts per building:

1. Element marks (always): each window and door whose escape-opening mark is blank, and each door whose exit-door
   mark is blank. "before": every blank one is asked (one left blank leaves the whole kind unread, so each must be
   answered); "after": only those the law doesn't make moot (model_measurement/interior/moot.py), the same code the
   check runs, so this count is what the measuring now needs answered.
2. The checker's distinct asks (`--check`): the check run on the request, and the distinct ask keys over every row in
   review (ui_data's asks: rows sharing a key ask the same thing), by kind; "from you" is the pane's split (a mark, a
   model fix, a survey, a measurement by hand, an open question; ResultViews.FromYou), the rest are to confirm or
   decide. Run it in each checkout to compare (the checker of this checkout only: make_apartment_answer.own_checkout).

The buildings: the four-unit apartment and the twelve-unit apartment (the add-in's Revit recordings), and Europa's
288 Linwood Ave after setup (a real permit model, a house turned bed and breakfast), each as recorded."""

from __future__ import annotations

import argparse
import collections
import json
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[4]
# each building's request, and whether the house law (the Residential Code) governs it: only the house law reads the
# description's has_none claims (the Building Code's escape check drops them: design_checker.egress._escape_openings),
# so only there may a room not sleeping leave its openings' marks moot. The apartments are under the Building Code;
# 288 Linwood's code isn't decided (its recorded result's which_code is null), so its claims aren't used either (the
# cautious count). None of the three recordings carries has_none, so the counts are the same either way
BUILDINGS = {
    "four_unit_apartment": (REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json", False),
    "twelve_unit_apartment": (REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json", False),
    "288_linwood_ave": (REPO / "test_data/permit_models/288_linwood_ave/revit_request_after_setup.json", False),
}
FROM_YOU = ("mark", "fix_model", "survey", "measure", "open_question")


def element_marks(interior: dict, house: bool = True) -> dict:
    """{"escape": (before, after), "exit": (before, after), "elements": (openings, doors)}: the blank marks asked.
    `house`: the house law governs (its has_none claims read, as the check reads them only there)."""
    from model_measurement.interior import has_none, moot
    claims = has_none.read(interior)[0] if house and isinstance(interior, dict) else {}
    scope = moot.Scope(interior, interior, claims)
    openings = [o for o in interior.get("openings") or [] if isinstance(o, dict)]
    doors = [d for d in interior.get("doors") or [] if isinstance(d, dict)]

    def counts(items, flag, kind):
        blank = [i for i in items if i.get(flag) is None]
        asked = sum(1 for i in blank if not moot.why_moot(kind, i, scope))
        # every one set aside: the measuring leaves the kind unread and the checklist asks them all (_given's
        # all_set_aside stop), so each is still asked (review of the final commit, 2026-12-06)
        if items and asked == 0 and len(blank) == len(items):
            asked = len(blank)
        return len(blank), asked

    return {"escape": counts(openings, "escape", "emergency_escape_opening"),
            "exit": counts(doors, "exit", "egress_door"), "elements": (len(openings), len(doors))}


def checker_asks(request: dict) -> dict:
    """{"from_you": n, "to_confirm_or_decide": n, "by_kind": {kind: n}, "in_review": rows}: distinct ask keys."""
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import make_apartment_answer
    answer = json.loads(make_apartment_answer.text(request))["result"]
    keys = collections.defaultdict(set)
    in_review = 0
    for item in answer["view"]["items"]:
        asks = item.get("asks") or []
        in_review += bool(asks)
        for a in asks:
            keys[a["kind"]].add(a["key"])
    return {"from_you": sum(len(keys[k]) for k in FROM_YOU),
            "to_confirm_or_decide": sum(len(v) for k, v in keys.items() if k not in FROM_YOU),
            "by_kind": {k: len(v) for k, v in sorted(keys.items())}, "in_review": in_review}


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--check", action="store_true", help="also run the checker and count its distinct asks")
    args = parser.parse_args(argv)
    for name, (path, house) in BUILDINGS.items():
        request = json.loads(path.read_text(encoding="utf-8"))
        got = element_marks(request.get("interior") or {}, house)
        (eb, ea), (xb, xa) = got["escape"], got["exit"]
        print(f"{name}: {got['elements'][0]} windows and doors, {got['elements'][1]} doors")
        print(f"  escape-opening marks asked: before {eb}, after {ea}")
        print(f"  exit-door marks asked:      before {xb}, after {xa}")
        if args.check:
            asks = checker_asks(request)
            print(f"  checker: {asks['from_you']} distinct asks from you, {asks['to_confirm_or_decide']} to confirm or "
                  f"decide, {asks['in_review']} rows in review; by kind {asks['by_kind']}")
    return 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    sys.exit(main())
