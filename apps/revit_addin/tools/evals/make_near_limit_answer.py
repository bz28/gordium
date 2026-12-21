"""Makes the pane renders' near-limit answer (GOD-32): the four-unit apartment's answer, its results swapped for a few
of the Building Code's own rules with readings at or within a hair of their limits, each row's figure and how-far
words made by this commit's checker (design_checker.panel_data.figures, as the parts check makes them).

The four-unit building's real readings sit nowhere near a limit, so its renders can't show how the words read there;
this answer does, with the checker's own words of whatever commit runs it (main's, or a pull request's), so a render of
it before and after a change to those words shows only that change. Made, never committed, like the answers it is
made from:

    python apps/revit_addin/tools/evals/make_apartment_answer.py
    python apps/revit_addin/tools/evals/make_near_limit_answer.py

Each row's status is the one the checker's comparison gives its reading (rule_format.formula.evaluate), or needs
review where the row says so; the readings are made up (a render input, never a check of a model).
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
TEMPLATE = "general.bc_1010_1_1_door_width"

# (row id, rule id, its title, the part it is of, its check, the measure, the reading, the row's outcome or None: the
# checker's own); the rules and their checks as the Building Code's rulebook holds them (chapter_10.yaml)
ROWS = [
    ("near.door_width_pass", "general.bc_1010_1_1_door_width",
     "Door clear width at least 32 in, from one leaf of a pair (BCNYS 1010.1.1)", "means_of_egress_door",
     "moe_door_clear_width >= 32", "moe_door_clear_width", 31.9999999, None),
    ("near.tread_depth_review", "general.bc_1011_5_2_tread_depth", "Stair treads at least 11 in deep (BCNYS 1011.5.2)",
     "stair", "stair_tread_depth >= 11", "stair_tread_depth", 10.9999995, "needs_review"),
    ("near.guard_opening_at_limit", "general.bc_1015_4_guard_openings",
     "Guard openings under a 4 inch sphere (BCNYS 1015.4)", "open_side", "guard_opening_sphere < 4",
     "guard_opening_sphere", 4.0, None),
    ("near.guard_opening_under_a_cent", "general.bc_1015_4_guard_openings",
     "Guard openings under a 4 inch sphere (BCNYS 1015.4)", "open_side", "guard_opening_sphere < 4",
     "guard_opening_sphere", 3.996, None),
]
STATUS = {"pass": "complies", "fail": "does_not_comply", "needs_review": "needs_review"}
MARK = {"complies": "✓", "does_not_comply": "✗", "needs_review": "?"}


def main() -> int:
    sys.path[:0] = [str(REPO / "packages" / p) for p in ("design_checker", "rule_format", "model_measurement")]
    from design_checker import panel_data
    from rule_format import formula

    answer = json.loads(SOURCE.read_text(encoding="utf-8"))
    view = answer["result"]["view"]
    template = next(i for i in view["items"] if i.get("rule") == TEMPLATE)
    items, groups = [], {}
    for row_id, rule_id, title, part, check, measure, reading, outcome in ROWS:
        if outcome is None:
            outcome = "pass" if formula.evaluate(check, {measure: reading}, {measure: "number"}) else "fail"
        got = panel_data.figures({"id": rule_id, "for_each": part, "check": check}, {"outcome": outcome, "part": part,
                                 "id": row_id}, {"measures": {measure: reading}}, {}, {}, None)
        status = STATUS[outcome]
        item = copy.deepcopy(template)
        item.update(id=row_id, rule=rule_id, name=f"{measure.replace('_', ' ').capitalize()} {reading:g} in · {title}",
                    status=status, mark=MARK[status], reason=f"Measured {reading:g} in ({title}).",
                    part={"part": part, "id": row_id, "name": row_id, "within": None})
        item.pop("figure", None)
        item.pop("how_far", None)
        item.update({k: v for k, v in got.items() if k in ("figure", "how_far")})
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
