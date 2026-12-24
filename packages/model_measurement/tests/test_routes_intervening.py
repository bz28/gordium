"""The rooms a space's egress passes through before an exit (model_measurement/routes/intervening.py: BCNYS 1016.2),
from the story's measured routes: the four-unit apartment's real model description, small layouts for each case the
law turns on, and every reason the counts aren't measured.

What makes a 0 safe: a route only crosses rooms the architect states may be crossed (a corridor, or a room stated
pass-through and not lockable), so a room that can be locked, a kitchen, a store room, a closet, a toilet or a
sleeping room is never on one; and the counts are measured only where every door and passage of the space is one
the routes account for (an exit's, its exit access door, a door to the outside, its own closet's), so no way out of the
space runs through a room no route crosses; never for a space that may be a whole dwelling or sleeping unit drawn as one
room (its bedrooms, bathrooms and closets not drawn). A rule passes on them only where the space's routes cross
corridors alone, or it is itself an exit."""

import copy
import json
import sys
from pathlib import Path

import pytest

from model_measurement.routes import measure
from model_measurement.routes.intervening import KITCHEN, LOBBY, LOCKED, MEASURES, OTHER, SLEEPING
from model_measurement.routes.stops import STOPS

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room as _room, room_on_corridor as _room_on_corridor  # noqa: E402


def room(rid, outline, use="corridor", **more):
    """routes_layouts.room, a space stating a function that is no dwelling or sleeping unit's (business): a space that
    may be a whole unit drawn as one room measures nothing (test_a_unit_drawn_as_one_room_measures_nothing)."""
    if use != "corridor":
        more.setdefault("function", "business")
    return _room(rid, outline, use=use, **more)


def room_on_corridor():
    desc = _room_on_corridor()
    desc["rooms"][0]["function"] = "business"
    return desc

REPO = Path(__file__).resolve().parents[3]
INTERVENING_KEYS = {"passed_unread", "passed_no_exit_access", "passed_served_through", "passed_door_elsewhere",
                    "passed_passage_elsewhere", "passed_lobby", "passed_exit_unclear", "passed_unit_inside",
                    "passed_exit_behind", "passed_function_on_the_way",
                    "passed_function_unknown"}


def space(desc, rid):
    return next(p for p in measure(desc)["parts"]["space"] if p["id"] == rid)


def counts(desc, rid):
    p = space(desc, rid)
    return {m: p["measures"][m] for m in MEASURES if m in p["measures"]}, \
        {m: p["not_measured"][m] for m in MEASURES if m in p["not_measured"]}


ZERO = {m: 0 for m in MEASURES}


def test_the_four_unit_apartments_exits_pass_through_nothing_and_its_units_drawn_whole_measure_nothing():
    """The Revit eval building (make_ny_build_data.interior_of): each stair enclosure is itself an exit, nothing crossed;
    each apartment is a whole dwelling unit drawn as one room (function residential), its bedrooms and bathrooms not
    drawn, so what its egress passes through isn't known (item 5): never 0."""
    sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    got = measure(build.interior_of(), ground={"flat": 0.0})  # the eval's stated ground (flat at 0): its stairs' doors out derived (merge train 2)
    spaces = got["parts"]["space"]
    assert len(spaces) == 8
    for p in spaces:
        if p["measures"].get("space_is_exit"):
            assert {m: p["measures"].get(m) for m in MEASURES} == ZERO, p["name"]
        else:
            assert not set(MEASURES) & set(p["measures"]), p["name"]
            assert p["not_measured"][SLEEPING] == STOPS["passed_unit_inside"].format(name=p["name"])


@pytest.mark.parametrize("function", [None, "residential", "dormitory", "institutional_sleeping", "Residential",
                                      "residental", "apartment", 5, ["business"]])
def test_a_unit_drawn_as_one_room_measures_nothing(function):
    desc = room_on_corridor()
    desc["rooms"][0].pop("function")
    if function:
        desc["rooms"][0]["function"] = function
    got, why = counts(desc, "r")
    assert got == {} and why[SLEEPING] == STOPS["passed_unit_inside"].format(name="r")
    desc["rooms"][0]["sleeping"] = True       # a hotel or dormitory room is a whole sleeping unit: still nothing
    assert counts(desc, "r")[0] == {}


def test_an_exit_door_whose_room_is_neither_side_measures_nothing():
    desc = room_on_corridor()
    desc["doors"].append(door("x", (-0.25, 7), (0, 1), ("r", "outside"), exit_id="zz", kind="exit_passageway"))
    got, why = counts(desc, "r")
    assert got == {} and why[OTHER] == STOPS["passed_exit_unclear"].format(name="r", door="x")


