"""The Building Code check's windows (section group 7f, BCNYS 1015.8): every opening that isn't a door reaches the
rule as a window part of its own, its id marked so it never shares one with the escape opening it may also be; a
window with no id keeps none, so its rows say it has none (review round 1: it read "None (window)" and passed)."""

from design_checker import egress
from rule_format import parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"


def _desc(**window):
    w = {"id": "w", "name": "Window", "room": "r", "escape": False, "operation": "casement",
         "frame": {"left": 0, "right": 30, "bottom": 140, "top": 180},
         "hinged": {"side": "left", "open_angle": 90, "sash_width": 30, "sash_thickness": 2, "hinge_offset": 0},
         "ground_outside": 0, "fall_prevention": "astm_f2090_fall_prevention_device"}
    w.update(window)
    return {"format": "gordium.interior/1", "units": "in",
            "rooms": [{"id": "r", "name": "Living", "sleeping": False, "floor": [[0, 0], [120, 0], [120, 120], [0, 120]],
                       "floor_elevation": 120, "ceiling_height": 96}],
            "openings": [w, {"id": "d", "name": "Door", "room": "r", "escape": False, "operation": "side_hinged_door"}],
            "openings_complete": True, "ramps": [], "alternating_tread_devices": [], "ships_ladders": [],
            "stairs": [{"id": "far", "nosings": [[[500, 0, 7], [500, 36, 7]], [[510, 0, 14], [510, 36, 14]]]}]}   # a stair away from the room (an upper floor has one)


def _rule():
    return next(r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]
                if r["id"] == "general.bc_1015_8_window_openings")


def test_each_window_is_a_part_of_its_own_and_a_door_is_none():
    got = egress._escape_openings(_desc())["parts"]["window"]
    assert [p["id"] for p in got] == ["w (window)"] and got[0]["more"]["described_id"] == "w"
    rows = parts.rows(_rule(), {"window": got}, {"occupancy_group": "R-2"}, Context.for_jurisdiction(NY).allowed())
    assert [r["outcome"] for r in rows] == ["pass"]                # a 20 in sill 140 in up, an F2090 device


def test_a_window_with_no_id_keeps_none_and_never_passes():
    got = egress._escape_openings(_desc(id=None))["parts"]["window"]
    assert got[0]["id"] is None
    rows = parts.rows(_rule(), {"window": got}, {"occupancy_group": "R-2"}, Context.for_jurisdiction(NY).allowed())
    assert [r["outcome"] for r in rows] == ["needs_review"]
