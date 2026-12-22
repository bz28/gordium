"""A property walk over New York's Building Code door capacity (BCNYS 1005.3.2, p.314; GOD-107,
docs/decisions/2026-12-21_door_capacity.md): the rule "Capacity of doors and of any ramp or exit passageway".

The rule is walked over every occupancy group (and a building of two or more, and one whose group isn't stated), each
sprinkler fact (903.3.1.1, 903.3.1.2) and the voice/alarm fact stated yes, no or not at all, and a grid of widths and
occupant loads around 0.15 and 0.2 in per occupant. The oracle is written from the law here, never from the rule:
- a door passes only where its clear width is at least 0.2 in per occupant, or 0.15 in where exception 1 holds on
  stated facts: not Group H or I-2 (nor a building of two or more groups, which may hold either), sprinklered per
  903.3.1.1, or per 903.3.1.2 in Group R-1 to R-4 (Group I-1 may use 903.3.1.2 only as a Condition 1 facility, 903.2.6
  exception 1, which isn't a fact here, so I-1 counts only 903.3.1.1), and a voice/alarm system;
- it passes only where the building is stated to have no ramp, no exit passageway and no mall (1005.3.2 and 402.8
  size those too, and they aren't measured), and only for a side-hinged swinging door (a revolving or power-operated
  door's capacity has limits of its own, 1010.3);
- it never fails: the load is the most the door may serve, and a door given as one leaf may be one opening of a pair
  with a mullion, so a short door is reviewed;
- where every fact is stated and nothing is ruled in, it passes wherever that factor is met (never reviewed for
  nothing);
- with the load given as two readings (the least and the most), a pass must hold at the most."""

import itertools

import pytest

from rule_format import parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
RULE = "general.bc_1005_3_2_other_components"
GROUPS = ["A-1", "A-2", "A-3", "A-4", "A-5", "B", "E", "F-1", "F-2", "H-1", "H-2", "H-3", "H-4", "H-5", "I-1", "I-2",
          "I-3", "I-4", "M", "R-1", "R-2", "R-3", "R-4", "S-1", "S-2", "U"]
UNSTATED = object()
STATES = (True, False, UNSTATED)
EXCEPTION_1_OUT = {"H-1", "H-2", "H-3", "H-4", "H-5", "I-2"}      # 1005.3.2 exception 1: "other than Group H and I-2"
NFPA_13R_GROUPS = {"R-1", "R-2", "R-3", "R-4"}                    # 903.3.1.2: Group R buildings up to four stories
WIDTHS = (20, 29.9, 30, 31.95, 32, 36, 40, 44)
LOADS = (0, 9, 150, 160, 161, 200, 213, 214)
SWINGING_LEAF = {"moe_door_leaves": 1, "moe_door_swinging": True}
NONE_STATED = {"building_has_ramps": False, "exit_passageways": False, "special_egress_spaces": False}


def factor(group, s13, s13r, voice):
    """The least factor the law allows on these stated facts (0.15 only on exception 1's facts all stated yes)."""
    if group is UNSTATED or group == "mixed" or group in EXCEPTION_1_OUT:
        return 0.2
    sprinklered = s13 is True or (s13r is True and group in NFPA_13R_GROUPS)
    return 0.15 if sprinklered and voice is True else 0.2


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def rule():
    return next(r for r in load(RULEBOOK)["rules"] if r["id"] == RULE)


def _given(group, s13, s13r, voice, others=NONE_STATED):
    g = dict(others)
    for k, v in (("occupancy_group", group), ("sprinklered_903_3_1_1", s13), ("sprinklered_903_3_1_2", s13r),
                 ("emergency_voice_alarm_system", voice)):
        if v is not UNSTATED:
            g[k] = v
    return g


def _outcome(rule, part, given, ctx):
    return parts.rows(rule, {"means_of_egress_door": [{"id": "p", "name": "door", **part}]}, given,
                      ctx.allowed())[0]["outcome"]


