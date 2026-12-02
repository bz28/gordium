"""A pass resting on a stair's door out derived from the model (not marked) says so on its line (the coordinator,
after merge train 2), the rows worked from the story's figures too: 1031.2's sleeping room."""
import os
import sys
from pathlib import Path

from design_checker import egress
from rule_format.rulebook import REPO, Context

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "apps/revit_addin/tools/evals"))


def test_1031_2_resting_on_a_derived_door_out_says_so():
    import make_ny_build_data as build
    desc = build.interior_of()
    for d in desc["doors"]:
        if d["id"] in ("L1WO", "L1EO"):
            d.pop("exit_kind", None), d.pop("exit_id", None)
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": False, "r2_sleeping_units": False, "special_egress_spaces": False,
                        "corridors_within_dwelling_units": False, "occupied_outdoor_areas": False}
    desc["rooms"][0]["sleeping"] = True
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    here = os.getcwd()
    os.chdir(ROOT)
    try:
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc,
                           {"use": "multiple_family", "dwelling_units": 4}, Context.for_jurisdiction(place).allowed(),
                           ground={"flat": 0.0})
    finally:
        os.chdir(here)
    rows = [r for r in got["rows"] if "1031_2_escape_opening_where" in r["rule"] and r["outcome"] == "pass"]
    assert rows and all("worked out from the model" in str(r.get("rests_on")) for r in rows), rows


def test_a_swing_read_from_a_door_out_passes_only_with_outdoor_areas_ruled_out():
    """The coordinator (#369): a door's way of egress read from a door to outside being only a way out (that door, marked
    an exterior exit door or derived as a stair's door out, and the stair's entry door read from it) could be reversed
    by a patio's occupants coming in (1004.7): never a pass while occupied outdoor areas aren't ruled out, marked or
    derived (the same gap on main for marked doors)."""
    from model_measurement.routes import measure
    from rule_format.parts import rows
    from rule_format.rulebook import load
    import make_ny_build_data as build
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    (rule,) = [r for r in load(ny / "5_building_code_rules/drafted/general/chapter_10.yaml")["rules"]
               if r["id"] == "general.bc_1010_1_2_1_direction_of_swing"]
    allowed = Context.for_jurisdiction(ny).allowed()
    for marked in (True, False):
        desc = build.interior_of()
        for d in desc["doors"]:
            d["swings_into"] = d["sides"][1]
            if d["id"] in ("L1WO", "L1EO"):
                room = next(s for s in d["sides"] if s != "outside")
                if marked:
                    d.update(exit_kind="exterior_at_discharge", exit_id=room)
                else:
                    d.pop("exit_kind", None), d.pop("exit_id", None)
        every = measure(desc, ground={"flat": 0.0})["parts"]["means_of_egress_door"]
        others = [p for p in every if p["id"] not in ("L1WO", "L1EO", "L1W", "L1E")]   # (a skeptic: measured on every
        assert others and all(p["measures"]["moe_door_egress_by_outside_door"] is False for p in others)   # door)
        doors = [p for p in every if p["id"] in ("L1WO", "L1EO", "L1W", "L1E")]
        assert all(p["measures"].get("moe_door_egress_by_outside_door") is True for p in doors), marked
        base = {"occupancy_group": "R-2", "occupancy_group_i4": False, "other_occupancy_present": True}
        unstated = {r["id"]: r["outcome"] for r in rows(rule, {"means_of_egress_door": doors}, base, allowed)}
        ruled_out = {r["id"]: r["outcome"] for r in rows(rule, {"means_of_egress_door": doors},
                                                         {**base, "occupied_outdoor_areas": False}, allowed)}
        assert set(unstated.values()) == {"needs_review"}, (marked, unstated)
        assert set(ruled_out.values()) == {"pass"}, (marked, ruled_out)
