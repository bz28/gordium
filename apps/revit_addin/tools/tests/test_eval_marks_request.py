"""The eval marks file turns into a set-marks request with every room, door type and exit, and refuses a gap."""

from __future__ import annotations

import sys
from pathlib import Path

import pytest
import yaml

TOOLS = Path(__file__).resolve().parents[1]
REPO = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(TOOLS))

import eval_marks_request as tool  # noqa: E402

LIBBY = REPO / "test_data/answer_keys/portland_me_19_libby_st/eval_marks.yaml"


def test_the_libby_street_marks_make_a_request_for_every_room_and_exit():
    marks = yaml.safe_load(LIBBY.read_text(encoding="utf-8"))
    made = tool.request(marks, "m.rvt", "c.rvt")
    entries = made["marks"]
    rooms = {e["room"] for e in entries if "room" in e}
    assert len(rooms) == 25 + 14                    # the sheet's rooms and the 14 enclosed areas it names
    assert len(made["place_rooms"]) == 14
    assert {"level": "Level 1", "at": [9.16, 42.92], "name": "VESTIBULE", "number": "31"} in made["place_rooms"]
    assert len(marks["rooms_to_place"]) + len(marks["not_rooms"]) == 18      # every enclosed area with no Room, classified
    build = tool.build_request(marks, "d.json", "m.rvt")
    assert [next(k for k in c if k != "why" and k != "wall") for c in build["corrections"]] == \
        ["extend_end_to"] * 2 + ["trim_end_to", "trim_start_to", "trim_end_to", "trim_start_to", "trim_start_to"] + ["merge"] * 2 + ["fill"] * 2
    assert sum(1 for e in entries if e.get("mark") == "Gordium: Use") == 39
    assert [e["door"] for e in entries if e.get("mark") == "Gordium: Exit"] == ["D41", "D02", "D03", "D12"]
    assert made["by"].startswith("eval assumption")
    corridor = [e for e in entries if e.get("room") == "26"]
    assert {"room": "26", "mark": "Gordium: Use", "value": "Corridor"} in corridor
    assert {"room": "26", "mark": "Gordium: Can be locked", "value": False} in corridor


def test_each_rooms_reason_agrees_with_its_marks():
    # review round 1: six rooms marked pass_through true said "end-only"
    marks = yaml.safe_load(LIBBY.read_text(encoding="utf-8"))
    defaults = marks["room_defaults"]
    for room in marks["rooms"] + marks["rooms_to_place"]:
        through = room.get("pass_through", defaults["pass_through"])
        if through:
            assert "end-only" not in room["why"], room["number"]
    assert "LENIENT" in LIBBY.read_text(encoding="utf-8")       # the header says which way the crossing choice leans


def test_a_room_missing_a_flag_stops_the_tool():
    with pytest.raises(tool.BadMarks):
        tool.request({"by": "x", "rooms": [{"number": "1", "use": "Other", "lockable": True}]}, "m", "c")
    with pytest.raises(tool.BadMarks):
        tool.request({"rooms": []}, "m", "c")


def test_a_rooms_not_occupied_is_written_only_where_the_file_states_it():
    marks = {"by": "x", "rooms": [{"number": "32", "sleeping": False, "not_occupied": True},
                                  {"number": "33", "sleeping": False}]}
    entries = tool.request(marks, "m", "c")["marks"]
    assert {"room": "32", "mark": "Gordium: Not occupied", "value": True} in entries
    assert not any(e.get("room") == "33" and e.get("mark") == "Gordium: Not occupied" for e in entries)
    with pytest.raises(tool.BadMarks):
        tool.request({"by": "x", "rooms": [{"number": "32", "sleeping": False, "not_occupied": "yes"}]}, "m", "c")


def test_any_other_mark_named_on_a_room_door_or_window_is_written_and_a_bad_one_refused():
    # the twelve-unit test building's marks (make_twelve_unit_building.py): a room's Function and Unit, a door's
    # Hardware and its type's Leaves, a window's Operation, each named under `marks`
    base = {"by": "eval", "rooms": [{"number": "101-1", "sleeping": True, "use": "Other", "lockable": True,
                                     "pass_through": False,
                                     "marks": {"Gordium: Function": "Residential", "Gordium: Unit": "101"}}],
            "element_marks": [{"door": "D01", "marks": {"Gordium: Hardware": "Other latch or lock", "Gordium: Leaves": 1},
                               "why": "w"},
                              {"window": "WN01", "marks": {"Gordium: Operation": "Casement"}, "why": "w"}]}
    entries = tool.request(base, "m.rvt", "c.rvt")["marks"]
    assert {"room": "101-1", "mark": "Gordium: Function", "value": "Residential"} in entries
    assert {"room": "101-1", "mark": "Gordium: Unit", "value": "101"} in entries
    assert {"door": "D01", "mark": "Gordium: Leaves", "value": 1} in entries
    assert {"window": "WN01", "mark": "Gordium: Operation", "value": "Casement"} in entries
    for bad in ({"Gordium: Leaves": 1.5}, {"Leaves": 1}, {"Gordium: Unit": None}, {}):
        with pytest.raises(tool.BadMarks):
            tool.request({**base, "element_marks": [{"door": "D01", "marks": bad, "why": "w"}]}, "m.rvt", "c.rvt")
    for item in ({"door": "D01", "window": "WN01", "marks": {"Gordium: Leaves": 1}, "why": "w"},   # two elements
                 {"door": "D01", "marks": {"Gordium: Leaves": 1}}):                                # no why
        with pytest.raises(tool.BadMarks):
            tool.request({**base, "element_marks": [item]}, "m.rvt", "c.rvt")


def test_the_twelve_unit_marks_make_a_request():
    marks = yaml.safe_load((REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/eval_marks.yaml")
                           .read_text(encoding="utf-8"))
    entries = tool.request(marks, "m.rvt", "c.rvt")["marks"]
    assert sum(e.get("mark") == "Gordium: Function" for e in entries) == 3 * 11
    assert sum(e.get("mark") == "Gordium: Hardware" for e in entries) == 60
    assert len(tool.check_request(marks, "c.rvt")["marks"]) == len(marks["project_information"])
