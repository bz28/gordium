"""BCNYS 1003.2 (ceiling height of the means of egress) on the four-unit apartment, end to end through the egress check:
its rooms and corridor are measured (every one 108 in, so both rules pass), and the exterior means of egress is a
person's check. Review round 1 of the PR that measured 1003.2: a covered porch outside the west stair's exit door, its
roof at 6 ft 6 in (78 in), is read as the outside (routes/outdoor.py), so no room or corridor row ever sees it; 1003.1
applies 1003.2 to the exit discharge too, so the building's 1003.2 never reads as wholly complying."""

import copy
import sys
from pathlib import Path

from design_checker import egress

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import ALLOWED, FLAT, VALUES, build  # noqa: E402

ROOMS, CORRIDORS, EXTERIOR = ("general.bc_1003_2_ceiling_height", "general.bc_1003_2_ceiling_height_corridors",
                              "general.bc_1003_2_ceiling_height_exterior")


def _with_porch(desc):
    """An 8 by 10 ft porch west of the west stair (x -8.5 to -0.5, y 10 to 20 ft), roofed at 6.5 ft, the stair's door
    out opening onto it."""
    desc = copy.deepcopy(desc)
    desc["rooms"].append({"id": "P1", "name": "Porch", "function": "porch", "sleeping": False, "level": "L1",
                          "floor": [[-8.5, 10], [-0.5, 10], [-0.5, 20], [-8.5, 20]], "floor_elevation": 0,
                          "ceiling_height": 6.5, "use": "other", "lockable": False, "pass_through": False,
                          "holes": [], "obstructions": [], "floor_unconfirmed": []})
    for d in desc["doors"]:
        if d["id"] == "L1WO":
            d["sides"] = ["L1SW", "P1"]
    return desc


def test_a_low_porch_outside_an_exit_door_keeps_1003_2_a_persons_check():
    desc = _with_porch(build.interior_of())
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                       ground=FLAT)
    # the porch is read as the outside: no room or corridor part of it, so the measured rules pass on the rooms ...
    assert got["results"][ROOMS] == "pass" and got["results"][CORRIDORS] == "pass"
    # ... and the exterior means of egress (the porch among it) is a person's check, never a silent pass
    assert got["results"][EXTERIOR] == "needs_review"
    [item] = [i for i in got["items"] if i.get("rule") == EXTERIOR]
    assert "porch" in item["reason"]


def test_the_exterior_flag_sits_in_1003_2s_clause_so_that_clause_never_reads_as_complying():
    """Merge train 5: a row is shown at its rule's first quote (contents.in_code), and the results by chapter (#377)
    and the Excel code tabs (#378) group rows by that piece. The exterior flag quoted 1003.1 first, so with the porch
    the clause "1003.2 Ceiling height" held only the passing room and corridor rows (Excel: Non-conforming? No) while
    the porch's review sat under 1003.1. Its 1003.2 quote comes first now: the clause holds all three rules."""
    from design_checker import contents
    from excel_export.code_tabs import clause_row
    laws = egress.laws("regulations/jurisdictions/new_york/ithaca_city")
    got = egress.check(laws, _with_porch(build.interior_of()), VALUES, ALLOWED, ground=FLAT)
    books = contents.books(laws["laws"], None, None)
    rules = {r["id"]: (law, r) for law in laws["laws"] for r in law["rules"]}
    by_piece = {}
    for item in got["items"]:
        if item.get("rule") in (ROOMS, CORRIDORS, EXTERIOR):
            law, rule = rules[item["rule"]]
            where = contents.in_code({"rule": rule["id"], "group": "law", "law_key": law["key"]}, rule, books)
            by_piece.setdefault(where["piece"], []).append(item)
    assert set(by_piece) == {"1003.2"}
    assert {i["rule"] for i in by_piece["1003.2"]} == {ROOMS, CORRIDORS, EXTERIOR}
    assert not clause_row("1003.2 Ceiling height", by_piece["1003.2"])["non_conforming"].startswith("No")
