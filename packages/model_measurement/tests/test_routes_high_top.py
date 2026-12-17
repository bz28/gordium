"""RT-28: a thing standing in a room with a flat top higher than 4 ft, 24 in or more across, is walked round (the Revit
add-in's `high_top_reading`: RouteReader.HighTop). Its top is never floor, so the story's most remote point may lie on
it unmeasured (a loft drawn as one generic-model box, reached by a stair; BCNYS 1017.3, 1006.2.1): Gordium's reading,
never a plain pass. Every route figure of its story says it, to confirm (a pass on it needs review until it is
confirmed); it is no change in level, so BCNYS 1003.5's list (LEVEL_READINGS) never holds it."""

import copy
import sys
from pathlib import Path

import pytest

from model_measurement.routes import HIGH_TOP_READING, LEVEL_READING, LEVEL_READINGS, measure

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import room_on_corridor  # noqa: E402

SAID = 'GenericModel "Storage loft" has a flat top 72 in above its floor, 24 in or more across, walked round'


def _story(got):
    return next(s for s in got["parts"]["story"] if s["id"] == "L1")


def test_a_room_with_a_high_top_walked_round_has_every_figure_of_its_story_to_confirm():
    plain = measure(room_on_corridor())
    d = room_on_corridor()
    d["rooms"][0]["high_top_reading"] = "  " + SAID + "\n"
    got = measure(d)
    story, before = _story(got), _story(plain)
    said = HIGH_TOP_READING.format(where=f"r: {SAID}")
    assert story["measures"] == before["measures"]               # walked round as before: the same figures
    for m in story["measures"]:
        assert story["confirm"][m] == said, m
    spaces = [p for p in got["parts"]["space"] if p["id"] == "r"]
    assert spaces and all(said in p["confirm"].get("space_common_path", "") for p in spaces)
    corridors = [p for p in got["parts"]["corridor"] if p.get("within") == "L1" and p["measures"]]
    assert corridors and all(set(p["confirm"]) >= set(p["measures"]) - {"corridor_fire_rating_hours",
                                                                         "corridor_walls_smoke_partitions"}
                             for p in corridors)
    assert LEVEL_READINGS not in got["building"].get("more", {})   # no change in level: 1003.5's list holds none
    assert "confirm" not in before or all(said not in w for w in before.get("confirm", {}).values())


def test_a_high_top_and_a_level_change_on_one_story_are_both_said():
    d = room_on_corridor()
    d["rooms"][0]["high_top_reading"] = SAID
    d["rooms"][0]["level_change_reading"] = "a slab 1/8 in above its floor"
    got = measure(d)
    words = _story(got)["confirm"]["egress_travel_distance"]
    assert HIGH_TOP_READING.format(where=f"r: {SAID}") in words
    assert LEVEL_READING.format(where="r: a slab 1/8 in above its floor") in words
    assert got["building"]["more"][LEVEL_READINGS] == ["r: a slab 1/8 in above its floor"]


@pytest.mark.parametrize("bad", ["", "   ", 7, ["words"], {"a": 1}])
def test_a_high_top_reading_that_isnt_words_leaves_the_room_unread(bad):
    d = room_on_corridor()
    d["rooms"][0]["high_top_reading"] = bad
    story = _story(measure(copy.deepcopy(d)))
    assert "egress_travel_distance" not in story["measures"]
    assert "isn't read" in story["not_measured"]["egress_travel_distance"]
