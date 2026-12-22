"""GOD-124: what the model shows, worked out when Setup opens (design_checker/model_shows.py, the worker's
`model_shows`): no routes, no rules, no AI. Each reading only refuses a "none" on the building checklist (a stair
through a floor: Shafts or floor openings, GOD-83; a level below the rooms with none on it: Basements, GOD-86; a
lodging use: Special rooms or uses, GOD-85); it never says the building has one. Expected values typed from the issues
and the checklist lines' own words, never from the code under test."""

import copy
import json
import time
from pathlib import Path

import pytest

from design_checker import model_shows
from design_checker.__main__ import answer
from model_measurement.interior.through_floors import levels_below_rooms, stairs_through_floors

REPO = Path(__file__).resolve().parents[3]
SITES = REPO / "test_data/test_sites/new_york/ithaca_city"


def _room(ident, level, z, x0=0, y0=0, x1=10, y1=10, name=None):
    return {"id": ident, "name": name or ident, "level": level, "floor_elevation": z,
            "floor": [[x0, y0], [x1, y0], [x1, y1], [x0, y1]]}


def _stair(bottom, top, x=5, y0=2, y1=8, n=10):
    rise = (top - bottom) / n
    return {"id": "s1", "name": "Stair A", "bottom_elevation": bottom, "spiral": False,
            "nosings": [[[x - 1.5, y0 + i * (y1 - y0) / n, bottom + (i + 1) * rise],
                         [x + 1.5, y0 + i * (y1 - y0) / n, bottom + (i + 1) * rise]] for i in range(n - 1)]}


def _two_storeys(**more):
    d = {"format": "gordium.interior/1", "units": "ft",
         "levels": [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}],
         "rooms": [_room("hall1", "L1", 0, name="Hall"), _room("hall2", "L2", 10, name="Landing"),
                   _room("bed", "L2", 10, 20, 0, 30, 10, name="Bedroom")],
         "stairs": [_stair(0, 10)], "openings": [],
         # the way in at Level 1 (a door to the outside), so Level 1 is at the ground (has_none.below_entrance)
         "doors": [{"id": "front", "name": "Front", "sides": ["hall1", "outside"], "level": "L1"}]}
    d.update(more)
    return d


# ---- a stair through a floor (GOD-83) ---------------------------------------------------------------------------------

def test_an_open_stair_reaching_the_floor_above_refuses_a_none_on_shafts_or_floor_openings():
    got = stairs_through_floors(_two_storeys())
    assert [(s["from"], s["to"]) for s in got] == [("Level 1", "Level 2")]
    assert "the floor it reaches needs an opening" in got[0]["words"]
    shown = model_shows.shown(_two_storeys(), {})
    assert shown["features"]["shafts_or_floor_openings"]["sure"] is False      # a maybe: never "the building has one"
    assert "Stair A" in shown["features"]["shafts_or_floor_openings"]["words"]


@pytest.mark.parametrize("room", ["hall1", "hall2"])
def test_a_stair_in_a_room_an_exit_enclosure_door_opens_into_is_the_lines_own_exception(room):
    # the Shafts line's own words: "(its interior exit stairways' and ramps' enclosures aside)"; at its foot or where
    # it arrives (a stair whose ground floor door discharges outside is marked an enclosure upstairs only)
    door = {"id": "d1", "name": "D1", "exit_kind": "exit_enclosure", "sides": [room, "bed"]}
    doors = [*_two_storeys()["doors"], door]
    assert stairs_through_floors(_two_storeys(doors=doors)) == []
    assert "shafts_or_floor_openings" not in model_shows.shown(_two_storeys(doors=doors), {})["features"]


def test_a_door_marked_anything_else_is_no_enclosure():
    door = {"id": "d1", "name": "D1", "exit_kind": "exterior_at_discharge", "sides": ["hall1", "outside"]}
    assert len(stairs_through_floors(_two_storeys(doors=[door]))) == 1


def test_a_stair_within_one_storey_reaches_no_floor():
    assert stairs_through_floors(_two_storeys(stairs=[_stair(0, 3)])) == []     # a few steps down within a floor


def test_a_stair_in_inches_reads_the_same():
    inches = _two_storeys(units="in")
    inches["levels"] = [{**l, "elevation": l["elevation"] * 12} for l in inches["levels"]]
    inches["rooms"] = [{**r, "floor_elevation": r["floor_elevation"] * 12,
                        "floor": [[x * 12, y * 12] for x, y in r["floor"]]} for r in inches["rooms"]]
    s = _stair(0, 120, x=60, y0=24, y1=96)
    inches["stairs"] = [s]
    assert [(x["from"], x["to"]) for x in stairs_through_floors(inches)] == [("Level 1", "Level 2")]


# ---- a level below the rooms (GOD-86) -----------------------------------------------------------------------------------

