"""Rooms that are outdoors (model_measurement/routes/outdoor.py): a porch, a balcony, a deck or a terrace drawn as a
room is no indoor floor area and no indoor route room, and where whether a room is outdoors can't be told, its
story's routes need review (the coordinator's decision, 2026-11-29). Each case is a small one-story house in feet:
a living room 20 by 20 with its front door (an exterior exit door at the level of exit discharge) in the west wall,
and a room 8 by 20 off its east wall through a door."""

import copy
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).parent))
from routes_layouts import description, door, rect, room  # noqa: E402

from model_measurement.routes import measure, outdoor  # noqa: E402
from model_measurement.routes.floor import read  # noqa: E402


def house(name="Porch", function=None, east=None, inner_door_exit=False, passage=False, outer_door=True):
    """The living room (business) and, east of it, the room named `name` stating `function` (left out where None)."""
    extra = {} if function is None else {"function": function}
    rooms = [room("liv", rect(0, 0, 20, 20), use="other", function="business", name="Living room"),
             room("e", rect(20.5, 0, 28.5, 20), use="other", name=name, **extra)]
    if east is not None:
        rooms[1].update(east)
    doors = [door("front", (-0.25, 10), (0, 1), ("liv", "outside"), exit_id="A")]
    if not passage:
        doors.append(door("in", (20.25, 10), (0, 1), ("liv", "e"),
                          **({"exit_id": "B"} if inner_door_exit else {})))
    if outer_door:
        doors.append(door("steps", (28.75, 10), (0, 1), ("e", "outside")))
    return description(rooms, doors, [(("liv", "e"), [(20.25, 2), (20.25, 6)])] if passage else ())


def _story(desc):
    return measure(desc)["parts"]["story"][0]


def _spaces(desc):
    return {p["id"] for p in measure(desc)["parts"]["space"]}


@pytest.mark.parametrize("room_, expected", [
    ({"id": "a", "function": "porch"}, True), ({"id": "a", "function": "balcony", "name": "Bedroom"}, True),
    ({"id": "a", "function": "deck"}, True), ({"id": "a", "function": "terrace", "use": "corridor"}, True),
    ({"id": "a", "name": "Porch"}, True), ({"id": "a", "name": "  BALCONY "}, True), ({"id": "a", "name": "deck"}, True),
    ({"id": "a", "name": "Terrace"}, True),
    # a stated indoor function is the architect's word that the room is indoors, whatever its name
    ({"id": "a", "name": "Porch", "function": "residential"}, False),
    ({"id": "a", "name": "Deck", "function": "pool_deck"}, False),
    ({"id": "a", "name": "Bedroom"}, False), ({"id": "a"}, False), ({"id": "a", "name": "Porch", "function": None}, True),
    ({"id": "a", "name": "Porch", "function": " "}, True), ({"id": "a", "name": "Front porch", "function": ""}, ("name", "porch")),
    # a function none of Table 1004.5's rows, holding no outdoor word: indoors as before (its load is refused)
    ({"id": "a", "name": "Office", "function": "office"}, False), ({"id": "a", "name": "Porch", "function": 3}, False),
    # can't be told: a word among others, a plural, a rink's deck, a word run into others (review round 1); a function
    # none of the table's rows that holds an outdoor word, as the add-in sends a word typed outside its list
    ({"id": "a", "name": "Front porch"}, ("name", "porch")), ({"id": "a", "name": "Porch 2"}, ("name", "Porch")),
    ({"id": "a", "name": "Pool deck"}, ("name", "deck")), ({"id": "a", "name": "Roof terraces"}, ("name", "terraces")),
    ({"id": "a", "name": "Balconies"}, ("name", "Balconies")), ({"id": "a", "name": "Porch1"}, ("name", "Porch")),
    ({"id": "a", "name": "Deck_2"}, ("name", "Deck")), ({"id": "a", "name": "BalconyB"}, ("name", "BalconyB")),
    ({"id": "a", "name": "FrontPorch"}, ("name", "FrontPorch")), ({"id": "a", "name": "Decking store"}, ("name", "Decking")),
    ({"id": "a", "function": "Porch"}, ("function", "Porch")), ({"id": "a", "function": " deck"}, ("function", " deck")),
    ({"id": "a", "name": "Porch", "function": "Covered porch"}, ("function", "Covered porch")),
    ({"id": "a", "function": "decks"}, ("function", "decks")), ({"id": "a", "function": "sun deck"}, ("function", "sun deck")),
])
def test_which_rooms_are_outdoors(room_, expected):
    assert outdoor.outdoors(room_) == expected


