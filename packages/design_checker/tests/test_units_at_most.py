"""The most dwelling and sleeping units a building can contain (design_checker/units_at_most.py, GOD-93): BCNYS
907.2.9.1's third condition. An upper bound from what the architect states only: never Gordium's own grouping, never
a count for a building that may hold sleeping units or other groups' units, never less than either source gives."""

import pytest

from design_checker.units_at_most import NOT, UNITS_MOST, WORDS, units_at_most

MARKED = {"story_dwelling_units": "counted from the rooms' unit marks"}


def levels(n):
    """The routes' building level facts for n levels, every one listed (story_place.building)."""
    ids = [f"L{i}" for i in range(1, n + 1)]
    return {"measures": {"stories_above_lowest_at_most": n - 1}, "more": {"level_ids": ids, "levels": ids}}


def story(lid, units, marked=True):
    s = {"id": lid, "name": lid, "measures": {"story_dwelling_units": units}, "not_measured": {}, "more": {}}
    if marked:
        s["architect_stated"] = dict(MARKED)
    else:
        s["rests_on"] = {"story_dwelling_units": "Gordium's reading"}
    return s


R2 = {"occupancy_groups": ["R-2"], "r2_sleeping_units": False}
STATED = {"dwelling_units": 12, "accessory_dwelling_unit": False}


def test_the_stated_dwelling_units_bound_an_all_dwelling_unit_r2_building():
    got = units_at_most({}, levels(3), R2, STATED)
    assert got["measures"] == {UNITS_MOST: 12}
    assert "12 as Gordium: Dwelling units states" in got["more"][WORDS]


def test_the_unit_marks_added_over_every_level_bound_it_too():
    parts = {"story": [story("L1", 4), story("L2", 4), story("L3", 5)]}
    got = units_at_most(parts, levels(3), R2, {})
    assert got["measures"] == {UNITS_MOST: 13}


def test_where_both_are_given_the_larger_stands():
    """The marks count a unit on two stories twice, and a stated count may be short: never the smaller."""
    parts = {"story": [story("L1", 6), story("L2", 6), story("L3", 6)]}
    assert units_at_most(parts, levels(3), R2, STATED)["measures"] == {UNITS_MOST: 18}
    assert units_at_most(parts, levels(3), R2, {**STATED, "dwelling_units": 40})["measures"] == {UNITS_MOST: 40}


@pytest.mark.parametrize("parts, lv", [
    ({"story": [story("L1", 4), story("L2", 4)]}, levels(3)),                       # a level with no story part
    ({"story": [story("L1", 4), story("L2", 4), story("L3", 4, marked=False)]}, levels(3)),   # Gordium's grouping
    ({"story": [story("L1", 4), story("L2", 4), story("L3", None)]}, levels(3)),    # a story not counted
    ({"story": [story("L1", 4), story("L2", 4), story("L3", 4)]}, {"measures": {}, "more": {}}),   # levels not read
])
def test_the_marks_count_only_where_every_level_is_counted_from_the_marks(parts, lv):
    got = units_at_most(parts, lv, R2, {})
    assert got["measures"] == {} and got["not_measured"][UNITS_MOST] == NOT["count"]


@pytest.mark.parametrize("facts", [
    {"dwelling_units": 12},                                         # an accessory dwelling unit not ruled out
    {"dwelling_units": 12, "accessory_dwelling_unit": True},        # one stated: Gordium: Dwelling units leaves it out
    {"dwelling_units": True, "accessory_dwelling_unit": False},     # not a count
    {"dwelling_units": -1, "accessory_dwelling_unit": False},
    {"dwelling_units": 12.5, "accessory_dwelling_unit": False},
])
def test_a_stated_count_that_may_miss_units_is_no_bound(facts):
    got = units_at_most({}, levels(3), R2, facts)
    assert got["measures"] == {} and got["not_measured"][UNITS_MOST] == NOT["count"]


@pytest.mark.parametrize("building, why", [
    ({"occupancy_groups": ["R-2", "B"], "r2_sleeping_units": False}, "groups"),
    ({"occupancy_groups": ["R-1"], "r2_sleeping_units": False}, "groups"),
    ({"r2_sleeping_units": False}, "groups"),
    ({"occupancy_groups": ["R-2"]}, "sleeping"),                    # blank: may be sleeping units
    ({"occupancy_groups": ["R-2"], "r2_sleeping_units": True}, "sleeping"),
])
def test_sleeping_units_or_other_groups_leave_it_unmeasured(building, why):
    got = units_at_most({"story": [story("L1", 1)]}, levels(1), building, STATED)
    assert got["measures"] == {} and got["not_measured"][UNITS_MOST] == NOT[why]