def test_a_level_below_the_lowest_floor_of_rooms_with_none_on_it_refuses_a_none_on_basements():
    d = _two_storeys(levels=[{"id": "B1", "name": "Level B1", "elevation": -9}, *_two_storeys()["levels"]])
    below = levels_below_rooms(d)
    assert [(b["level"], b["elevation"], b["rooms"]) for b in below] == [("Level B1", -9, 0)]
    shown = model_shows.shown(d, {})
    assert shown["basement_shown"]["level"] == "Level B1" and shown["basement_shown"]["rooms"] == 0
    assert "none_readings" not in shown or "basement" not in shown["none_readings"]   # never both


def test_a_level_within_6_in_of_the_lowest_floor_is_that_floor():
    d = _two_storeys(levels=[{"id": "T", "name": "Top of slab", "elevation": -0.25}, *_two_storeys()["levels"]])
    assert levels_below_rooms(d) == []
    assert "basement_shown" not in model_shows.shown(d, {})


# ---- the lot facts (GOD-85) ---------------------------------------------------------------------------------------------

def test_a_bed_and_breakfast_shows_special_rooms_or_uses_before_any_check():
    got = model_shows.shown(None, {"use": "bed_and_breakfast_inn"})
    assert got["features"]["special_rooms_or_uses"]["sure"] is True
    assert "lodging house" in got["features"]["special_rooms_or_uses"]["words"]


# ---- nothing read is never a none ---------------------------------------------------------------------------------------

@pytest.mark.parametrize("bad", [None, {}, {"units": "parsecs"}, {"units": "ft", "stairs": "x", "levels": 3},
                                 {"units": "ft", "stairs": [{"nosings": "x"}], "rooms": [{"floor": 1}]}])
def test_a_description_that_cant_be_read_gives_nothing_never_a_crash(bad):
    assert stairs_through_floors(bad) == [] and levels_below_rooms(bad) == []
    got = model_shows.shown(bad, {})
    assert got["stairs_through_floors"] == [] and got["levels_below_rooms"] == []


# ---- the worker command and the samples ---------------------------------------------------------------------------------

def _sample(name):
    return json.loads((SITES / name / "revit_check_site_request.json").read_text(encoding="utf-8"))


def test_the_worker_answers_model_shows_and_refuses_what_it_cant_read():
    r = _sample("four_unit_apartment")
    a = answer({"id": 1, "cmd": "model_shows", "protocol": "1.5", "interior": r["interior"], "facts": r["facts"]})
    assert a["ok"] is True and a["id"] == 1 and "about" in a
    assert set(a["result"]["shown"]) >= {"features", "levels_below_rooms", "stairs_through_floors", "levels"}
    bad = answer({"id": 2, "cmd": "model_shows", "protocol": "1.5", "interior": "x", "facts": {}})
    assert bad["ok"] is False


def test_the_twelve_unit_samples_stairs_are_enclosed_and_its_basement_reading_stands():
    r = _sample("twelve_unit_apartment")
    got = model_shows.shown(r["interior"], r["facts"])
    assert got["stairs_through_floors"] == []          # all eight flights stand in stair rooms marked exit enclosures
    assert got["levels_below_rooms"] == [] and "basement_shown" not in got
    assert "basement" in got["none_readings"]          # #572's reading still offered
    assert [l["name"] for l in got["levels"]] == ["Level 1", "Level 2", "Level 3", "Roof"]
    assert [l["rooms"] for l in got["levels"]][-1] == 0


def test_the_twelve_unit_with_its_enclosure_marks_taken_off_shows_its_stairs_through_floors():
    r = _sample("twelve_unit_apartment")
    i = copy.deepcopy(r["interior"])
    for d in i["doors"]:
        if d.get("exit_kind") == "exit_enclosure":
            d.pop("exit_kind")
    got = model_shows.shown(i, r["facts"])
    assert len(got["stairs_through_floors"]) == 4      # the four runs arriving at Level 2 and Level 3
    assert {(s["from"], s["to"]) for s in got["stairs_through_floors"]} == {("Level 1", "Level 2"), ("Level 2", "Level 3")}
    assert got["features"]["shafts_or_floor_openings"]["sure"] is False


def test_the_pass_is_quick_on_the_twelve_unit():
    r = _sample("twelve_unit_apartment")
    model_shows.shown(r["interior"], r["facts"])                  # warm (the worker is running when Setup opens)
    t = time.perf_counter()
    model_shows.shown(r["interior"], r["facts"])
    assert time.perf_counter() - t < 5.0                         # generous for a busy CI runner; ~0.2 s here


def test_levels_with_no_id_are_each_read():
    d = _two_storeys(levels=[{"name": "Level B1", "elevation": -9}, {"name": "Level B2", "elevation": -18},
                             *_two_storeys()["levels"]])
    assert [b["level"] for b in levels_below_rooms(d)] == ["Level B2", "Level B1"]
