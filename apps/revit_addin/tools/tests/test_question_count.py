"""The question count script counts what the measuring needs answered (apps/revit_addin/tools/evals/question_count.py):
a blank mark the law makes moot isn't counted, unless every one of its kind is set aside, when the measuring leaves the
kind unread and every one is asked (interior/__init__.py's all_set_aside). Expected values worked by hand."""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "evals"))
import question_count  # noqa: E402

ROOMS = [{"id": "a", "name": "Hall", "sleeping": False}, {"id": "b", "name": "Bedroom", "sleeping": True},
         {"id": "c", "name": "Closet", "sleeping": False}]


def interior(doors):
    return {"rooms": ROOMS, "openings": [dict(d) for d in doors], "doors": [dict(d) for d in doors]}


def test_a_door_between_two_rooms_isnt_counted_beside_one_to_the_outside():
    got = question_count.element_marks(interior([{"id": "1", "between_rooms": ["a", "b"]}, {"id": "2"}]))
    assert got["exit"] == (2, 1) and got["escape"] == (2, 1)


def test_every_door_set_aside_is_every_door_asked():
    # both doors between two rooms, both blank: the measuring reads none of them (all_set_aside), so 2 are asked
    got = question_count.element_marks(interior([{"id": "1", "between_rooms": ["a", "b"]},
                                                 {"id": "2", "between_rooms": ["b", "c"]}]))
    assert got["exit"] == (2, 2) and got["escape"] == (2, 2)


def test_a_marked_door_beside_them_leaves_the_set_aside_ones_uncounted():
    got = question_count.element_marks(interior([{"id": "1", "between_rooms": ["a", "b"]},
                                                 {"id": "2", "exit": True, "escape": False}]))
    assert got["exit"] == (1, 0) and got["escape"] == (1, 0)
