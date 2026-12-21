"""Met (as you stated) for a rule's pass that rests only on the architect's statement (docs/decisions/
2026-11-30_met_as_stated.md, "Passes that rest on a statement alone"; the coordinator's decision, 2026-11-30): a part's
pass whose rule's check holds on the stated facts alone (903.2.x on a stated sprinkler system, 905.3.1 on a stated
standpipe class, 907.2.1.1 and 907.2.3 on a stated voice/alarm system, Table 1020.2's rows on a stated NFPA 13 system
with the corridor's rating not measured...) shows as "Met (as you stated)", quoting the statement; a pass that needs
anything measured stays "complies".

The walk: every rule whose check reads a stated fact, through the checker's own path (each_part.check_parts), with
and without the stated facts' list (code_scope.STATED), over the facts it reads and its part's measures: every row and
the rule's one answer are the same but for a pass, which is met as stated exactly where the check holds on the stated
facts alone, doesn't hold without the provided ones (a system, a feature, a rating: the model and the classifications
alone don't settle it), and the statement is quoted. No row moves between needs review and settled."""

import itertools
import random

import pytest

from design_checker import code_scope, each_part, existing_work, present
from rule_format import formula, parts
from rule_format.rulebook import MET, REPO, Context, _kinds, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
GROUPS = [None, *code_scope.GROUPS, "mixed"]


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def book():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def _reading_stated(book):
    """Every rule (Gordium decides it) whose check reads a stated fact: the walk's rules."""
    return sorted(rid for rid, r in book.items() if r.get("kind") == "rule" and isinstance(r.get("check"), str)
                  and formula.names(r["check"]) & code_scope.STATED)


def test_the_walk_covers_every_rule_whose_check_reads_a_stated_fact(book):
    rids = _reading_stated(book)
    assert len(rids) >= 15 and all(parts.is_part_rule(book[r]) for r in rids)      # each a rule for each part
    assert {"general.bc_903_2_8_group_r_sprinklers", "general.bc_905_3_1_class_iii_by_height",
            "general.bc_907_2_1_1_group_a_voice_alarm", "general.bc_907_2_3_group_e_voice_alarm",
            "general.bc_table_1020_2_i2", "general.bc_table_1020_2_i4"} <= set(rids)


MAX_NAMES = 12                  # facts and measures one rule's walk may vary: more is refused, never walked
SETTINGS = 3 ** 4               # settings walked per group at most: every one where there are fewer, else drawn


def _names(rule) -> list[str]:
    """What the walk varies: the names the rule's applies_when and check read (whether it applies, and its pass).
    Its review_when facts are left unknown (a row they would decide needs review, before and after alike)."""
    return sorted(set().union(*(formula.names(rule[k]) for k in ("applies_when", "check")
                                if isinstance(rule.get(k), str))))


def _settings(rule, kind, rng):
    """Facts settings for the walk, streamed (never a list of them): each group (one, two or more, not stated), and
    with it every fact the rule reads yes, no or not stated and each part measure it reads none, small or large: all
    of them where there are at most SETTINGS, else SETTINGS drawn one by one with a fixed seed."""
    names = _names(rule)
    own = set(parts.measure_kinds(kind))
    facts = [n for n in names if n not in own and n != "occupancy_group"]
    measures = [n for n in names if n in own]
    assert len(facts) + len(measures) <= MAX_NAMES, (rule["id"], "too many names to walk", facts, measures)
    mkinds = parts.measure_kinds(kind)
    choices = [[None, True, False]] * len(facts) + [
        [None, True, False] if mkinds.get(m) == "boolean" else [None, 0, 5000, 20000] for m in measures]
    count = 1
    for c in choices:
        count *= len(c)

    def split(rest):
        values = {n: v for n, v in zip(facts, rest[:len(facts)]) if v is not None}
        return values, {n: v for n, v in zip(measures, rest[len(facts):]) if v is not None}
    for group in GROUPS:
        rests = itertools.product(*choices) if count <= SETTINGS else             (tuple(rng.choice(c) for c in choices) for _ in range(SETTINGS))
        for rest in rests:
            values, mine = split(rest)
            if group is not None:
                values["occupancy_group"] = group
            yield values, mine


def _holds(check, values, kinds) -> bool:
    """Whether the check is worked out true on these values alone (three-valued: unknowns can't change it)."""
    try:
        return formula.evaluate(check, values, kinds) is True
    except (formula.MissingMeasure, formula.EvaluationError, formula.FormulaError, ArithmeticError):
        return False


# rules the walk must see met at least once (a walk that never reaches a met pass would prove nothing for them).
# Not 905.3.1: its review_when reads facts the walk leaves unknown, so it never passes there; its met is pinned by
# test_a_met_part_quotes_the_statement_and_has_no_figures
MOVES = {"general.bc_903_2_8_group_r_sprinklers", "general.bc_907_2_1_1_group_a_voice_alarm",
         "general.bc_table_1020_2_i2", "general.bc_table_1020_2_i4"}


RULES = _reading_stated({r["id"]: r for r in load(RULEBOOK)["rules"]})