def test_a_horizontal_exit_ends_the_walk():
    """Two corridors joined by a horizontal exit door (an exit: an end, never passed through): the rooms beyond it are
    never counted (a lounge stated pass-through off the far corridor)."""
    desc = room_on_corridor()
    desc["rooms"].append(_room("c2", rect(40.5, 15.5, 80, 23.5)))
    desc["rooms"].append(room("lounge", rect(60, 24, 70, 34), use="other", pass_through=True))
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "e"]
    desc["doors"].append(door("h", (40.25, 19.5), (0, 1), ("c", "c2"), exit_id="H", kind="horizontal_exit"))
    desc["doors"].append(door("dl", (65, 23.75), (1, 0), ("c2", "lounge")))
    desc["doors"].append(door("e2", (80.25, 19.5), (0, 1), ("c2", "outside"), exit_id="B"))
    got, why = counts(desc, "r")
    assert got == ZERO, (got, why)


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


def test_an_unread_story_measures_nothing_and_says_why():
    desc = room_on_corridor()
    desc["unknown_spaces"] = [{"id": "u", "name": "Area", "level": "L1"}]   # an enclosed space with no room
    got, why = counts(desc, "r")
    assert got == {} and set(why) == set(MEASURES)
    # (GOD-14: measured round the area as solid, floor.solid: a route may cross it, so the rooms passed aren't known)
    assert all(w.startswith(STOPS["solid_ceiling"].split("{")[0]) for w in why.values()), why


def test_each_reason_has_a_case():
    seen = set()
    desc = room_on_corridor()
    desc["rooms"].append(room("k", rect(20.5, 0, 25, 5), use="closet", pass_through=False))
    desc["doors"].append(door("dk", (20.25, 2.5), (0, 1), ("r", "k")))
    for key, got in (("passed_no_exit_access", counts(_through(lockable=True, pass_through=False), "r")),
                     ("passed_served_through", counts(desc, "k")),
                     ("passed_lobby", counts(_through(use="lobby"), "r"))):
        words = {STOPS[key].format(name=n, room="r", lobbies="m") for n in ("r", "k")}
        assert set(got[1].values()) & words, (key, got[1])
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
    seen |= {"passed_exit_unclear", "passed_unit_inside", "passed_exit_behind", "passed_function_on_the_way",
                    "passed_function_unknown"}
    assert seen == INTERVENING_KEYS


def test_a_passage_into_a_dead_end_corridor_measures_nothing():
    """Review round 2: an opening with no door into a corridor whose only way on is a lockable room with its own exit
    door: no route from the opening reaches an exit, so the space's egress may run through the lockable room (item 4);
    the same layout through a door measures nothing, and so does the opening."""
    desc = room_on_corridor()
    desc["rooms"].append(_room("c2", rect(20, 0, 30, 15)))
    desc["rooms"].append(room("L", rect(30.5, 0, 40, 15), use="other", lockable=True))
    desc["passages"].append({"rooms": ["r", "c2"], "line": [[20, 3], [20, 12]]})
    desc["doors"].append(door("dl", (30.25, 7), (0, 1), ("c2", "L")))
    desc["doors"].append(door("xl", (40.25, 7), (0, 1), ("L", "outside"), exit_id="X"))
    got, why = counts(desc, "r")
    assert got == {} and why[LOCKED] == STOPS["passed_passage_elsewhere"].format(name="r")


def test_a_room_not_read_on_a_read_story_says_why():
    """routes._space_part's room-not-read branch: the five counts carry its reason, never "not measured yet"."""
    desc = room_on_corridor()
    desc["rooms"][0]["floor"] = "not an outline"
    p = space(desc, "r")
    assert not set(MEASURES) & set(p["measures"])
    assert all("not_measured_yet" not in w and w != STOPS["not_measured_yet"] for m, w in p["not_measured"].items()
               if m in MEASURES), p["not_measured"]


