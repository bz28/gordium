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


def test_a_stair_in_rooms_exit_enclosure_doors_open_into_at_each_floor_is_the_lines_own_exception():
    # the Shafts line's own words: "(its interior exit stairways' and ramps' enclosures aside)": the stair stands, at its
    # foot and where it arrives, in rooms a door marked an exit enclosure opens into (each the side holding the stair)
    doors = [*_two_storeys()["doors"],
             {"id": "d1", "name": "D1", "exit_kind": "exit_enclosure", "sides": ["hall1", "bed"]},
             {"id": "d2", "name": "D2", "exit_kind": "exit_enclosure", "sides": ["hall2", "bed"]}]
    assert stairs_through_floors(_two_storeys(doors=doors)) == []
    # the building has two stories: whether every opening through a floor is enclosed is the architect's one click
    # (the orchestrator's round 3 on #603: the true superset)
    assert model_shows.shown(_two_storeys(doors=doors), {})["features"]["shafts_or_floor_openings"]["words"] == \
        "the model lists 2 levels (Level 1 and Level 2), each may be a story (mark a roof or datum level Gordium: Not a story): a stair, shaft or opening may run through a floor; confirm whether any does"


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
def test_a_description_that_cant_be_read_never_crashes_and_never_reads_none(bad):
    got = model_shows.shown(bad, {})
    assert isinstance(got["stairs_through_floors"], list) and isinstance(got["levels_below_rooms"], list)
    if isinstance(bad, dict) and bad.get("stairs") is not None:
        assert got["features"]["shafts_or_floor_openings"]["sure"] is False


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


def test_the_twelve_unit_samples_stairs_are_enclosed_but_one_ground_floor_stair_door_isnt_marked():
    r = _sample("twelve_unit_apartment")
    got = model_shows.shown(r["interior"], r["facts"])
    # every stair room's door is marked an exit enclosure but Stair 2's on Level 1 (D06): its flight to Level 2 stands
    # there, so Shafts or floor openings is the architect's to answer, never None of the others'
    assert [(s["from"], s["to"]) for s in got["stairs_through_floors"]] == [("Level 1", "Level 2")]
    assert "STAIR 2 (S2-1)" in got["stairs_through_floors"][0]["words"]
    assert got["levels_below_rooms"] == [] and "basement_shown" not in got
    # the sample (re-saved 2026-12-21, GOD-105) carries the architect's own no-basements tick: a kind already claimed is
    # never read again (none_readings._claimed), so no reading is offered beside it
    assert any(c.get("kind") == "basement" for c in r["interior"]["has_none"])
    assert "basement" not in got.get("none_readings", {})
    # with the ticks taken off, #572's reading is offered again (the model shows the ground below every floor of rooms)
    unticked = {k: v for k, v in r["interior"].items() if k != "has_none"}
    assert "basement" in model_shows.shown(unticked, r["facts"])["none_readings"]
    assert [l["name"] for l in got["levels"]] == ["Level 1", "Level 2", "Level 3", "Roof"]
    assert [l["rooms"] for l in got["levels"]][-1] == 0
    # with D06 marked as the others are, none is
    i = copy.deepcopy(r["interior"])
    next(d for d in i["doors"] if d["name"].endswith("(D06)"))["exit_kind"] = "exit_enclosure"
    assert model_shows.shown(i, r["facts"])["stairs_through_floors"] == []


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


# ---- review round 1 -----------------------------------------------------------------------------------------------------

def test_stairs_found_but_not_every_stair_are_read_too():
    d = _two_storeys()
    d["stairs_found"] = d.pop("stairs")
    # the flight found, then the rest: the stairs found are never every stair (review of #603, finding 1)
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Stair A", "(the stairs)"]
    assert "shafts_or_floor_openings" in model_shows.shown(d, {})["features"]


@pytest.mark.parametrize("bad", [{"nosings": []}, {"nosings": None, "bottom_elevation": 0}, {"bottom_elevation": True}])
def test_a_flight_whose_rise_cant_be_read_may_run_through_a_floor(bad):
    d = _two_storeys(stairs=[{"id": "s", "name": "Spiral", **bad}])
    got = stairs_through_floors(d)
    assert [s["stair"] for s in got] == ["Spiral"] and "can't be read" in got[0]["words"]
    assert model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["sure"] is False


def test_a_flight_whose_rise_cant_be_read_in_a_one_floor_building_reaches_none():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}],
                     rooms=[_room("hall1", "L1", 0)], stairs=[{"id": "s", "name": "Spiral", "nosings": []}])
    assert stairs_through_floors(d) == []


def test_an_open_stair_in_the_lobby_an_enclosure_door_opens_from_isnt_excused():
    # the lobby holds an open stair; its door into the enclosed stair room is marked an exit enclosure
    d = _two_storeys()
    d["rooms"].append(_room("enc1", "L1", 0, 40, 0, 50, 10, name="Stair room"))
    d["rooms"].append(_room("enc2", "L2", 10, 40, 0, 50, 10, name="Stair room 2"))
    d["stairs"].append({**_stair(0, 10, x=45), "id": "s2", "name": "Enclosed stair"})
    d["doors"].append({"id": "e", "name": "E", "exit_kind": "exit_enclosure", "sides": ["hall1", "enc1"]})
    got = stairs_through_floors(d)
    # the door joins two rooms each holding a stair: which side is the enclosure can't be told, so neither is excused
    assert {s["stair"] for s in got} == {"Stair A", "Enclosed stair"}


