"""Met (as you stated) for a rule's pass that rests only on the architect's statement (docs/decisions/
2026-11-30_met_as_stated.md, "Passes that rest on a statement alone"; the coordinator's decision, 2026-11-30): a rule
whose check reads only facts the architect states (903.2.x on a stated sprinkler system, 905.3.1 on a stated standpipe
class, 907.2.1.1 and 907.2.3 on a stated voice/alarm system, Table 1020.2's I-2 row) shows its pass as "Met (as you
stated)", quoting the statement; a pass that reads anything measured stays "complies".

The walk: each such rule through the checker's own path (each_part.check_parts), with and without its met_when, over
the facts it reads and its part's measures: every row and the rule's one answer are the same but for a pass, which is
met as stated exactly where the statement can be quoted. No row moves between needs review and settled."""

import itertools
import random

import pytest

from design_checker import code_scope, each_part, existing_work, present
from rule_format import formula, parts
from rule_format.rulebook import MET, REPO, Context, _kinds, _met_when_problems, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
BY_STATEMENT = {
    "general.bc_903_2_1_1_group_a1_sprinklers", "general.bc_903_2_1_2_group_a2_sprinklers",
    "general.bc_903_2_1_3_group_a3_sprinklers", "general.bc_903_2_1_4_group_a4_sprinklers",
    "general.bc_903_2_3_group_e_sprinklers", "general.bc_903_2_4_group_f1_sprinklers",
    "general.bc_903_2_5_1_group_h_sprinklers", "general.bc_903_2_6_group_i_sprinklers",
    "general.bc_903_2_7_group_m_sprinklers", "general.bc_903_2_8_group_r_sprinklers",
    "general.bc_903_2_9_group_s1_sprinklers", "general.bc_905_3_1_class_iii_by_height",
    "general.bc_907_2_1_1_group_a_voice_alarm", "general.bc_907_2_3_group_e_voice_alarm",
    "general.bc_table_1020_2_i2"}
GROUPS = [None, *code_scope.GROUPS, "mixed"]
PER_GROUP = 24                  # facts settings walked per group (all of them where there are fewer), fixed seed


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def book():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def test_exactly_the_rules_whose_check_reads_only_stated_facts_carry_it(book, ctx):
    stated = ctx.stated()
    by_statement = {rid for rid, r in book.items() if r.get("kind") == "rule" and isinstance(r.get("check"), str)
                    and formula.names(r["check"]) <= stated}
    assert by_statement == BY_STATEMENT
    for rid in BY_STATEMENT:
        r = book[rid]
        assert " ".join(r["met_when"].split()) == " ".join(r["check"].split()), rid
    # the format requires it, and refuses it elsewhere
    r = book["general.bc_903_2_8_group_r_sprinklers"]
    assert _met_when_problems(r, ctx) == []
    assert any("give it a met_when" in p for p in _met_when_problems({k: v for k, v in r.items() if k != "met_when"}, ctx))
    assert any("word for word" in p for p in _met_when_problems(dict(r, met_when="sprinklered_903_3_1_1"), ctx))
    mixed = next(x for x in book.values() if x.get("kind") == "rule" and isinstance(x.get("check"), str)
                 and formula.names(x["check"]) - stated and formula.names(x["check"]) & stated)
    assert any("isn't a fact the architect states" in p for p in _met_when_problems(dict(mixed, met_when=mixed["check"]), ctx))


def _settings(rule, kind, rng):
    """Facts settings for the walk: each group (one, two or more, not stated), and with it every fact the rule reads
    yes, no or not stated and each part measure it reads none, small or large (all of them, or PER_GROUP of them)."""
    names = sorted(parts.formula_names(rule))
    own = set(parts.measure_kinds(kind))
    facts = [n for n in names if n not in own and n != "occupancy_group"]
    measures = [n for n in names if n in own]
    every = list(itertools.product(*([[None, True, False]] * len(facts) + [[None, 0, 5000, 20000]] * len(measures))))
    for group in GROUPS:
        for rest in every if len(every) <= PER_GROUP else rng.sample(every, PER_GROUP):
            values = {n: v for n, v in zip(facts, rest[:len(facts)]) if v is not None}
            if group is not None:
                values["occupancy_group"] = group
            yield values, {n: v for n, v in zip(measures, rest[len(facts):]) if v is not None}


