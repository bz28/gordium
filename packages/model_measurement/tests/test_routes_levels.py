"""The building's level facts (model_measurement/routes/story_place.py building): how many stories it can have and
whether anything lies below its level of exit discharge, for the flags of BCNYS 1005.6, 1009.2.1 and 1023.8. The
property walk, the real eval models, and every reason a fact isn't measured.

The walk's oracle is written from the 2025 Building Code of New York State's own words, never from story_place.py:
202 LEVEL OF EXIT DISCHARGE ("The story at the point at which an exit terminates and an exit discharge begins": a
story holding a door to the outside), 1023.8 ("An interior exit stairway and ramp shall not continue below its level
of exit discharge"), 1005.6 ("the means of egress from stories above and below converge at an intermediate level")
and 1009.2.1 ("four or more stories above or below a level of exit discharge", "three or more stories above the
level of exit discharge"). For each building it lists every world the model allows (each level with no rooms drawn
and not marked Not a story is a story or not; a door out of a room whose floor isn't at its level's height leaves the
exit discharge between two stories; whatever the model can't show, a floor under the lowest level a stair reaches or
the ground leaves room for, a floor above the highest a stair reaches, two stories drawn on one level, a model holding
fewer levels than the stories stated, is a world where the fact fails), and requires every fact measured to hold in
every world.
"""

import itertools
import json
import re
import random
import sys
from pathlib import Path

import pytest
from shapely.geometry import Polygon
from shapely.ops import unary_union

from model_measurement.interior.read import Reader
from model_measurement.routes import measure
from model_measurement.routes.floor import Story
from model_measurement.routes.story_place import ABOVE_LOWEST, BUILDING_FACTS, NO_INTERMEDIATE, NONE_BELOW, building
from model_measurement.routes.stops import STOPS

REPO = Path(__file__).resolve().parents[3]
APARTMENT = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json"
ITHACA_RD = REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd"
FT = 12.0
LEVELS_KEYS = {"levels_ground_bare",
               "levels_fewer_than_stated", "levels_stair_not_read", "levels_stair_below", "levels_stair_above",
               "levels_lowest_no_rooms", "levels_room_below", "levels_doors_not_read", "levels_door_not_read",
               "levels_door_outside_above", "levels_door_room_raised", "levels_passage_outside",
               "levels_no_door_outside", "levels_intermediate", "levels_under_ground", "levels_stairs_not_read",
               "levels_door_raised", "levels_stories_unread", "levels_lowest_under_ground",
               "levels_upper_at_ground"}


AUTO = "one flight from the lowest level to the highest"


def described(levels, rooms, doors, not_stories=(), stairs=AUTO, openings=None, sills=None):
    """A description and its stories (the levels with rooms): `levels` [(id, elevation ft)], every level of the model;
    `rooms` [(id, level, floor elevation ft)]; `doors` [(id, level, side, side)] (a side a room id or "outside"), each
    standing on its level's floor (`sill_elevation`) but those `sills` {door id: its bottom, ft} says; `stairs`
    [(foot, top)] the flights read (AUTO: one from the lowest level to the highest, none for one level; `[]`: none;
    None leaves the list out, not read). Its ramps, alternating tread devices and ship's ladders are said none (each
    list given empty), as a model whose every way between floors is drawn says."""
    if stairs == AUTO:
        zs = sorted(z for lid, z in levels if lid not in not_stories)
        stairs = [(zs[0], zs[-1])] if len(zs) > 1 else []
    every = [{"id": lid, "name": f"Level {lid}", "elevation": z, **({"not_a_story": True} if lid in not_stories else {})}
             for lid, z in levels]
    with_rooms = {lv for _, lv, _ in rooms}
    desc = {"units": "ft", "levels": [{"id": lid, "name": f"Level {lid}", "elevation": z} for lid, z in levels
                                      if lid in with_rooms],
            "all_levels": every,
            "rooms": [{"id": rid, "name": f"Room {rid}", "level": lv, "floor_elevation": z} for rid, lv, z in rooms],
            "doors": [{"id": did, "name": f"Door {did}", "level": lv, "sides": [a, b],
                       "sill_elevation": (sills or {}).get(did, dict(levels)[lv])} for did, lv, a, b in doors],
            "passages": [], "ramps": [], "alternating_tread_devices": [], "ships_ladders": []}
    if stairs is not None:
        desc["stairs"] = [{"bottom_elevation": foot, "nosings": [[[0, 0, foot + 0.6], [3, 0, foot + 0.6]],
                                                                 [[0, 1, top], [3, 1, top]]]} for foot, top in stairs]
    if openings is not None:
        desc["openings"] = openings
    stories = {lid: Story(lid, f"Level {lid}") for lid, _ in levels if lid in with_rooms}
    return desc, stories


FLAT = {"flat": 0}
BOX = Polygon([(0, 0), (40 * FT, 0), (40 * FT, 30 * FT), (0, 30 * FT)])     # a story's outer faces, inches
CORNERS = [(-1, -1), (41, -1), (41, 31), (-1, 31)]                           # 1 ft out from each of its corners, feet


class _Room:
    def __init__(self, outline):
        self.outline = outline


def outlined(desc, stories, outline=BOX):
    """The description and its stories, each story with rooms given its outer outline (as the routes' floor reads
    it), so spot grades can be held against its walls (story_place._spots_round)."""
    for lid, s in stories.items():
        s.outer = outline
        s.rooms = {r["id"]: _Room(outline) for r in desc["rooms"] if r["level"] == lid}
    return desc, stories


def measured(desc, stories, ground=FLAT, problems=(), stated=None):
    """story_place.building as the routes run it: the ways between floors read by the routes' own _stair_points."""
    from model_measurement.routes import ANYWHERE, _stair_points
    try:
        unread = any(w is ANYWHERE for w in _stair_points(desc, stated, ground))
    except Exception:
        unread = True
    return building(desc, Reader("ft"), stories, ground, problems, stated, ways_unread=unread)