def test_an_enclosure_at_the_foot_only_doesnt_excuse_a_stair_arriving_open():
    d = _two_storeys()
    d["doors"].append({"id": "e", "name": "E", "exit_kind": "exit_enclosure", "sides": ["hall1", "bed"]})
    # hall1 (foot) holds the stair and is entered by an exit enclosure door; it arrives in the open landing (hall2)
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Stair A"]


def test_with_no_rooms_read_every_level_below_the_top_may_hold_a_basement():
    d = {"format": "gordium.interior/1", "units": "ft", "rooms_not_read": ["No rooms are drawn"],
         "all_levels": [{"id": "B1", "name": "B1", "elevation": -10}, {"id": "L1", "name": "Level 1", "elevation": 0},
                        {"id": "L2", "name": "Level 2", "elevation": 10}]}
    assert [b["level"] for b in levels_below_rooms(d)] == ["B1", "Level 1"]
    assert model_shows.shown(d, {})["basement_shown"]["level"] == "B1"


def test_a_level_stated_no_story_isnt_a_basement_but_one_stated_with_no_rooms_may_be():
    base = _two_storeys()
    d = _two_storeys(levels=[{"id": "F", "name": "T.O. Footing", "elevation": -4, "not_a_story": True}, *base["levels"]])
    assert levels_below_rooms(d) == []
    # an unfinished basement or a mechanical level holds no rooms and is still a story below the ground (review round 2)
    d = _two_storeys(levels=[{"id": "B1", "name": "Level B1", "elevation": -9, "no_rooms": True}, *base["levels"]])
    assert [b["level"] for b in levels_below_rooms(d)] == ["Level B1"]


# ---- review round 2 -----------------------------------------------------------------------------------------------------

def test_an_enclosure_at_the_foot_with_no_room_found_where_it_arrives_never_excuses_it():
    d = _two_storeys()
    d["rooms"] = [r for r in d["rooms"] if r["id"] != "hall2"]           # Level 2 has rooms, none over the stair
    d["doors"].append({"id": "e", "name": "E", "exit_kind": "exit_enclosure", "sides": ["hall1", "bed"]})
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Stair A"]


def test_a_flight_through_two_floors_needs_its_enclosure_on_each():
    d = _two_storeys(levels=[*_two_storeys()["levels"], {"id": "L3", "name": "Level 3", "elevation": 20}],
                     stairs=[_stair(0, 20, n=20)])
    d["rooms"].append(_room("hall3", "L3", 20, name="Hall 3"))
    doors = [{"id": f"e{i}", "name": f"E{i}", "exit_kind": "exit_enclosure", "sides": [h, "bed"]}
             for i, h in enumerate(("hall1", "hall3"))]
    d["doors"] += doors
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Stair A"]   # Level 2's hall is open
    d["doors"].append({"id": "e2", "name": "E2", "exit_kind": "exit_enclosure", "sides": ["hall2", "bed"]})
    assert stairs_through_floors(d) == []


def test_a_nosing_that_cant_be_read_makes_the_rise_unread():
    d = _two_storeys()
    d["stairs"][0]["nosings"][-1][0][2] = "ten"
    got = stairs_through_floors(d)
    assert [s["stair"] for s in got] == ["Stair A"] and "can't be read" in got[0]["words"]


def test_a_flight_reaching_no_floor_known_may_run_through_one():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)])
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Stair A"]


def test_units_that_cant_be_read_show_the_stairs_and_levels_as_may_be():
    d = _two_storeys(units=None, levels=[{"id": "B1", "name": "B1", "elevation": -9}, *_two_storeys()["levels"]])
    got = model_shows.shown(d, {})
    assert got["features"]["shafts_or_floor_openings"]["sure"] is False
    assert "basement_shown" in got


def test_a_level_whose_elevation_cant_be_read_may_hold_a_basement():
    d = _two_storeys(levels=[{"id": "B1", "name": "B1", "elevation": "x"}, *_two_storeys()["levels"]])
    assert [b["level"] for b in levels_below_rooms(d)] == ["B1"]
    got = model_shows.shown(d, {})
    assert got["basement_shown"]["level"] == "B1" and isinstance(got["basement_shown"]["elevation"], float)


def test_the_building_blocks_own_showings_are_read_as_the_check_reads_them():
    got = model_shows.shown({"format": "gordium.interior/1", "units": "ft",
                             "building": {"occupancy_groups": ["R-1"], "egress_balcony_increase_taken": True,
                                          "smoke_barriers": "maybe"}}, {})["features"]
    assert got["special_rooms_or_uses"]["sure"] is True and "R-1" in got["special_rooms_or_uses"]["words"]
    assert got["egress_balconies"]["sure"] is True
    assert got["smoke_barriers"]["sure"] is False
    assert model_shows.shown(None, {"occupancy_groups": ["I-3"]})["features"]["special_rooms_or_uses"]["sure"] is True


