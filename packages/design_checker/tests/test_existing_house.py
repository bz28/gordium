"""Work on an existing house: the Residential Code's own guard, before and after, on the real rulebook
(design_checker/existing_work.py `_apply_house`; docs/decisions/2026-11-30_existing_houses_which_law.md).

A house the Residential Code covers is governed, for work on it as an existing building, by that code's Appendix BO
(19 NYCRR 1227.2(d)(1); R102.6.1). Before this guard, a basement stair altered in an existing house passed R318.7's
headroom, landings and risers on a new stair's limits, though Appendix BO can be stricter there (BO105.10.2 to
BO105.10.4): a false pass. Here one fully measured basement stair, every stair rule of the real rulebook run on it,
then the guard: stated new, every answer as before; stated existing or not stated, no rule Appendix BO can make
stricter passes, and every other answer stands."""

import copy

import pytest

from design_checker import each_part, existing_work, present
from rule_format.rulebook import REPO, load

RC = load(REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml")
LAW = {"scope": "residential_code", "rules": RC["rules"]}
# a 36 in wide straight basement stair, 13 risers of 7 1/2 in, 10 in treads, 6 ft 10 in headroom, 36 in landings,
# a handrail on one side: within every new-stair limit of R318.7
STAIR = {"id": "s1", "name": "Basement stair", "measures": {
    "stair_riser_height": 7.5, "stair_tread_depth": 10, "stair_headroom": 82, "stair_clear_width": 36,
    "stair_clear_width_at_handrail": 32, "stair_handrail_sides": 1, "stair_riser_count": 13,
    "stair_riser_variation": 0, "stair_tread_variation": 0, "stair_spiral": False, "stair_serves_sleeping_loft": False,
    "stair_vertical_rise": 97.5, "stair_exterior": False, "stair_top_landing": True, "stair_bottom_landing": True,
    "stair_width": 36, "stair_top_landing_width": 36, "stair_bottom_landing_width": 36, "stair_landing_depth": 36,
    "stair_straight_run": True, "stair_landings_rectangular": True, "stair_top_door": False,
    "stair_top_door_swings_over": False, "stair_top_door_exterior": False, "stair_at_enclosed_garage": False,
    "stair_top_landing_drop": 0, "stair_to_grade_serving_deck": False, "stair_egress_door_access": False,
    "stair_treads_identical": True, "stair_bulkhead": False, "stair_required_egress": True}}
STRICTER = set(existing_work.house_tightened())


def _checked():
    stairs = [r for r in RC["rules"] if r.get("for_each") == "stair"]
    got = each_part.check_parts(copy.deepcopy(stairs), {"stair": [copy.deepcopy(STAIR)]}, {}, {})
    return got["items"], got["rows"], got["results"]


def _guarded(given):
    items, rows, results = _checked()
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    return existing_work.apply(LAW, items, rows, results, given, own), rows, results


def _passes(items):
    return {i["rule"] for i in items if i.get("rule") and i["status"] == present.COMPLIES}


def test_the_stair_passes_the_new_stair_rules_before_the_guard():
    """The setup: the stair meets the new-stair limits, so headroom, risers, treads and landings pass."""
    items, _, _ = _checked()
    passed = _passes(items)
    assert {"general.r318_7_2_stair_headroom", "general.r318_7_5_1_stair_riser_height_max",
            "general.r318_7_5_2_stair_tread_depth_min", "general.r318_7_6_top_landing_width",
            "general.r318_7_6_straight_run_landing_depth", "general.r318_7_1_stair_clear_width_above_handrail",
            "general.r318_7_8_stair_handrail_one_side"} <= passed


def test_stated_new_every_answer_is_as_before():
    before, _, results_before = _checked()
    after, _, results_after = _guarded({"existing_building_work": False})
    assert [(i["id"], i["status"]) for i in after] == [(i["id"], i["status"]) for i in before]
    assert results_after == results_before


@pytest.mark.parametrize("given", [{"existing_building_work": True}, {}, {"existing_building_work": "maybe"}],
                         ids=["stated existing", "not stated", "unreadable"])
def test_an_existing_house_passes_nothing_appendix_bo_can_make_stricter(given):
    """After: no rule the walk finds Appendix BO can make stricter passes (headroom, risers, treads, landings); the
    rest pass as before (width, BO105.10.1 only relaxes; a handrail, BO105.10.6 the same as R318 and R320); the one
    line first; every turned row names its Appendix BO section."""
    before, _, _ = _checked()
    after, rows, results = _guarded(given)
    passed_before, passed_after = _passes(before), _passes(after)
    assert not passed_after & STRICTER
    assert passed_after == passed_before - STRICTER
    assert {"general.r318_7_1_stair_clear_width_above_handrail", "general.r318_7_8_stair_handrail_one_side"} \
        <= passed_after
    line = after[0]
    assert line["id"] in (existing_work.HOUSE_GOVERNS_ID, existing_work.HOUSE_QUESTION_ID)
    assert line["status"] == present.REVIEW and "Appendix BO" in line["reason"]
    for i in after:
        if i.get("rule") in passed_before & STRICTER:
            assert i["status"] == present.REVIEW and any(s in i["reason"] for s in existing_work.house_tightened()[
                i["rule"]]), i["rule"]
    assert not [k for k, v in results.items() if v == "pass" and k in STRICTER]
    assert not [r for r in rows if r.get("outcome") == "pass" and r.get("rule") in STRICTER]


def test_the_before_and_after_in_numbers():
    """The PR's own before and after, pinned: what passes on this stair for a new house and an existing one."""
    before, _, _ = _checked()
    after, _, _ = _guarded({"existing_building_work": True})
    turned = sorted(_passes(before) - _passes(after))
    assert turned == ["general.r318_7_2_stair_headroom", "general.r318_7_5_1_stair_riser_height_max",
                      "general.r318_7_5_1_stair_riser_variation_max", "general.r318_7_5_2_stair_tread_depth_min",
                      "general.r318_7_5_2_stair_tread_variation_max", "general.r318_7_6_bottom_landing_width",
                      "general.r318_7_6_stair_bottom_landing", "general.r318_7_6_stair_top_landing",
                      "general.r318_7_6_straight_run_landing_depth", "general.r318_7_6_top_landing_width"]
