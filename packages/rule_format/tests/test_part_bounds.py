"""A part's ceilings on measures it has no value for (parts.under_bounds: `bounds`, given by the checker's occupant
loads, design_checker/occupant_load.py): a rule is decided on a ceiling only where each of its formulas is provably
monotone in the measure and has the same truth at none and at the ceiling, so it gives that answer for every value the
measure can take. Anything else (a formula the proof can't follow, a rule that answers differently somewhere between,
a ceiling that isn't a number) leaves the row as it was: never a pass a value under the ceiling could deny.

Every rule here is SYNTHETIC: made up for these tests; the numbers only look like egress numbers."""

import pytest

from rule_format import parts

THREE_EXITS = "space_is_exit or (space_occupant_load <= 500 or space_exit_count >= 3)"


def rule(check, **more):
    return {"id": "t.bound", "kind": "rule", "for_each": "space", "when_none": "needs_review", "check": check, **more}


def space(bound=None, if_stated=None, **measures):
    got = {"id": "s1", "name": "Hall", "measures": {"space_is_exit": False, "space_exit_count": 2, **measures}}
    if bound is not None or if_stated is not None:
        entry = {} if bound is None else {"at_most": bound, "why": "the story's area at the densest factor"}
        if if_stated is not None:
            entry["if_stated"] = {"at_most": if_stated, "why": "w", "facts": ["mezzanines"]}
        got["bounds"] = {"space_occupant_load": entry}
    return {"space": [got]}


def row(r, given):
    got = parts.rows(r, given, {}, {})
    assert len(got) == 1
    return got[0]


def test_a_monotone_rule_passing_at_its_ceiling_passes_and_says_why():
    got = row(rule(THREE_EXITS), space(360))
    assert got["outcome"] == "pass"
    assert got["reason"] == ("complies at any value up to the most it can be (its occupant load can be at most 360: "
                             "the story's area at the densest factor)")


def test_a_ceiling_over_the_threshold_settles_nothing():
    assert row(rule(THREE_EXITS), space(501))["outcome"] == "needs_review"
    assert row(rule(THREE_EXITS), space(None))["outcome"] == "needs_review"     # no proven ceiling: no answer
    assert row(rule(THREE_EXITS), space())["outcome"] == "needs_review"         # none at all: as before


@pytest.mark.parametrize("check", [
    "space_occupant_load <= 10 or space_occupant_load >= 300",       # true at 0 and at 400, false at 100
    "space_occupant_load == 0 or space_exit_count >= 3",             # an == the proof can't follow
    "space_exit_count >= (2 if space_occupant_load <= 500 else 3)",  # an if-else the proof can't follow
])
def test_a_rule_the_proof_cant_show_monotone_is_never_decided_on_a_ceiling(check):
    """The false pass this guards against: the first check passes at none and at the ceiling of 400, yet fails for
    a load of 100. Evaluating only the two ends would pass it."""
    got = row(rule(check), space(400))
    assert got["outcome"] == "needs_review", check


def test_a_review_condition_that_turns_on_between_the_ends_keeps_it_in_review():
    r = rule("space_occupant_load <= 500", review_when=[{"when": "space_occupant_load > 49", "reason": "r"}])
    assert row(r, space(360))["outcome"] == "needs_review"             # false at none, true at 360
    assert row(r, space(40))["outcome"] == "pass"                      # false at both ends: false everywhere


def test_applies_when_on_the_ceiling_must_agree_too():
    r = rule("space_exit_count >= 3", applies_when="space_occupant_load > 500", when_none="not_applicable")
    assert row(r, space(360))["outcome"] == "not_applicable"           # never over 500
    assert row(r, space(600))["outcome"] == "needs_review"             # applies only somewhere between


def test_a_ceiling_that_isnt_a_number_is_none():
    for bad in (True, "360", float("nan"), float("inf"), -1):
        assert row(rule(THREE_EXITS), space(bad))["outcome"] == "needs_review", bad