def test_an_indoor_room_off_the_living_room_is_a_space_and_holds_its_area():
    """The control: the same room stating an indoor function is a room of the routes, as before."""
    desc = house(name="Sunroom", function="business")
    assert outdoor.indoors(desc) == (desc, [])
    assert _spaces(desc) == {"liv", "e"}


@pytest.mark.parametrize("how", [{"name": "Porch"}, {"name": "Sunroom", "function": "porch"},
                                 {"name": "Deck", "function": "deck"}])
def test_a_porch_is_no_room_of_the_routes_and_its_door_is_a_door_to_the_outside(how):
    desc = house(**how)
    before = copy.deepcopy(desc)
    got = measure(desc)
    assert desc == before                                     # the description given is never changed
    assert {p["id"] for p in got["parts"]["space"]} == {"liv"}
    story = read(outdoor.indoors(desc)[0]).stories["L1"]
    assert tuple(story.doors["in"].sides) == ("liv", "outside") and "steps" not in story.doors
    assert not story.stops
    sp = got["parts"]["story"][0]
    assert sp["measures"]["story_exit_count"] == 1            # the front door: the porch's door is no sure way out
    # the porch's own door, wholly outdoors, is said, never dropped in silence
    assert any("the door steps is wholly outdoors" in p for p in got["problems"]), got["problems"]
    doors = {d["id"] for d in got["parts"]["means_of_egress_door"]}
    assert doors == {"front", "in"}
    exterior = {d["id"]: d["measures"].get("moe_door_exterior") for d in got["parts"]["means_of_egress_door"]}
    assert exterior == {"front": True, "in": True}


def test_a_porch_with_no_door_of_its_own_says_nothing_more():
    got = measure(house(outer_door=False))
    assert got["problems"] == []
    assert {p["id"] for p in got["parts"]["space"]} == {"liv"}


def test_the_door_into_a_porch_marked_an_exterior_exit_is_the_buildings_exit():
    got = measure(house(inner_door_exit=True, outer_door=False))
    assert got["parts"]["story"][0]["measures"]["story_exit_count"] == 2


def test_an_exit_marked_beyond_the_porch_leaves_the_story_at_needs_review():
    """The porch's steps door marked the exit: the building's own exit is the door into the porch, unmarked, so
    which is the exit can't be told; the story's routes need review, never one exit fewer (a false fail) or more."""
    desc = house()
    desc["doors"][2].update(exit_kind="exterior_at_discharge", exit_id="C")
    sp = _story(desc)
    assert "story_exit_count" not in sp["measures"]
    why = sp["not_measured"]["story_exit_count"]
    assert "the door steps is marked an exit (exterior_at_discharge) but stands beyond Porch, which is outdoors" in why
    assert "Mark the door into Porch instead" in why


def test_an_exit_beyond_the_porch_on_no_level_stops_every_story():
    """Review round 1: the dropped door's level not read, its stop reached no story and the story was measured."""
    desc = house()
    desc["doors"][2].update(exit_kind="exterior_at_discharge", exit_id="C", level=None)
    desc["doors"][1]["level"] = None
    sp = _story(desc)
    assert "story_exit_count" not in sp["measures"]
    assert "Porch" in sp["not_measured"]["story_exit_count"]


@pytest.mark.parametrize("kind", ["exit_enclosure", "exit_passageway", "horizontal_exit"])
def test_a_door_into_a_porch_marked_another_exit_leaves_the_story_at_needs_review(kind):
    """Its words name it the door into the porch (review round 1: they told it to mark the door into the porch)."""
    desc = house(outer_door=False)
    desc["doors"][1].update(exit_kind=kind, exit_id="X")
    sp = _story(desc)
    assert "story_exit_count" not in sp["measures"]
    assert f"the door in, into Porch, which is outdoors, is marked an exit ({kind})" in \
        sp["not_measured"]["story_exit_count"]