def two_story(**kw):
    """Two levels, 10 ft apart, a room on each and a door out from the lower room."""
    return described([("1", 0), ("2", 10)], [("a", "1", 0), ("b", "2", 10)],
                     [("out", "1", "a", "outside"), ("in", "2", "b", "b")], **kw)


# --- the oracle, from the law's words ------------------------------------------------------------------------------

def oracle(levels, rooms, doors, not_stories=(), stairs=(), ground=None, stated=None, spread_ft=4.0, sills=None):
    """(whether nothing can lie below a level of exit discharge, whether no level can have stories both above and
    below it, the most stories any story can be above another) over every world the model allows."""
    z = dict(levels)
    room_at = {rid: (lv, f) for rid, lv, f in rooms}
    with_rooms = {lv for lv, _ in room_at.values()}
    roomless = [lid for lid, _ in levels if lid not in with_rooms and lid not in not_stories]
    counted = [lid for lid, _ in levels if lid not in not_stories]
    low, high = min(z[lid] for lid in counted), max(z[lid] for lid in counted)
    # a floor under the lowest level the model can't show: a stair reaching down there, or ground leaving room for a
    # story (an undercroft); a room's floor below the lowest level is that level's own story (two stories on one
    # level are two_on_one), but something below the lowest story all the same (1023.8's "levels below")
    # no finished ground stated: the model may be some upper floors, or a basement, alone; no stairs drawn beside two
    # or more levels: a stair nobody drew may reach a floor with no level
    unknown = ground is None or (len(counted) > 1 and not stairs)
    hidden_below = unknown or any(foot < low for foot, _ in stairs) or (ground is not None and low > ground + 6)
    under = unknown or ground is not None and high < ground - 6    # a basement drawn alone: stories above it
    sunk = any(f < low for _, f in room_at.values())
    hidden_above = any(top > high for _, top in stairs) or under
    two_on_one = any(max([f for lv2, f in room_at.values() if lv2 == lv] + [z[lv]]) -
                     min([f for lv2, f in room_at.values() if lv2 == lv] + [z[lv]]) > spread_ft for lv in with_rooms)
    unread = any(d is None for d in doors)
    below_ok, middle_ok, most = True, True, 0
    for chosen in itertools.product((False, True), repeat=len(roomless)):
        stories = sorted([lid for lid in with_rooms] + [lid for lid, on in zip(roomless, chosen) if on], key=z.get)
        extra = int(hidden_below) + int(hidden_above) + int(two_on_one)
        most = max(most, len(stories) - 1 + extra)
        if stated is not None and stated > len(counted):
            below_ok = middle_ok = False
            most = max(most, stated - 1)
        out = [d for d in doors if d is not None and "outside" in d[2:]]
        discharge = {d[1] for d in out}
        landing = any(abs(room_at[next(s for s in d[2:] if s != "outside")][1] - z[d[1]]) > 1e-9 or
                      abs((sills or {}).get(d[0], z[d[1]]) - z[d[1]]) > 1e-9 for d in out)
        lowest = stories[0]
        if unread or not out or landing or hidden_below or hidden_above or sunk or discharge != {lowest} or                 two_on_one:
            below_ok = False
        if not (len(stories) + int(hidden_above) + int(two_on_one) <= 1 or
                len(stories) + int(hidden_above) + int(two_on_one) + int(hidden_below) == 2 and below_ok):
            middle_ok = False
    return below_ok, middle_ok, most


def _random_building(rng):
    n = rng.randint(1, 4)
    zs = sorted(rng.sample([-12, -10, 0, 2, 10, 13, 20, 30, 41], n))
    levels = [(str(i), zs[i]) for i in range(n)]
    drawn = [lid for lid, _ in levels if rng.random() < 0.75] or [levels[0][0]]
    not_stories = {lid for lid, _ in levels if lid not in drawn and rng.random() < 0.4}
    rooms = []
    for lid in drawn:
        base = dict(levels)[lid]
        rooms.append((f"r{lid}", lid, base))
        if rng.random() < 0.2:
            rooms.append((f"s{lid}", lid, base + rng.choice([-5, -1, 1, 5])))
    doors = []
    for rid, lid, _ in rooms:
        if rng.random() < 0.5:
            doors.append((f"d{rid}", lid, rid, "outside"))
    if rng.random() < 0.1:
        doors.append(None)                               # a door the description doesn't read
    stairs = [(rng.choice([zs[0] - 10, zs[0], zs[-1] - 10]), rng.choice([zs[-1], zs[-1] + 10]))
              for _ in range(rng.randint(0, 1))]
    ground = rng.choice([None, zs[0], zs[0], zs[0] - 8, zs[-1] + 8])
    stated = rng.choice([None, None, 1, 2, 3, 5])
    sills = {d[0]: dict(levels)[d[1]] + rng.choice([0, 0, 0, 4]) for d in doors if d is not None}
    return levels, rooms, doors, not_stories, stairs, ground, stated, sills


def _description_of(levels, rooms, doors, not_stories, stairs, sills=None):
    desc, stories = described(levels, rooms, [d for d in doors if d is not None], not_stories, stairs=stairs,
                              sills=sills)
    for d in doors:
        if d is None:
            desc["doors"].append({"id": "unread", "name": "Door unread", "level": levels[0][0]})   # no sides
    return desc, stories