@pytest.mark.parametrize("bad_room", [{"id": ["x"]}, {"name": ["x"]}, {"level": ["L1"]}])
def test_rooms_that_cant_be_read_never_crash_the_pass(bad_room):
    d = _two_storeys()
    d["rooms"][0] = {**d["rooms"][0], **bad_room}
    got = model_shows.shown(d, {})
    a = answer({"id": 3, "cmd": "model_shows", "protocol": "1.5", "interior": d, "facts": {}})
    assert a["ok"] is True
    assert "shafts_or_floor_openings" in got["features"]


def test_a_level_whose_elevation_cant_be_read_still_has_its_rooms_floor_reached():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": "10"}])
    assert len(stairs_through_floors(d)) == 1
    d.pop("levels")
    assert len(stairs_through_floors(d)) == 1                  # no levels at all: the rooms' floors are the floors


# ---- review round 3 -----------------------------------------------------------------------------------------------------

def test_the_room_at_a_flights_foot_is_on_its_own_floor_never_the_enclosure_a_floor_below():
    d = _two_storeys(levels=[*_two_storeys()["levels"], {"id": "L3", "name": "Level 3", "elevation": 20}],
                     stairs=[_stair(10, 20)])
    d["rooms"] = [r for r in d["rooms"] if r["id"] != "hall2"]            # nothing around the stair on Level 2
    d["rooms"].append(_room("hall3", "L3", 20, name="Hall 3"))
    d["doors"] += [{"id": f"e{i}", "name": f"E{i}", "exit_kind": "exit_enclosure", "sides": [h, "bed"]}
                   for i, h in enumerate(("hall1", "hall3"))]
    got = stairs_through_floors(d)
    assert [(s["from"], s["to"]) for s in got] == [("Level 2", "Level 3")]
    assert "no room found around it" in got[0]["words"]


@pytest.mark.parametrize("bad", [{"stairs": {}}, {"stairs": 3}, {"stairs": True}, {"stairs_found": "x"}])
def test_stairs_sent_in_a_form_that_cant_be_read_may_run_through_a_floor(bad):
    d = _two_storeys()
    d.pop("stairs")
    d.update(bad)
    assert model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["sure"] is False


def test_an_unread_rise_where_the_floors_cant_be_told_apart_may_run_through_one():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": "x"}],
                     rooms=[_room("hall1", "L1", 0)], stairs=[{"id": "s", "name": "Spiral", "nosings": []}])
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Spiral"]


def test_an_unread_rise_beside_a_room_whose_floor_cant_be_placed_may_run_through_a_floor():
    # review round 4: a room on an unlisted level with no readable floor may stand on another floor
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}],
                     rooms=[_room("h", "L1", 0), {**_room("h2", "L2", 0), "floor_elevation": "x"}],
                     stairs=[{"id": "s", "name": "X", "nosings": []}])
    assert [s["stair"] for s in stairs_through_floors(d)] == ["X"]


# ---- review of #603 (orchestrator's round, head 8db7c21b8) -------------------------------------------------------------

def test_the_four_unit_samples_stairs_not_sent_on_two_floors_may_run_through_a_floor():
    # finding 1: the four-unit sends no `stairs` and no `stairs_found` (none drawn, or not read) and has rooms on two
    # levels: "None of the others" must never answer Shafts "No" over it (BCNYS 712/713 would read "doesn't apply")
    r = _sample("four_unit_apartment")
    assert "stairs" not in r["interior"] and "stairs_found" not in r["interior"]
    got = model_shows.shown(r["interior"], r["facts"])
    assert [s["stair"] for s in got["stairs_through_floors"]] == ["(the stairs)"]
    assert got["features"]["shafts_or_floor_openings"]["sure"] is False
    assert "stairs aren't read" in got["features"]["shafts_or_floor_openings"]["words"]


def test_only_the_architects_no_stairs_or_one_floor_shows_no_stair_through_a_floor():
    d = _two_storeys()
    d.pop("stairs")
    assert [s["stair"] for s in stairs_through_floors(d)] == ["(the stairs)"]     # not sent: not read
    assert stairs_through_floors({**d, "stairs": []}) == []                        # the architect's "no stairs"
    one = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)])
    one.pop("stairs")
    assert stairs_through_floors(one) == []                                        # one floor: no floor to run through


def test_stories_drawn_on_two_levels_with_one_floor_height_known_may_have_a_stair_through_a_floor():
    # the rooms all on Level 1, Level 2 not listed but its exterior walls drawn (`story_outlines`): two floors
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                     story_outlines=[{"level": "L1", "outline": []}, {"level": "L2", "outline": []}])
    d.pop("stairs")
    assert [s["stair"] for s in stairs_through_floors(d)] == ["(the stairs)"]
    d["story_outlines"] = d["story_outlines"][:1]
    assert stairs_through_floors(d) == []


def test_the_stairs_found_only_beside_their_reasons_say_another_may_run_through_a_floor():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}])
    d["stairs_found"] = [_stair(0, 3)]                 # a short run found, beside a generic family that may be a stair
    d["stairs_not_complete"] = ["a generic family may be a stair"]
    d.pop("stairs")
    got = stairs_through_floors(d)
    assert [s["stair"] for s in got] == ["(the stairs)"] and "may not be every stair" in got[0]["words"]


def _run(bottom, top, name, x=5):
    return {**_stair(bottom, top, x=x), "id": name, "name": name}


