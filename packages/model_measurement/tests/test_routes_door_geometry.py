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


# every reason this file's doors give, each with its case here (test_routes_paths.py::test_every_reason_has_a_case)
GEOMETRY_KEYS = {"door_encroachment_not_read", "door_level_not_given", "door_step_floor_not_level",
                 "door_step_floor_unconfirmed", "door_step_other_level", "door_step_outside", "door_step_room_not_read",
                 "door_step_stair_room", "door_step_stairs_floor_unconfirmed", "door_step_stairs_unplaced",
                 "door_step_way_drawn", "door_step_way_unplaced", "door_unit_not_marked", "door_unit_side_off_story"}


def _flat(**door_more):
    """A room 0 to 20 by 0 to 15 on a corridor 15.5 to 23.5 (its door at (10, 15.25)), the corridor's exit west; no
    stairs anywhere (a one-level description stating none)."""
    d = door("d", (10, 15.25), (1, 0), ("r", "c"), width=34 / 12)
    d.update(door_more)
    x = door("x", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="A")
    desc = description([room("r", rect(0, 0, 20, 15), use="other", lockable=True),
                        room("c", rect(0, 15.5, 30, 23.5))], [d, x])
    desc["stairs"] = []
    return _no_ways(desc)


def _no_ways(desc):
    """Ramps, alternating tread devices and ship's ladders given as none (a way not ruled out may stand at any door)."""
    desc.update(ramps=[], alternating_tread_devices=[], ships_ladders=[])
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
    # its own floor is said first, the architect's to fix (review round 1: it was hidden behind the stairs' reason)
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_floor_unconfirmed"].format(name="d", room="r")


def test_a_floor_not_confirmed_elsewhere_names_that_room_for_the_stairs():
    """One room's floor not confirmed leaves where every flight stands unknown (stair_rooms): never compared, and the
    reason names the room, so the architect knows what stops it (review round 1)."""
    desc = _flat()
    desc["rooms"].append(room("q", rect(40, 0, 50, 10)))
    del _rooms(desc)["q"]["floor_elevation"]
    got = _parts(desc)["d"]
    assert "moe_door_floor_step" not in got["measures"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_stairs_floor_unconfirmed"].format(
        name="d", room="q")


