"""The building facts' marks, PR C (docs/decisions/2026-11-28_revit_marks_building_facts.md): Gordium: Smokeproof
enclosures, a stated fact (every interior exit stairway and ramp a smokeproof enclosure per 909.20 and 1023.12, or none
is), never the model's rooms. Each flag it reads walked over every value, beside the high-rise and underground facts,
against an oracle written from the sections' words: it only ever sets a flag aside, and nothing passes on it.

- 1023.12 ("Where required by Section 403.5.4, 405.7.2 or 412.2.2.1, interior exit stairways and ramps shall be
  smokeproof enclosures in accordance with Section 909.20") and 403.5.4 ("Every required interior exit stairway serving
  floors more than 75 feet ..."): met where every interior exit stairway and ramp is one (All).
- 405.7.2 ("Every required stairway serving floor levels more than 30 feet ... below") never reads it: a required
  exterior or exit access stairway isn't an interior exit stairway, so All doesn't speak for it (review round 1).
- 1023.12.1 ("A smokeproof enclosure shall terminate at an exit discharge or a public way") and 1023.12.2 ("Access to
  the stairway or ramp within a smokeproof enclosure"): bind a smokeproof enclosure alone, so none applies where none
  is (None).
- 909.20's flags never read it: 909.6.3 holds every pressurized stairway, smokeproof or not, to 909.20's requirements
  (the reading Chapter 9 part e's merge review recorded), and 1023.3.1 exception 3 reaches 909.20.4. 412.2.2.1 never
  reads it either: it also asks Section 1011."""

import itertools

import pytest

from design_checker import code_scope
from rule_format.rulebook import REPO, Context, load, outcome

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
OWN = ["general.bc_1023_12_1_smokeproof_termination", "general.bc_1023_12_2_smokeproof_access"]
REQUIRED = {"general.bc_1023_12_smokeproof_enclosures": None,
            "general.bc_403_5_4_smokeproof_enclosures": "high_rise_building"}


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def book():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def _law(rid, smokeproof, fact, underground=None):
    if rid in OWN:
        # 405.7.2 holds an underground building's every required stairway below 30 ft to 1023.12's requirements, these
        # two among them, smokeproof enclosure or not (review round 3 of PR C)
        return "not_applicable" if smokeproof is False and underground is False else "needs_review"
    if REQUIRED[rid] is not None and fact is False:
        return "not_applicable"                 # not a high-rise (or underground building), as stated
    return "not_applicable" if smokeproof is True else "needs_review"


@pytest.mark.parametrize("rid", OWN + sorted(REQUIRED))
def test_each_flag_is_set_aside_only_by_what_the_building_states(book, ctx, rid):
    rule, allowed = book[rid], ctx.allowed()
    assert rule["kind"] == "flag" and "check" not in rule           # never a pass
    for groups in (None, ["B"], ["R-2"], ["A-1", "B"]):
        for smokeproof, fact, under in itertools.product((None, True, False), (None, True, False), (None, True, False)):
            b = {k: v for k, v in (("occupancy_groups", groups), ("smokeproof_enclosures", smokeproof),
                                   (REQUIRED.get(rid) or "high_rise_building", fact),
                                   ("underground_building", under)) if v is not None}
            got = outcome(rule, code_scope.building_measures(b), allowed)
            assert got == _law(rid, smokeproof, fact, under), (rid, groups, smokeproof, fact, under, got)


def test_the_oracle_catches_a_flag_set_aside_the_wrong_way(book, ctx):
    allowed = ctx.allowed()
    wrong = dict(book["general.bc_1023_12_smokeproof_enclosures"], applies_when="smokeproof_enclosures")
    got = outcome(wrong, code_scope.building_measures({"smokeproof_enclosures": False}), allowed)
    assert got != _law("general.bc_1023_12_smokeproof_enclosures", False, None)
    wrong = dict(book["general.bc_1023_12_1_smokeproof_termination"], applies_when="not smokeproof_enclosures")
    got = outcome(wrong, code_scope.building_measures({"smokeproof_enclosures": True}), allowed)
    assert got != _law("general.bc_1023_12_1_smokeproof_termination", True, None)
    # set aside on None in a building that may be underground (405.7.2): caught
    wrong = dict(book["general.bc_1023_12_1_smokeproof_termination"], applies_when="smokeproof_enclosures")
    got = outcome(wrong, code_scope.building_measures({"smokeproof_enclosures": False}), allowed)
    assert got != _law("general.bc_1023_12_1_smokeproof_termination", False, None, None)


def test_909_20s_flags_405_7_2_and_412_2_2_1_never_read_it(book):
    """909.6.3's pressurized stairways reach 909.20 whatever the mark says; 405.7.2 asks every required stairway;
    412.2.2.1 asks Section 1011 too."""
    readers = sorted(rid for rid, r in book.items() if "smokeproof_enclosures" in (r.get("applies_when") or "")
                     or "smokeproof_enclosures" in (r.get("check") or "")
                     or any("smokeproof_enclosures" in w["when"] for w in r.get("review_when") or []))
    assert readers == sorted(OWN + list(REQUIRED))
    assert all(book[rid]["kind"] == "flag" for rid in readers)