def test_a_door_naming_a_porch_as_the_exit_it_enters_leaves_the_story_at_needs_review():
    """A door that doesn't touch the porch but names it as its exit is told so, never that it touches it."""
    desc = house(outer_door=False)
    desc["rooms"].append(room("c", rect(0, 20.5, 20, 26), use="corridor", name="Hall"))
    desc["doors"].append(door("x", (10, 20.25), (1, 0), ("liv", "c"), exit_id="e", kind="exit_enclosure"))
    why = _story(desc)["not_measured"]["story_exit_count"]
    assert "the door x is marked an exit (exit_enclosure) entering Porch, which is outdoors" in why
    assert "touches" not in why


def test_a_door_on_another_story_onto_a_porch_is_refused_never_an_exit():
    """Review round 4: a door on L2 naming the L1 porch as a side read as a door outside, and counted L2's exit."""
    desc = house(outer_door=False)
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    desc["rooms"].append({**room("b", rect(0, 0, 20, 20), use="other", function="business", name="Office"),
                          "level": "L2", "floor_elevation": 10})
    desc["doors"].append({**door("up", (20.25, 10), (0, 1), ("b", "e"), exit_id="U"), "level": "L2"})
    got = measure(desc)
    l2 = next(sp for sp in got["parts"]["story"] if sp["id"] == "L2")
    assert "story_exit_count" not in l2["measures"]
    assert "the door up opens onto Porch, which is outdoors, but is on another story" in \
        l2["not_measured"]["story_exit_count"]


def test_a_door_swinging_into_a_porch_swings_outside():
    """Review round 1: its sides read the outside, its swing still named the porch, and was said to be no side."""
    desc = house(outer_door=False)
    desc["doors"][1]["swings_into"] = "e"
    got = measure(desc)
    door_in = next(d for d in got["parts"]["means_of_egress_door"] if d["id"] == "in")
    assert door_in["more"]["swings_into"] == "outside"
    assert "not one of the two sides" not in str(door_in["not_measured"])


def test_a_door_with_one_side_is_refused_as_before():
    """Review round 1: a one-sided door onto a porch was dropped as wholly outdoors, and the story measured."""
    desc = house(outer_door=False)
    desc["doors"].append(door("odd", (28.75, 5), (0, 1), ("e",)))
    got = measure(desc)
    assert "story_exit_count" not in got["parts"]["story"][0]["measures"]
    assert not any("wholly outdoors" in p for p in got["problems"])


def test_a_porch_sharing_an_id_with_another_room_is_never_taken_out():
    """Review round 1: taking the porch out hid the duplicate id, and its door read as a door outside."""
    desc = house(outer_door=False)
    desc["rooms"].append(room("e", rect(0, 20.5, 20, 26), use="other", name="Bedroom", function="residential"))
    got = measure(desc)
    assert any("2 rooms have the id 'e'" in p for p in got["problems"]), got["problems"]
    assert "story_exit_count" not in got["parts"]["story"][0]["measures"]


@pytest.mark.parametrize("level", [None, "L9"])
def test_a_porch_on_no_listed_level_is_left_for_the_floor_to_refuse(level):
    """Review round 1: a porch with no level taken out, its door marked an exit counted a second exit."""
    desc = house(inner_door_exit=True, outer_door=False)
    desc["rooms"][1]["level"] = level
    assert outdoor.indoors(desc)[0]["rooms"] == desc["rooms"]
    assert "story_exit_count" not in _story(desc)["measures"]


def test_an_opening_to_a_porch_on_no_story_stops_the_indoor_rooms_story():
    desc = house(passage=True, outer_door=False)
    got = outdoor.indoors(desc)[1]
    assert got[0][0] == ("L1", "L1")                           # the indoor room's level first


def test_an_opening_to_a_porch_with_no_door_leaves_the_story_at_needs_review():
    sp = _story(house(passage=True, outer_door=False))
    assert "story_exit_count" not in sp["measures"]
    assert "the opening between Living room and Porch, which is outdoors, is read as no way out" in \
        sp["not_measured"]["story_exit_count"]


@pytest.mark.parametrize("how, words", [
    ({"name": "Front porch"}, "its name holds 'porch'"), ({"name": "Pool deck"}, "its name holds 'deck'"),
    ({"name": "Room", "function": "Terrace"}, "its function 'Terrace' is none of Table 1004.5's rows"),
    ({"name": "Porch", "function": "Covered porch"}, "its function 'Covered porch' is none of Table 1004.5's rows"),
    ({"name": "Porch1"}, "its name holds 'Porch'")])
