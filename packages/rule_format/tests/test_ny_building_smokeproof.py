"""The building facts' marks, PR C (docs/decisions/2026-11-28_revit_marks_building_facts.md): Gordium: Smokeproof
enclosures, a stated fact (every interior exit stairway and ramp a smokeproof enclosure per 909.20 and 1023.12, or none
is), never the model's rooms. Each flag it reads walked over every value, beside the high-rise and underground facts,
against an oracle written from the sections' words: it only ever sets a flag aside, and nothing passes on it.

- 1023.12 ("Where required by Section 403.5.4, 405.7.2 or 412.2.2.1, interior exit stairways and ramps shall be
  smokeproof enclosures in accordance with Section 909.20") and 403.5.4 ("Every required interior exit stairway serving
  floors more than 75 feet ..."): met where every interior exit stairway and ramp is one (All). 1023.12 is set aside
  too where the building is stated not a high-rise, not underground and not aircraft-related: none of the three
  sections it sends to can then require one (the needs-review audit, 2026-11-29).
- 405.7.2 ("Every required stairway serving floor levels more than 30 feet ... below") never reads it: a required
  exterior or exit access stairway isn't an interior exit stairway, so All doesn't speak for it (review round 1).
- 1023.12.1 ("A smokeproof enclosure shall terminate at an exit discharge or a public way") and 1023.12.2 ("Access to
  the stairway or ramp within a smokeproof enclosure"): bind a smokeproof enclosure, or a stairway a section holds to
  1023.12's requirements (405.7.2, 403.5.4, 412.2.2.1), so none applies only where none is (None) and no section can
  require one (the building stated not underground, not a high-rise, not aircraft-related: review rounds 3 and 4).
- 909.20's flags never read it: 909.6.3 holds every pressurized stairway, smokeproof or not, to 909.20's requirements
  (the reading Chapter 9 part e's merge review recorded), and 1023.3.1 exception 3 reaches 909.20.4. 412.2.2.1 never
  reads it either: it also asks Section 1011."""

import itertools

import pytest

from design_checker import code_scope
from rule_format.rulebook import MET, REPO, Context, load, outcome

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


def _law(rid, smokeproof, fact, underground=None, aircraft=None):
    if rid in OWN:
        # 405.7.2, 403.5.4 and 412.2.2.1 hold their stairways to 1023.12's requirements, these two among them,
        # smokeproof enclosure or not (review rounds 3 and 4 of PR C); `fact` is the high-rise fact here
        spared = smokeproof is False and underground is False and fact is False and aircraft is False
        return "not_applicable" if spared else "needs_review"
    if REQUIRED[rid] is not None and fact is False:
        return "not_applicable"                 # not a high-rise, as stated
    if (rid == "general.bc_1023_12_smokeproof_enclosures" and fact is False and underground is False
            and aircraft is False):
        return "not_applicable"                 # none of 403.5.4, 405.7.2, 412.2.2.1 can require one (the audit)
    return MET if smokeproof is True else "needs_review"        # met as stated: never a pass


@pytest.mark.parametrize("rid", OWN + sorted(REQUIRED))
def test_each_flag_is_set_aside_only_by_what_the_building_states(book, ctx, rid):
    rule, allowed = book[rid], ctx.allowed()
    assert rule["kind"] == "flag" and "check" not in rule           # never a pass
    for groups in (None, ["B"], ["R-2"], ["A-1", "B"]):
        for smokeproof, fact, under, air in itertools.product(*[(None, True, False)] * 4):
            b = {k: v for k, v in (("occupancy_groups", groups), ("smokeproof_enclosures", smokeproof),
                                   (REQUIRED.get(rid) or "high_rise_building", fact),
                                   ("underground_building", under), ("aircraft_related_occupancy", air))
                 if v is not None}
            got = outcome(rule, code_scope.building_measures(b), allowed)
            assert got == _law(rid, smokeproof, fact, under, air), (rid, groups, smokeproof, fact, under, air, got)


def test_the_oracle_catches_a_flag_set_aside_the_wrong_way(book, ctx):
    allowed = ctx.allowed()
    wrong = dict(book["general.bc_1023_12_smokeproof_enclosures"], applies_when="smokeproof_enclosures")
    got = outcome(wrong, code_scope.building_measures({"smokeproof_enclosures": False}), allowed)
    assert got != _law("general.bc_1023_12_smokeproof_enclosures", False, None)
    wrong = dict(book["general.bc_1023_12_1_smokeproof_termination"], applies_when="not smokeproof_enclosures")
    got = outcome(wrong, code_scope.building_measures({"smokeproof_enclosures": True}), allowed)
    assert got != _law("general.bc_1023_12_1_smokeproof_termination", True, None)
    # set aside on None in a building that may be underground (405.7.2) or a high-rise (403.5.4): caught
    for wrong_when in ("smokeproof_enclosures", "smokeproof_enclosures or underground_building"):
        wrong = dict(book["general.bc_1023_12_1_smokeproof_termination"], applies_when=wrong_when)
        b = {"smokeproof_enclosures": False, "underground_building": False, "aircraft_related_occupancy": False}
        got = outcome(wrong, code_scope.building_measures(b), allowed)
        assert got != _law("general.bc_1023_12_1_smokeproof_termination", False, None, False, False), wrong_when


def test_909_20s_flags_405_7_2_and_412_2_2_1_never_read_it(book):
    """909.6.3's pressurized stairways reach 909.20 whatever the mark says; 405.7.2 asks every required stairway;
    412.2.2.1 asks Section 1011 too."""
    readers = sorted(rid for rid, r in book.items() if "smokeproof_enclosures" in (r.get("applies_when") or "")
                     or "smokeproof_enclosures" in (r.get("met_when") or "")
                     or "smokeproof_enclosures" in (r.get("check") or "")
                     or any("smokeproof_enclosures" in w["when"] for w in r.get("review_when") or []))
    # and 909.20's own, beside the smoke control fact: set aside only where both say none (the where-provided features)
    own_909 = sorted(rid for rid in book if rid.startswith("general.bc_909_20"))
    assert len(own_909) == 15 and all("smoke_control_system" in book[rid]["applies_when"] for rid in own_909)
    assert readers == sorted(OWN + list(REQUIRED) + own_909)
    assert all(book[rid]["kind"] == "flag" for rid in readers)