def test_every_fact_measured_holds_in_every_world_the_model_allows():
    """The property: each fact measured holds in every world (nothing below a level of exit discharge, no level with
    stories above and below, no story more stories above another than the count says). And the measuring is no
    lazier than it must be: a plain two-story building with its doors out at the bottom settles all three."""
    rng = random.Random(20261129)
    seen = {f: 0 for f in BUILDING_FACTS}
    for _ in range(3000):
        levels, rooms, doors, not_stories, stairs, ground, stated, sills = _random_building(rng)
        desc, stories = _description_of(levels, rooms, doors, not_stories, stairs, sills)
        got = measured(desc, stories, {"none": "no ground"} if ground is None else {"flat": ground},
                       stated=None if stated is None else (stated, "the architect states {n} stories"))
        below_ok, middle_ok, most = oracle(levels, rooms, doors, not_stories, stairs, ground, stated, sills=sills)
        case = (levels, rooms, doors, sorted(not_stories), stairs, ground, stated, got)
        for f in BUILDING_FACTS:
            assert (f in got["measures"]) != (f in got["not_measured"]), case
            seen[f] += f in got["measures"]
        if got["measures"].get(NONE_BELOW):
            assert below_ok, case
        if got["measures"].get(NO_INTERMEDIATE):
            assert middle_ok, case
        if ABOVE_LOWEST in got["measures"]:
            assert got["measures"][ABOVE_LOWEST] >= most, case
    assert all(n > 20 for n in seen.values()), seen        # the walk reaches every fact measured
    got = measured(*two_story())
    assert got["measures"] == {ABOVE_LOWEST: 1, NONE_BELOW: True, NO_INTERMEDIATE: True}


def test_the_oracle_catches_a_measuring_that_reads_only_the_lowest_level():
    """A measuring that took the lowest level's door out as the whole answer (the hillside's upper door, the split
    entry's raised room, the level with nothing drawn below, all missed) is caught by the oracle."""
    cases = [([("1", 0), ("2", 10)], [("a", "1", 0), ("b", "2", 10)], [("o", "1", "a", "outside"),
                                                                        ("u", "2", "b", "outside")]),
             ([("1", 0), ("2", 10)], [("a", "1", 4), ("b", "2", 10)], [("o", "1", "a", "outside")]),
             ([("0", -10), ("1", 0)], [("a", "1", 0)], [("o", "1", "a", "outside")])]
    for levels, rooms, doors in cases:
        assert oracle(levels, rooms, doors)[0] is False
        assert NONE_BELOW not in measured(*described(levels, rooms, doors))["measures"]


# --- the real eval models ----------------------------------------------------------------------------------------

def _apartment(every=True, stairs=True):
    """The apartment as Revit sent it (the 2026-11-23 recording), with what the reader sends since: every level listed
    (RouteReader.cs all_levels: its two levels are all the model has) and each door's bottom (sill_elevation: every
    door's Sill Height is 0, revit_build_data.json), and, with `stairs`, its two stairs drawn as the test model will
    draw them (the recording has none: the demo model's own gap, the audit's class 6), one straight flight each from
    Level 1's floor to Level 2's."""
    interior = json.loads(APARTMENT.read_text(encoding="utf-8"))["interior"]
    at = {lv["id"]: lv["elevation"] for lv in interior["levels"]}
    if every:
        interior["all_levels"] = [dict(lv) for lv in interior["levels"]]
    for d in interior["doors"]:
        d["sill_elevation"] = at[d["level"]]
    interior.update(ramps=[], alternating_tread_devices=[], ships_ladders=[])   # said none (the reader's ticks)
    if stairs:
        top = max(at.values())
        interior["stairs"] = [{"bottom_elevation": 0, "nosings": [[[x, 13, 0.6], [x + 3, 13, 0.6]],
                                                                  [[x, 17, top], [x + 3, 17, top]]]} for x in (1, 52)]
    return interior


def test_the_four_unit_apartment_has_nothing_below_its_level_of_exit_discharge():
    """Level 1 at 0 and Level 2 at 10 ft, every room's floor at its level, the two stair doors out (D05, D06) on Level
    1 from the stairs' rooms at 0: at most two stories, one above the other, nothing below the level of exit
    discharge, no intermediate level. Each with the words a person reads it by."""
    got = measure(_apartment(), ground=FLAT)["building"]
    assert got["measures"] == {ABOVE_LOWEST: 1, NONE_BELOW: True, NO_INTERMEDIATE: True}
    more = got["more"]
    assert more["levels"] == ["Level 1", "Level 2"] and more["lowest_story"] == "Level 1"
    assert [d[-5:] for d in more["doors_to_outside"]] == ["(D05)", "(D06)"]
    assert "at most 2 stories" in more["count_words"] and "Gordium's reading" in more["levels_reading"]


def test_the_apartment_as_recorded_lists_only_its_storys_levels_so_nothing_is_measured():
    """The 2026-11-23 recording has no `all_levels`: a level with nothing drawn on it may be a story, so none of the
    three is measured (the risk: a model holding only some floors). Nor with every level but its stairs not read (the
    recording draws none): one may go down to a floor with no level."""
    got = measure(_apartment(every=False), ground=FLAT)["building"]
    assert got["measures"] == {}
    assert got["not_measured"] == {f: STOPS["place_levels_not_all"] for f in BUILDING_FACTS}
    got = measure(_apartment(stairs=False), ground=FLAT)["building"]
    assert got["measures"] == {}
    assert got["not_measured"] == {f: STOPS["levels_stairs_not_read"] for f in BUILDING_FACTS}


def test_the_apartment_with_three_stories_stated_holds_only_some_floors():
    got = measure(_apartment(), ground=FLAT, stated_stories=3)["building"]
    assert got["measures"] == {}
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_fewer_than_stated"].format(
        count=2, said="the check gives the building 3 stories")


