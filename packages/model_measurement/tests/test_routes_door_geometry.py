"""Door geometry from data the host already sends (GOD-106): each door part's `moe_door_floor_step` (BCNYS 1010.1.4),
`moe_door_within_dwelling_unit` (1005.7.1 exception 2) and `moe_door_encroachment_most` (1005.7.1),
model_measurement/routes/doors.py. Never a false pass: a floor not confirmed, a stair beside the door, a door to the
outside, an unmarked unit, a swinging door's reach: not measured, so the rule needs review."""

import copy
import sys
from pathlib import Path

import pytest

from model_measurement.routes import measure
from model_measurement.routes.stops import STOPS

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402


def _flat(**door_more):
    """A room 0 to 20 by 0 to 15 on a corridor 15.5 to 23.5 (its door at (10, 15.25)), the corridor's exit west; no
    stairs anywhere (a one-level description stating none)."""
    d = door("d", (10, 15.25), (1, 0), ("r", "c"), width=34 / 12)
    d.update(door_more)
    x = door("x", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="A")
    desc = description([room("r", rect(0, 0, 20, 15), use="other", lockable=True),
                        room("c", rect(0, 15.5, 30, 23.5))], [d, x])
    desc["stairs"] = []
    return desc


def _parts(desc):
    return {p["id"]: p for p in measure(desc)["parts"]["means_of_egress_door"]}


def _rooms(desc):
    return {r["id"]: r for r in desc["rooms"]}


# --- 1010.1.4: the floors either side ----------------------------------------------------------------------------------

def test_two_confirmed_level_floors_at_one_elevation_step_zero():
    assert _parts(_flat())["d"]["measures"]["moe_door_floor_step"] == 0


def test_within_a_sixteenth_is_the_same_floor_and_more_is_measured_in_inches():
    desc = _flat()
    _rooms(desc)["r"]["floor_elevation"] = (1 / 32) / 12
    assert _parts(desc)["d"]["measures"]["moe_door_floor_step"] == 0
    _rooms(desc)["r"]["floor_elevation"] = -14 / 12                   # a sunken room 14 in down
    assert _parts(desc)["d"]["measures"]["moe_door_floor_step"] == pytest.approx(14)
    _rooms(desc)["r"]["floor_elevation"] = 0.375 / 12
    assert _parts(desc)["d"]["measures"]["moe_door_floor_step"] == pytest.approx(0.375)


def test_a_door_to_the_outside_is_never_measured():
    """The ground or landing outside a door isn't read: never a pass on the inside floor alone (the twelve-unit
    building's entrances swing out over ground 6 in below, expected.yaml's not_planted 1010.1.4)."""
    got = _parts(_flat())["x"]
    assert "moe_door_floor_step" not in got["measures"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_outside"].format(name="x")


def test_a_floor_the_host_didnt_confirm_is_never_compared():
    desc = _flat()
    del _rooms(desc)["r"]["floor_elevation"]              # the host sends it only when one slab top agrees
    desc["rooms"][0]["floor_not_read"] = None
    got = _parts(desc)["d"]
    assert "moe_door_floor_step" not in got["measures"]


def test_a_sloped_floor_part_on_no_slab_or_a_small_change_in_level_is_not_level():
    for change in ({"floor_slope": 1 / 40}, {"level_change_reading": "a slab 1/8 in up stands in it"},
                   {"floor_unconfirmed": [[[1, 1], [3, 1], [3, 3], [1, 3]]]}):
        desc = _flat()
        _rooms(desc)["r"].update(change)
        got = _parts(desc)["d"]
        assert "moe_door_floor_step" not in got["measures"], change
        assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_floor_not_level"].format(
            name="d", room="r"), change


