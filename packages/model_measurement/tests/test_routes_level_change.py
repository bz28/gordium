"""A change in level of 1/4 in or less walked as one floor (the Revit add-in's `level_change_reading`: a slab standing in
a room at most 1/4 in above its floor, or slab tops under it at most 1/4 in apart; InteriorReader.RaisedStep): Gordium's
reading, never a plain pass. Every route figure of its story says it, to confirm (a pass on it needs review until it is
confirmed), and the building's `more` lists where, for BCNYS 1003.5's flag (design_checker/egress.py)."""

import copy
import sys
from pathlib import Path

import pytest

from model_measurement.routes import LEVEL_READING, LEVEL_READINGS, measure

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import room_on_corridor  # noqa: E402

SAID = 'StructuralFoundation "4" Foundation Slab" stands 0.25 in above its floor'


def _story(got):
    return next(s for s in got["parts"]["story"] if s["id"] == "L1")


def test_a_room_with_a_quarter_inch_change_in_level_has_every_figure_of_its_story_to_confirm():
    plain = measure(room_on_corridor())
    d = room_on_corridor()
    d["rooms"][0]["level_change_reading"] = "  " + SAID + "\n"
    got = measure(d)
    story, before = _story(got), _story(plain)
    said = LEVEL_READING.format(where=f"r: {SAID}")
    assert story["measures"] == before["measures"]               # walked as one floor: the same figures
    for m in ("egress_travel_distance", "common_path_of_travel"):
        assert m in story["measures"] or m in story["not_measured"]
        assert story["confirm"][m] == said, m
    # the sampled common path (two exits) stands on the reading: not measured, the reading said (GOD-152)
    assert "common_path_of_travel" not in story["measures"] and "bounds" not in story
    assert said in story["not_measured"]["common_path_of_travel"]
    for m in story["measures"]:                                  # every figure of the story, the work area's too
        assert story["confirm"][m] == said, m
    spaces = [p for p in got["parts"]["space"] if p["id"] == "r"]
    assert spaces and all(said in p["confirm"].get("space_common_path", "") for p in spaces)
    assert all("space_floor_area" not in p.get("confirm", {}) for p in spaces)   # its outline's: never walked
    corridors = [p for p in got["parts"]["corridor"] if p.get("within") == "L1" and p["measures"]]
    assert corridors and all(set(p["confirm"]) >= set(p["measures"]) for p in corridors)
    doors = [p for p in got["parts"]["means_of_egress_door"] if p.get("within") == "L1" and p["measures"]]
    assert doors and all(said in p["confirm"][m] for p in doors for m in p["measures"]
                         if m not in ("moe_door_fire_rating_hours", "moe_door_wall_rating_hours"))
    assert got["building"]["more"][LEVEL_READINGS] == [f"r: {SAID}"]
    assert "confirm" not in before or all(said not in w for w in before.get("confirm", {}).values())
    assert LEVEL_READINGS not in plain["building"].get("more", {})


@pytest.mark.parametrize("bad", ["", "   ", 7, ["words"], {"a": 1}])
def test_a_reading_that_isnt_words_leaves_the_room_unread(bad):
    d = room_on_corridor()
    d["rooms"][0]["level_change_reading"] = bad
    story = _story(measure(copy.deepcopy(d)))
    assert "egress_travel_distance" not in story["measures"]
    assert "isn't read" in story["not_measured"]["egress_travel_distance"]
