"""Met (as you stated): a flag's met_when (docs/decisions/2026-11-30_met_as_stated.md).

A flag whose requirement a fact the architect states meets is "met as stated", never "not applicable" (it applies, and
the architect says it is met) and never a pass (Gordium didn't verify it). These tests pin the format's guards, the
outcome's order, and that the fourteen flags marked with it set aside exactly what they set aside before, only said
apart: no row moves between needs review and settled.
"""

import itertools

import pytest

from rule_format import formula
from rule_format.rulebook import (MET, REPO, Context, _kinds, _met_when_problems, _rule_problems, load, needed_by_problems,
                                  outcome, set_aside_when)

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
PROPOSED = NY / "5_building_code_rules/drafted/records/proposed_measures.yaml"

MFA = "manual_fire_alarm_system"
# each flag's applies_when before it had a met_when (main at 6bb8941a9; 1023.12 as #312 narrowed it, main at
# 3ffdb9edf), word for word: the met part was "and not ..."
BEFORE = {
    "general.bc_403_5_4_smokeproof_enclosures": "high_rise_building and not smokeproof_enclosures",
    "general.bc_1023_12_smokeproof_enclosures": "(high_rise_building or underground_building or aircraft_related_occupancy) "
                                                "and not smokeproof_enclosures",
    "general.bc_907_2_1_group_a_fire_alarm": 'occupancy_group in ["A-1", "A-2", "A-3", "A-4", "A-5", "mixed"] and not '
                                             '(manual_fire_alarm_system and not occupancy_group in ["mixed"])',
    "general.bc_907_2_2_group_b_fire_alarm": f'occupancy_group in ["B", "mixed"] and not {MFA}',
    "general.bc_907_2_4_group_f_fire_alarm": f'occupancy_group in ["F-1", "F-2", "mixed"] and not {MFA}',
    "general.bc_907_2_7_1_group_m_fire_alarm": f'occupancy_group in ["M", "mixed"] and not {MFA}',
    "general.bc_907_2_8_1_group_r1_fire_alarm": f'occupancy_group in ["R-1", "mixed"] and not {MFA}',
    "general.bc_907_2_9_1_group_r2_fire_alarm": f'occupancy_group in ["R-2", "mixed"] and not {MFA}',
    "general.bc_907_2_10_1_storage_fire_alarm": f'occupancy_group in ["S-1", "S-2", "mixed"] and not {MFA}',
    "general.bc_907_2_1_1_mixed_voice_alarm": 'occupancy_group in ["mixed"] and not emergency_voice_alarm_system',
    # NFPA 13R within 903.3.1.2's limits meets 903.2.11.1 too (GOD-94: 903.3.1 lets such a Group R building use it, and
    # 903.2.11.1 names no standard), so the set-aside these three had then reads both systems
    "general.bc_903_2_11_1_stories_without_openings":
        'not (sprinklered_903_3_1_1 or sprinklered_903_3_1_2) and not occupancy_group in ["U"]',
    "general.bc_903_2_11_1_2_openings_on_one_side":
        'not (sprinklered_903_3_1_1 or sprinklered_903_3_1_2) and not occupancy_group in ["U"]',
    "general.bc_903_2_11_1_3_basements": 'not (sprinklered_903_3_1_1 or sprinklered_903_3_1_2) and not occupancy_group in ["U"]',
    "general.bc_903_2_11_3_buildings_55_feet": 'not sprinklered_903_3_1_1 and not occupancy_group in ["U", "F-2"]',
}
GROUPS = [None, "A-2", "B", "E", "F-1", "F-2", "M", "R-1", "R-2", "R-3", "S-1", "U", "mixed"]


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def book():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def test_exactly_these_flags_are_met_as_stated(book):
    """The set-asides that mean "a stated fact meets the requirement" (the decision's list), and no other rule."""
    assert sorted(rid for rid, r in book.items() if "met_when" in r) == sorted(BEFORE)
    assert all(book[rid]["kind"] == "flag" and "check" not in book[rid] for rid in BEFORE)


