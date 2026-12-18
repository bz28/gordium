"""Chapters 5 and 6's B5: the Chapter 7 flags whose own words name a type of construction read the stated type
(docs/decisions/2026-12-15_ny_building_chapters_5_6.md). A type the section doesn't cover sets the flag aside; its own
types, more than one type, or none stated keep it a person's check. Never a pass."""
import pytest

from rule_format import parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
TYPES = ("IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB")
FLAGS = {"general.bc_705_2_1_type_i_ii_projections": {"IA", "IB", "IIA", "IIB"},
         "general.bc_705_2_2_type_iii_iv_v_projections": {"IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB"},
         "general.bc_705_7_1_type_iii_floor_assemblies": {"IIIA", "IIIB"}}


@pytest.fixture(scope="module")
def rules():
    return {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general/chapter_07.yaml")["rules"]}


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


def _outcome(rule, given, ctx):
    from rule_format.rulebook import _outcome as outcome
    return outcome(rule, given, ctx.allowed())


@pytest.mark.parametrize("rid", sorted(FLAGS))
def test_each_flag_applies_only_for_its_own_types(rid, rules, ctx):
    rule = rules[rid]
    assert rule["kind"] == "flag"
    for kind in TYPES:
        want = "needs_review" if kind in FLAGS[rid] else "not_applicable"
        assert _outcome(rule, {"construction_type": kind}, ctx) == want, (rid, kind)
    assert _outcome(rule, {"construction_type": "mixed"}, ctx) == "needs_review"      # some portion may be
    assert _outcome(rule, {}, ctx) == "needs_review"                                    # not stated


def test_no_note_says_the_type_is_read_by_no_rule():
    """B3 to B5 read the type, so no rule's notes may still say no rule reads it."""
    for path in (NY / "5_building_code_rules/drafted/general").glob("*.yaml"):
        assert "no rule reads it yet" not in path.read_text(encoding="utf-8"), path.name


def test_a_flag_set_aside_by_the_type_says_the_type_in_the_architects_words():
    from design_checker import set_aside
    from rule_format.rulebook import _kinds
    ctx = Context.for_jurisdiction(NY)
    when = 'construction_type in ["IA", "IB", "IIA", "IIB", "mixed"]'
    values = {"construction_type": "VB", set_aside.GIVEN: {"construction_type": "VB"}}
    got = set_aside.words(when, values, _kinds(ctx.allowed()))
    assert got and "Construction type: Type VB" in got, got


def test_a_flag_needing_review_with_a_type_stated_never_says_none_is_stated():
    """Review round 1: a flag that needs review shows its first needs-review example's note; with a type stated, it
    never says "No type of construction stated"."""
    from design_checker import egress
    found = egress.laws("regulations/jurisdictions/new_york/ithaca_city")
    law = next(x for x in found["laws"] if x["key"].endswith("new_york_state_building"))
    by_id = {r["id"]: (n, r) for n, r in enumerate(law["rules"], 1) if isinstance(r, dict)}
    for rid, kind in (("general.bc_705_2_1_type_i_ii_projections", "IIB"),
                      ("general.bc_705_2_2_type_iii_iv_v_projections", "VB"),
                      ("general.bc_705_7_1_type_iii_floor_assemblies", "IIIB")):
        n, rule = by_id[rid]
        item = egress._flag_item(law, rule, f"k{n}", {"construction_type": kind}, {}, {})
        assert item["status"] != "complies" and "No type of construction stated" not in item["reason"], (rid, item["reason"])
