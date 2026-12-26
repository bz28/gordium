"""Step 3's flat tick lists (Ben, 2026-12-20): on the Revit pane's Escape windows and Unit entry doors pages, a window or
door left unticked is saved as No. These pin that a No can never make a false pass, through the checker itself:

- a bedroom whose windows and doors are all No fails the house code's "every sleeping room has an escape opening"
  (RCNYS R319.1; its rule's when_none is fail), never a pass and never only needs review;
- a house whose doors are all No fails R318.2's "one egress door per dwelling unit" where one unit is stated, and
  needs review (its review_when) where more than one is or the count isn't: never a pass;
- under the Building Code, a sleeping room with no opening marked Yes counts none (never "not known"), and 1031.2
  fails it where it requires one;
- a blank (not answered) is never read as No: the whole list stays unread, so those rules need review.
"""

import copy
import sys
from pathlib import Path

import pytest
import yaml

from design_checker import egress, escape_openings, present
from design_checker.check import check_site

sys.path.insert(0, str(Path(__file__).parent))
import test_egress as t  # noqa: E402

REPO = Path(__file__).resolve().parents[3]
EVERY_BEDROOM = "general.r319_1_sleeping_room_escape_opening_operable"
EXIT_PER_UNIT = "general.r318_2_egress_door_per_dwelling_unit"
WHERE_REQUIRED = "general.bc_1031_2_escape_opening_where_required"


def _check(house, units=None):
    facts = dict(t.FACTS) if units is None else {**t.FACTS, "dwelling_units": units}
    return check_site(t.SITE, facts, interior=house)


def _bedroom_rows(got):
    return {(i["part"].get("within") or {}).get("id"): i["status"] for i in t.rows_of(got, EVERY_BEDROOM)}


def test_the_ranch_as_drawn_fails_neither_so_the_nos_below_are_what_fails_it():
    got = _check(t.ranch())
    assert present.FAILS not in _bedroom_rows(got).values()
    assert got["egress"]["results"][EVERY_BEDROOM] != "fail"
    assert _check(t.ranch(), units=1)["egress"]["results"][EXIT_PER_UNIT] == "pass"


def test_a_bedroom_whose_windows_are_all_no_fails_r319_1():
    house = t.ranch()
    for o in house["openings"]:
        o["escape"] = False                       # every one unticked on the page, then saved
    got = _check(house)
    assert got["egress"]["results"][EVERY_BEDROOM] == "fail"
    assert _bedroom_rows(got) == {"bed1": present.FAILS, "bed2": present.FAILS}


def test_one_bedroom_left_with_no_yes_fails_the_rule():
    house = t.ranch()
    for o in house["openings"]:
        if o["room"] == "bed2":
            o["escape"] = False
    got = _check(house)
    assert got["egress"]["results"][EVERY_BEDROOM] == "fail"
    assert _bedroom_rows(got)["bed2"] == present.FAILS


@pytest.mark.parametrize("units,outcome", [(1, "fail"), (2, "needs_review"), (None, "needs_review")],
                         ids=["one unit: fails", "two units: R318.2's review_when", "units not stated"])
def test_a_house_whose_doors_are_all_no_never_passes_r318_2(units, outcome):
    """One dwelling unit stated: no egress door marked fails R318.2 (its when_none). More than one, or the count not
    stated: the rule's review_when (which unit a door serves isn't in the model) makes it needs review, never a pass."""
    house = t.ranch()
    for d in house["doors"]:
        d["exit"] = False
    assert _check(house, units=units)["egress"]["results"][EXIT_PER_UNIT] == outcome


def test_a_blank_is_never_read_as_no_its_rules_need_review():
    house = t.ranch()
    house["openings"][0].pop("escape")             # one left blank: never saved by the page
    got = _check(house)
    assert got["egress"]["results"][EVERY_BEDROOM] == "needs_review"
    house = t.ranch()
    house["doors"][0].pop("exit")
    assert _check(house, units=1)["egress"]["results"][EXIT_PER_UNIT] == "needs_review"


def test_under_the_building_code_a_bedroom_with_every_opening_no_counts_none_and_1031_2_fails_it():
    d = yaml.safe_load((REPO / "test_data/interior_houses/2_two_story_small_window/house.yaml").read_text(encoding="utf-8"))
    for o in d["openings"]:
        o["escape"] = False
    measured = egress._escape_openings(d)
    # read, and none: never unread (beside the escape openings the model may leave out, which count for no room and
    # change no room's count: GOD-214)
    from model_measurement.interior import OPENINGS_LEFT_OUT
    assert [o["id"] for o in measured["parts"]["emergency_escape_opening"]] == [OPENINGS_LEFT_OUT]
    assert measured["parts"]["sleeping_room"]

    from rule_format import parts as part_rules
    from rule_format.rulebook import Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    rules = {r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]}
    one = {"id": "L1", "measures": {"story_exit_count": 1, "story_fourth_or_higher_above_grade_plane": False}}
    parts = {"sleeping_room": [{"id": "b", "name": "Bedroom", "measures": {}, "not_measured": {}}], "story": [one],
             "emergency_escape_opening": copy.deepcopy(measured["parts"]["emergency_escape_opening"]),
             "means_of_egress_door": [{"id": "d", "more": {"sides": ["b", "c"]}}]}
    escape_openings.link(parts, {"rooms": [{"id": "b", "level": "L1"}]}, list(rules.values()))
    assert parts["sleeping_room"][0]["measures"]["sleeping_room_escape_openings"] == 0
    given = {"occupancy_group": "R-3", **{f"sprinklered_903_3_1_{n}": False for n in (1, 2, 3)}}
    rows = part_rules.rows(rules[WHERE_REQUIRED], parts, given, Context.for_jurisdiction(ny).allowed())
    assert [r["outcome"] for r in rows] == ["fail"]


def test_a_bedroom_with_no_window_or_door_drawn_fails_r319_1():
    """The confirmation names a bedroom with nothing drawn to tick (FlatTicks.Without) as one that fails: the checker
    agrees, it fails R319.1 (never a pass, never only needs review) while the other bedroom's escape window stands."""
    house = t.ranch()
    house["openings"] = [o for o in house["openings"] if o["room"] != "bed2"]
    got = _check(house)
    assert got["egress"]["results"][EVERY_BEDROOM] == "fail"
    assert _bedroom_rows(got)["bed2"] == present.FAILS
    assert _bedroom_rows(got)["bed1"] != present.FAILS
