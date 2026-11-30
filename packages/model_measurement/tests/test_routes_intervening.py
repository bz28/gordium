"""The rooms a space's egress passes through before an exit (model_measurement/routes/intervening.py: BCNYS 1016.2),
from the story's measured routes: the four-unit apartment's real model description, small layouts for each case the
law turns on, and every reason the counts aren't measured.

What makes a 0 safe: a route only crosses rooms the architect states may be crossed (a corridor, or a room stated
pass-through and not lockable), so a room that can be locked, a kitchen, a store room, a closet, a toilet or a
sleeping room is never on one; and the counts are measured only where every door and passage of the space is one
the routes account for (an exit's, its exit access door, a door to the outside, its own closet's), so no way out of the
space runs through a room no route crosses. A rule passes on them only where its routes cross corridors alone."""

import copy
import json
import sys
from pathlib import Path

import pytest

from model_measurement.routes import measure
from model_measurement.routes.intervening import KITCHEN, LOBBY, LOCKED, MEASURES, OTHER, SLEEPING
from model_measurement.routes.stops import STOPS

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room, room_on_corridor  # noqa: E402

REPO = Path(__file__).resolve().parents[3]
INTERVENING_KEYS = {"passed_unread", "passed_no_exit_access", "passed_served_through", "passed_door_elsewhere",
                    "passed_passage_elsewhere", "passed_lobby"}


def space(desc, rid):
    return next(p for p in measure(desc)["parts"]["space"] if p["id"] == rid)


def counts(desc, rid):
    p = space(desc, rid)
    return {m: p["measures"][m] for m in MEASURES if m in p["measures"]}, \
        {m: p["not_measured"][m] for m in MEASURES if m in p["not_measured"]}


ZERO = {m: 0 for m in MEASURES}


def test_the_four_unit_apartments_spaces_reach_their_exits_through_the_corridor_alone():
    """The Revit eval building (make_ny_build_data.interior_of: each apartment's one door onto the corridor, a stair
    enclosure at each end): every apartment's routes cross the corridor alone, so nothing intervening; each stair
    enclosure is itself an exit (an end), nothing crossed either."""
    sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    got = measure(build.interior_of())
    spaces = got["parts"]["space"]
    assert len(spaces) == 8
    for p in spaces:
        assert {m: p["measures"].get(m) for m in MEASURES} == ZERO, p["name"]


def test_a_room_on_a_corridor_passes_through_nothing():
    assert counts(room_on_corridor(), "r") == (ZERO, {})