def test_106_ithaca_rds_roof_level_counts_until_marked_not_a_story():
    """The Revit eval's levels (Level 1 at 0, Roof at 35 with nothing drawn): the Roof may be a story (a roof terrace
    level, an open story) until the architect marks it Gordium: Not a story."""
    build = json.loads((ITHACA_RD / "revit_build_data.json").read_text(encoding="utf-8"))
    levels = [(lv["name"], lv["elevation_ft"]) for lv in build["levels"]]
    assert levels == [("Level 1", 0), ("Roof", 35)]
    desc, stories = described(levels, [("house", "Level 1", 0)], [("front", "Level 1", "house", "outside")])
    got = measured(desc, stories)
    assert got["measures"] == {ABOVE_LOWEST: 1, NONE_BELOW: True, NO_INTERMEDIATE: True}
    desc, stories = described(levels, [("house", "Level 1", 0)], [("front", "Level 1", "house", "outside")],
                              not_stories={"Roof"})
    got = measured(desc, stories)
    assert got["measures"] == {ABOVE_LOWEST: 0, NONE_BELOW: True, NO_INTERMEDIATE: True}
    assert got["more"]["levels_not_stories"] == ["Level Roof"]


# --- the cases the law turns on ------------------------------------------------------------------------------------

def test_a_door_out_from_an_upper_story_is_another_level_of_exit_discharge():
    """A hillside: a door out from Level 2 too. Level 1 is below that level of exit discharge, so a stair from Level 2
    may continue below it (1023.8): never "nothing below"; the count stands."""
    desc, stories = described([("1", 0), ("2", 10)], [("a", "1", 0), ("b", "2", 10)],
                              [("o", "1", "a", "outside"), ("u", "2", "b", "outside")])
    got = measured(desc, stories)
    assert got["measures"] == {ABOVE_LOWEST: 1}
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_door_outside_above"].format(name="Door u", level="Level 2")
    assert got["not_measured"][NO_INTERMEDIATE] == got["not_measured"][NONE_BELOW]


def test_a_split_entry_between_two_stories_is_never_settled():
    """The door out is from a foyer 4 ft above Level 1 (a split entry): egress from the stories above and below meets
    at that landing, an intermediate level (1005.6)."""
    desc, stories = described([("1", 0), ("2", 8)], [("a", "1", 0), ("foyer", "1", 4), ("b", "2", 8)],
                              [("o", "1", "foyer", "outside")])
    got = measured(desc, stories)
    assert NONE_BELOW not in got["measures"] and NO_INTERMEDIATE not in got["measures"]
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_door_room_raised"].format(name="Door o")


def test_three_levels_have_an_intermediate_one():
    desc, stories = described([("1", 0), ("2", 10), ("3", 20)], [("a", "1", 0), ("b", "2", 10), ("c", "3", 20)],
                              [("o", "1", "a", "outside")])
    got = measured(desc, stories)
    assert got["measures"] == {ABOVE_LOWEST: 2, NONE_BELOW: True}
    assert got["not_measured"][NO_INTERMEDIATE] == STOPS["levels_intermediate"].format(n=3)


def test_one_story_has_no_intermediate_level_wherever_its_doors_lead():
    # (a room 0.36 in up: rooms' floors more than 1/2 in apart would leave "no stairs" untaken, routes #279)
    desc, stories = described([("1", 0)], [("a", "1", 0), ("b", "1", 0.03)], [("o", "1", "b", "outside")])
    got = measured(desc, stories)
    assert got["measures"] == {ABOVE_LOWEST: 0, NO_INTERMEDIATE: True}


# --- every reason ----------------------------------------------------------------------------------------------------

def test_each_reason_a_level_fact_isnt_measured():
    seen = set()

    def said(key, got, fact=NONE_BELOW, **blanks):
        seen.add(key)
        reason = got["not_measured"][fact]
        assert reason == STOPS[key].format(**blanks), (key, reason)

    said("levels_fewer_than_stated", measured(*two_story(), stated=(3, "the architect states {n} stories")),
         count=2, said="the architect states 3 stories")
    desc, stories = two_story(stairs=[(0, 10)])
    desc["stairs"][0]["bottom_elevation"] = "low"
    said("levels_stair_not_read", measured(desc, stories), n=1)
    said("levels_stair_below", measured(*two_story(stairs=[(-10, 0)])), lowest="Level 1")
    said("levels_stair_above", measured(*two_story(stairs=[(10, 20)])), highest="Level 2")
    said("levels_stairs_not_read", measured(*two_story(stairs=None)))
    said("levels_under_ground", measured(*two_story(), {"flat": 17}), gap="7 ft")
    said("levels_door_raised", measured(*two_story(sills={"out": 4})), name="Door out")
    desc, stories = described([("0", -10), ("1", 0)], [("a", "1", 0)], [("o", "1", "a", "outside")])
    said("levels_lowest_no_rooms", measured(desc, stories, {"flat": -10}), name="Level 0")
    desc, stories = described([("1", 0)], [("a", "1", 0), ("pit", "1", -0.03)], [("o", "1", "a", "outside")])
    said("levels_room_below", measured(desc, stories), name="Level 1")
    desc, stories = two_story()
    desc["doors"] = None
    said("levels_doors_not_read", measured(desc, stories))
    desc, stories = two_story()
    del desc["doors"][0]["sides"]
    said("levels_door_not_read", measured(desc, stories), name="Door out")
    desc, stories = described([("1", 0), ("2", 10)], [("a", "1", 0), ("b", "2", 10)],
                              [("o", "1", "a", "outside"), ("u", "2", "b", "outside")])
    said("levels_door_outside_above", measured(desc, stories), name="Door u", level="Level 2")
    desc, stories = described([("1", 0)], [("a", "1", 1)], [("o", "1", "a", "outside")])
    said("levels_door_room_raised", measured(desc, stories), name="Door o")
    desc, stories = two_story()
    desc["passages"] = [{"rooms": ["a", "outside"], "line": [[0, 0], [1, 0]]}]
    said("levels_passage_outside", measured(desc, stories))
    desc, stories = described([("1", 0)], [("a", "1", 0)], [])
    said("levels_no_door_outside", measured(desc, stories))
    desc, stories = described([("1", 0), ("2", 10), ("3", 20)], [("a", "1", 0), ("b", "2", 10), ("c", "3", 20)],
                              [("o", "1", "a", "outside")])
    said("levels_intermediate", measured(desc, stories), NO_INTERMEDIATE, n=3)
    seen.add("levels_stories_unread")                     # its own test: test_a_story_count_that_cant_be_read
    seen |= {"levels_lowest_under_ground", "levels_upper_at_ground"}     # review round 4's own tests
    seen.add("levels_ground_bare")                        # its own tests: GOD-245
    assert seen == LEVELS_KEYS


