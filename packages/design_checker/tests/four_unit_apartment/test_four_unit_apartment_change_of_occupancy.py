"""The four-unit apartment (Group R-2, hand-worked as a new building in this folder's eval) as a change of occupancy
under the work area method, one test per way the change goes by EBCNYS Table 1011.5 (part d2 of
docs/decisions/2026-11-29_ny_existing_building_code.md). Worked by hand before the code ran:

- **Up: B (category 4) to R-2 (category 3).** 1011.5.1 holds the means of egress to the Building Code's Chapter 10.
  The new building's passes of Chapter 10 rules the Existing Building Code is never stricter on (the walk of part b)
  stand: three or more exits (1006.2.1.1), exit and doorway remoteness (1007.1.1, both), a space needing three exits
  (1007.1.2), door height (1010.1.1), intervening spaces (1016.2) and dead ends (1020.5). Panic hardware (1010.2.8:
  804.6.4) and a space's one exit in R-2 (Table 1006.2.1: 804.6.1.1's 75 ft) can be stricter under 804, so their
  passes need review. Table 1006.2.1's R-2 fails stand: no exception of 1011.5.1 reaches a room's number of exits.
  The sprinkler fail (903.2.8) is no Chapter 10 rule (1011.2.1 is a flag): it needs review, as before.
- **Equal: R-1 (3) to R-2 (3), and down: I-2 (2) to R-2 (3).** 1011.5.2: newly built elements meet the Building Code,
  existing ones 905 (804), which asks no more on those subjects: the same passes stand. Every fail needs review (an
  existing element meets 905, not the Building Code), Table 1006.2.1's R-2 fails among them.
- **Shared: R-2 to R-2,** and **not stated:** nothing lifts."""

import sys
from pathlib import Path

import pytest

from design_checker import present

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _work  # noqa: E402

BC = "new_york/new_york_state_building"
WORK = {"existing_building_work": True, "existing_building_method": "work_area", "change_of_occupancy": True}
STAND = {"general.bc_1006_2_1_1_three_or_more_exits", "general.bc_1007_1_1_remoteness",
         "general.bc_1007_1_1_space_remoteness", "general.bc_1007_1_2_space_three_or_more",
         "general.bc_1010_1_1_door_height", "general.bc_1016_2_intervening_spaces_other_groups",
         "general.bc_1020_5_dead_end_other_groups"}
PASS_REVIEW = {"general.bc_1010_2_8_panic_hardware", "general.bc_table_1006_2_1_r2"}
# 1003.2's ceiling heights (merge train 5's #382, measured at 108 in, pass in the new building): Chapter 10 rules the
# Existing Building Code is never stricter on (801.4's 7 ft is looser), walked in merge train 6, so their passes stand
STAND |= {"general.bc_1003_2_ceiling_height", "general.bc_1003_2_ceiling_height_corridors"}
# GOD-129: 508.2.3 passes in the new building (no accessory occupancy, the four-unit's expected.yaml); under a change
# of occupancy it turns to review like the other Chapter 5 passes the Existing Building Code doesn't walk
PASS_REVIEW |= {"general.bc_508_2_3_accessory_area"}
FAIL_STANDS = {"general.bc_table_1006_2_1_r2"}
FAIL_REVIEW = {"general.bc_903_2_8_group_r_sprinklers"}


def _by_rule(got, new):
    """{(rule, the new building's status): {statuses here}} over the Building Code's rows."""
    here = {i["id"]: i for i in got["items"] if i.get("law_key") == BC}
    out = {}
    for k, i in new.items():
        if i["status"] in (present.COMPLIES, present.FAILS):
            out.setdefault((i["rule"], i["status"]), set()).add(here[k]["status"])
    return out


@pytest.fixture(scope="module")
def new(got):
    return {i["id"]: i for i in got["items"] if i.get("law_key") == BC}


def test_the_new_buildings_answers_are_the_ones_worked_by_hand(new):
    passed = {i["rule"] for i in new.values() if i["status"] == present.COMPLIES}
    failed = {i["rule"] for i in new.values() if i["status"] == present.FAILS}
    assert passed == STAND | PASS_REVIEW and failed == FAIL_STANDS | FAIL_REVIEW


def test_up_b_to_r2(routes, new):
    got = _work(routes, **WORK, previous_occupancy_groups=["B"])
    seen = _by_rule(got, new)
    for r in STAND:
        assert seen[(r, present.COMPLIES)] == {present.COMPLIES}, r
    for r in PASS_REVIEW:
        assert seen[(r, present.COMPLIES)] == {present.REVIEW}, r
    for r in FAIL_STANDS:
        assert seen[(r, present.FAILS)] == {present.FAILS}, r
    for r in FAIL_REVIEW:
        assert seen[(r, present.FAILS)] == {present.REVIEW}, r
    stood = next(i for i in got["items"] if i.get("rule") == "general.bc_table_1006_2_1_r2"
                 and i["status"] == present.FAILS)
    assert "1011.5.1" in stood["reason"] and "B (category 4) to R-2 (category 3)" in stood["reason"]


@pytest.mark.parametrize("before", [["R-1"], ["I-2"]])
def test_equal_and_down(routes, new, before):
    got = _work(routes, **WORK, previous_occupancy_groups=before)
    seen = _by_rule(got, new)
    for r in STAND:
        assert seen[(r, present.COMPLIES)] == {present.COMPLIES}, r
    for r in PASS_REVIEW:
        assert seen[(r, present.COMPLIES)] == {present.REVIEW}, r
    for r in FAIL_STANDS | FAIL_REVIEW:
        assert seen[(r, present.FAILS)] == {present.REVIEW}, r
    fail = next(i for i in got["items"] if i.get("rule") == "general.bc_table_1006_2_1_r2"
                and i["status"] == present.REVIEW and "isn't met" in i["reason"])
    assert "1011.5.2" in fail["reason"] and "905" in fail["reason"]


@pytest.mark.parametrize("before", [None, ["R-2"]])
def test_shared_or_not_stated_lifts_nothing(routes, new, before):
    got = _work(routes, **WORK, **({"previous_occupancy_groups": before} if before else {}))
    assert {s for v in _by_rule(got, new).values() for s in v} == {present.REVIEW}


def test_the_change_of_occupancys_flags_follow_the_way_it_goes(routes):
    """The Existing Building Code's own rows: 1011.5.1's flag shows for a change that may go up, 1011.5.2's and 905's
    for one that may go equal or lower, each not applicable where the stated groups rule it out."""
    def ebc(**facts):
        got = _work(routes, **WORK, **facts)
        return {i["rule"]: i["status"] for i in got["items"]
                if i.get("law_key") == "new_york/new_york_state_existing_building" and i.get("rule")}
    up, down, unknown = ebc(previous_occupancy_groups=["B"]), ebc(previous_occupancy_groups=["I-2"]), ebc()
    higher, lower = "general.ebc_1011_5_1_means_egress_higher_hazard", "general.ebc_1011_5_2_means_egress_equal_lower_hazard"
    assert up[higher] == present.REVIEW and up[lower] == present.NOT_APPLICABLE
    assert down[higher] == present.NOT_APPLICABLE and down[lower] == present.REVIEW
    assert unknown[higher] == unknown[lower] == present.REVIEW
    assert down["general.ebc_905_2_means_egress_lighting"] == present.REVIEW
    assert up["general.ebc_1011_8_2_stairways"] == present.REVIEW
    assert down["general.ebc_1011_8_2_stairways"] == present.NOT_APPLICABLE