def test_a_room_that_may_be_outdoors_leaves_its_story_at_needs_review(how, words):
    desc = house(**how)
    sp = _story(desc)
    assert "story_exit_count" not in sp["measures"] and "egress_travel_distance" not in sp["measures"]
    assert "isn't known" in sp["not_measured"]["story_exit_count"]
    assert words in sp["not_measured"]["story_exit_count"]
    assert _spaces(desc) == {"liv", "e"}                       # kept: its load waits on its function too


def test_a_porch_outside_the_exterior_walls_no_longer_stops_the_diagonal():
    """Revit's story outline is its gross building area (the exterior walls), which a porch stands outside of: read
    as an indoor room, it wasn't held by the outline and the diagonal wasn't measured."""
    def with_outline(desc):
        desc["story_outlines"] = [{"level": "L1", "outer": rect(-0.5, -0.5, 20.5, 20.5),
                                   "inner": rect(0, 0, 20, 20)}]
        return desc
    indoor = _story(with_outline(house(name="Sunroom", function="business")))
    assert "exit_remoteness_ratio" not in indoor["measures"]
    porch = _story(with_outline(house(inner_door_exit=True, outer_door=False)))
    assert "exit_remoteness_ratio" in porch["measures"], porch["not_measured"].get("exit_remoteness_ratio")
    assert porch["measures"]["story_gross_floor_area"] == pytest.approx(400)


def test_a_deck_level_alone_still_counts_against_no_stairs():
    """The stairs and levels are read whole: a deck alone on an upper level marked no story still makes "no stairs"
    refused there (a deck's stair is a stair), as it was."""
    desc = house(outer_door=False, inner_door_exit=True)
    desc["levels"].append({"id": "L2", "name": "Deck level", "elevation": 10})
    desc["all_levels"] = [dict(lv) for lv in desc["levels"]]
    desc["all_levels"][1]["not_a_story"] = True
    desc["rooms"].append({**room("d", rect(0, 0, 10, 10), use="other", name="Deck"), "level": "L2",
                          "floor_elevation": 10})
    desc["stairs"] = []
    got = measure(desc)
    liv = next(p for p in got["parts"]["space"] if p["id"] == "liv")
    assert "space_holds_stairs" not in liv["measures"], liv["measures"].get("space_holds_stairs")


def test_a_deck_level_alone_still_counts_against_no_stairs_for_the_ways_up():
    """The ways to another story (_stair_points) are read whole too (review round 1: reading them from the indoor
    copy passed every test). A flat of a living room and a bedroom, its one door out the front, and a deck alone on
    L2 marked no story: "no stairs" isn't taken, so a stair may stand in the flat and its dwelling units aren't
    counted; with no deck, they are."""
    rooms = [room("liv", rect(0, 0, 20, 20), use="other", function="residential", name="Living room"),
             room("b", rect(0, 20.5, 20, 30), use="other", function="residential", name="Bedroom", sleeping=True)]
    doors = [door("front", (-0.25, 10), (0, 1), ("liv", "outside"), exit_id="A"),
             door("bd", (10, 20.25), (1, 0), ("liv", "b"))]
    desc = description(rooms, doors)
    desc["levels"].append({"id": "L2", "name": "Deck level", "elevation": 10})
    desc["all_levels"] = [dict(lv) for lv in desc["levels"]]
    desc["all_levels"][1]["not_a_story"] = True
    for key in ("stairs", "ramps", "alternating_tread_devices", "ships_ladders"):
        desc[key] = []
    assert _story(desc)["measures"]["story_dwelling_units"] == 1           # the control: no deck
    desc["rooms"].append({**room("d", rect(0, 0, 10, 10), use="other", name="Deck"), "level": "L2",
                          "floor_elevation": 10})
    sp = _story(desc)
    assert "story_dwelling_units" not in sp["measures"], sp["measures"].get("story_dwelling_units")



@pytest.mark.parametrize("mark, words", [({"sleeping": True}, "is marked a sleeping room"),
                                         ({"use": "day_care"}, "is marked a day care")])
