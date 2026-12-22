"""The needs-review audit's nothing-below-exit-discharge fix (docs/audits/2026-11-29_needs_review_audit.md, class 2):
three flags read the building's level facts measured from the model (model_measurement/routes/story_place.py
building), each walked over every value against an oracle written from its section's words. Each only ever sets a
flag aside; nothing passes on them, and unmeasured, each flag shows.

- 1005.6 ("Where the means of egress from stories above and below converge at an intermediate level"): set aside only
  where no level has stories both above and below it (no_intermediate_level).
- 1009.2.1 ("a required accessible floor is four or more stories above or below a level of exit discharge or ... an
  accessible occupiable roof is above a story that is three or more stories above the level of exit discharge"): set
  aside only where no story can be three or more above another (stories_above_lowest_at_most at most 2): the roof
  clause's limit, stricter than the floors' (a fourth story is three above the first).
- 1023.8 ("An interior exit stairway and ramp shall not continue below its level of exit discharge"): set aside only
  where nothing lies below the level of exit discharge (no_level_below_exit_discharge).

And a fourth (GOD-93), 907.2.9.1's Group R-2 manual fire alarm, required where "1. Any dwelling unit or sleeping unit
is located three or more stories above the lowest level of exit discharge. 2. Any dwelling unit or sleeping unit is
located more than one story below the highest level of exit discharge of exits serving the dwelling unit or sleeping
unit. 3. The building contains more than 16 dwelling units or sleeping units": set aside only where none can hold
(test_907_2_9_1_is_set_aside_only_where_none_of_its_three_conditions_can_hold)."""

import pytest

from rule_format.rulebook import REPO, Context, load, outcome

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
FACTS = ("stories_above_lowest_at_most", "no_level_below_exit_discharge", "no_intermediate_level")
READS = {"general.bc_1005_6_convergence": "no_intermediate_level",
         "general.bc_1009_2_1_elevators_required": "stories_above_lowest_at_most",
         "general.bc_1023_8_barrier_at_exit_discharge": "no_level_below_exit_discharge"}


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def book():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def _law(rid, values):
    """The section's own test, from its words (module docstring)."""
    if rid == "general.bc_1009_2_1_elevators_required":
        above = values.get("stories_above_lowest_at_most")
        return "not_applicable" if above is not None and above < 3 else "needs_review"
    return "not_applicable" if values.get(READS[rid]) is True else "needs_review"


@pytest.mark.parametrize("rid", sorted(READS))
def test_each_flag_is_set_aside_only_where_its_sections_words_say(book, ctx, rid):
    rule, allowed = book[rid], ctx.allowed()
    assert rule["kind"] == "flag" and "check" not in rule           # never a pass
    for above in (None, 0, 1, 2, 3, 4, 9):
        for below in (None, True):                                   # measured yes, or not measured (never no)
            for middle in (None, True):
                values = {k: v for k, v in zip(FACTS, (above, below, middle)) if v is not None}
                got = outcome(rule, values, allowed)
                assert got == _law(rid, values), (rid, values, got)


def test_the_oracle_catches_a_flag_set_aside_the_wrong_way(book, ctx):
    allowed = ctx.allowed()
    rid = "general.bc_1009_2_1_elevators_required"
    # the floors' clause alone (four or more stories): a four-story building's roof clause missed
    wrong = dict(book[rid], applies_when="stories_above_lowest_at_most >= 4")
    assert outcome(wrong, {"stories_above_lowest_at_most": 3}, allowed) != _law(rid, {"stories_above_lowest_at_most": 3})
    rid = "general.bc_1005_6_convergence"
    # set aside on nothing below the level of exit discharge alone: three stories have a middle one
    wrong = dict(book[rid], applies_when="not no_level_below_exit_discharge")
    values = {"no_level_below_exit_discharge": True, "stories_above_lowest_at_most": 2}
    assert outcome(wrong, values, allowed) != _law(rid, values)


FIRE_ALARM = "general.bc_907_2_9_1_group_r2_fire_alarm"
UNITS = "dwelling_units_at_most"


def test_only_these_four_flags_read_the_level_facts(book):
    readers = sorted(rid for rid, r in book.items()
                     if any(f in (r.get("applies_when") or "") or f in (r.get("check") or "") or
                            any(f in w["when"] for w in r.get("review_when") or []) for f in FACTS + (UNITS,)))
    assert readers == sorted([*READS, FIRE_ALARM])
    assert all(book[rid]["kind"] == "flag" for rid in readers)


def _fire_alarm_law(values):
    """907.2.9.1 from its words: set aside only where it is shown no condition holds. (1) needs every story at most two
    above the lowest (the lowest level of exit discharge is no lower than the lowest story); (2) needs at most two
    stories, or the lowest the only level of exit discharge (every door out on it); (3) needs at most 16 units. Only
    a Group R-2 building's (R-2 or mixed): another group's is not applicable."""
    group = values.get("occupancy_group")
    if group is not None and group not in ("R-2", "mixed"):
        return "not_applicable"
    above, below, units = (values.get(k) for k in ("stories_above_lowest_at_most", "no_level_below_exit_discharge",
                                                   UNITS))
    shown = (above is not None and above <= 2 and (above <= 1 or below is True)
             and units is not None and units <= 16)
    return "not_applicable" if shown else "needs_review"


def test_907_2_9_1_is_set_aside_only_where_none_of_its_three_conditions_can_hold(book, ctx):
    rule, allowed = book[FIRE_ALARM], ctx.allowed()
    assert rule["kind"] == "flag" and "check" not in rule           # never a pass
    for group in (None, "R-2", "mixed", "B"):
        for above in (None, 0, 1, 2, 3, 4):
            for below in (None, True):                               # measured yes, or not measured (never no)
                for units in (None, 1, 12, 16, 17, 40):
                    values = {k: v for k, v in zip(("occupancy_group", FACTS[0], FACTS[1], UNITS),
                                                   (group, above, below, units)) if v is not None}
                    got = outcome(rule, values, allowed)
                    assert got == _fire_alarm_law(values), (values, got)


def test_the_fire_alarm_oracle_catches_a_condition_left_out(book, ctx):
    """Condition 2 left out: three stories with a door out on the second may put a unit two stories below it."""
    allowed = ctx.allowed()
    wrong = dict(book[FIRE_ALARM], applies_when='occupancy_group in ["R-2", "mixed"] and not '
                                                '(stories_above_lowest_at_most <= 2 and dwelling_units_at_most <= 16)')
    values = {"occupancy_group": "R-2", "stories_above_lowest_at_most": 2, UNITS: 12}
    assert outcome(wrong, values, allowed) != _fire_alarm_law(values)