def test_two_half_story_runs_meeting_at_a_landing_with_no_floor_known_above_may_run_through_a_floor():
    # finding 2: each run rises 5.5 ft, under a story alone; with the landing between them they rise 11 ft
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                     stairs=[_run(0, 5.5, "Run 1"), _run(5.5, 11, "Run 2", x=8)])
    got = stairs_through_floors(d)
    assert [s["stair"] for s in got] == ["Run 1"] and "rises a story with the runs above its landing" in got[0]["words"]
    assert model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["sure"] is False


def test_runs_that_dont_meet_at_a_landing_or_rise_under_a_story_together_reach_no_floor():
    one = [{"id": "L1", "name": "Level 1", "elevation": 0}]
    apart = _two_storeys(levels=one, rooms=[_room("hall1", "L1", 0)],
                         stairs=[_run(0, 3, "Stoop"), _run(5.5, 9, "Other")])        # 2.5 ft between: no landing
    assert stairs_through_floors(apart) == []
    low = _two_storeys(levels=one, rooms=[_room("hall1", "L1", 0)],
                       stairs=[_run(0, 3, "Run 1"), _run(3, 6, "Run 2")])            # 6 ft together: under a story
    assert stairs_through_floors(low) == []


def test_an_unnamed_room_beside_an_open_stair_is_never_room_none():
    d = _two_storeys()
    for r in d["rooms"]:
        r.pop("name")
        if r["id"] == "hall1":
            r.pop("id")
    words = stairs_through_floors(d)[0]["words"]
    assert "None" not in words and "(unnamed)" in words


def test_an_elevation_too_big_in_metres_is_unread_and_the_answer_stays_valid_json():
    # finding 4: 1e308 m is finite, but in feet it overflows to Infinity, which isn't valid JSON
    d = _two_storeys(units="m", levels=[{"id": "L0", "name": "Huge", "elevation": 1e308},
                                        {"id": "L1", "name": "Level 1", "elevation": 0},
                                        {"id": "L2", "name": "Level 2", "elevation": 3}])
    for r in d["rooms"]:
        r["floor_elevation"] = 0 if r["level"] == "L1" else 3
    d["rooms"].append({**_room("odd", "L2", 0), "floor_elevation": 1e308})
    d["stairs"] = [_stair(0, 3)]
    got = model_shows.shown(d, {})
    json.dumps(got, allow_nan=False)                                   # raises on Infinity or NaN
    assert any(b["level"] == "Huge" and b["elevation"] is None for b in got["levels_below_rooms"])
    assert all(l["name"] != "Huge" for l in got["levels"])


def test_units_that_cant_be_read_with_the_stairs_not_sent_may_show_a_stair_through_a_floor():
    d = _two_storeys(units="cubits")
    d.pop("stairs")
    assert model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["sure"] is False
    # "no stairs" can't be read against floors whose heights can't be told: not taken either
    assert model_shows.shown({**d, "stairs": []}, {})["features"]["shafts_or_floor_openings"]["sure"] is False


# ---- review round 1 of the fixes ----------------------------------------------------------------------------------------

@pytest.mark.parametrize("order", [0, 1])
def test_a_run_to_a_landing_beside_a_flight_whose_rise_cant_be_read_may_run_through_a_floor(order):
    # a straight run to a landing, then a winder sending no nosings (or the winder first): together a story
    runs = [_run(0, 5.5, "Run 1"), {"id": "w", "name": "Winder", "nosings": []}] if order == 0 else \
        [{"id": "w", "name": "Winder", "nosings": []}, _run(5.5, 11, "Run 2")]
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                     stairs=runs)
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Winder"]
    # even a few steps beside it: the winder may be the rest of that stair, rising to a floor not sent (round 2)
    d["stairs"] = [_run(0, 3, "Steps"), {"id": "w", "name": "Winder", "nosings": []}]
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Winder"]
    d["stairs"] = [{"id": "w", "name": "Winder", "nosings": []}]          # alone, in a building of one floor: none
    assert stairs_through_floors(d) == []


def test_three_runs_to_two_landings_rise_a_story_together():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                     stairs=[_run(0, 3, "Run 1"), _run(3, 6, "Run 2", x=8), _run(6, 9, "Run 3", x=11)])
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Run 1"]


def test_runs_with_no_bottom_elevation_still_chain_at_their_landing():
    # with no bottom_elevation a run's bottom is its first nosing, one riser above the landing (within REACH_FT)
    runs = [_run(0, 5.5, "Run 1"), _run(5.5, 11, "Run 2", x=8)]
    for r in runs:
        r.pop("bottom_elevation")
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                     stairs=runs)
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Run 1"]


def test_stairs_not_sent_with_no_floor_known_or_a_level_unread_may_run_through_a_floor():
    d = _two_storeys(levels=[], rooms=[])
    d.pop("stairs")
    assert [s["stair"] for s in stairs_through_floors(d)] == ["(the stairs)"]       # no floor known at all
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "L2", "elevation": "?"}],
                     rooms=[_room("hall1", "L1", 0)])
    d.pop("stairs")
    assert [s["stair"] for s in stairs_through_floors(d)] == ["(the stairs)"]       # a level that can't be read