def test_a_porch_marked_slept_in_or_a_day_care_is_kept_and_its_story_needs_review(mark, words):
    """Review round 2: taken out, a 70 ft sleeping porch's travel read 0 and a 50 ft limit passed. The marks and the
    function disagree, so it is read as neither: kept, its story at needs review."""
    desc = house(east=mark, outer_door=False)
    desc["rooms"][1]["floor"] = [list(p) for p in rect(20.5, 0, 90.5, 20)]
    sp = _story(desc)
    assert "egress_travel_in_sleeping_room" not in sp["measures"] and "story_exit_count" not in sp["measures"]
    assert words in sp["not_measured"]["story_exit_count"]
    assert _spaces(desc) == {"liv", "e"}


def test_a_door_beyond_the_building_naming_a_porch_as_its_exit_is_refused_never_a_crash():
    """Review round 2: a door with the outside on both sides, naming the porch as the exit it enters, crashed."""
    desc = house(outer_door=False)
    desc["doors"].append(door("x", (28.75, 10), (0, 1), ("outside", "outside"), exit_id="e", kind="exit_enclosure"))
    sp = _story(desc)
    assert "story_exit_count" not in sp["measures"]
    assert "entering Porch, which is outdoors" in sp["not_measured"]["story_exit_count"]


@pytest.mark.parametrize("rooms", [["e"], ["e", "e"]])
def test_a_malformed_passage_onto_a_porch_is_refused_as_before(rooms):
    """Review round 2: a passage naming only the porch was dropped unsaid, and the story measured."""
    desc = house(outer_door=False)
    desc["passages"] = [{"rooms": rooms, "line": [[20.25, 2], [20.25, 6]]}]
    sp = _story(desc)
    assert "story_exit_count" not in sp["measures"]
    assert "passage #1 isn't read" in sp["not_measured"]["story_exit_count"]


def test_a_porch_marked_in_the_work_area_is_in_it_and_so_is_its_door():
    """Review round 2: read without the outdoor rooms, a porch marked in the work area left its door, and its story,
    read as out of it."""
    desc = house(outer_door=False)
    desc["rooms"][0]["in_work_area"] = False
    desc["rooms"][1]["in_work_area"] = True
    got = measure(desc)
    assert got["parts"]["story"][0]["measures"]["story_has_work_area"] is True
    door_in = next(d for d in got["parts"]["means_of_egress_door"] if d["id"] == "in")
    assert door_in["measures"]["moe_door_in_work_area"] is True


def test_the_ids_taken_out_and_those_that_may_be_outdoors():
    desc = house()
    desc["rooms"].append(room("f", rect(0, 20.5, 20, 26), use="other", name="Front porch"))
    assert outdoor.outdoor_ids(desc) == {"e"}
    assert [r["id"] for r in outdoor.maybe_outdoors(desc)] == ["e", "f"]


@pytest.mark.parametrize("mark", [{"sleeping": "yes"}, {"sleeping": 1}, {"sleeping": None}, {"use": "Day care"}, {"use": ["day_care"]}])
def test_a_porch_whose_sleeping_or_use_mark_cant_be_read_is_refused_as_before(mark):
    """Review round 3: a mark the floor can't read ("yes", a list) took the porch out, its sleeping travel read 0."""
    desc = house(east=mark, outer_door=False)
    assert outdoor.outdoor_ids(desc) == set()
    assert "story_exit_count" not in _story(desc)["measures"]


@pytest.mark.parametrize("how", [{"function": "porch"}, {}])
def test_a_porch_with_no_sleeping_mark_is_outdoors(how):
    """The add-in sends no sleeping mark where Gordium: Sleeping room isn't set: the function, or the name, says the
    room is outdoors, and an outdoor room is no sleeping room of the routes (review round 3, both skeptics)."""
    desc = house(**how, outer_door=False)
    del desc["rooms"][1]["sleeping"]
    assert outdoor.outdoor_ids(desc) == {"e"}
    assert _story(desc)["measures"]["story_exit_count"] == 1


def test_a_porch_marked_slept_in_with_a_blank_function_is_named_by_its_name():
    r = {"id": "e", "name": "Porch", "function": " ", "sleeping": True, "level": "L1"}
    _, why = outdoor.indoors({"levels": [{"id": "L1"}], "rooms": [r]})[1][0]
    assert "says 'Porch'" in why, why