@pytest.mark.parametrize("rid", sorted(BY_STATEMENT))
def test_only_a_pass_becomes_met_and_only_with_its_statement(book, ctx, rid):
    rule, allowed = book[rid], ctx.allowed()
    old = {k: v for k, v in rule.items() if k != "met_when"}
    kind = rule["for_each"]
    rng = random.Random(rid)
    moved = 0
    for values, mine in _settings(rule, kind, rng):
        given = {kind: [{"id": "p1", "name": "Part 1", "measures": dict(mine)}]}
        before = each_part.check_parts([old], given, values, allowed)
        after = each_part.check_parts([rule], given, values, allowed)
        rows = list(zip(before["rows"], after["rows"]))
        assert len(before["rows"]) == len(after["rows"]), (rid, values, mine)
        for b, a in rows:
            if b["outcome"] == "pass":
                assert a["outcome"] in ("pass", MET), (rid, values, mine)
                if a["outcome"] == MET:
                    moved += 1
                    assert a["reason"].startswith("Met (as you stated). You stated: "), a["reason"]
                    assert formula.evaluate(rule["met_when"], values, _kinds(allowed)) is True
                else:          # stays a pass only where the statement can't be quoted
                    assert code_scope.stated_words(formula.names(rule["met_when"]), values) == []
            else:
                assert a["outcome"] == b["outcome"], (rid, values, mine, b["outcome"], a["outcome"])
        (rb,), (ra,) = before["results"].values(), after["results"].values()
        assert ra == rb or (rb == "pass" and ra == MET), (rid, values, mine, rb, ra)
        assert [i["status"] for i in after["items"]] == [
            present.MET if i["status"] == present.COMPLIES and r["outcome"] == MET else i["status"]
            for i, (_, r) in zip(before["items"], rows)], (rid, values, mine)
    assert moved > 0, rid                                     # the walk reached a pass


def test_a_met_part_quotes_the_statement_and_has_no_figures(book, ctx):
    rule = book["general.bc_903_2_8_group_r_sprinklers"]
    values = code_scope.building_measures({"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13"})
    got = each_part.check_parts([rule], {"story": [{"id": "l1", "name": "Level 1", "measures": {}}]}, values,
                                ctx.allowed())
    (item,) = got["items"]
    assert item["status"] == present.MET and got["results"]["general.bc_903_2_8_group_r_sprinklers"] == MET
    assert "Met (as you stated). You stated: Occupancy groups = R-2; Sprinkler system = NFPA 13." in item["reason"]
    assert "complies" not in item["reason"].lower() and not item.get("how_far")
    # 905.3.1 on a stated Class III standpipe
    rule = book["general.bc_905_3_1_class_iii_by_height"]
    values = code_scope.building_measures({"occupancy_groups": ["M"], "standpipe_system": "class_iii"})
    (item,) = each_part.check_parts([rule], {"story": [{"id": "l1", "name": "Level 1", "measures": {}}]}, values,
                                    ctx.allowed())["items"]
    assert item["status"] == present.MET and "Standpipe system = Class III" in item["reason"]


def test_a_pass_that_reads_anything_measured_stays_complies(book, ctx):
    """A rule whose check reads a measured figure beside a stated fact: its pass is Gordium's, "complies"."""
    stated = ctx.stated()
    mixed = [r for r in book.values() if r.get("kind") == "rule" and isinstance(r.get("check"), str)
             and formula.names(r["check"]) & stated and formula.names(r["check"]) - stated]
    assert mixed and not any("met_when" in r for r in mixed)


def test_work_on_an_existing_building_still_turns_a_met_pass(book, ctx):
    """The existing-building guard turns a rule's pass to needs review; a pass met as stated is that pass (never left
    settled where it was needs review)."""
    rule = book["general.bc_903_2_8_group_r_sprinklers"]
    assert existing_work._as_pass(present.MET) == "pass" and existing_work._as_pass("fail") == "fail"
    values = code_scope.building_measures({"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13"})
    got = each_part.check_parts([rule], {"story": [{"id": "l1", "name": "Level 1", "measures": {}}]}, values,
                                ctx.allowed())
    law = {"scope": existing_work.SCOPE, "rules": [rule]}
    items = existing_work.apply(law, got["items"], got["rows"], got["results"],
                                {"existing_building_work": True}, lambda *a: {"id": a[0], "status": a[2]}, {})
    turned = [i for i in items if i.get("rule") == rule["id"]]
    assert turned and all(i["status"] == present.REVIEW for i in turned)
    assert got["results"][rule["id"]] == "needs_review" and all(r["outcome"] == "needs_review" for r in got["rows"])