def test_the_story_place_reasons_hold_every_fact_too():
    """What leaves the story places unknown (the description not read whole, every level not listed, two stories on
    one level, a story under the lowest level the ground leaves room for) leaves the building's facts unknown too."""
    desc, stories = two_story()
    got = measured(desc, stories, problems=["the room R is on level 'L9', not one of the model's levels"])
    assert set(got["not_measured"]) == set(BUILDING_FACTS) and not got["measures"]
    desc, stories = two_story()
    del desc["all_levels"]
    assert measured(desc, stories)["not_measured"][ABOVE_LOWEST] == STOPS["place_levels_not_all"]
    desc, stories = described([("1", 0), ("2", 10)], [("a", "1", 0), ("b", "2", 10), ("low", "2", 4)],
                              [("o", "1", "a", "outside")])
    assert measured(desc, stories)["not_measured"][ABOVE_LOWEST] == STOPS["place_story_spread"].format(
        name="Level 2", spread="6 ft")
    desc, stories = two_story()
    assert measured(desc, stories, {"flat": -7})["not_measured"][NONE_BELOW] == STOPS["place_under_lowest"].format(
        gap="7 ft")
    assert measured(desc, stories, {"flat": -5})["measures"][NONE_BELOW] is True
    # finished ground stated lower at an opening counts too
    desc, stories = two_story(openings=[{"id": "w", "ground_outside": -7}])
    assert NONE_BELOW not in measured(desc, stories, {"flat": 0})["measures"]
    desc, stories = two_story()
    desc["all_levels"][1]["not_a_story"] = True                      # a level with rooms marked not a story
    assert measured(desc, stories)["not_measured"][NONE_BELOW] == STOPS["place_not_a_story_has_rooms"].format(
        name="Level 2")


@pytest.mark.parametrize("mark", [True, False, None])
def test_a_level_with_nothing_drawn_below_the_rooms_is_set_aside_only_when_marked(mark):
    """A datum level under Level 1 with nothing drawn on it: a story nobody drew rooms on (a crawl space, an open
    parking story) unless the architect marks it Gordium: Not a story."""
    desc, stories = described([("0", -4), ("1", 0)], [("a", "1", 0)], [("o", "1", "a", "outside")],
                              not_stories={"0"} if mark else ())
    if mark is False:
        desc["all_levels"][0]["not_a_story"] = False
    got = measured(desc, stories)
    if mark:
        assert got["measures"] == {ABOVE_LOWEST: 0, NONE_BELOW: True, NO_INTERMEDIATE: True}
    else:
        assert got["measures"] == {ABOVE_LOWEST: 1}
        assert got["not_measured"][NONE_BELOW] == STOPS["levels_lowest_no_rooms"].format(name="Level 0")


# --- review round 1 (each a case that measured something it must not) ---------------------------------------------

def test_a_split_entry_door_up_a_lower_wall_is_never_at_the_level_of_exit_discharge():
    """The door out is on Level 1, from a stair hall at Level 1's floor, but its bottom is 4 ft up (a split entry's
    landing): the stories' egress meets there (1005.6), so neither fact is measured; a door whose bottom isn't sent,
    neither."""
    for sill in (4, None):
        desc, stories = two_story(sills={"out": sill})
        got = measured(desc, stories)
        assert NONE_BELOW not in got["measures"] and NO_INTERMEDIATE not in got["measures"], sill
        assert got["not_measured"][NONE_BELOW] == STOPS["levels_door_raised"].format(name="Door out")


def test_a_basement_drawn_alone_under_the_ground_is_never_the_whole_building():
    """Two levels at -20 and -10 ft under flat ground at 0, a door out from the lower one (an areaway): stories with no
    level may stand above, so nothing is measured; the stair that would lead up to them, neither."""
    desc, stories = described([("B2", -20), ("B1", -10)], [("a", "B2", -20), ("b", "B1", -10)],
                              [("o", "B2", "a", "outside")])
    got = measured(desc, stories, {"flat": 0})
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["levels_under_ground"].format(gap="10 ft")
    desc, stories = described([("B2", -20), ("B1", -10)], [("a", "B2", -20), ("b", "B1", -10)],
                              [("o", "B2", "a", "outside")], stairs=[(-10, 0)])
    assert measured(desc, stories)["measures"] == {}


@pytest.mark.parametrize("stairs", [None, 5, {"flights": []}])
def test_stairs_not_read_are_never_none(stairs):
    desc, stories = two_story()
    if stairs is None:
        del desc["stairs"]
    else:
        desc["stairs"] = stairs
    got = measured(desc, stories)
    assert got["measures"] == {} and set(got["not_measured"].values()) == {STOPS["levels_stairs_not_read"]}


@pytest.mark.parametrize("side", ["Outside", "exterior", "ghost_room"])
def test_a_door_side_that_is_neither_the_outside_nor_a_room_is_a_door_not_read(side):
    desc, stories = two_story()
    desc["doors"][1]["sides"] = ["b", side]
    got = measured(desc, stories)
    assert NONE_BELOW not in got["measures"]
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_door_not_read"].format(name="Door in")


