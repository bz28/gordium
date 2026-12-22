"""Whose egress passes through each room (GOD-130; 2025 BCNYS 1004.2, "the cumulative occupant load shall be the
total of occupant loads of all spaces that egress through it"): serves.room_passed, worked on the story's rooms and
doors as the doors' loads are. `may`: every room from which a walk may come in through a door of the room with a way
out beyond it; `must`: those with no way out once the room is taken away. Every set worked by hand from the layout.
Feet in the layouts."""

import sys
from pathlib import Path

from model_measurement.routes import measure
from model_measurement.routes.serves import Serves, room_passed
from model_measurement.routes.stops import STOPS, Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room, story  # noqa: E402


def _is_exit(st, rid):
    return any(d.exit_kind == "exit_enclosure" and d.exit_id == rid for d in st.doors.values())


def apartment(second_door=False):
    """A corridor C (0-40 x 0-6) with its exit to outside at (20, -0.25); a living room L (0-20 x 6.5-20) off it by
    door lc at (10, 6.25); off the living room a bedroom B (0-10 x 20.5-30, door bl at (5, 20.25)) and a closet K
    (10.5-20 x 20.5-30, door kl at (15, 20.25)); a second apartment's room M (20.5-40 x 6.5-20, door mc at (30,
    6.25)). `second_door`: the bedroom has its own exit door to outside, bo at (-0.25, 25)."""
    rooms = [room("C", rect(0, 0, 40, 6)), room("L", rect(0, 6.5, 20, 20), use="other", pass_through=True),
             room("B", rect(0, 20.5, 10, 30), use="other"), room("K", rect(10.5, 20.5, 20, 30), use="closet"),
             room("M", rect(20.5, 6.5, 40, 20), use="other")]
    doors = [door("x", (20, -0.25), (1, 0), ("C", "outside"), exit_id="A"),
             door("lc", (10, 6.25), (1, 0), ("L", "C")), door("bl", (5, 20.25), (1, 0), ("B", "L")),
             door("kl", (15, 20.25), (1, 0), ("K", "L")), door("mc", (30, 6.25), (1, 0), ("M", "C"))]
    if second_door:
        doors.append(door("bo", (-0.25, 25), (0, 1), ("B", "outside"), exit_id="B2"))
    return description(rooms, doors)


def _passed(desc):
    st = story(desc)
    from model_measurement.routes.paths import StoryRoutes
    StoryRoutes(st, 12.0)
    return room_passed(st, {}, set(), False, _is_exit)


def test_the_bedroom_and_closet_leave_through_the_living_room_and_must():
    got = _passed(apartment())
    # by hand: B and K open only into L, L into C, C out: both may and must pass L; M and C never enter L with a way
    # out beyond it (L's far side, B and K, holds no exit)
    assert got["L"] == Serves(may=["B", "K"], must=["B", "K"], other_levels=[], outside=[], placed=[])
    # the corridor: everyone but itself may and must (its exit door is the only way out)
    assert got["C"].may == ["B", "K", "L", "M"] and got["C"].must == ["B", "K", "L", "M"]
    assert got["B"].may == [] and got["K"].may == [] and got["M"].may == []


def test_a_room_with_its_own_way_out_may_but_need_not_pass():
    """The bedroom with its own door out: it may still leave through the living room (the most) but needn't (the
    least): in `may`, not `must`. The closet still must. And now the corridor's people (C, M) may walk through the
    living room and out the bedroom's door: in the most too, as a door's `may` counts every walk that may cross."""
    got = _passed(apartment(second_door=True))
    assert got["L"].may == ["B", "C", "K", "M"] and got["L"].must == ["K"]


def test_a_stair_that_may_stand_anywhere_brings_other_stories_into_every_room():
    st = story(apartment())
    got = room_passed(st, {}, None, True, _is_exit)
    assert got["L"].other_levels == ["B", "K", "L"]          # any room may hold a stair: other stories may come


def test_the_space_part_carries_it_and_other_stories_are_said():
    desc = apartment()
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    m = measure(desc)
    living = next(p for p in m["parts"]["space"] if p["id"] == "L")
    assert living["more"]["passed_by"] == {"may": ["B", "K"], "must": ["B", "K"], "outside": []}
    desc = apartment()                                     # no stairs list: a stair may stand anywhere
    living = next(p for p in measure(desc)["parts"]["space"] if p["id"] == "L")
    assert "passed_by" not in living["more"]
    assert living["more"]["passed_by_why"] == STOPS["passed_load_other_levels"].format(name="L", rooms="B, K, L")
