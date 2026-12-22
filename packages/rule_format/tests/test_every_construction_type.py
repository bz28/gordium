"""GOD-92 (the read-everything plan's A1): a rule that reads the building's construction type, left blank, is tried
under every type 602 allows and passes only where it passes under each one. "Mixed" (portions of different types,
503.1's fire walls or 510's special provisions) is ruled out only by the architect's stated No to both, never by a
blank, and every rule sends "mixed" to review, so without both Nos the proof never passes.

Walked over every rule that reads the construction type, each of its own worked examples (the rule's story counts,
heights, areas and sprinkler facts, each a real cell of its table) with the type taken out, under each state of the
two statements, against an oracle written from the law: pass only if the rule, given each type stated in turn, passes
under every one the statements leave possible."""

import itertools

import pytest

from rule_format import parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
TYPES = ("IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB")   # 602.2 to 602.5
STATED = (None, False, True)


@pytest.fixture(scope="module")
def allowed():
    return Context.for_jurisdiction(NY, use_cache=False).allowed()


TYPED_RULES = [r for r in load(RULEBOOK)["rules"] if r.get("kind") == "rule" and r.get("for_each")
               and "construction_type" in parts.formula_names(r)]


@pytest.fixture(scope="module")
def typed_rules():
    return TYPED_RULES


def _outcomes(rule, ex, given, allowed):
    return [row["outcome"] for row in parts.rows(rule, ex["parts"], given, allowed)]


def _law(rule, ex, given, allowed, fire_walls, special):
    """Pass on a row only where it passes with each type the statements leave possible stated in turn ("mixed"
    possible unless both are stated No: 503.1, 510)."""
    possible = TYPES if (fire_walls is False and special is False) else TYPES + ("mixed",)
    each = [_outcomes(rule, ex, {**given, "construction_type": t}, allowed) for t in possible]
    return [all(o[i] == "pass" for o in each) for i in range(len(each[0]))]


def test_the_construction_types_tried_are_the_ones_602_lists(allowed):
    assert set(allowed["construction_type"]) == set(TYPES) | {"mixed"}


def test_the_walk_covers_every_rule_that_reads_the_type():
    # Tables 504.3, 504.4, 506.2 and 601's rows; a rulebook read wrong would leave the walk below with nothing to walk
    assert len(TYPED_RULES) >= 100
    for table in ("504_3", "504_4", "506_2", "601"):
        assert any(r["id"].startswith(f"general.bc_table_{table}_") for r in TYPED_RULES), table


# One test per rule, so the walk (about 1.6 s a rule) spreads over CI's workers and no one test runs long
# (conftest.py's TOO_SLOW); test_mixed_is_ruled_out_only_by_both_statements_no proves it both ways (a pass, a review).
@pytest.mark.parametrize("rule", TYPED_RULES, ids=[r["id"] for r in TYPED_RULES])
def test_a_blank_type_passes_only_where_every_possible_type_passes(rule, allowed):
    wrong = []
    for ex in rule.get("examples") or []:
        if not isinstance(ex.get("parts"), dict):
            continue
        base = {k: v for k, v in (ex.get("given") or {}).items()
                if k not in ("construction_type", "fire_walls", "special_height_area_provisions")}
        for fw, sp in itertools.product(STATED, STATED):
            given = {**base, **{k: v for k, v in (("fire_walls", fw), ("special_height_area_provisions", sp))
                                if v is not None}}
            got = _outcomes(rule, ex, given, allowed)
            law = _law(rule, ex, given, allowed, fw, sp)
            for o, may in zip(got, law):
                if (o == "pass") != may:
                    wrong.append((ex.get("note", "")[:60], fw, sp, o, may))
    assert not wrong, wrong[:10]


def test_mixed_is_ruled_out_only_by_both_statements_no(typed_rules, allowed):
    # a two-story Group R-2 building sprinklered with NFPA 13 throughout: Table 504.4 allows it under every type
    # (Type VB's S cell, 3 stories, the least)
    rule = next(r for r in typed_rules if r["id"] == "general.bc_table_504_4_r2")
    ex = {"parts": {"story": [{"id": "p1", "name": "Level 1", "measures": {}}]}}
    base = {"occupancy_group": "R-2", "sprinklered_903_3_1_1": True, "sprinklered_903_3_1_2": False,
            "sprinklered_903_3_1_3": False, "nfpa_13r_stated": False, "stories_above_grade_plane": 2}
    for t in TYPES:
        assert _outcomes(rule, ex, {**base, "construction_type": t, "special_height_area_provisions": False},
                         allowed) == ["pass"], t
    for fw, sp in itertools.product(STATED, STATED):
        given = {**base, **{k: v for k, v in (("fire_walls", fw), ("special_height_area_provisions", sp))
                            if v is not None}}
        got = _outcomes(rule, ex, given, allowed)
        assert (got == ["pass"]) == (fw is False and sp is False), (fw, sp, got)
    over = {**base, "stories_above_grade_plane": 4, "fire_walls": False, "special_height_area_provisions": False}
    assert _outcomes(rule, ex, over, allowed) == ["needs_review"]      # 4 stories: Type VB's 3 fails, VA's 4 passes