def test_a_flight_arriving_where_no_room_covers_it_compares_no_door():
    """A flight rising from Level 1's stair room to Level 2, where no room covers its top (the stair opening left out
    of the hall): the hall may hold its landing, so the hall's door to a bedroom is never compared (review round 1:
    it passed)."""
    s = room("s", rect(0, 0, 10, 20))
    h = room("h", rect(10, 0, 30, 10), level="L2", floor_elevation=10)
    b = room("b", rect(10, 10.5, 30, 20), use="other", level="L2", floor_elevation=10)
    x = door("x", (-0.25, 15), (0, 1), ("s", "outside"), exit_id="A")
    d = door("d", (20, 10.25), (1, 0), ("h", "b"), level="L2")
    desc = _no_ways(description([s, h, b], [x, d]))
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    desc["stairs"] = [{"id": "st", "name": "st", "nosings": [[[1 + 0.4 * i, 2, i * 10 / 16], [1 + 0.4 * i, 6, i * 10 / 16]]
                                                             for i in range(1, 17)]}]
    got = _parts(desc)["d"]
    assert "moe_door_floor_step" not in got["measures"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_stairs_unplaced"].format(name="d")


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
    # this one nosing lands nowhere known, so where the flights stand is unknown too: either way, never compared
    assert got["not_measured"]["moe_door_floor_step"] in (STOPS["door_step_stair_room"].format(name="d", room="r"),
                                                          STOPS["door_step_stairs_unplaced"].format(name="d"))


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
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_other_level"].format(name="d", room="r")


# --- 1005.7.1 -----------------------------------------------------------------------------------------------------------

def test_within_one_unit_only_where_both_rooms_carry_one_unit_mark():
    desc = _flat()
    _rooms(desc)["r"]["unit"], _rooms(desc)["c"]["unit"] = "Apt 1", "Apt  1"     # spacing aside, as the count
    got = _parts(desc)
    assert got["d"]["measures"]["moe_door_within_dwelling_unit"] is True
    assert got["x"]["measures"]["moe_door_within_dwelling_unit"] is False       # a side outside
    _rooms(desc)["c"]["unit"] = "Apt 2"
    assert _parts(desc)["d"]["measures"]["moe_door_within_dwelling_unit"] is False
    for blank in (None, "", "  "):                                                # a blank is never a No
        _rooms(desc)["c"]["unit"] = blank
        got = _parts(desc)["d"]
        assert "moe_door_within_dwelling_unit" not in got["measures"], blank
        assert got["not_measured"]["moe_door_within_dwelling_unit"] == STOPS["door_unit_not_marked"].format(name="d")


def test_within_one_unit_only_where_the_unit_count_takes_the_marks():
    """The count's own checks of what the marks name run first (review round 1): a unit whose rooms are all a use no
    dwelling has (offices) is no dwelling unit, so its doors are never lifted."""
    desc = _flat()
    for r in desc["rooms"]:
        r["unit"], r["function"], r["use"] = "Office 1", "business", "other"
    got = _parts(desc)["d"]
    assert "moe_door_within_dwelling_unit" not in got["measures"]
    assert got["not_measured"]["moe_door_within_dwelling_unit"] == STOPS["units_mark_not_dwelling"].format(
        unit="Office 1")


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
    _rooms(desc)["r"]["floor_elevation"] = -7.5 / 12                # exception 3's 7 3/4 in, the room maybe a porch
    assert _rows("general.bc_1010_1_4_floor_elevation", desc, {})["d"] == "needs_review"
    _rooms(desc)["r"]["floor_elevation"] = -8 / 12                  # past every exception
    assert _rows("general.bc_1010_1_4_floor_elevation", desc, {})["d"] == "fail"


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


def test_an_unmarked_room_elsewhere_on_the_story_leaves_two_marked_rooms_one_unit():
    """The count refuses a story with a room left unmarked (it may be a unit's), but that changes neither marked room's
    unit: the door between two rooms marked "101" is within unit 101 all the same (the twelve-unit building's stair
    rooms carry no unit mark)."""
    desc = _flat()
    _rooms(desc)["r"]["unit"] = _rooms(desc)["c"]["unit"] = "101"
    desc["rooms"].append(room("q", rect(40, 0, 50, 10), use="other"))     # no mark, no function
    assert _parts(desc)["d"]["measures"]["moe_door_within_dwelling_unit"] is True


def test_a_room_not_read_on_the_story_leaves_the_unit_unknown_and_never_crashes():
    """Review round 2: an unread room sits in the story as None; the count refuses the story (units_on's guard), and
    the door's unit is not measured, never a crash."""
    desc = _flat()
    _rooms(desc)["r"]["unit"] = _rooms(desc)["c"]["unit"] = "101"
    q = room("q", rect(40, 0, 50, 10))
    del q["floor_unconfirmed"]                              # a room the floor can't read
    desc["rooms"].append(q)
    got = _parts(desc)["d"]
    assert "moe_door_within_dwelling_unit" not in got["measures"]
    assert got["not_measured"]["moe_door_within_dwelling_unit"].startswith(STOPS["story_not_measured"].split("{")[0])


def test_a_door_level_that_isnt_a_name_never_crashes():
    desc = _flat(level=["L1"])
    _rooms(desc)["r"]["unit"] = _rooms(desc)["c"]["unit"] = "101"
    got = _parts(desc)["d"]
    assert "moe_door_within_dwelling_unit" not in got["measures"]


def test_marks_alike_but_for_capitals_or_spacing_are_not_known():
    desc = _flat()
    _rooms(desc)["r"]["unit"], _rooms(desc)["c"]["unit"] = "Apt 1", "APT1"
    got = _parts(desc)["d"]
    assert got["not_measured"]["moe_door_within_dwelling_unit"] == STOPS["units_mark_alike"].format(names="APT1, Apt 1")


def test_the_second_sides_own_floor_is_said_before_the_stairs():
    desc = _flat()
    _rooms(desc)["c"]["floor_slope"] = 1 / 40
    desc["rooms"].append(room("q", rect(40, 0, 50, 10)))
    del _rooms(desc)["q"]["floor_elevation"]
    got = _parts(desc)["d"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_floor_not_level"].format(name="d", room="c")


def test_a_flight_placed_in_a_room_beside_the_door_is_never_compared():
    """A flight from Level 1's room s up to Level 2, its top covered by Level 2's hall h: s holds it, so the door
    between s and a Level 1 room r is never compared (its floor at the door may be the stair's landing)."""
    s = room("s", rect(0, 0, 10, 20))
    r = room("r", rect(10, 0, 30, 20), use="other")
    h = room("h", rect(0, 0, 30, 20), level="L2", floor_elevation=10)
    x = door("x", (-0.25, 15), (0, 1), ("s", "outside"), exit_id="A")
    d = door("d", (10, 10), (0, 1), ("s", "r"))
    desc = _no_ways(description([s, r, h], [x, d]))
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    desc["stairs"] = [{"id": "st", "name": "st", "nosings": [[[1 + 0.4 * i, 2, i * 10 / 16], [1 + 0.4 * i, 6, i * 10 / 16]]
                                                             for i in range(1, 17)]}]
    got = _parts(desc)["d"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_stair_room"].format(name="d", room="s")



def test_a_mark_naming_several_units_says_so():
    desc = _flat()
    _rooms(desc)["r"]["unit"], _rooms(desc)["c"]["unit"] = "1A, 1B", "1A"
    got = _parts(desc)["d"]
    assert got["not_measured"]["moe_door_within_dwelling_unit"].startswith(STOPS["units_mark_several"].split("{")[0])
    assert "carries no unit mark" not in got["not_measured"]["moe_door_within_dwelling_unit"]


def test_a_ramp_or_ladder_not_ruled_out_compares_no_door():
    """Review round 3: a ramp, alternating tread device or ship's ladder not ruled out may stand at any door, its floor
    there the way's: never a pass (nor a fail) on the rooms' floors."""
    for key in ("ramps", "alternating_tread_devices", "ships_ladders"):
        for given in (None, [{"id": "w"}]):
            desc = _flat()
            if given is None:
                del desc[key]
            else:
                desc[key] = given
            got = _parts(desc)["d"]
            assert "moe_door_floor_step" not in got["measures"], (key, given)
            assert "may stand at the door d" in got["not_measured"]["moe_door_floor_step"], (
                key, given)
            if given is None:                         # not ruled out, none drawn: the unplaced words, never the drawn
                why = got["not_measured"]["moe_door_floor_step"]
                assert why.endswith(STOPS["door_step_way_unplaced"].split("{name}")[1]), key
                assert "door d" in why and ": one may stand" not in why, key


def test_a_door_with_no_id_is_paired_with_its_own_sides():
    desc = _flat()
    desc["doors"][0].pop("id")
    got = measure(desc)["parts"]["means_of_egress_door"][0]
    assert got["measures"]["moe_door_floor_step"] == 0


def test_a_drawn_ramp_says_its_place_isnt_read_not_tick_none():
    """Review round 4: a ramp drawn is Gordium's gap (where it stands isn't read yet), never "tick no ramps"."""
    desc = _flat()
    desc["ramps"] = [{"id": "w"}]
    why = _parts(desc)["d"]["not_measured"]["moe_door_floor_step"]
    assert why == STOPS["door_step_way_drawn"].format(name="d", ways="a ramp drawn (where it stands isn't read yet)")
    assert "This house has no ramps" not in why


def test_a_door_naming_no_level_says_so():
    desc = _flat()
    desc["doors"][0].pop("level")
    got = _parts(desc)["d"]
    assert "moe_door_floor_step" not in got["measures"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_level_not_given"].format(name="d")


def test_one_unit_on_both_sides_of_a_door_whose_level_isnt_a_story_is_never_lifted():
    """Both rooms marked one unit, but the door's level isn't a story read: the unit count's checks can't run there."""
    desc = _flat()
    _rooms(desc)["r"]["unit"] = _rooms(desc)["c"]["unit"] = "Apt 1"
    desc["doors"][0]["level"] = "not a level"
    got = _parts(desc)["d"]
    assert "moe_door_within_dwelling_unit" not in got["measures"]
    assert got["not_measured"]["moe_door_within_dwelling_unit"] == STOPS["door_unit_side_off_story"].format(name="d")


def test_a_side_that_isnt_read_as_a_room_is_never_compared():
    """A side whose room isn't read (here, its level not given) names that room: its floor isn't known."""
    desc = _flat()
    _rooms(desc)["r"]["level"] = None
    got = _parts(desc)["d"]
    assert "moe_door_floor_step" not in got["measures"]
    assert got["not_measured"]["moe_door_floor_step"] == STOPS["door_step_room_not_read"].format(name="d", room="r")
