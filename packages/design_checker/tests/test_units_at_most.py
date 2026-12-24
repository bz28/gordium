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


def three_marked(a=4, b=4, c=4):
    return {"story": [story("L1", a), story("L2", b), story("L3", c)]}


def test_the_unit_marks_added_over_every_level_bound_it():
    got = units_at_most(three_marked(4, 4, 5), levels(3), R2, {})
    assert got["measures"] == {UNITS_MOST: 13}
    assert "13 counted from the rooms' unit marks" in got["more"][WORDS]


def test_a_stated_count_alone_is_no_bound():
    """Gordium: Dwelling units is this lot's units, and a building may stand on more than one lot (BCNYS 706.1.1
    exception 2: lot lines with no party wall), so the lot's count alone never bounds the building's (review round 2
    of #573: 5 units on this lot of a 20-unit building would set 907.2.9.1 aside)."""
    got = units_at_most({}, levels(3), R2, STATED)
    assert got["measures"] == {} and got["not_measured"][UNITS_MOST] == NOT["count"]


@pytest.mark.parametrize("facts, want", [
    ({"dwelling_units": 18}, 18),                                  # the lot states more: never kinder
    ({"attached_units_in_building": 20}, 20),                      # the whole attached building states more
    ({"dwelling_units": 5, "attached_units_in_building": 20}, 20),
    ({"dwelling_units": 5}, 12),                                   # a smaller stated count never lowers the marks'
])
def test_a_stated_count_only_raises_the_marks(facts, want):
    assert units_at_most(three_marked(), levels(3), R2, facts)["measures"] == {UNITS_MOST: want}


@pytest.mark.parametrize("parts, lv", [
    ({"story": [story("L1", 4), story("L2", 4)]}, levels(3)),                       # a level with no story part
    ({"story": [story("L1", 4), story("L2", 4), story("L3", 4, marked=False)]}, levels(3)),   # Gordium's grouping
    ({"story": [story("L1", 4), story("L2", 4), story("L3", None)]}, levels(3)),    # a story not counted
    ({"story": [story("L1", 4), story("L2", 4), story("L3", 4)]}, {"measures": {}, "more": {}}),   # levels not read
])
def test_the_marks_count_only_where_every_level_is_counted_from_the_marks(parts, lv):
    got = units_at_most(parts, lv, R2, {})
    assert got["measures"] == {} and got["not_measured"][UNITS_MOST] == NOT["count"]


@pytest.mark.parametrize("facts", [{"dwelling_units": True}, {"dwelling_units": -1}, {"dwelling_units": 12.5}])
def test_a_stated_value_that_isnt_a_count_is_never_used(facts):
    assert units_at_most(three_marked(), levels(3), R2, facts)["measures"] == {UNITS_MOST: 12}


@pytest.mark.parametrize("building, why", [
    ({"occupancy_groups": ["R-2", "B"], "r2_sleeping_units": False}, "groups"),
    ({"occupancy_groups": ["R-1"], "r2_sleeping_units": False}, "groups"),
    ({"r2_sleeping_units": False}, "groups"),
    ({"occupancy_groups": ["R-2"]}, "sleeping"),                    # blank: may be sleeping units
    ({"occupancy_groups": ["R-2"], "r2_sleeping_units": True}, "sleeping"),
])
def test_sleeping_units_or_other_groups_leave_it_unmeasured(building, why):
    got = units_at_most({"story": [story("L1", 1)]}, levels(1), building, {})
    assert got["measures"] == {} and got["not_measured"][UNITS_MOST] == NOT[why]
