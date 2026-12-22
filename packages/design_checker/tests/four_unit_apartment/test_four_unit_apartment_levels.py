"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): the
levels: nothing below the level of exit discharge, an underground or high-rise building stated. The building, its
fixtures and its stated ground are in four_unit_case.py and conftest.py beside this file."""

import sys
from pathlib import Path

import pytest

from design_checker import egress

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import ALLOWED, build, FLAT, VALUES  # noqa: E402


LEVEL_FLAGS = ("general.bc_1005_6_convergence", "general.bc_1009_2_1_elevators_required",
               "general.bc_1023_8_barrier_at_exit_discharge")


def _with_stairs(desc):
    """The apartment with its two stairs drawn (each a straight flight from Level 1's floor to Level 2's, in its
    enclosure), as the test model will draw them: the eval building draws none (the audit's class 6), and stairs not
    read leave the building's level facts unmeasured."""
    desc["stairs"] = [{"bottom_elevation": 0, "nosings": [[[x, 13, 0.6], [x + 3, 13, 0.6]], [[x, 17, 10], [x + 3, 17, 10]]]}
                      for x in (1, 52)]
    desc.update(ramps=[], alternating_tread_devices=[], ships_ladders=[])    # said none, as the reader's ticks say
    return desc


# the rules that route to an exit, which need review wherever a stair isn't traced to its door out (#355)
UNTRACED_ROUTED = {"general.bc_1007_1_1_remoteness", "general.bc_1007_1_1_space_remoteness",
                   "general.bc_1007_1_2_space_three_or_more", "general.bc_1020_5_dead_end_other_groups",
                   "general.bc_table_1006_2_1_r2"}


def test_nothing_below_its_level_of_exit_discharge_sets_three_flags_aside(got, laws):
    """The needs-review audit's nothing-below-exit-discharge fix: every level of the model listed (Level 1 and Level 2,
    as the Revit reader sends them), the stairs' doors out on Level 1 at its floor, its stairs drawn. 1005.6 (no level
    with stories above and below), 1009.2.1 (no story three above another) and 1023.8 (nothing below the level of exit
    discharge) don't apply, each saying how the model's levels showed it, Gordium's reading with it (the ground stated
    flat at 0, its ramps, alternating tread devices and ship's ladders said none). As the eval building is (no stairs
    drawn, no ground stated), or with every level not listed (a model that may hold only some floors), each is
    a person's check saying why, and nothing else moves; never a pass."""
    now = egress.check(laws, _with_stairs(build.interior_of()), VALUES, ALLOWED, ground=FLAT)
    items = {i.get("rule"): i for i in now["items"]}
    for rid in LEVEL_FLAGS:
        assert now["results"][rid] == "not_applicable", rid
        why = items[rid]["reason"]
        assert why.startswith("Not applicable, as the model's levels show: ") and "is not so" not in why, why
        assert "a story stands only where the model has a level for it" in why, why
    assert "nothing lies below Level 1" in items["general.bc_1023_8_barrier_at_exit_discharge"]["reason"]
    assert "at most 2 stories" in items["general.bc_1009_2_1_elevators_required"]["reason"]
    old = {i.get("rule"): i for i in got["items"]}
    for rid in LEVEL_FLAGS:                       # the eval building as it is: no stairs drawn, so not settled
        assert got["results"][rid] == "needs_review"
        assert "Gordium couldn't settle whether this applies from the model's levels: " in old[rid]["reason"],             old[rid]["reason"]
    for desc in (build.interior_of(), _with_stairs(build.interior_of())):
        desc.pop("all_levels")
        after = egress.check(laws, desc, VALUES, ALLOWED, ground=FLAT)["results"]
        moved = {k: (now["results"][k], after[k]) for k in now["results"] if now["results"][k] != after[k]}
        assert {k: v for k, v in moved.items() if k in LEVEL_FLAGS} == {rid: ("not_applicable", "needs_review")
                                                                       for rid in LEVEL_FLAGS}
        # (merge train 2: with no `all_levels` no stair is traced to its door out (#345's round 3, #355), so the rules
        # that route to an exit need review too: only ever toward review)
        # (GOD-130: with the stairs drawn no other story can come through an apartment, so its load is worked out and
        # 1006.2.1.1 passes: the one move toward a pass, settled by what is drawn)
        # (GOD-130: drawn, the stairs let each apartment's load be worked out (no other story comes through it), so
        # without them 1006.2.1.1 needs review too: again only toward review)
        assert set(moved) - set(LEVEL_FLAGS) <= UNTRACED_ROUTED | {"general.bc_1006_2_1_1_three_or_more_exits"} \
            and all(v[1] == "needs_review" for v in moved.values())


@pytest.mark.parametrize("fact, kept", [("underground_building", ()), ("high_rise_building", ())])
def test_a_stated_underground_or_high_rise_building_outranks_the_models_levels(laws, fact, kept):
    """The architect states what the model's two levels can't hold: a floor more than 30 ft below the level of exit
    discharge (405.1), or one more than 75 ft up (202). The levels' facts it speaks to are left out, so their flags are
    a person's check again, all three (an underground building's deep floors are stories the levels don't hold:
    review round 4)."""
    desc = _with_stairs(build.interior_of())
    desc["building"] = {**desc["building"], fact: True}
    got = egress.check(laws, desc, VALUES, ALLOWED, ground=FLAT)["results"]
    for rid in LEVEL_FLAGS:
        assert got[rid] == ("not_applicable" if rid in kept else "needs_review"), (fact, rid, got[rid])