def test_stairs_not_sent_beside_a_story_count_of_two_may_run_through_a_floor_the_model_doesnt_draw():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)])
    d.pop("stairs")
    assert "shafts_or_floor_openings" not in model_shows.shown(d, {})["features"]
    got = model_shows.shown(d, {"stories_above_grade_plane": 2})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and got["words"] == "2-story building: a stair, shaft or opening may run through a floor; confirm whether any does"
    # the architect's "no stairs" beside two stories isn't taken (as the egress check refuses it: Ben, 2026-12-22)
    assert "'no stairs' isn't taken" in model_shows.shown({**d, "stairs": []}, {"stories": 2})["features"][
        "shafts_or_floor_openings"]["words"]


def test_units_that_cant_be_read_are_named_as_what_cant_be_read():
    d = _two_storeys(units=None)
    d.pop("stairs")
    assert "units can't be read" in model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["words"]



# ---- review round 2 of the fixes ----------------------------------------------------------------------------------------

def test_a_one_story_house_whose_roof_level_is_marked_no_story_shows_no_stair_through_a_floor():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                     all_levels=[{"id": "L1", "name": "Level 1", "elevation": 0},
                                 {"id": "R", "name": "Roof", "elevation": 10, "not_a_story": True},
                                 {"id": "F", "name": "T.O. Footing", "elevation": -4.5, "not_a_story": True}])
    d.pop("stairs")
    assert stairs_through_floors(d) == []
    # not marked, a level with nothing drawn on it may be a story with its rooms not drawn (the format's not_a_story)
    d["all_levels"][1].pop("not_a_story")
    assert [s["stair"] for s in stairs_through_floors(d)] == ["(the stairs)"]


def test_a_story_count_of_any_size_never_crashes_the_pass(monkeypatch):
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)])
    d.pop("stairs")
    got = model_shows.shown(d, {"stories": 10 ** 5000})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "are more than a million:" in got["words"]
    # a count that can't be told at all may be two or more: never a none
    monkeypatch.setattr(model_shows.egress, "_routes_stories", lambda *a: 1 / 0)
    got = model_shows.shown(d, {"stories": 2})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "more than one story" in got["words"]


def test_stairs_found_beside_a_story_count_say_they_may_not_be_every_stair():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)])
    d.pop("stairs")
    d["stairs_found"], d["stairs_not_complete"] = [_run(0, 3, "Steps")], ["a generic family may be a stair"]
    words = model_shows.shown(d, {"stories": 2})["features"]["shafts_or_floor_openings"]["words"]
    assert words == "2-story building: a stair, shaft or opening may run through a floor; confirm whether any does"               # the true superset (orchestrator's round 3)


# ---- review round 3 of the fixes ----------------------------------------------------------------------------------------

def _one_floor_no_stairs(**more):
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)], **more)
    d.pop("stairs")
    return d


def test_a_half_story_count_with_the_stairs_not_sent_may_show_a_stair_through_a_floor():
    got = model_shows.shown(_one_floor_no_stairs(), {"stories": 1.5})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "1.5" in got["words"]
    assert "shafts_or_floor_openings" not in model_shows.shown(_one_floor_no_stairs(), {"stories": 1})["features"]


def test_a_story_count_in_the_building_block_that_cant_be_read_may_show_a_stair_through_a_floor():
    d = _one_floor_no_stairs(building={"stories_above_grade_plane": "2"})
    got = model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "story count can't be read" in got["words"]


def test_the_story_count_and_the_stairs_words_are_two_clauses():
    words = model_shows.shown(_one_floor_no_stairs(), {"stories": 2})["features"]["shafts_or_floor_openings"]["words"]
    assert words == "2-story building: a stair, shaft or opening may run through a floor; confirm whether any does"


@pytest.mark.parametrize("units,z", [("ft", float("inf")), ("m", 1e308)])
def test_a_flight_whose_nosing_heights_cant_be_told_in_a_two_story_building_may_run_through_a_floor(units, z):
    d = _two_storeys(units=units, stairs=[{"id": "s", "name": "S", "nosings": [[[5, 5, z], [6, 5, z]]]}])
    got = stairs_through_floors(d)
    assert [s["stair"] for s in got] == ["S"] and "can't be read" in got[0]["words"]


def test_the_stairs_not_sent_words_say_how_to_answer_them():
    words = stairs_through_floors(_one_floor_no_stairs(
        all_levels=[{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "R", "name": "Roof", "elevation": 10}]))[0]["words"]
    assert "say so in Setup" in words and "Gordium: Not a story" in words


# ---- review round 4 of the fixes ----------------------------------------------------------------------------------------

def test_the_stairs_found_and_story_count_words_say_how_to_answer_them():
    d = _one_floor_no_stairs(all_levels=[{"id": "L1", "name": "Level 1", "elevation": 0},
                                         {"id": "R", "name": "Roof", "elevation": 10}])
    d["stairs_found"] = [_run(0, 3, "Steps")]
    assert "tick Gordium: These are all the stairs" in stairs_through_floors(d)[-1]["words"]


def test_a_building_block_that_cant_be_read_may_hold_a_story_count():
    got = model_shows.shown(_one_floor_no_stairs(building=["2 stories"]), {})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "building block can't be read" in got["words"]


