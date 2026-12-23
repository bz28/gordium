"""Makes the pane renders' near-limit answer (GOD-32): the four-unit apartment's answer, its results swapped for a few
of the Building Code's own rules with readings at or within a hair of their limits, each row's figure and how-far
words made by this commit's checker (design_checker.panel_data.figures, as the parts check makes them).

The four-unit building's real readings sit nowhere near a limit, so its renders can't show how the words read there;
this answer does, with the checker's own words of whatever commit runs it (main's, or a pull request's), so a render of
it before and after a change to those words shows only that change. Made, never committed, like the answers it is
made from:

    python apps/revit_addin/tools/evals/make_apartment_answer.py
    python apps/revit_addin/tools/evals/make_near_limit_answer.py

Each row is a copy of the four-unit answer's own result of that rule (its section, quote and law), its open asks
taken off; its status is the one the checker's comparison gives its reading (rule_format.formula.evaluate), and its
name and reason say the reading is made up (a render input, never a check of a model). A row the checker gives no
how-far words stops the tool: a render with nothing to compare is never made.
"""

from __future__ import annotations

import copy
import json
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[4]
ANSWERS = REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers"
SOURCE = ANSWERS / "four_unit_apartment_check_answer.json"
OUT = ANSWERS / "near_limit_check_answer.json"

# (row id, rule id, its title, the part it is of, its check, the measure, the reading); the rules and their checks as
# the Building Code's rulebook holds them (chapter_10.yaml)
ROWS = [
    ("near.door_width_pass", "general.bc_1010_1_1_door_width",
     "Door clear width at least 32 in, from one leaf of a pair (BCNYS 1010.1.1)", "means_of_egress_door",
     "moe_door_clear_width >= 32", "moe_door_clear_width", 31.9999999),
    ("near.tread_depth_pass", "general.bc_1011_5_2_tread_depth", "Stair treads at least 11 in deep (BCNYS 1011.5.2)",
     "stair", "stair_tread_depth >= 11", "stair_tread_depth", 10.9999995),
    ("near.guard_opening_at_limit", "general.bc_1015_4_guard_openings",
     "Guard openings under a 4 inch sphere (BCNYS 1015.4)", "open_side", "guard_opening_sphere < 4",
     "guard_opening_sphere", 4.0),
    ("near.guard_opening_under_a_cent", "general.bc_1015_4_guard_openings",
     "Guard openings under a 4 inch sphere (BCNYS 1015.4)", "open_side", "guard_opening_sphere < 4",
     "guard_opening_sphere", 3.996),
]
STATUS = {"pass": "complies", "fail": "does_not_comply"}
MARK = {"complies": "✓", "does_not_comply": "✗", "needs_review": "?"}


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")       # the words hold ≥: Windows pipes stdout (as CI does) in cp1252, which can't encode it
    sys.path[:0] = [str(REPO / "packages" / p) for p in ("design_checker", "rule_format", "model_measurement")]
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    from design_checker import panel_data
    from design_checker.recorders import refuse_dropped
    from rule_format import formula

    answer = json.loads(SOURCE.read_text(encoding="utf-8"))
    refuse_dropped(answer, SOURCE.name)  # made from an answer short of a law: never written (GOD-185)
    view = answer["result"]["view"]
    items, groups = [], {}
    for row_id, rule_id, title, part, check, measure, reading in ROWS:
        template = next(i for i in view["items"] if i.get("rule") == rule_id)   # its own section, quote and law
        outcome = "pass" if formula.evaluate(check, {measure: reading}, {measure: "number"}) else "fail"
        got = panel_data.figures({"id": rule_id, "for_each": part, "check": check}, {"outcome": outcome, "part": part,
                                 "id": row_id}, {"measures": {measure: reading}}, {}, {}, None)
        status = STATUS[outcome]
        item = copy.deepcopy(template)
        said = f"{reading!r} in (a made-up reading, for the pane's pictures)"
        item.update(id=row_id, rule=rule_id, name=f"{title}: {said}", status=status, mark=MARK[status],
                    reason=f"Measured {said}.", part={"part": part, "id": row_id, "name": row_id, "within": None},
                    asks=[], causes=[])
        item.pop("open", None)                     # what it waits on: a made-up reading waits on nothing
        item.pop("figure", None)
        item.pop("how_far", None)
        item.update({k: v for k, v in got.items() if k in ("figure", "how_far")})
        if not item.get("how_far"):
            raise SystemExit(f"{row_id}: the checker gave no how-far words ({got}), so nothing to compare is drawn")
        item["detail"] = {**item["detail"], "line": item["reason"], "quotes": []}
        items.append(item)
        groups.setdefault(status, []).append(row_id)
    view["items"] = items
    view["groups"] = [{"key": k, "title": k, "items": v} for k, v in groups.items()]
    view["state"] = "does_not_comply" if "does_not_comply" in groups else "needs_review"
    OUT.write_text(json.dumps(answer, ensure_ascii=False, indent=1), encoding="utf-8")
    for i in items:
        print(f"{i['id']}: {i['status']} | {i.get('figure', {}).get('words')} | {i.get('how_far')}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