@pytest.mark.parametrize("group", GROUPS + ["mixed", UNSTATED])
def test_a_door_passes_only_at_the_laws_factor_and_never_fails(ctx, rule, group):
    bad = []
    for s13, s13r, voice, w, n in itertools.product(STATES, STATES, STATES, WIDTHS, LOADS):
        got = _outcome(rule, {"measures": {"moe_door_clear_width": w, "moe_door_occupant_load": n, **SWINGING_LEAF}},
                       _given(group, s13, s13r, voice), ctx)
        if got == "pass" and w < factor(group, s13, s13r, voice) * n:
            bad.append((s13, s13r, voice, w, n, "passes short of the law's factor"))
        if got in ("fail", "not_applicable"):
            bad.append((s13, s13r, voice, w, n, got))
        stated = group is not UNSTATED and UNSTATED not in (s13, s13r, voice)
        if stated and got != "pass" and w >= factor(group, s13, s13r, voice) * n:
            bad.append((s13, s13r, voice, w, n, f"{got} where the law's factor is met"))
    assert not bad, f"{len(bad)} wrong answers, e.g. {bad[:5]}"


@pytest.mark.parametrize("fact", sorted(NONE_STATED))
@pytest.mark.parametrize("state", [True, UNSTATED])
def test_a_door_never_passes_where_a_ramp_an_exit_passageway_or_a_mall_isnt_ruled_out(ctx, rule, fact, state):
    others = {k: v for k, v in NONE_STATED.items() if k != fact}
    if state is not UNSTATED:
        others[fact] = state
    for w, n in itertools.product(WIDTHS, LOADS):
        got = _outcome(rule, {"measures": {"moe_door_clear_width": w, "moe_door_occupant_load": n, **SWINGING_LEAF}},
                       _given("B", True, False, True, others), ctx)
        assert got == "needs_review", (fact, state, w, n, got)


@pytest.mark.parametrize("group", ["B", "R-2", "H-3"])
def test_given_as_its_least_and_its_most_a_door_passes_only_at_its_most(ctx, rule, group):
    """The door's load as design_checker/occupant_load.py gives it: two readings, the least it must serve and the
    most it may serve. A pass must hold at the most."""
    bad = []
    for w, lo, hi in itertools.product(WIDTHS, LOADS, LOADS):
        if lo > hi:
            continue
        part = {"measures": {"moe_door_clear_width": w, "moe_door_leaves": 1, "moe_door_swinging": True},
                "not_measured": {"moe_door_occupant_load": "two readings"},
                "readings": {"moe_door_occupant_load": [{"value": lo, "named": {"door_load": "least"}},
                                                        {"value": hi, "named": {"door_load": "most"}}]}}
        got = _outcome(rule, part, _given(group, True, True, True), ctx)
        if got == "pass" and w < factor(group, True, True, True) * hi:
            bad.append((w, lo, hi, "passes short of its most"))
        if got in ("fail", "not_applicable"):
            bad.append((w, lo, hi, got))
        if lo == hi and w >= 0.2 * hi and got != "pass":
            bad.append((w, lo, hi, f"{got} where both readings have enough at 0.2 in"))
    assert not bad, f"{len(bad)} wrong answers, e.g. {bad[:5]}"


@pytest.mark.parametrize("swinging", [False, UNSTATED])
def test_a_door_that_doesnt_swing_or_isnt_said_to_never_passes(ctx, rule, swinging):
    for w, n in itertools.product(WIDTHS, LOADS):
        m = {"moe_door_clear_width": w, "moe_door_occupant_load": n, "moe_door_leaves": 1}
        if swinging is not UNSTATED:
            m["moe_door_swinging"] = swinging
        got = _outcome(rule, {"measures": m}, _given("B", True, False, True), ctx)
        assert got == "needs_review", (swinging, w, n, got)