def test_the_pass_says_why():
    rule = {"id": "x", "kind": "rule", "for_each": "story", "check": 'construction_type in ["IA", "IB", "IIA", '
            '"IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB"]',
            "review_when": [{"when": 'construction_type in ["mixed"]', "reason": "mixed"}]}
    allowed = {"construction_type": set(TYPES) | {"mixed"}, "fire_walls": "boolean",
               "special_height_area_provisions": "boolean"}
    values = {"fire_walls": False, "special_height_area_provisions": False}
    why = parts.passes_whatever(rule, values, allowed)
    assert why and "IA" in why and "VB" in why and "mixed" not in why and "503.1" in why
    assert why.startswith("complies whatever the building's construction type")   # the panel's word (round 3)
    assert parts.passes_whatever(rule, {**values, "fire_walls": None}, allowed) is None
    assert parts.passes_whatever(rule, {**values, "construction_type": "VB"}, allowed) is None   # stated: no proof
    assert parts.passes_whatever(rule, values, {**allowed, "construction_type": "text"}) is None  # no listed values
    # review round 2: a rule passing as "mixed" too, the statements blank, never claims them
    loose = {"id": "y", "kind": "rule", "for_each": "story", "check": 'construction_type in ["IA"] or 1 > 0'}
    why = parts.passes_whatever(loose, {}, allowed)
    assert why and "stated to have no fire wall" not in why and "as more than one type" in why
    assert "mixed" not in why


def test_under_an_open_questions_readings_each_reading_is_tried_under_every_type():
    # Table 506.2's story area is read two ways (question 3: inside the exterior walls or to their outer faces):
    # the proof runs under each reading, and passes only where every reading passes under every type
    rule = {"id": "x", "kind": "rule", "for_each": "story", "when_none": "not_applicable",
            "check": 'construction_type in ["IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", '
                     '"VA", "VB"] and story_building_area <= (7000 if construction_type in ["VB"] else 12000)',
            "review_when": [{"when": 'construction_type in ["mixed"]', "reason": "mixed"}]}
    allowed = {"construction_type": set(TYPES) | {"mixed"}}
    stated = {"fire_walls": False, "special_height_area_provisions": False}

    def story(inside, outer):
        return {"story": [{"id": "p1", "name": "Level 1", "readings": {"story_building_area": [
            {"named": {"question 3": "inside"}, "value": inside}, {"named": {"question 3": "outer"}, "value": outer}]}}]}

    [row] = parts.rows(rule, story(6800, 6950), stated, allowed)
    assert row["outcome"] == "pass" and "602" in row["reason"]
    [row] = parts.rows(rule, story(6800, 7100), stated, allowed)          # Type VB under the outer reading: over
    assert row["outcome"] == "needs_review"
    [row] = parts.rows(rule, story(6800, 6950), {"fire_walls": False}, allowed)   # "mixed" not ruled out
    assert row["outcome"] == "needs_review"


def test_a_type_stated_but_unread_never_rules_mixed_out():
    # review round 4: code_scope drops a type it can't read ("3B / 5B"); it may be more than one type (PR #582's
    # review round 13 sets the fire walls No aside beside it), so "mixed" stays tried and the proof never passes
    from design_checker import code_scope
    values = code_scope.building_measures({"occupancy_groups": ["R-2"], "construction_type": "3B / 5B",
                                           "fire_walls": False, "special_height_area_provisions": False})
    assert "construction_type" not in values and "fire_walls" not in values
    rule = {"id": "x", "kind": "rule", "for_each": "story", "check": f"construction_type in {list(TYPES)}",
            "review_when": [{"when": 'construction_type in ["mixed"]', "reason": "mixed"}]}
    allowed = {"construction_type": set(TYPES) | {"mixed"}, "fire_walls": "boolean",
               "special_height_area_provisions": "boolean"}
    assert parts.passes_whatever(rule, values, allowed) is None


def test_a_blank_type_is_never_kinder_than_a_stated_one(typed_rules, allowed):
    # review round 5: a pass proved under every type is met as stated wherever any one type would be
    # (docs/decisions/2026-11-30_met_as_stated.md point 2), quoting the Nos that ruled "mixed" out
    from design_checker import each_part
    from rule_format.rulebook import MET
    checked = 0
    for rule in typed_rules:
        for ex in rule.get("examples") or []:
            if not isinstance(ex.get("parts"), dict):
                continue
            base = {k: v for k, v in (ex.get("given") or {}).items() if k != "construction_type"}
            base.update(fire_walls=False, special_height_area_provisions=False)
            for i, row in enumerate(parts.rows(rule, ex["parts"], base, allowed)):
                if row["outcome"] != "pass":
                    continue
                each_part._met(rule, row, base, allowed)
                met = False
                for t in TYPES:
                    one = parts.rows(rule, ex["parts"], {**base, "construction_type": t}, allowed)[i]
                    each_part._met(rule, one, {**base, "construction_type": t}, allowed)
                    met |= one["outcome"] == MET
                assert (row["outcome"] == MET) == met, (rule["id"], row)
                if met:
                    assert "Fire walls = No" in row["reason"] and "Special height and area provisions = No" in row["reason"]
                    assert "It holds whatever the building's construction type, which isn't given as one of 602's"                         in row["reason"]                                 # the proof's words kept (review round 6)
                    checked += 1
    assert checked


@pytest.mark.parametrize("block", [{"fire_walls": "maybe", "special_height_area_provisions": "dunno"},
                                   {"fire_walls": None, "special_height_area_provisions": None},
                                   {"special_height_area_provisions": "dunno"}])
def test_a_no_in_the_values_never_outranks_the_blocks_answer(allowed, block):
    # review round 5: the state-law path sends the facts in the check's values too; the block's unread answer wins,
    # so the values' No never rules a type out
    from design_checker import code_scope, egress
    from rule_format.rulebook import load
    sent = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13", "stories_above_grade_plane": 2,
            "fire_walls": False, "special_height_area_provisions": False}
    got, kinds = egress._law_values({"scope": code_scope.BUILDING}, sent, allowed, block, None, None)
    assert not any(got.get(k) is False for k in block)
    rule = next(r for r in load(RULEBOOK)["rules"] if r["id"] == "general.bc_table_504_4_r2")
    assert parts.passes_whatever(rule, got, kinds) is None
