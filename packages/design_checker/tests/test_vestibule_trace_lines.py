"""A pass resting on a stair traced through its vestibule's door out says so (the vestibule trace's round 2: 1031.2
passed on it silently, its escape openings set aside on the stair's two exits)."""
import copy
import sys
from pathlib import Path

from design_checker import egress
from rule_format.rulebook import REPO, Context

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement/tests"))
from routes_layouts import door, rect, room  # noqa: E402
from test_routes_exits_reached import corridor, outline  # noqa: E402


def test_1031_2_resting_on_a_stair_through_its_vestibule_says_so():
    d = corridor(exits=("x",))
    d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                   room("V", rect(44.5, -6.5, 52, -0.5), use="lobby", lockable=True)]
    d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                   door("sv", (44.25, -3.5), (0, 1), ("S", "V"), exit_id="S", kind="exit_enclosure"),
                   door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]
    d["story_outlines"] = [outline(-0.5, -7, 53, 18.5)]
    d["all_levels"] = [dict(x) for x in d["levels"]]
    for r in d["rooms"]:
        if r["id"] in ("b0", "b1", "b2"):
            r["sleeping"] = True
    d["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13", "stories_above_grade_plane": 1,
                     "special_egress_spaces": False, "existing_building_work": False,
                     "corridors_within_dwelling_units": False}
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    got = egress.check(egress.laws(str(place)), copy.deepcopy(d), {"use": "multiple_family", "dwelling_units": 3},
                       Context.for_jurisdiction(place).allowed())
    rows = [r for r in got["rows"] if "1031_2_escape_opening_where" in r["rule"] and r["outcome"] == "pass"]
    assert rows and all("through V" in str(r.get("rests_on")) for r in rows), rows