@pytest.mark.parametrize("rid", RULES)
def test_only_a_pass_becomes_met_and_only_on_the_statement_alone(book, ctx, rid, monkeypatch):
    rule, allowed = book[rid], ctx.allowed()
    kind = rule["for_each"]
    kinds = _kinds(allowed, parts.measure_kinds(kind))
    rng = random.Random(rid)
    moved = 0
    for values, mine in _settings(rule, kind, rng):
        given = {kind: [{"id": "p1", "name": "Part 1", "measures": dict(mine)}]}
        monkeypatch.setattr(code_scope, "STATED", frozenset())         # before: no fact counts as stated
        before = each_part.check_parts([rule], given, values, allowed)
        monkeypatch.undo()
        after = each_part.check_parts([rule], given, values, allowed)
        rows = list(zip(before["rows"], after["rows"]))
        assert len(before["rows"]) == len(after["rows"]), (rid, values, mine)
        for b, a in rows:
            if b["outcome"] == "pass":
                assert a["outcome"] in ("pass", MET), (rid, values, mine)
                if a["outcome"] == MET:
                    moved += 1
                    assert a["reason"].startswith("Met (as you stated). You stated: "), a["reason"]
                    alone = {k: v for k, v in values.items() if k in code_scope.STATED}
                    assert formula.evaluate(rule["check"], alone, kinds) is True, (rid, values, mine)
                    measured = {**{k: v for k, v in values.items() if k not in code_scope.PROVIDED}, **b["values"]}
                    assert _holds(rule["check"], measured, kinds) is False, (rid, values, mine)   # never the model's
                else:          # stays a pass where the stated facts alone don't settle it, or the model does too
                    alone = {k: v for k, v in values.items() if k in code_scope.STATED}
                    measured = {**{k: v for k, v in values.items() if k not in code_scope.PROVIDED}, **b["values"]}
                    assert not _holds(rule["check"], alone, kinds) or _holds(rule["check"], measured, kinds) or \
                        code_scope.stated_words(formula.names(rule["check"]), values) == [], (rid, values, mine)
            else:
                assert a["outcome"] == b["outcome"], (rid, values, mine, b["outcome"], a["outcome"])
        (rb,), (ra,) = before["results"].values(), after["results"].values()
        assert ra == rb or (rb == "pass" and ra == MET), (rid, values, mine, rb, ra)
        assert [i["status"] for i in after["items"]] == [
            present.MET if i["status"] == present.COMPLIES and r["outcome"] == MET else i["status"]
            for i, (_, r) in zip(before["items"], rows)], (rid, values, mine)
    assert moved > 0 or rid not in MOVES, rid                 # the walk reached a met pass where one is expected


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


def test_a_pass_is_met_only_where_the_statement_alone_settles_it(book, ctx):
    """Table 1020.2's I-4 row (a 0-hour corridor with NFPA 13, else 1 hour): with NFPA 13 stated and the corridor's
    rating not measured, the pass rests on the statement alone, met as stated, as the I-2 row's (review round 1);
    with no sprinkler system and a measured 1-hour rating, Gordium's own pass, "complies"."""
    rule = book["general.bc_table_1020_2_i4"]
    corridor = lambda measures: {"corridor": [{"id": "c1", "name": "Corridor 1", "measures": measures}]}

    def status(building, measures):
        got = each_part.check_parts([rule], corridor(measures), code_scope.building_measures(building), ctx.allowed())
        return [i["status"] for i in got["items"]]
    assert status({"occupancy_groups": ["I-4"], "sprinkler_system": "nfpa_13"}, {}) == [present.MET]
    assert status({"occupancy_groups": ["I-4"], "sprinkler_system": "none"}, {"corridor_fire_rating_hours": 1}) == \
        [present.COMPLIES]
    # NFPA 13 stated and a measured 1-hour rating: the model proves it on its own, "complies" (review round 2)
    assert status({"occupancy_groups": ["I-4"], "sprinkler_system": "nfpa_13"}, {"corridor_fire_rating_hours": 1}) == \
        [present.COMPLIES]
    # a 13R system's pass quotes the limits it counts within (review round 1)
    r8 = book["general.bc_903_2_8_group_r_sprinklers"]
    b = code_scope.building_measures({"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r",
                                      "stories_above_grade_plane": 3, "nfpa_13r_heights_within": True})
    (item,) = each_part.check_parts([r8], {"story": [{"id": "l1", "name": "Level 1", "measures": {}}]}, b,
                                    ctx.allowed())["items"]
    assert item["status"] == present.MET
    assert ("You stated: Occupancy groups = R-2; Sprinkler system = NFPA 13R; Stories above grade plane = 3; "
            "13R heights within limits = Yes.") in item["reason"], item["reason"]


def test_a_pass_a_classification_settles_stays_complies(book, ctx):
    """1010.2.8 asks panic or fire exit hardware only in Groups A, E and H: a door of a building stated Group R-2 is
    settled on its group, a classification (what kind of building it is), which decides whether the rule reaches it and
    never meets it: it doesn't apply (since the results correctness audit, 2026-12-21; it read "complies" before),
    never "Met (as you stated)" (the coordinator, 2026-11-30)."""
    rule = book["general.bc_1010_2_8_panic_hardware"]
    kind = rule["for_each"]
    for groups in (["R-2"], ["B"], ["R-1"]):
        values = code_scope.building_measures({"occupancy_groups": groups, "sprinkler_system": "nfpa_13"})
        got = each_part.check_parts([rule], {kind: [{"id": "d1", "name": "Door 1", "measures": {}}]}, values,
                                    ctx.allowed())
        # results correctness (2026-12-21, GOD-103): the rule doesn't reach a door of another group, so it is set
        # aside (doesn't apply), never a pass, and never "Met (as you stated)"
        assert got["results"][rule["id"]] == "not_applicable", groups
        assert all(i["status"] == present.NOT_APPLICABLE for i in got["items"]), groups   # (none listed, or set aside)
        assert all("Met (as you stated)" not in (i.get("reason") or "") for i in got["items"]), groups
    # the fact registry: occupancy_group is a classification; the systems are provided
    assert "occupancy_group" in code_scope.STATED and "occupancy_group" not in code_scope.PROVIDED
    assert {"sprinklered_903_3_1_1", "standpipe_class_iii", "emergency_voice_alarm_system"} <= code_scope.PROVIDED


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