def test_a_value_given_wins_over_the_ceiling():
    assert row(rule(THREE_EXITS), space(360, space_occupant_load=600))["outcome"] == "fail"


def test_a_ceiling_the_facts_would_prove_names_them_and_keeps_the_row_in_review():
    got = row(rule(THREE_EXITS), space(540, if_stated=360))
    assert got["outcome"] == "needs_review" and got["bound_facts"] == ["mezzanines"]
    assert "bound_facts" not in row(rule(THREE_EXITS), space(540, if_stated=520))     # it wouldn't settle it


def test_a_part_that_may_not_be_of_its_kind_is_never_passed_on_a_ceiling():
    given = space(360)
    given["space"][0]["maybe"] = "it may be a corridor"
    assert row(rule(THREE_EXITS), given)["outcome"] == "needs_review"


# --- a floor too (GOD-159): the least the measure can be, proved ------------------------------------------------------

def floored(low, high, **measures):
    got = space(high, **measures)
    got["space"][0]["bounds"]["space_occupant_load"]["at_least"] = low
    return got


def test_a_floor_over_the_limit_makes_a_fail_a_fail():
    """At least 520, at most 600: over 500 at every value it can be, so the three-exit rule fails there (with two
    exits), proved; without the floor it can be anything up to 600, and only needs review."""
    got = row(rule(THREE_EXITS), floored(520, 600))
    assert got["outcome"] == "fail"
    assert got["reason"] == ("does not comply at any value from the least it can be to the most (its occupant load "
                             "can be at least 520 and at most 600: the story's area at the densest factor)")
    assert row(rule(THREE_EXITS), space(600))["outcome"] == "needs_review"


def test_a_floor_under_the_limit_settles_nothing_and_a_pass_stays_a_pass():
    assert row(rule(THREE_EXITS), floored(400, 600))["outcome"] == "needs_review"
    got = row(rule(THREE_EXITS), floored(100, 360))
    assert got["outcome"] == "pass" and "from the least it can be to the most" in got["reason"]


@pytest.mark.parametrize("low", [None, -1, float("nan"), float("inf"), "520", 700])
def test_a_floor_that_isnt_a_number_or_is_over_the_most_is_none(low):
    """Not a finite number at or above 0, or over the most it can be: no floor (0, as before), never a fail on it."""
    assert row(rule(THREE_EXITS), floored(low, 600))["outcome"] == "needs_review"


def test_a_floor_never_decides_a_rule_the_proof_cant_show_monotone():
    got = row(rule("space_occupant_load <= 10 or space_occupant_load >= 300"), floored(50, 400))
    assert got["outcome"] == "needs_review"



def test_a_floor_that_is_gordiums_reading_fails_only_as_a_reading_to_confirm():
    """GOD-159, option A: a least that is Gordium's reading (`least_reading`), not a proof. A row only it settles fails
    on that reading, said as one and marked to confirm, never "does not comply at any value"; a row the proved most
    settles alone keeps its proof's words; and a reading never makes a pass (a rule longer-is-better)."""
    given = floored(520, 600)
    given["space"][0]["bounds"]["space_occupant_load"]["least_reading"] = "the most Gordium counts in a room"
    got = row(rule(THREE_EXITS), given)
    assert got["outcome"] == "fail" and got["reason"].startswith("fails on Gordium's reading, to confirm, as ")
    assert "at any value" not in got["reason"] and "can be longer than the law's own figure" in got["reason"]
    assert got["confirm"] == ["Gordium's reading, to confirm: the most Gordium counts in a room"]
    passing = floored(100, 360)
    passing["space"][0]["bounds"]["space_occupant_load"]["least_reading"] = "w"
    got = row(rule(THREE_EXITS), passing)
    assert got["outcome"] == "pass" and got["reason"].startswith("complies at any value up to the most it can be")
    better = floored(520, 600)
    better["space"][0]["bounds"]["space_occupant_load"]["least_reading"] = "w"
    got = row(rule("space_occupant_load >= 510"), better)
    assert got["outcome"] == "needs_review" and not (got.get("reason") or "").startswith(parts.ON_A_READING)
    assert "confirm" not in got                          # a pass is never worked out on a reading at all



