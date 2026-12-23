"""The building checklist's eval (plan A1, Ben approved 2026-12-15): what "None of the others" does to the twelve-unit
test building's check, through the checker's real request path.

The Revit add-in's Setup card asks the building-wide "does it have X?" facts once (BuildingChecklist.cs); ticking
"None of the others" is the architect's own statement that the building has none of the lines left blank, saved as
those facts' marks on Project Information, which the check reads as every other answer (BuildingFacts.Read: the
request's `interior.building`; HasNone: its `has_none` claims). The C# tests hold that path, and hold this file's
lists to the card's (BuildingChecklistTests.The_eval_tool_states_what_the_card_states). This tool states the same
facts on the twelve-unit building's Revit request
(test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json) and checks it twice
with this checkout's checker (make_apartment_answer.text, the pane's own answers' maker):

  blank      the request as it is: the checklist left blank
  checklist  every checklist fact the request doesn't state set to "none", and its "has none" claims (HAS_NONE)

and prints, for each, the rules that need review, fail and pass, and the questions by kind; then holds:

  - fails unchanged: the same rules fail either way (a statement of "none" never hides a fail);
  - a blank never passes: with the checklist blank, no rule whose formulas read a checklist fact the request leaves
    unstated passes (it needs review: principle 4); and a blank decides nothing: each such rule settled with the
    checklist blank (complies, met as stated, doesn't apply: by something else it reads) is settled the same way once
    the facts are stated (review round 1: a rule set aside on a blank would show here). The has_none claims are no
    formula's names: the checker's own has_none tests hold them;
  - fewer rules need review with the statement than without.

    python apps/revit_addin/tools/evals/building_checklist_eval.py [--keep DIR]   # minutes; exit 1 when one fails
"""

from __future__ import annotations

import collections
import copy
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))

import make_apartment_answer  # noqa: E402

REQUEST = make_apartment_answer.SITES / "twelve_unit_apartment/revit_check_site_request.json"

# the card's facts that feed `interior.building`, in its order (BuildingChecklist.Facts), each stated false ("none";
# the smokeproof enclosures' None is false too: Marks.cs SmokeproofWords)
BUILDING = [
    "fire_rated_glazing", "elevators", "special_rooms_or_uses", "special_interior_finishes", "shafts_or_floor_openings",
    "exit_passageways", "smoke_barriers", "horizontal_exits", "exterior_exit_stairways", "smoke_partitions",
    "special_fire_protectives", "areas_of_refuge", "egress_balconies", "smoke_control_system", "smokeproof_enclosures",
    "special_door_hardware", "alternative_systems", "accessory_occupancies", "shared_exits_or_corridors",
    "manual_fire_alarm_system", "assembly_spaces", "stages_or_platforms", "service_corridors",
    "aircraft_related_occupancy",
]
# the card's "has none" ticks, in HasNone.Claims' order, each sent with the source HasNone.Source gives it
HAS_NONE = ["basement", "ramp", "alternating_tread_device", "ships_ladder"]
SOURCE = "ticked by the architect (Gordium: This house has no {words}: Yes, on Project Information)"
WORDS = {"basement": "basements", "ramp": "ramps", "alternating_tread_device": "alternating tread devices",
         "ships_ladder": "ship ladders"}

PASS = ("complies", "met_as_stated")


def stated(request: dict) -> dict:
    """The request with the checklist's "None of the others" stated: each checklist fact it leaves unstated set false,
    and the "has none" claims (HAS_NONE) added (a fact the request states keeps its answer: the statement covers only
    the lines left blank)."""
    r = copy.deepcopy(request)
    building = r["interior"].setdefault("building", {})
    for key in BUILDING:
        building.setdefault(key, False)
    claims = r["interior"].setdefault("has_none", [])
    have = {c.get("kind") for c in claims if isinstance(c, dict)}
    claims.extend({"kind": k, "source": SOURCE.format(words=WORDS[k])} for k in HAS_NONE if k not in have)
    return r