def test_a_room_a_flight_stands_in_is_never_compared():
    """1010.1.4 exception 1: a unit's door may open at the top step of an interior flight; and a stair room's floor at
    the door is the stair's landing, not the room's slab: not measured."""
    desc = _flat()
    desc["stairs"] = [{"id": "s", "name": "s", "nosings": [[[2, 2, 0.6], [6, 2, 0.6]]]}]
    got = _parts(desc)["d"]
    assert "moe_door_floor_step" not in got["measures"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_stair_room"].format(name="d", room="r")


def test_where_the_stairs_stand_isnt_known_nothing_is_compared():
    desc = _flat()
    del desc["stairs"]                                     # no stairs list: a flight may stand anywhere
    got = _parts(desc)["d"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_stairs_unplaced"].format(name="d")


def test_a_room_read_on_another_level_than_the_door_is_not_compared():
    desc = _flat()
    desc["levels"].append({"id": "L0", "name": "Level 0", "elevation": -10})
    _rooms(desc)["r"]["level"] = "L0"
    got = _parts(desc)["d"]
    assert "moe_door_floor_step" not in got["measures"]


# --- 1005.7.1 -----------------------------------------------------------------------------------------------------------

def test_within_one_unit_only_where_both_rooms_carry_one_unit_mark():
    desc = _flat()
    _rooms(desc)["r"]["unit"], _rooms(desc)["c"]["unit"] = "Apt 1", "apt  1"     # capitals and spacing aside
    got = _parts(desc)
    assert got["d"]["measures"]["moe_door_within_dwelling_unit"] is True
    assert got["x"]["measures"]["moe_door_within_dwelling_unit"] is False       # a side outside
    _rooms(desc)["c"]["unit"] = "Apt 2"
    assert _parts(desc)["d"]["measures"]["moe_door_within_dwelling_unit"] is False
    for blank in (None, "", "  ", "1A, 1B"):                                      # a blank is never a No
        _rooms(desc)["c"]["unit"] = blank
        got = _parts(desc)["d"]
        assert "moe_door_within_dwelling_unit" not in got["measures"], blank
        assert got["not_measured"]["moe_door_within_dwelling_unit"] == STOPS["door_unit_not_marked"].format(name="d")


def test_only_a_pocket_door_has_its_reach_measured():
    assert _parts(_flat(operation="pocket"))["d"]["measures"]["moe_door_encroachment_most"] == 0
    for op in ("side_hinged", "sliding", "folding", "other"):
        got = _parts(_flat(operation=op))["d"]
        assert "moe_door_encroachment_most" not in got["measures"], op
        assert got["not_measured"]["moe_door_encroachment_most"] == STOPS["door_encroachment_not_read"].format(
            name="d"), op
    got = _parts(_flat())["d"]
    assert got["not_measured"]["moe_door_encroachment_most"] == STOPS["door_operation_not_given"].format(name="d")


# --- the rules, end to end through the checker's own evaluation ----------------------------------------------------------

def _rule(rid):
    from rule_format.rulebook import load
    root = Path(__file__).resolve().parents[3]
    path = root / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general.yaml"
    return next(r for r in load(path)["rules"] if r["id"] == rid)


def _rows(rid, desc, given):
    from rule_format.parts import rows
    parts = measure(desc)["parts"]
    return {r.get("id"): r["outcome"] for r in rows(_rule(rid), parts, given, {"occupancy_group": [given.get(
        "occupancy_group")]} if given.get("occupancy_group") else {})}


def test_1010_1_4_passes_one_floor_fails_a_big_step_and_never_settles_a_door_out():
    desc = _flat()
    got = _rows("general.bc_1010_1_4_floor_elevation", desc, {})
    assert got == {"d": "pass", "x": "needs_review"}
    _rooms(desc)["r"]["floor_elevation"] = -14 / 12
    assert _rows("general.bc_1010_1_4_floor_elevation", desc, {})["d"] == "fail"
    _rooms(desc)["r"]["floor_elevation"] = -7 / 12                  # exception 6's 7 in: a person's check
    assert _rows("general.bc_1010_1_4_floor_elevation", desc, {})["d"] == "needs_review"


def test_1005_7_1_lifts_a_door_within_an_r2_unit_and_reviews_every_swinging_door():
    desc = _flat(operation="side_hinged")
    _rooms(desc)["r"]["unit"] = _rooms(desc)["c"]["unit"] = "101"
    got = _rows("general.bc_1005_7_1_door_encroachment", desc, {"occupancy_group": "R-2"})
    assert got["d"] == "not_applicable" and got["x"] == "needs_review"
    assert _rows("general.bc_1005_7_1_door_encroachment", desc, {"occupancy_group": "B"})["d"] == "needs_review"
    _rooms(desc)["c"]["unit"] = None
    assert _rows("general.bc_1005_7_1_door_encroachment", desc, {"occupancy_group": "R-2"})["d"] == "needs_review"
    desc = _flat(operation="pocket")
    assert _rows("general.bc_1005_7_1_door_encroachment", desc, {"occupancy_group": "B"})["d"] == "pass"