@pytest.mark.parametrize("kind", ["exterior_at_discharge"])
def test_an_exterior_exit_door_into_a_room_is_no_end(kind):
    """Review round 3: a door marked an exterior exit that joins two rooms (a store room beyond it, with its own door
    out): the routes stop at it, but the real way out runs through the store room (item 6), so nothing is measured;
    the same where such a door is met on the way, off a corridor."""
    desc = room_on_corridor()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "d"]
    desc["rooms"].append(room("s", rect(20.5, 0, 30, 15), use="accessory_storage"))
    desc["doors"].append(door("rs", (20.25, 7), (0, 1), ("r", "s"), exit_id="R", kind=kind))
    desc["doors"].append(door("so", (30.25, 7), (0, 1), ("s", "outside"), exit_id="S"))
    got, why = counts(desc, "r")
    # (an exterior stair or ramp's door stops the story's routes itself: decision 4)
    assert got == {} and why[KITCHEN] == STOPS["passed_exit_unclear"].format(name="r", door="rs")
    desc = room_on_corridor()
    desc["rooms"].append(room("s", rect(-20, 24, 0, 34), use="accessory_storage"))
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "w"]
    desc["doors"].append(door("cs", (-10, 23.75), (1, 0), ("c", "s"), exit_id="A", kind=kind))
    got, why = counts(desc, "r")
    assert got == {} and why[KITCHEN] == STOPS["passed_exit_unclear"].format(name="r", door="cs")


@pytest.mark.parametrize("use, more", [("accessory_storage", {}), ("kitchen", {}), ("other", {"lockable": True})])
def test_an_exit_reached_only_through_a_room_no_route_crosses_measures_nothing(use, more):
    """Review round 4: the corridor's west exit is reached cleanly, its second only through a store room, a kitchen or
    a room that can be locked at its east end: that exit's way passes through a room 1016.2 may bar (items 4, 6),
    and the story's exit count holds it all the same, so nothing is measured."""
    desc = room_on_corridor()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "e"]
    desc["rooms"].append(room("s", rect(40.5, 15.5, 50, 23.5), use=use, **more))
    desc["doors"].append(door("cs", (40.25, 19.5), (0, 1), ("c", "s")))
    desc["doors"].append(door("so", (50.25, 19.5), (0, 1), ("s", "outside"), exit_id="B"))
    got, why = counts(desc, "r")
    assert got == {} and why[OTHER] == STOPS["passed_exit_behind"].format(name="r", room="s")


@pytest.mark.parametrize("function, measure", [("commercial_kitchen", KITCHEN), ("storage_stock_shipping", KITCHEN),
                                               ("dormitory", SLEEPING)])
def test_a_crossed_room_stating_a_kitchens_or_bedrooms_function_leaves_its_count_out(function, measure):
    for use in ("corridor", "other"):
        desc = _through(use=use, function=function)
        got, why = counts(desc, "r")
        assert measure not in got and why[measure] == STOPS["passed_function_on_the_way"].format(name="r", rooms="m")


@pytest.mark.parametrize("function, canonical, measure", [
    ("Residential", "residential", SLEEPING), (" Commercial_Kitchen ", "commercial_kitchen", KITCHEN),
    ("DORMITORY", "dormitory", SLEEPING), ("Storage_Stock_Shipping\t", "storage_stock_shipping", KITCHEN)])
def test_a_crossed_rooms_function_in_any_case_or_spacing_counts_as_its_listed_word(function, canonical, measure):
    """Review (fix/room-fields-normalised): the function was read as typed, so "Residential" or " Commercial_Kitchen "
    on a crossed room matched neither list and items 5 and 6 counted 0 crossings: a pass. Now read as the floor reads
    it (floor.function_of: trimmed, lower case), the same as the listed word, from a sleeping room too."""
    for sleeping in (False, True):
        for use in ("corridor", "other"):
            want, odd = (_through(use=use, function=f) for f in (canonical, function))
            for d in (want, odd):
                d["rooms"][0]["sleeping"] = sleeping
            assert counts(odd, "r") == counts(want, "r"), (function, use, sleeping)
            got, why = counts(odd, "r")
            assert measure not in got and why[measure] == STOPS["passed_function_on_the_way"].format(name="r",
                                                                                                    rooms="m")


@pytest.mark.parametrize("function", ["Kitchenette", "commercial kitchen", "bedroom", " Kitchen ", 5, ["residential"]])
def test_a_crossed_room_stating_a_function_none_of_the_lists_leaves_items_5_and_6_unmeasured(function):
    """A crossed room stating a function that is none of Table 1004.5's words even trimmed and in lower case (a word
    typed outside the list, not text at all) may be a kitchen or a bedroom: items 5 and 6 need review, never 0. Blank
    text is no mark (test_a_crossed_rooms_blank_function_is_no_mark)."""
    for use in ("corridor", "other"):
        desc = _through(use=use, function=function)
        desc["rooms"][0]["sleeping"] = True
        got, why = counts(desc, "r")
        shown = function.strip().lower() if isinstance(function, str) else function
        for measure in (KITCHEN, SLEEPING):
            assert measure not in got and why[measure] == STOPS["passed_function_unknown"].format(
                name="r", rooms=f"m ({shown!r})"), (function, use, why)
        assert got[OTHER] == (use != "corridor") and got[LOCKED] == 0, (function, got)   # the rest as before


