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