@pytest.mark.parametrize("kind", ["exterior_at_discharge", "exterior_stair_or_ramp"])
def test_an_upper_door_marked_an_exterior_exit_leads_out_whatever_its_sides(kind):
    """A Level 2 door marked an exterior exit onto a deck drawn as a room: the architect's mark says an exit ends on
    Level 2, a level of exit discharge above Level 1."""
    desc, stories = described([("1", 0), ("2", 10)], [("a", "1", 0), ("b", "2", 10), ("deck", "2", 10)],
                              [("o", "1", "a", "outside"), ("u", "2", "b", "deck")])
    desc["doors"][1]["exit_kind"] = kind
    got = measured(desc, stories)
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_door_outside_above"].format(name="Door u", level="Level 2")


def test_a_story_count_too_big_for_a_float_is_said_never_a_crash():
    got = measured(*two_story(), stated=(10 ** 400, "the architect states {n} stories"))
    assert got["measures"] == {}
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_fewer_than_stated"].format(
        count=2, said=f"the architect states {10 ** 400} stories")


def test_the_words_name_the_levels_marked_not_a_story():
    desc, stories = described([("0", -4), ("1", 0), ("2", 10)], [("a", "1", 0), ("b", "2", 10)],
                              [("o", "1", "a", "outside")], not_stories={"0"})
    more = measured(desc, stories)["more"]
    assert "Level 0 set aside as no story" in more["count_words"]
    assert "Level 0 set aside as no story" in more["below_words"]
    assert "no story is more than 1 story above another" in more["count_words"]
    desc, stories = described([("1", 0)], [("a", "1", 0)], [("o", "1", "a", "outside")])
    assert "no story is above another" in measured(desc, stories)["more"]["count_words"]


# --- review round 2 --------------------------------------------------------------------------------------------------

def test_no_finished_ground_stated_measures_nothing():
    """Levels 5 to 7 of a seven-story building, or a basement alone, look whole without the ground: with no finished
    ground stated (or existing ground only), nothing is measured, as the story places measure nothing."""
    upper, stories = described([("5", 50), ("6", 60), ("7", 70)], [("a", "5", 50), ("b", "6", 60), ("c", "7", 70)],
                               [("o", "5", "a", "outside")])
    for ground in (None, {"none": STOPS["no_ground"]}, {"none": STOPS["ground_existing"]}):
        got = measured(upper, stories, ground)
        assert got["measures"] == {}, ground
    assert measured(upper, stories, {"flat": 0})["not_measured"][NONE_BELOW] == STOPS["place_under_lowest"].format(
        gap="50 ft")


def test_no_stairs_beside_two_levels_or_a_ramp_not_said_none_measures_nothing():
    """The routes' own refusal (#279): "no stairs" beside two or more levels isn't taken, and a ramp, alternating tread
    device or ship's ladder may be anywhere unless said none (1023.8 names stairways and ramps)."""
    desc, stories = two_story(stairs=[])
    assert measured(desc, stories)["not_measured"][NONE_BELOW] == STOPS["levels_stairs_not_read"]
    for key in ("ramps", "alternating_tread_devices", "ships_ladders"):
        desc, stories = two_story()
        del desc[key]
        assert measured(desc, stories)["measures"] == {}, key
        desc, stories = two_story()
        desc[key] = [{"bottom_elevation": -10}]
        assert measured(desc, stories)["measures"] == {}, key
    desc, stories = described([("1", 0)], [("a", "1", 0)], [("o", "1", "a", "outside")], stairs=[])
    assert measured(desc, stories)["measures"][NONE_BELOW] is True            # one level: none is no stairs


def test_spot_grades_that_arent_a_list_are_never_a_crash():
    got = measured(*two_story(), {"spots": 5})
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["ground_spots_not_read"]


# --- review round 3 --------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("told", ["5", "five", float("nan")])
def test_a_story_count_that_cant_be_read_measures_nothing(told):
    """A count the architect gives that isn't a number may be any count: the building's own block, or the check's
    (egress._routes_stories' words)."""
    desc, stories = two_story()
    desc["building"] = {"stories_above_grade_plane": told}
    got = measured(desc, stories)
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["levels_stories_unread"]
    desc, stories = two_story()
    got = measured(desc, stories, stated=(2, "a story count the check gives can't be read, so the building may have {n} "
                                             "stories"))
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["levels_stories_unread"]


def test_measure_hands_the_routes_own_stair_reading_to_the_level_facts():
    """Through routes.measure, not the helper: two levels with no stairs drawn, or a ramp not said none, measure
    nothing (the routes' _stair_points refuses both)."""
    desc = _apartment()
    assert measure(desc, ground=FLAT)["building"]["measures"]          # as drawn: measured
    for change in ({"stairs": []}, {"ramps": [{"bottom_elevation": 0}]}):
        d = {**_apartment(), **change}
        got = measure(d, ground=FLAT)["building"]
        assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["levels_stairs_not_read"], change


def test_a_flight_whose_nosings_go_below_its_foot_reaches_down_that_far():
    desc, stories = two_story(stairs=[(0, 10)])
    desc["stairs"][0]["nosings"][0] = [[0, 0, -10], [3, 0, -10]]
    assert measured(desc, stories)["not_measured"][NONE_BELOW] == STOPS["levels_stair_below"].format(lowest="Level 1")


@pytest.mark.parametrize("ground", [{"flat": True}, {"flat": float("nan")}, {"flat": 10 ** 400}, {"spots": []}])
def test_ground_that_isnt_a_place_is_no_ground(ground):
    got = measured(*two_story(), ground)
    assert got["measures"] == {} and set(got["not_measured"]) == set(BUILDING_FACTS)


# --- review round 4 --------------------------------------------------------------------------------------------------