def test_an_unread_flight_beside_a_roof_marked_no_story_reaches_no_floor():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0},
                             {"id": "R", "name": "Roof", "elevation": 10, "not_a_story": True}],
                     rooms=[_room("hall1", "L1", 0)], stairs=[{"id": "c", "name": "Curved", "nosings": []}])
    assert stairs_through_floors(d) == []
    d["levels"][1].pop("not_a_story")
    assert [s["stair"] for s in stairs_through_floors(d)] == ["Curved"]


def test_a_nosing_height_too_big_to_be_a_number_is_unread_never_a_crash():
    d = _two_storeys(stairs=[{"id": "s", "name": "S", "nosings": [[[5, 5, 10 ** 400], [6, 5, 10 ** 400]]]}])
    assert [s["stair"] for s in stairs_through_floors(d)] == ["S"]



# ---- Ben's decision, 2026-12-22: "no stairs" where the egress check refuses it ------------------------------------------

def test_the_architects_no_stairs_on_two_floors_is_not_taken_as_the_egress_check_refuses_it():
    d = _two_storeys(stairs=[])
    got = model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "'no stairs' isn't taken" in got["words"]
    assert got["words"].endswith("; a stair may run through a floor")


def test_the_architects_no_stairs_on_one_floor_is_taken():
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                     stairs=[], doors=[])
    assert "shafts_or_floor_openings" not in model_shows.shown(d, {})["features"]


def test_shafts_reads_no_stairs_through_the_egress_checks_own_test(monkeypatch):
    from design_checker import egress
    d = _one_floor(stairs=[])
    monkeypatch.setattr(egress, "no_stairs_refused", lambda *a: None)
    assert "shafts_or_floor_openings" not in model_shows.shown(d, {})["features"]
    monkeypatch.setattr(egress, "no_stairs_refused", lambda *a: "refused for a test")
    assert model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["words"].startswith("refused for a test")



# ---- the orchestrator's review of #603 at db2c86c ----------------------------------------------------------------------

def _one_floor(**more):
    return _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}], rooms=[_room("hall1", "L1", 0)],
                        doors=[], **more)


