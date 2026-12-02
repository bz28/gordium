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