def test_a_lowest_level_under_the_ground_is_a_basement_whose_stories_above_cant_be_counted():
    """Levels at -10, 0 and 10 ft on flat ground at 0, the only door out from the lowest (an areaway): the lowest is a
    basement, so the stories above grade plane stated (three) can't be held against the levels; nothing measured."""
    desc, stories = described([("B", -10), ("1", 0), ("2", 10)], [("a", "B", -10), ("b", "1", 0), ("c", "2", 10)],
                              [("o", "B", "a", "outside")])
    got = measured(desc, stories, {"flat": 0}, stated=(3, "the architect states {n} stories"))
    assert got["measures"] == {}
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_lowest_under_ground"].format(gap="10 ft")


def test_an_upper_floor_near_the_ground_may_be_a_level_of_exit_discharge():
    """Level 2 only 5 ft above flat ground (a split level): a porch drawn as a room, or an opening with no door, may
    lead out from it, so nothing is said below the level of exit discharge; the count stands. And a hillside (spot
    grades from 0 to 10 ft beside a building whose lowest level is at 0): the lowest is a walk-out below the ground, so
    nothing at all."""
    desc, stories = described([("1", 0), ("2", 5)], [("a", "1", 0), ("b", "2", 5)], [("o", "1", "a", "outside")])
    got = measured(desc, stories, {"flat": 0})
    assert ABOVE_LOWEST in got["measures"] and NONE_BELOW not in got["measures"]
    assert got["not_measured"][NONE_BELOW] == STOPS["levels_upper_at_ground"].format(name="Level 2")
    assert NO_INTERMEDIATE not in got["measures"]
    got = measured(*outlined(*two_story()), {"spots": [[x, y, 0 if x < 20 else 10] for x, y in CORNERS]})
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["levels_lowest_under_ground"].format(
        gap="10 ft")


# --- GOD-245: spot grades all round the building ------------------------------------------------------------------------

def _box(x0, y0, x1, y1):
    """A rectangle in feet, as an outline in inches."""
    return Polygon([(x0 * FT, y0 * FT), (x1 * FT, y0 * FT), (x1 * FT, y1 * FT), (x0 * FT, y1 * FT)])


def _ring_spots(points, z=0):
    return {"spots": [[x, y, z] for x, y in points]}


def test_spot_grades_on_one_side_only_state_none_of_the_building_facts():
    """GOD-245: building() read only the spot grades' lowest and highest heights, never where they stand. Spots on
    the uphill side only (a walkout on the downhill side, no stair and no level drawn down there) gave the ground's
    lowest as their own, so nothing was said below Level 1. Every wall needs a spot near each end (_spots_round); else
    no building fact is stated, and the rules wait at review."""
    desc, stories = outlined(*two_story())
    uphill = _ring_spots([(-1, 31), (41, 31)])                          # the north wall's two corners alone
    got = measured(desc, stories, uphill)
    assert got["measures"] == {} and set(got["not_measured"]) == set(BUILDING_FACTS)
    # west, south and east: Level 2's walls stand on Level 1's, which hold the ground there
    assert bare_said(got["not_measured"][NONE_BELOW], "levels_ground_bare")[0] == 3
    # a spot at every corner: stated, as before
    got = measured(desc, stories, _ring_spots(CORNERS))
    assert got["measures"][NONE_BELOW] is True and got["measures"][ABOVE_LOWEST] == 1
    # flat ground needs no spot: as before
    assert measured(desc, stories, FLAT)["measures"][NONE_BELOW] is True


def test_a_long_wall_needs_a_spot_near_each_end():
    """One spot along a wall leaves its far end's ground unknown (GOD-245): a spot at one end, spots at two diagonal
    corners only, or one at each wall's middle state nothing; one at every corner does."""
    desc, stories = outlined(*two_story())
    got = measured(desc, stories, _ring_spots(CORNERS[:3]))           # the north-west corner left out
    assert bare_said(got["not_measured"][NONE_BELOW], "levels_ground_bare")[0] == 2   # north and west
    got = measured(desc, stories, _ring_spots([CORNERS[0], CORNERS[2]]))       # two diagonal corners
    assert bare_said(got["not_measured"][NONE_BELOW], "levels_ground_bare")[0] == 4
    got = measured(desc, stories, _ring_spots([(-1, 15), (20, -1), (41, 15), (20, 31)]))     # each wall's middle
    assert bare_said(got["not_measured"][NONE_BELOW], "levels_ground_bare")[0] == 4
    # a spot under a lower story stands in for no upper story's corner (round 4): Level 2 overhangs Level 1 by 3 ft
    # on the north, half its width, so (20, 20) is an inside corner held by Level 2's wall alone
    corners = [(-1, -1), (41, -1), (41, 21), (-1, 21), (-1, 24), (21, 24)]     # (-1, 21): where the grade steps
    stories2 = _shaped(*two_story(), {"1": _box(0, 0, 40, 20), "2": _box(0, 0, 20, 23)})
    got = measured(*stories2, _ring_spots(corners + [(21, 19)]))           # under Level 1's floor
    assert bare_said(got["not_measured"][NONE_BELOW], "levels_ground_bare")[0] == 1
    assert measured(*stories2, _ring_spots(corners + [(20.5, 20.5)]))["measures"][NONE_BELOW] is True
    # spots 1 ft inside each corner are under the building, not beside it (round 3)
    got = measured(desc, stories, _ring_spots([(1, 1), (39, 1), (39, 29), (1, 29)]))
    assert bare_said(got["not_measured"][NONE_BELOW], "levels_ground_bare")[0] == 4
    assert measured(desc, stories, _ring_spots(CORNERS))["measures"][NONE_BELOW] is True