@pytest.mark.parametrize("case", ["upper level empty", "block count unread", "stories at most", "count as text"])
def test_no_stairs_the_routes_refuse_is_never_taken_for_shafts(case):
    # finding 1: the routes refuse "no stairs" beside two levels listed (nothing drawn on the upper), a block count
    # that can't be read, a place's most stories or a count given as text; Shafts reads the very same refusal
    from design_checker import egress
    from model_measurement import routes
    d, facts = _one_floor(stairs=[]), {}
    if case == "upper level empty":
        d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    elif case == "block count unread":
        d["building"] = {"stories_above_grade_plane": "two"}
    elif case == "stories at most":
        facts = {"stories_at_most": 2}
    else:
        facts = {"stories": "2"}
    got = model_shows.shown(d, facts)["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "'no stairs' isn't taken" in got["words"]
    # where the routes place a stair anywhere (they refuse it), egress.no_stairs_refused says why
    plain = routes._stair_points(_one_floor(stairs=[]))         # a ramp or ladder not ruled out, each anywhere
    anywhere = len(routes._stair_points(d, egress._routes_stories(d, facts))) == len(plain) + 1
    assert anywhere and egress.no_stairs_refused(d, facts) is not None


def test_no_stairs_on_one_floor_with_no_count_is_taken_by_both():
    from design_checker import egress
    from model_measurement import routes
    d = _one_floor(stairs=[])
    assert routes._stair_points({**d, "ramps": [], "alternating_tread_devices": [], "ships_ladders": []}) == []
    assert egress.no_stairs_refused(d, {}) is None
    assert "shafts_or_floor_openings" not in model_shows.shown(d, {})["features"]


@pytest.mark.parametrize("where", ["facts", "block"])
def test_a_flight_whose_rise_cant_be_read_beside_a_count_of_two_stories_may_run_through_a_floor(where):
    # finding 2: the model draws only Level 1 (its upper floor not modelled yet), with a curved stair
    d = _one_floor(stairs=[{"id": "c", "name": "Curved", "nosings": []}])
    facts = {"stories_above_grade_plane": 2} if where == "facts" else {}
    if where == "block":
        d["building"] = {"stories_above_grade_plane": 2}
    got = model_shows.shown(d, facts)["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and "Curved" in got["words"]
    assert "shafts_or_floor_openings" not in model_shows.shown(_one_floor(stairs=[{"id": "c", "name": "Curved",
                                                                                    "nosings": []}]), {})["features"]


def test_a_stair_runs_from_one_floor_to_another_in_words():
    assert "runs from Level 1 to Level 2" in stairs_through_floors(_two_storeys())[0]["words"]
    d = _two_storeys(levels=[])                          # floors known only from the rooms'
    assert "runs from its floor to the floor above" in stairs_through_floors(d)[0]["words"]


def test_no_stairs_and_stairs_not_sent_read_the_same_story_count():
    # a half story above the first: the stairs not sent show Shafts may-be, and so does "no stairs" beside it
    sent, not_sent = _one_floor(stairs=[]), _one_floor()
    not_sent.pop("stairs")
    for d in (sent, not_sent):
        assert model_shows.shown(d, {"stories": 1.5})["features"]["shafts_or_floor_openings"]["sure"] is False



# ---- the orchestrator's round 2 on #603 (416b603): one superset rule --------------------------------------------------

def test_a_short_flight_beside_a_count_of_two_stories_may_run_through_a_floor():
    d = _one_floor(stairs=[_run(0, 1.5, "Step")])
    got = model_shows.shown(d, {"stories": 2})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and got["words"] == "2-story building: a stair, shaft or opening may run through a floor; confirm whether any does"


def test_a_short_flight_with_no_story_count_shows_no_shafts_line():
    assert "shafts_or_floor_openings" not in model_shows.shown(_one_floor(stairs=[_run(0, 1.5, "Step")]), {})["features"]


def test_a_stair_reaching_level_2_reads_as_before_beside_a_count_of_two():
    d = _two_storeys()
    before = model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]
    assert model_shows.shown(d, {"stories": 2})["features"]["shafts_or_floor_openings"] == before
    assert "runs from Level 1 to Level 2" in before["words"]
    # an enclosed exit stair reaching Level 2: a may-be all the same (the orchestrator's round 3)
    doors = [*d["doors"], {"id": "e1", "sides": ["hall1", "lobby"], "exit_kind": "exit_enclosure"},
             {"id": "e2", "sides": ["hall2", "corr"], "exit_kind": "exit_enclosure"}]
    enclosed = {**d, "doors": doors}
    assert model_shows.stairs_through_floors(enclosed) == []
    assert model_shows.shown(enclosed, {"stories": 2})["features"]["shafts_or_floor_openings"]["words"] == "2-story building: a stair, shaft or opening may run through a floor; confirm whether any does"


def test_an_unreadable_count_says_so_once():
    # P3 of round 2: once a "so" (the count's), never "..., so ..., so 'no stairs' isn't taken"
    words = model_shows.shown(_one_floor(stairs=[_run(0, 1.5, "Step")]), {"stories": "two"})["features"][
        "shafts_or_floor_openings"]["words"]
    assert words.count(", so ") <= 1, words


def test_an_enclosed_stair_reaching_a_half_story_beside_a_count_of_one_and_a_half_may_be_one():
    # Level 2 a half story (5 ft) up: the stair reaches a known floor though it rises under 7 ft
    d = _two_storeys(levels=[{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 5}],
                     stairs=[_stair(0, 5)])
    for r in d["rooms"]:
        r["floor_elevation"] = 0 if r["level"] == "L1" else 5
    d["doors"] = [*d["doors"], {"id": "e1", "sides": ["hall1", "lobby"], "exit_kind": "exit_enclosure"},
                  {"id": "e2", "sides": ["hall2", "corr"], "exit_kind": "exit_enclosure"}]
    assert stairs_through_floors(d) == []
    assert model_shows.shown(d, {"stories": 1.5})["features"]["shafts_or_floor_openings"]["words"].startswith(
        "1.5-story building: ")



# ---- the orchestrator's round 3 on #603 (d0f33f4): the true superset ---------------------------------------------------

def _enclosure_doors(d):
    return [*d["doors"], {"id": "e1", "sides": ["hall1", "lobby"], "exit_kind": "exit_enclosure"},
            {"id": "e2", "sides": ["hall2", "corr"], "exit_kind": "exit_enclosure"}]


def test_probe_a_an_enclosed_stair_one_story_up_beside_a_count_of_three_may_be_one():
    d = _two_storeys()
    d["doors"] = _enclosure_doors(d)
    got = model_shows.shown(d, {"stories": 3})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and got["words"].startswith("3-story building: ")


def test_probe_b_an_enclosed_basement_stair_beside_two_stories_above_grade_may_be_one():
    d = _two_storeys(levels=[{"id": "B", "name": "Basement", "elevation": -10}, {"id": "L1", "name": "Level 1", "elevation": 0}],
                     rooms=[_room("hall1", "B", -10, name="Hall"), _room("hall2", "L1", 0, name="Landing")],
                     stairs=[_stair(-10, 0)])
    d["doors"] = _enclosure_doors(d)
    assert stairs_through_floors(d) == []                           # the stair reading excuses the enclosed stair
    got = model_shows.shown(d, {"stories_above_grade_plane": 2})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and got["words"] == "2-story building: a stair, shaft or opening may run through a floor; confirm whether any does"


def test_a_one_story_building_with_no_count_shows_no_shafts_line():
    assert "shafts_or_floor_openings" not in model_shows.shown(_one_floor(stairs=[]), {})["features"]
    assert "shafts_or_floor_openings" not in model_shows.shown(_one_floor(stairs=[_run(0, 1.5, "Step")]), {})["features"]


def test_an_open_stair_from_level_1_to_level_2_keeps_its_own_words():
    got = model_shows.shown(_two_storeys(), {})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and got["words"].startswith("stair Stair A runs from Level 1 to Level 2")


def test_two_levels_listed_or_rooms_on_two_levels_may_have_more_than_one_story():
    listed = _one_floor(stairs=[], all_levels=[{"id": "L1", "name": "Level 1", "elevation": 0},
                                               {"id": "L2", "name": "Level 2", "elevation": 10}])
    listed["stairs"] = [_run(0, 1.5, "Step")]
    assert model_shows.shown(listed, {})["features"]["shafts_or_floor_openings"]["words"] == "the model lists 2 levels (Level 1 and Level 2), each may be a story (mark a roof or datum level Gordium: Not a story): a stair, shaft or opening may run through a floor; confirm whether any does"
    listed["all_levels"][1]["not_a_story"] = True                   # a roof marked no story: one story
    assert "shafts_or_floor_openings" not in model_shows.shown(listed, {})["features"]
    rooms = _one_floor(stairs=[_run(0, 1.5, "Step")])
    rooms["levels"] = []
    rooms["rooms"] = [{**_room("a", "A", 0), "floor_elevation": 0}, {**_room("b", "B", 0), "floor_elevation": 0}]
    assert model_shows.shown(rooms, {})["features"]["shafts_or_floor_openings"]["words"] == "its rooms are on 2 levels (A and B): a stair, shaft or opening may run through a floor; confirm whether any does"



# ---- the orchestrator's round 4 on #603 (bcbf811): one reading of "may have more than one story" -----------------------

def _step_only(**more):
    d = {"format": "gordium.interior/1", "units": "ft", "stairs": [_run(0, 0.6, "Step")], "openings": [], "doors": []}
    d.update(more)
    return d


def _bare(ident, level):
    return {"id": ident, "name": ident, "level": level, "floor": [[0, 0], [10, 0], [10, 10], [0, 10]]}


@pytest.mark.parametrize("probe", ["A2", "A", "B", "N", "O"])
def test_a_building_the_egress_check_reads_as_more_than_one_story_shows_shafts_may_be(probe):
    # the round's probes: a model holding one short step, whose own data points to two levels
    one = [{"id": "L1", "name": "L1", "elevation": 0}]
    d = {"A2": lambda: _step_only(rooms=[_bare("r1", "L1"), _bare("r2", "L2")]),
         "A": lambda: _step_only(levels="garbage", rooms=[_bare("r1", "L1"), _bare("r2", "L2")]),
         "B": lambda: _step_only(levels=one, rooms=[_bare("r1", "L1"), _bare("r2", "L2")]),
         "N": lambda: _step_only(levels=one, rooms=[_bare("r1", "L1")],
                                 story_outlines=[{"level": "L1", "outline": []}, {"level": "L2", "outline": []}]),
         "O": lambda: _step_only(levels=one, rooms=[_bare("r1", "L1")],
                                 unknown_spaces=[{"id": "u", "level": "L2", "floor": []}])}[probe]()
    got = model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]
    assert got["sure"] is False and got["words"].endswith(": a stair, shaft or opening may run through a floor; "
                                                          "confirm whether any does")
    # one reading: the egress check refuses "no stairs" on the same building
    from design_checker import egress
    assert egress.no_stairs_refused({**d, "stairs": []}, {}, None) is not None