@pytest.mark.parametrize("function", ["Business", " business ", "BUSINESS"])
def test_a_spaces_own_function_in_any_case_or_spacing_is_read_as_its_listed_word(function):
    """The space's own function too (whether it may be a dwelling unit drawn as one room): " Business " is business,
    so the space is measured as with business; an unknown one still measures nothing (test above)."""
    want, odd = _through(), _through()
    odd["rooms"][0]["function"] = function
    assert counts(odd, "r") == counts(want, "r") == ({**ZERO, OTHER: 1}, {})


def test_a_crossed_rooms_blank_function_is_no_mark():
    """Blank text is no mark (the add-in leaves one out): the crossed room reads as one stating none, its use saying."""
    for use in ("corridor", "other"):
        want = _through(use=use)
        want["rooms"][1].pop("function", None)
        for blank in ("", "  "):
            odd = _through(use=use, function=blank)
            assert counts(odd, "r") == counts(want, "r"), (use, blank)


# --- GOD-93: a dwelling unit drawn as several rooms, by the architect's unit marks --------------------------------

def _unit_drawn_apart(mark_b="1A", unknown=False):
    """A dwelling unit drawn as two rooms off a corridor with an exit at each end: a living room "lr" (no function
    stated, so it may be a whole unit drawn as one room; stated pass-through, not lockable) whose door opens onto the
    corridor, and a bedroom "br" (residential, sleeping) whose one door opens into the living room. "lr" carries the
    unit mark 1A, "br" `mark_b`."""
    lr = _room("lr", rect(0, 0, 20, 15), use="other", pass_through=True, unit="1A")
    br = _room("br", rect(20.5, 0, 30, 15), use="other", function="residential", sleeping=True, unit=mark_b)
    desc = description([lr, br, _room("c", rect(-20, 15.5, 40, 23.5))],
                       [door("d", (10, 15.25), (1, 0), ("lr", "c")),
                        door("db", (20.25, 7), (0, 1), ("lr", "br")),
                        door("w", (-20.25, 19.5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("e", (40.25, 19.5), (0, 1), ("c", "outside"), exit_id="B")])
    if mark_b is None:
        desc["rooms"][1].pop("unit")
    if unknown:
        desc["unknown_spaces"] = [{"id": "u", "name": "Area", "level": "L1"}]
    return desc


def test_a_unit_drawn_as_several_marked_rooms_is_measured():
    """Both rooms carry the unit mark 1A on a story read whole: the unit is drawn as two rooms, so the bedroom is no
    unit drawn as one room. Its egress passes through the living room (item 2: one intervening room, a person's
    judgment), nothing lockable, no kitchen, no sleeping room or toilet. The living room is no whole unit either: what
    stops it is only its door into the bedroom, a dead end (its own stop, kept)."""
    got, why = counts(_unit_drawn_apart(), "br")
    assert got == {**ZERO, OTHER: 1} and why == {}
    got, why = counts(_unit_drawn_apart(), "lr")
    assert got == {} and STOPS["passed_unit_inside"].format(name="lr") not in why.values()


@pytest.mark.parametrize("mark_b", [None, "1B", "1A, 1B"])
def test_a_room_marked_alone_or_marks_that_dont_count_stay_a_unit_drawn_as_one_room(mark_b):
    """The bedroom unmarked (the marks then don't count the story: units_mark_left_out), marked another unit (it is
    then one room alone: may be a studio drawn whole), or marked two units at once: the bedroom may still be a whole
    unit drawn as one room, never measured on the marks (this pins the change: without the marks it stops)."""
    got, why = counts(_unit_drawn_apart(mark_b), "br")
    assert got == {} and why[SLEEPING] == STOPS["passed_unit_inside"].format(name="br")


def test_a_story_not_read_whole_never_takes_the_marks():
    """An enclosed space with no room on the story may be the unit's bathroom: nothing is measured, the marks
    notwithstanding (dwelling_units.drawn_apart needs a story with no stop)."""
    got, why = counts(_unit_drawn_apart(unknown=True), "br")
    assert got == {} and set(why) == set(MEASURES)
