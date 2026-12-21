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


def _one_floor():
    """One room at 0 with a window 78 in up, the ground at 0, "no stairs" and one level listed: R-2."""
    d = _desc(frame={"left": 0, "right": 30, "bottom": 78, "top": 118}, fall_prevention="none")
    d["rooms"][0]["floor_elevation"] = 0
    d["stairs"] = []
    d["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}]
    return d


def test_a_count_of_stories_the_check_gives_refuses_no_stairs_for_the_windows():
    """Confirming skeptic of round 4 (P2): a count of two stories given only in the check's values made the stair
    rules refuse "no stairs" while the windows took it (a sill 78 in above the floor, maybe 24 in above an undrawn
    landing, read not applicable). The check's count reaches the windows now."""
    assert egress._escape_openings(_one_floor())["parts"]["window"][0]["measures"]["window_sill_above_floor"] == 78.0
    got = egress._escape_openings(_one_floor(), 2)["parts"]["window"][0]
    assert "window_sill_above_floor" not in got["measures"]


def test_levels_whose_ids_cant_be_read_count_as_more_than_one():
    """Confirming skeptic of round 4 (P3): two levels with no ids read as one."""
    d = _one_floor()
    d["levels"] = [{"name": "Level 1", "elevation": 0}, {"name": "Level 2", "elevation": 120}]
    got = egress._escape_openings(d)["parts"]["window"][0]
    assert "window_sill_above_floor" not in got["measures"]


def test_a_houses_trusted_no_sleeping_lofts_claim_lets_the_floor_bound_stand():
    """A house's "no sleeping lofts" tick stands for `sleeping_lofts: []` for its windows' floor bound (GOD-99), as its
    no-ramps and no-ladders ticks do for the stairs; without it the bound isn't taken."""
    import sys
    from pathlib import Path
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement" / "tests"))
    from test_interior_windows import _low
    d = _low()
    del d["sleeping_lofts"], d["ramps"], d["alternating_tread_devices"], d["ships_ladders"]
    tick = lambda kind: {"kind": kind, "source": "ticked by the architect"}
    d["has_none"] = [tick("ramp"), tick("alternating_tread_device"), tick("ships_ladder")]
    part = egress._house_windows(d)["parts"][0]
    assert "window_floor_above_grade_most" not in part["more"] and part["measures"]["window_floor_proved_within_48"] is False
    d["has_none"].append(tick("sleeping_loft"))
    assert egress._house_windows(d)["parts"][0]["more"]["window_floor_above_grade_most"] == 12