def test_an_unmarked_roof_level_names_the_levels_and_the_not_a_story_fix():
    d = _one_floor(stairs=[_run(0, 1.5, "Step")], all_levels=[{"id": "L1", "name": "Level 1", "elevation": 0},
                                                             {"id": "R", "name": "Roof", "elevation": 10}])
    words = model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["words"]
    assert "Level 1" in words and "Roof" in words and "Gordium: Not a story" in words


# ---- the orchestrator's round 5 on #603 (52d1041): the story part only, never landing or step reasons --------------------

def test_a_one_story_house_with_a_stair_and_an_opening_2_ft_above_the_ground_shows_no_shafts_line():
    d = _one_floor(stairs=[_run(0, 1.5, "Step")], openings=[{"id": "w", "ground_outside": -2}])
    from design_checker import egress
    assert egress.no_stairs_refused({**d, "stairs": []}, {}, None) is not None   # the egress check's landing reason
    assert "shafts_or_floor_openings" not in model_shows.shown(d, {})["features"]


def test_two_rooms_7_in_apart_on_one_level_show_no_shafts_line():
    d = _one_floor()
    d.pop("stairs")                                             # the step between them not drawn as a stair
    d["rooms"] = [_room("a", "L1", 0), _room("b", "L1", 7 / 12, 20, 0, 30, 10)]
    assert "shafts_or_floor_openings" not in model_shows.shown(d, {})["features"]
    d["rooms"][1]["floor_elevation"] = 9                        # a story up: may be
    assert model_shows.shown(d, {})["features"]["shafts_or_floor_openings"]["sure"] is False


def test_the_egress_checks_no_stairs_reading_is_unchanged_by_the_shared_story_part():
    from model_measurement.interior import BUILDING_LANDING, HOUSE_LANDING, _stairs_against_floors, may_be_more_stories
    from model_measurement.interior.read import Reader
    step = _one_floor(stairs=[])
    step["rooms"] = [_room("a", "L1", 0), _room("b", "L1", 7 / 12, 20, 0, 30, 10)]
    assert "different heights" in _stairs_against_floors(step, Reader("ft"), None, HOUSE_LANDING)   # a step: refused
    assert may_be_more_stories(step, Reader("ft"), None, apart=48) is None                        # but one story
    ground = _one_floor(stairs=[], openings=[{"id": "w", "ground_outside": -2}])
    assert "above the ground" in _stairs_against_floors(ground, Reader("ft"), None, BUILDING_LANDING)
    assert may_be_more_stories(ground, Reader("ft"), None, apart=48) is None