def summary(answer: dict) -> dict:
    """The rules that need review, fail and pass (a rule passes when every row of it does), and the questions by kind:
    {kind: (rules asking, distinct asks)}."""
    items = answer["result"]["view"]["items"]
    by_rule = collections.defaultdict(set)
    for i in items:
        by_rule[str(i["rule"])].add(i["status"])     # a line of no rule (a law's own) is counted once, as "None"
    kinds, asks = collections.defaultdict(set), collections.defaultdict(set)
    for i in items:
        if i["status"] == "needs_review":
            for a in i.get("asks") or []:
                kinds[a["kind"]].add(str(i["rule"]))
                asks[a["kind"]].add(a["key"])
    return {
        "review": sorted(r for r, s in by_rule.items() if "needs_review" in s),
        "fail": sorted(r for r, s in by_rule.items() if "does_not_comply" in s),
        "pass": sorted(r for r, s in by_rule.items() if s <= set(PASS)),
        "statuses": {r: sorted(s) for r, s in by_rule.items()},
        "asks": {k: (len(kinds[k]), len(asks[k])) for k in sorted(kinds)},
    }


def readers(request: dict, facts: set) -> set:
    """The rules whose formulas (applies_when, met_when, check, review_when) read one of `facts`, by id."""
    from design_checker import egress, setup_facts
    place = request.get("site", {}).get("jurisdiction") or request.get("facts", {}).get("jurisdiction")
    out = set()
    for law in egress.laws(place)["laws"]:
        for rule, _text, names in setup_facts._formulas(law["rules"]):
            if names & facts:
                out.add(rule["id"])
    return out


def main(argv: list[str]) -> int:
    """`--keep DIR`: each answer also written there (blank.json, checklist.json), for a later look."""
    keep = Path(argv[argv.index("--keep") + 1]) if "--keep" in argv else None
    request = json.loads(REQUEST.read_text(encoding="utf-8"))
    blank_facts = {k for k in BUILDING if k not in (request["interior"].get("building") or {})}
    answers = {}
    for name, r in (("blank", request), ("checklist", stated(request))):
        made = make_apartment_answer.text(r, name=f"{REQUEST.name} ({name})")
        if keep is not None:
            keep.mkdir(parents=True, exist_ok=True)
            (keep / f"{name}.json").write_text(made, encoding="utf-8")
        answers[name] = summary(json.loads(made))
        a = answers[name]
        print(f"{name:9}  need review {len(a['review'])}  fail {len(a['fail'])}  pass {len(a['pass'])}  "
              f"questions by kind (rules, asks) {json.dumps(a['asks'])}")
    blank, checklist = answers["blank"], answers["checklist"]
    problems = []
    if blank["fail"] != checklist["fail"]:
        problems.append(f"fails changed: {blank['fail']} -> {checklist['fail']}")
    read = readers(request, blank_facts)
    passed = sorted(set(blank["pass"]) & read)
    if passed:
        problems.append(f"with the checklist blank, rules reading one of its facts pass: {passed}")
    settled = ("complies", "met_as_stated", "not_applicable")
    moved = sorted(r for r in read & set(blank["statuses"])
                   if set(blank["statuses"][r]) <= set(settled) and checklist["statuses"].get(r) != blank["statuses"][r])
    if moved:
        problems.append(f"rules settled with the checklist blank changed once it was stated (the blank decided them): {moved}")
    if not len(checklist["review"]) < len(blank["review"]):
        problems.append(f"the statement settled nothing: {len(blank['review'])} -> {len(checklist['review'])}")
    print(f"checklist facts the request leaves blank: {len(blank_facts)}; rules reading one: {len(read)}, "
          f"passing with them blank: {len(passed)}; settled with them blank and moved by stating them: {len(moved)}")
    print(f"rules that need review: {len(blank['review'])} -> {len(checklist['review'])}; "
          f"fails: {len(blank['fail'])} -> {len(checklist['fail'])} ({'unchanged' if blank['fail'] == checklist['fail'] else 'CHANGED'})")
    for p in problems:
        print("FAILED:", p, file=sys.stderr)
    return 1 if problems else 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    sys.exit(main(sys.argv[1:]))