def _shaped(desc, stories, outlines):
    for lid, s in stories.items():
        s.outer = outlines[lid]
        s.rooms = {r["id"]: _Room(outlines[lid]) for r in desc["rooms"] if r["level"] == lid}
    return desc, stories


def test_a_garage_wing_or_a_setback_upper_floor_needs_no_spot_up_there():
    """An upper story's wall over a lower roof has no ground beside it, so needs no spot (a two-story house, 28 by 30
    ft, with a one-story garage wing 12 by 20 ft flush with its south face; an upper floor set back 5 ft on every
    side). A spot at each corner of the ground floor states the facts; the same without the garage's east corners'
    doesn't."""
    wing = {"1": unary_union([_box(0, 0, 28, 30), _box(28, 0, 40, 20)]), "2": _box(0, 0, 28, 30)}
    desc, stories = _shaped(*two_story(), wing)
    around = [(-1, -1), (41, -1), (41, 21), (29, 21), (29, 31), (-1, 31)]   # the L's six corners
    got = measured(desc, stories, _ring_spots(around))
    assert got["measures"][NONE_BELOW] is True and got["measures"][ABOVE_LOWEST] == 1, got["not_measured"]
    got = measured(desc, stories, _ring_spots([p for p in around if p[0] != 41]))
    assert bare_said(got["not_measured"][NONE_BELOW], "levels_ground_bare")[0] == 3   # south, east, garage north
    desc, stories = _shaped(*two_story(), {"1": _box(0, 0, 40, 30), "2": _box(5, 5, 35, 25)})
    assert measured(desc, stories, _ring_spots(CORNERS))["measures"][NONE_BELOW] is True


def test_a_lowest_storys_wall_under_a_cantilever_keeps_its_own_spots():
    """Round 2 of GOD-245: Level 2 cantilevers 12 ft south of Level 1, a walkout patio dug to -8 ft under it. Spots
    only at the cantilever's corners (13 ft from Level 1's south wall) aren't the ground at that wall: nothing is
    stated. With the patio's spots beside the wall, the undercroft guard sees the low ground and refuses on it."""
    edge = [(-1, -13), (41, -13), (41, 31), (-1, 31)]
    desc, stories = _shaped(*two_story(), {"1": _box(0, 0, 40, 30), "2": _box(0, -12, 40, 30)})
    got = measured(desc, stories, _ring_spots(edge))
    said = got["not_measured"][NONE_BELOW]
    assert got["measures"] == {} and bare_said(said, "levels_ground_bare"), said
    patio = [[x, y, 0] for x, y in edge + [(-1, -1), (41, -1)]] + [[1, -1, -8], [39, -1, -8]]
    got = measured(desc, stories, {"spots": patio})
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["place_under_lowest"].format(gap="8 ft")


def test_a_curved_wall_drawn_in_short_pieces_still_needs_its_spots():
    """Round 2 of GOD-245: a wall Revit tessellates into pieces shorter than WALL_LEAST (a semicircle of 15 ft radius
    in 64 pieces of about 9 in) is held in runs, never dropped: spots at the straight sides' corners only state
    nothing."""
    import math
    curve = [((15 + 15 * math.cos(math.pi + math.pi * i / 64)) * FT, -15 * math.sin(math.pi * i / 64) * FT)
             for i in range(65)]
    round_end = Polygon(curve + [(30 * FT, 30 * FT), (0, 30 * FT)])
    desc, stories = _shaped(*two_story(), {"1": round_end, "2": round_end})
    got = measured(desc, stories, _ring_spots([(-1, -1), (31, -1), (31, 31), (-1, 31)]))
    said = got["not_measured"][NONE_BELOW]
    assert got["measures"] == {} and bare_said(said, "levels_ground_bare"), said
    # wherever the ring begins (mid-curve too), no stretch of the curve is left out (round 3)
    from model_measurement.routes.story_place import _walls
    for turn in (0, 1, 31, 63):
        ring = curve[turn:] + [(30 * FT, 30 * FT), (0, 30 * FT)] + curve[:turn]
        assert abs(sum(w.length for w in _walls(Polygon(ring))) - Polygon(ring).exterior.length) < 1e-6, turn


def test_two_wings_joined_only_by_a_breezeway_state_none_of_the_building_facts():
    """Two outlines that don't touch (an open breezeway between them is no room): two buildings for the ground, as
    the story places refuse them."""
    desc, stories = two_story()
    apart = {"1": unary_union([_box(0, 0, 20, 30), _box(30, 0, 50, 30)]), "2": _box(0, 0, 20, 30)}
    for lid, s in stories.items():
        s.outer = apart[lid]
        s.rooms = {r["id"]: _Room(apart[lid]) for r in desc["rooms"] if r["level"] == lid}
    spots = _ring_spots([(10, -1), (21, 15), (10, 31), (-1, 15), (40, -1), (51, 15), (40, 31), (29, 15)])
    got = measured(desc, stories, spots)
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["ground_buildings_apart"].format(count=2)


def test_spot_grades_with_no_story_outlined_state_none_of_the_building_facts():
    """No story's rooms or outline read (no walls to hold the spots against): never stated on the spots' heights alone."""
    got = measured(*two_story(), _ring_spots(CORNERS))
    assert got["measures"] == {} and got["not_measured"][NONE_BELOW] == STOPS["ground_no_outline"].format(
        missing="no story's rooms are read")


def bare_said(reason, key="levels_ground_bare"):
    """(how many walls, which) a bare-walls reason says, or None where `reason` isn't that reason (story_place.
    _bare_words names the walls: GOD-258)."""
    head, rest = STOPS[key].split("{count}")
    middle, tail = rest.split("{walls}")
    got = re.fullmatch(re.escape(head) + r"(\d+)" + re.escape(middle) + r"(.+)" + re.escape(tail), reason or "")
    return (int(got[1]), got[2]) if got else None