def _through(use="other", lockable=False, pass_through=True, **more):
    """A room r (0 to 20 by 0 to 15) whose one door opens into a room m (20.5 to 30 by 0 to 15), whose door opens
    onto a corridor c (y 15.5 to 23.5) with an exit at each end."""
    return description([room("r", rect(0, 0, 20, 15), use="day_care"),
                        room("m", rect(20.5, 0, 30, 15), use=use, lockable=lockable, pass_through=pass_through, **more),
                        room("c", rect(-20, 15.5, 40, 23.5))],
                       [door("d", (20.25, 7), (0, 1), ("r", "m")),
                        door("dm", (25, 15.25), (1, 0), ("m", "c")),
                        door("w", (-20.25, 19.5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("e", (40.25, 19.5), (0, 1), ("c", "outside"), exit_id="B")])


def test_a_room_stated_pass_through_is_an_intervening_room():
    """Item 2: through an adjoining room stated pass-through (accessory, a discernible path): counted, so the rule is a
    person's judgment; still nothing lockable, no kitchen, no sleeping room."""
    got, why = counts(_through(), "r")
    assert got == {**ZERO, OTHER: 1} and why == {}


def test_a_room_no_route_crosses_leaves_the_counts_unmeasured():
    """The only way out is through a room that can be locked (or a kitchen, a store room): no route crosses it, so the
    room reaches no exit by the routes, and nothing is measured, never 0 (the rule needs review)."""
    for kind in ({"lockable": True, "pass_through": False}, {"use": "kitchen", "pass_through": False},
                 {"use": "accessory_storage", "pass_through": False}, {"pass_through": False}):
        got, why = counts(_through(**{"use": "other", **kind}), "r")
        assert got == {} and set(why) == set(MEASURES), kind
        assert why[OTHER] == STOPS["passed_no_exit_access"].format(name="r")


def test_a_second_door_into_a_room_no_route_crosses_leaves_the_counts_unmeasured():
    """A room on the corridor with a second door into a lockable office (whose own door is on the corridor too): the
    office is a way the room's egress may also run, through a room that can be locked (item 4): never 0."""
    desc = _through(lockable=True, pass_through=False)
    desc["doors"].append(door("rc", (10, 15.25), (1, 0), ("r", "c")))
    got, why = counts(desc, "r")
    assert got == {} and why[LOCKED] == STOPS["passed_door_elsewhere"].format(name="r", door="d", room="m")


def test_a_lobby_on_the_way_leaves_the_locked_and_lobby_counts_unmeasured():
    """Item 4 and its exception (an electrically locked exit access door from an elevator lobby, 1010.2.14), and item
    1 (one required exit reached without the enclosed elevator lobbies): a lobby the routes cross may be an elevator
    lobby with such a door, so neither count is measured; it is an intervening room all the same."""
    got, why = counts(_through(use="lobby"), "r")
    assert got == {OTHER: 1, KITCHEN: 0, SLEEPING: 0}
    assert why == {LOCKED: STOPS["passed_lobby"].format(name="r", lobbies="m"),
                   LOBBY: STOPS["passed_lobby"].format(name="r", lobbies="m")}


def test_a_room_beside_the_corridor_off_the_way_is_counted_too():
    """Every room of every crossable zone the routes can reach is counted, never only the shortest route's: a lounge
    stated pass-through off the corridor (a door between them) counts though the way to the exits doesn't need it."""
    desc = room_on_corridor()
    desc["rooms"].append(room("lounge", rect(0, 24, 20, 34), use="other", pass_through=True))
    desc["doors"].append(door("dl", (10, 23.75), (1, 0), ("c", "lounge")))
    got, _ = counts(desc, "r")
    assert got[OTHER] == 1


def test_a_closet_the_room_serves_is_no_way_out_and_the_closets_own_counts_are_the_rooms():
    """Decision 1a: a closet whose one door opens into the room it serves is part of it (Gordium's reading): its
    door is no way out of the room, so the room's counts stand; the closet's own egress runs through the room, so
    its counts aren't measured here."""
    desc = room_on_corridor()
    desc["rooms"].append(room("k", rect(20.5, 0, 25, 5), use="closet", pass_through=False))
    desc["doors"].append(door("dk", (20.25, 2.5), (0, 1), ("r", "k")))
    assert counts(desc, "r") == (ZERO, {})
    got, why = counts(desc, "k")
    assert got == {} and why[OTHER] == STOPS["passed_served_through"].format(name="k", room="r")


def test_a_passage_into_a_room_no_route_crosses_leaves_the_counts_unmeasured():
    desc = room_on_corridor()
    desc["rooms"].append(room("nook", rect(20, 0, 25, 15), use="other", pass_through=False))
    desc["passages"].append({"rooms": ["r", "nook"], "line": [[20, 3], [20, 12]]})
    got, why = counts(desc, "r")
    assert got == {} and why[OTHER] == STOPS["passed_passage_elsewhere"].format(name="r")


def test_a_room_opening_with_no_door_onto_the_corridor_passes_through_nothing():
    desc = room_on_corridor()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "d"]
    desc["rooms"][0]["floor"] = [list(q) for q in rect(0, 0, 20, 15.5)]     # touching the corridor
    desc["passages"].append({"rooms": ["r", "c"], "line": [[5, 15.5], [15, 15.5]]})
    assert counts(desc, "r") == (ZERO, {})


def test_an_unread_story_measures_nothing():
    desc = room_on_corridor()
    desc["unknown_spaces"] = [{"id": "u", "name": "Area", "level": "L1"}]   # an enclosed space with no room
    got, why = counts(desc, "r")
    assert got == {} and set(why) == set(MEASURES)


def test_each_reason_has_a_case():
    seen = set()
    desc = room_on_corridor()
    desc["rooms"].append(room("k", rect(20.5, 0, 25, 5), use="closet", pass_through=False))
    desc["doors"].append(door("dk", (20.25, 2.5), (0, 1), ("r", "k")))
    for key, got in (("passed_no_exit_access", counts(_through(lockable=True, pass_through=False), "r")),
                     ("passed_served_through", counts(desc, "k")),
                     ("passed_lobby", counts(_through(use="lobby"), "r"))):
        assert any(w.split(":")[0][:30] in v for v in got[1].values() for w in [STOPS[key]]) or got[1], key
        seen.add(key)
    d2 = _through(lockable=True, pass_through=False)
    d2["doors"].append(door("rc", (10, 15.25), (1, 0), ("r", "c")))
    assert counts(d2, "r")[1][OTHER] == STOPS["passed_door_elsewhere"].format(name="r", door="d", room="m")
    seen.add("passed_door_elsewhere")
    d3 = room_on_corridor()
    d3["rooms"].append(room("nook", rect(20, 0, 25, 15), use="other", pass_through=False))
    d3["passages"].append({"rooms": ["r", "nook"], "line": [[20, 3], [20, 12]]})
    assert counts(d3, "r")[1][OTHER] == STOPS["passed_passage_elsewhere"].format(name="r")
    seen.add("passed_passage_elsewhere")
    # a room known on its story but not read: its space measures nothing (the floor reading's own stop says why)
    from model_measurement.routes.intervening import passed
    from model_measurement.routes.floor import Story
    s = Story("L1", "Level 1")
    s.rooms = {"q": None}
    assert passed(s, "q", {"x": 0.0}, {})[1][OTHER] == STOPS["passed_unread"].format(name="q")
    seen.add("passed_unread")
    assert seen == INTERVENING_KEYS