@pytest.mark.parametrize("rid", sorted(BEFORE))
def test_each_flag_settles_what_it_settled_before_only_said_apart(book, ctx, rid):
    """Over every value of every fact the flag reads (each yes, no or not stated; each group, two or more, or not
    stated): where the old applies_when set it aside, it is not applicable or met as stated; everywhere else the answer
    is the same as before. Met only where its met_when is worked out true: never on a No or a blank."""
    new, allowed = book[rid], ctx.allowed()
    old = {k: v for k, v in new.items() if k != "met_when"} | {"applies_when": BEFORE[rid]}
    assert set_aside_when(new) is not None
    names = sorted(formula.names(BEFORE[rid]) | formula.names(new["met_when"]) | formula.names(new.get("applies_when") or ""))
    yes_no = [n for n in names if n != "occupancy_group"]
    for group in GROUPS if "occupancy_group" in names else [None]:
        for ways in itertools.product((None, True, False), repeat=len(yes_no)):
            values = {n: v for n, v in zip(yes_no, ways) if v is not None} | (
                {"occupancy_group": group} if group else {})
            before, after = outcome(old, values, allowed), outcome(new, values, allowed)
            if before == "not_applicable":
                assert after in ("not_applicable", MET), (rid, values, after)
            else:
                assert after == before, (rid, values, before, after)
            if after == MET:     # met only on what the architect states true for it
                assert formula.evaluate(new["met_when"], values, _kinds(allowed)) is True, (rid, values)


@pytest.mark.parametrize("rid", sorted(BEFORE))
def test_each_has_a_met_example_and_one_that_needs_review(book, ctx, rid):
    expects = [e["expect"] for e in book[rid]["examples"]]
    assert MET in expects and "needs_review" in expects
    for e in book[rid]["examples"]:
        assert outcome(book[rid], e["given"], ctx.allowed()) == e["expect"], (rid, e)


def test_the_outcome_order():
    """applies_when false: not applicable, whatever is stated; met_when true: met (also where whether it applies isn't
    known: "applies and not met" is false whatever that is); a met_when not worked out (blank): the flag's own answer."""
    flag = {"id": "x.a", "kind": "flag", "applies_when": 'occupancy_group in ["R-2"]', "met_when": MFA}
    allowed = {"occupancy_group": {"R-2", "B"}, MFA: "boolean"}
    assert outcome(flag, {"occupancy_group": "B", MFA: True}, allowed) == "not_applicable"
    assert outcome(flag, {"occupancy_group": "R-2", MFA: True}, allowed) == MET
    assert outcome(flag, {MFA: True}, allowed) == MET
    assert outcome(flag, {"occupancy_group": "R-2", MFA: False}, allowed) == "needs_review"
    assert outcome(flag, {"occupancy_group": "R-2"}, allowed) == "needs_review"
    assert outcome(flag, {}, allowed) == "needs_review"
    # a met_when that can't be read is never met
    assert outcome(dict(flag, met_when="nonsense +"), {"occupancy_group": "R-2", MFA: True}, allowed) == "needs_review"
    # with no applies_when, the met_when alone
    alone = {"id": "x.b", "kind": "flag", "met_when": MFA}
    assert outcome(alone, {MFA: True}, allowed) == MET and outcome(alone, {MFA: False}, allowed) == "needs_review"


def test_a_met_when_goes_only_on_a_whole_building_flag_and_reads_only_stated_facts(ctx, book):
    flag = book["general.bc_907_2_9_1_group_r2_fire_alarm"]
    assert _met_when_problems(flag, ctx) == []
    assert _rule_problems(flag, "general", ctx) == []
    # a rule (its check decides it from the model) or a flag with a drafted check: refused
    assert any("only on a flag" in p for p in _met_when_problems(dict(flag, kind="rule", check="dwelling_units > 0"), ctx))
    assert any("only on a flag" in p for p in _met_when_problems(dict(flag, check="dwelling_units > 0"), ctx))
    # a flag for each part: refused
    assert any("for each part" in p for p in _met_when_problems(dict(flag, for_each="space"), ctx))
    # a fact Gordium measures or works out from the model (no stated: true): refused, each named
    for measured in ("assembly_spaces", "stages_or_platforms", "dwelling_units", "stories_above_grade_plane"):
        got = _met_when_problems(dict(flag, met_when=f"{MFA} and {measured}"), ctx)
        assert any(f"'{measured}'" in p and "isn't a fact the architect states" in p for p in got), measured
    # its formula is checked with the others (a measure name alone must be yes/no; unknown names said)
    assert any("unknown measure" in p for p in _rule_problems(dict(flag, met_when="no_such_fact"), "general", ctx))
    # examples: one met and one needing review, so the met_when is exercised
    examples = [e for e in flag["examples"] if e["expect"] != MET]
    assert any("met as stated and needing review" in p
               for p in _rule_problems(dict(flag, examples=examples), "general", ctx))