def test_a_reading_floor_never_sets_a_rule_aside():
    """A rule whose applies_when reads the measure is never "does not apply" on Gordium's reading of its least (the
    confirm words a "does not apply" row drops would hide the reading): needs review (round 2 of GOD-159)."""
    given = floored(520, 600)
    given["space"][0]["bounds"]["space_occupant_load"]["least_reading"] = "w"
    got = row(rule("space_exit_count >= 3", applies_when="space_occupant_load <= 500", when_none="not_applicable"), given)
    assert got["outcome"] == "needs_review"


def test_a_reading_floor_is_said_once_and_never_as_what_it_can_be():
    """The reason says the least is Gordium's reading, at least X there, and only the proved most as what it can be;
    the reading's own words are in `confirm` alone, never twice."""
    given = floored(520, 600)
    given["space"][0]["bounds"]["space_occupant_load"]["least_reading"] = "the most Gordium counts in a room"
    got = row(rule(THREE_EXITS), given)
    assert "can be at least" not in got["reason"] and "(at most 600)" in got["reason"]
    assert "the most Gordium counts in a room" not in got["reason"]



def test_only_the_readings_a_fail_needs_are_said():
    """Two measures with a reading least each, one over its limit and one under: only the one that fails it is said
    (round 4 of GOD-159: the other read as failing too)."""
    r = {"id": "t.two", "kind": "rule", "for_each": "space", "when_none": "needs_review",
         "check": "space_occupant_load <= 500 and space_common_path <= 75"}
    given = floored(520, 600)
    given["space"][0]["bounds"]["space_occupant_load"]["least_reading"] = "loads"
    given["space"][0]["bounds"]["space_common_path"] = {"at_most": 90.0, "at_least": 30.0, "least_reading": "paths"}
    got = row(r, given)
    assert got["outcome"] == "fail" and "occupant load is at least 520" in got["reason"]
    assert "common path" not in got["reason"] and got["confirm"] == ["Gordium's reading, to confirm: loads"]



def test_a_fail_resting_on_readings_any_of_which_would_do_says_them_all():
    """Load 520 is needed; path 80 and travel 80 each could be set aside, yet with load's alone the rule passes: the
    fail rests on them too, so every one is said and asked to confirm (focused review of GOD-159's round 4)."""
    r = {"id": "t.three", "kind": "rule", "for_each": "space", "when_none": "needs_review",
         "check": "space_occupant_load <= 500 or (space_common_path <= 75 and space_story_travel_distance <= 75)"}
    given = floored(520, 600)
    b = given["space"][0]["bounds"]
    b["space_occupant_load"]["least_reading"] = "loads"
    b["space_common_path"] = {"at_most": 90.0, "at_least": 80.0, "least_reading": "paths"}
    b["space_story_travel_distance"] = {"at_most": 90.0, "at_least": 80.0, "least_reading": "travels"}
    got = row(r, given)
    assert got["outcome"] == "fail"
    assert sorted(got["confirm"]) == sorted(f"Gordium's reading, to confirm: {w}" for w in ("loads", "paths", "travels"))


def test_a_least_in_feet_is_said_as_it_is():
    """75.1 ft is 'at least 75.10 ft', never 75.09 (a float a hair under its hundredth); 1.1 ft at most is 1.10."""
    r = {"id": "t.ft", "kind": "rule", "for_each": "space", "when_none": "needs_review",
         "check": "space_common_path <= 75"}
    given = {"space": [{"id": "s1", "name": "Hall", "measures": {},
                        "bounds": {"space_common_path": {"at_most": 80.1, "at_least": 75.1, "least_reading": "w"}}}]}
    got = row(r, given)
    assert "at least 75.10 ft" in got["reason"] and "(at most 80.10 ft)" in got["reason"]
