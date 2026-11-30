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
    ({"id": "a", "name": "Bedroom"}, False), ({"id": "a"}, False), ({"id": "a", "name": "Decking store"}, False),
    ({"id": "a", "name": "Porch", "function": None}, True),
    # can't be told: a word among others, a plural, a rink's deck; a function word not as the vocabulary writes it
    ({"id": "a", "name": "Front porch"}, ("name", "porch")), ({"id": "a", "name": "Porch 2"}, ("name", "Porch")),
    ({"id": "a", "name": "Pool deck"}, ("name", "deck")), ({"id": "a", "name": "Roof terraces"}, ("name", "terraces")),
    ({"id": "a", "name": "Balconies"}, ("name", "Balconies")), ({"id": "a", "function": "Porch"}, ("function", "Porch")),
    ({"id": "a", "function": " deck"}, ("function", " deck")),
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
    assert "the door steps is marked an exit (exterior_at_discharge) but touches Porch, which is outdoors" in why


@pytest.mark.parametrize("kind", ["exit_enclosure", "exit_passageway", "horizontal_exit"])
def test_a_door_marked_another_exit_into_a_porch_leaves_the_story_at_needs_review(kind):
    desc = house(outer_door=False)
    desc["doors"][1].update(exit_kind=kind, exit_id="e")
    sp = _story(desc)
    assert "story_exit_count" not in sp["measures"]
    assert "touches Porch, which is outdoors" in sp["not_measured"]["story_exit_count"]


def test_an_opening_to_a_porch_with_no_door_leaves_the_story_at_needs_review():
    sp = _story(house(passage=True, outer_door=False))
    assert "story_exit_count" not in sp["measures"]
    assert "the opening between Living room and Porch, which is outdoors, is read as no way out" in \
        sp["not_measured"]["story_exit_count"]


@pytest.mark.parametrize("how, words", [
    ({"name": "Front porch"}, "its name holds 'porch'"), ({"name": "Pool deck"}, "its name holds 'deck'"),
    ({"name": "Room", "function": "Terrace"}, "its function 'Terrace' isn't one of the function words")])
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