def test_the_stated_facts_are_only_the_architects_statements(ctx):
    """`stated: true` is on the facts the architect states and Gordium never measures nor works out from the model:
    never one the rooms can set (code_scope.building_measures: assembly spaces, fixed seating, stages, aircraft, special
    egress spaces from the rooms' functions)."""
    from design_checker import code_scope
    assert ctx.stated() == {"manual_fire_alarm_system", "smokeproof_enclosures", "emergency_voice_alarm_system",
                            "sprinklered_903_3_1_1", "sprinklered_903_3_1_2", "sprinklered_903_3_1_3",
                            "standpipe_class_i", "standpipe_class_iii", "occupancy_group", "construction_type",
                            "special_height_area_provisions", "unwalled_covered_areas", "fire_walls",
                            "other_fire_separations"}
    assert code_scope.STATED == ctx.stated()        # the checker's own list of them (each_part._met reads it)
    from_rooms = {"assembly_spaces", "assembly_fixed_seating", *code_scope.ROOM_SHOWS.values()}
    assert not ctx.stated() & from_rooms
    # each worked out from one stated fact alone, which the rooms never set
    functions = [*code_scope.ROOM_SHOWS, code_scope.FIXED_SEATS, *code_scope.ASSEMBLY_FUNCTIONS]
    every_room = {"rooms": [{"id": f"r{n}", "function": f} for n, f in enumerate(functions)]}
    for name in ctx.stated() - {"manual_fire_alarm_system", "smokeproof_enclosures", "emergency_voice_alarm_system"}:
        assert name in code_scope.DERIVED, name
    for system, standpipe in (("nfpa_13", "class_iii"), ("nfpa_13r", "class_i"), ("nfpa_13d", "none")):
        stated = {"occupancy_groups": ["R-2"], "sprinkler_system": system, MFA: True, "smokeproof_enclosures": True,
                  "emergency_voice_alarm_system": True, "standpipe_system": standpipe, "stories_above_grade_plane": 3,
                  "nfpa_13r_heights_within": True}
        assert {k: v for k, v in code_scope.building_measures(stated, every_room).items() if k in ctx.stated()} == \
            {k: v for k, v in code_scope.building_measures(stated).items() if k in ctx.stated()}


def test_each_stated_fact_is_provided_or_a_classification(ctx, tmp_path):
    """A stated fact says which kind it is: provided (a system, a feature, a rating the architect says the building
    has), which can meet a requirement; or a classification (what kind of building it is), which never does. A
    met_when must read a provided fact (the coordinator, 2026-11-30)."""
    from rule_format.rulebook import MEASURES_FILE, stated_problems
    assert stated_problems(PROPOSED) == [] and stated_problems(MEASURES_FILE) == []      # measures.yaml's too
    # the classifications: what kind of building it is (its group, its type of construction: B2, and whether it
    # takes an exception beyond Chapter 5's tables: B3)
    assert ctx.provided() == ctx.stated() - {"occupancy_group", "construction_type", "special_height_area_provisions",
                                                  "unwalled_covered_areas"}
    bad = tmp_path / "p.yaml"
    bad.write_text("a:\n  unit: yes_no\n  stated: true\nb:\n  unit: yes_no\n  fact: provided\n", encoding="utf-8")
    got = stated_problems(bad)
    assert any(p.startswith("a: a stated fact says which kind") for p in got)
    assert any(p.startswith("b: only a stated fact") for p in got)
    flag = {"id": "general.x", "kind": "flag", "met_when": 'occupancy_group in ["R-2"]'}
    assert any("reads no provided fact" in p for p in _met_when_problems(flag, ctx))
    # a provided fact read beside a group that could meet it alone: refused (the skeptic of the coordinator's change)
    either = dict(flag, met_when='manual_fire_alarm_system or occupancy_group in ["R-2"]')
    assert any("holds on a classification alone" in p for p in _met_when_problems(either, ctx))
    narrowed = dict(flag, met_when='manual_fire_alarm_system and not occupancy_group in ["mixed"]')   # 907.2.1's
    assert not any("classification" in p for p in _met_when_problems(narrowed, ctx))


def test_a_drafted_check_never_gives_met(ctx):
    from rule_format.rulebook import _drafted_check_problems
    flag = {"id": "general.x", "kind": "flag", "check": "dwelling_units > 0",
            "examples": [{"given": {}, "expect": "needs_review", "drafted_check": MET}]}
    assert any("drafted_check must be one of" in p for p in _drafted_check_problems(flag, flag["examples"], ctx, run=False))


def test_needed_by_counts_a_met_when():
    """A proposed measure's needed_by names the rules whose met_when reads it too: 1023.12 reads the smokeproof
    enclosures fact only in its met_when, and is listed (a needed_by that didn't read met_when would say it isn't)."""
    from rule_format.rulebook import rulebook_paths, rules_folder
    assert needed_by_problems(PROPOSED, list(rulebook_paths(rules_folder(NY)))) == []
    listed = load(PROPOSED)
    assert "general.bc_1023_12_smokeproof_enclosures" in listed["smokeproof_enclosures"]["needed_by"]
