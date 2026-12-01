"""The facts the routes read where a stair discharges through the level of exit discharge (BCNYS 1028.2,
model_measurement routes/discharge_level.py): passed from the check, the sprinkler systems as they count and the stated
construction, never a fact not stated."""
import pytest

from design_checker import egress


@pytest.fixture(autouse=True)
def credit_on(monkeypatch):
    """The 1028.2 credit switched on for these tests of what rests on it (it is off: discharge_level.CREDIT)."""
    from model_measurement.routes import discharge_level
    monkeypatch.setattr(discharge_level, "CREDIT", True)


def test_the_routes_get_the_sprinklers_as_they_count_and_the_stated_construction():
    interior = {"building": {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13",
                             "discharge_level_separated_below": True}}
    got = egress._route_facts(interior, {})
    assert got["sprinklered_903_3_1_1"] is True and got["discharge_level_separated_below"] is True
    assert "discharge_vestibule_fire_partition" not in got                      # not stated: not known
    r13 = egress._route_facts({"building": {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r"}}, {})
    assert r13.get("sprinklered_903_3_1_2") is not True                         # its limits not stated: not counted
    assert egress._route_facts(None, {"discharge_vestibule_fire_partition": True}) == {
        "discharge_vestibule_fire_partition": True}                             # a fact sent in the check's values


def test_a_row_passing_on_a_stair_through_the_level_says_the_reading_1031_2_too():
    """1028 round 2, skeptic A: 1031.2 (an escape opening in each sleeping room, R-2 excepted where the story has two
    exits) passed on a stair counted through the level of exit discharge without saying the reading it rests on."""
    import copy
    import sys
    from pathlib import Path
    from rule_format.rulebook import REPO, Context
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement/tests"))
    import test_routes_discharge_level as T
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    d = copy.deepcopy(T.building())
    for r in d["rooms"]:
        if r["id"] in ("b0", "b1", "b2"):
            r["sleeping"] = True
    d["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13", "stories_above_grade_plane": 2,
                     "special_egress_spaces": False, "existing_building_work": False,
                     "discharge_level_separated_below": True, "corridors_within_dwelling_units": False}
    got = egress.check(egress.laws(str(place)), d, {"use": "multiple_family", "dwelling_units": 6},
                       Context.for_jurisdiction(place).allowed(), ground=T.GROUND)
    passing = [r for r in got["rows"] if "1031_2_escape_opening_where" in r["rule"] and r["outcome"] == "pass"]
    assert passing and all("1028.2" in str(r.get("rests_on")) for r in passing), passing


def test_an_openings_rows_passing_on_its_rooms_one_exit_figure_say_the_reading_too():
    """1028 round 3, skeptic B: 1031.3's size rows are set aside where the room's story has two exits (R-2), and the
    opening's copy of that figure didn't carry the reading it rests on: a 6 in window passed silently."""
    import copy
    import sys
    from pathlib import Path
    from rule_format.rulebook import REPO, Context
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement/tests"))
    import test_routes_discharge_level as T
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    d = copy.deepcopy(T.building())
    for r in d["rooms"]:
        if r["id"] in ("b0", "b1", "b2"):
            r["sleeping"] = True
    d["openings"] = [{"id": "w1", "name": "Window 1", "room": "b0", "escape": True, "operation": "casement",
                      "frame": {"left": 0, "right": 0.5, "bottom": 2, "top": 2.5},
                      "hinged": {"side": "right", "open_angle": 90, "sash_width": 0.5, "sash_thickness": 0.125,
                                 "hinge_offset": 0},
                      "ground_outside": 0}]
    d["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13", "stories_above_grade_plane": 2,
                     "special_egress_spaces": False, "existing_building_work": False,
                     "discharge_level_separated_below": True, "corridors_within_dwelling_units": False}
    got = egress.check(egress.laws(str(place)), d, {"use": "multiple_family", "dwelling_units": 6},
                       Context.for_jurisdiction(place).allowed(), ground=T.GROUND)
    passing = [r for r in got["rows"] if "1031_3" in r["rule"] and r.get("part") == "escape_opening"
               and r["outcome"] == "pass"]
    assert all("1028.2" in str(r.get("rests_on")) for r in passing), passing
