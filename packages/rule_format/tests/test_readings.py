"""Gordium's readings on the rows they decide (rule_format.readings, GOD-184): which rows, the one wording, and the
also_decides check."""

import copy

import pytest

from rule_format import readings
from rule_format.rulebook import REPO, Context, load, research_entries, rulebook_paths, rules_folder

JURISDICTIONS = sorted({p.parent for p in (REPO / "regulations/jurisdictions").glob("*/*/5_*") if p.is_dir()})


@pytest.mark.parametrize("confirm_with, words", [
    ("the architects", "yours to confirm"),                        # the reader of a pane is the architect
    ("The architects", "yours to confirm"),
    ("the City zoning office", "confirm with the City zoning office"),
    ("the City zoning office (ideally from the BZA's written #3202 resolution)",
     "confirm with the City zoning office (ideally from the BZA's written #3202 resolution)"),
    ("the building department", "confirm with the building department"),
    (None, "yours to confirm"),
])
def test_who_confirms_is_said_as_the_architect_reads_it(confirm_with, words):
    """The coordinator, 2026-12-24: the architect reads the pane, so "confirm with the architects" reads wrong
    there; a reading the architects confirm is "yours to confirm", any other names its party."""
    assert readings.confirm_words(confirm_with) == words
    assert readings.prefix(confirm_with) == f"Gordium's reading · {words}"
    assert readings.prefix(confirm_with, "1006.2.2.6") == f"Gordium's reading (1006.2.2.6) · {words}"


def test_every_confirm_with_in_the_rulebooks_has_its_words():
    """Each party a reading names today is said one of the two ways, never "confirm with the architects"."""
    seen = {f.get("confirm_with") for j in JURISDICTIONS for _, e in research_entries(j)
            for f in e.get("findings") or [] if isinstance(f, dict) and f.get("kind") == "reading"}
    assert seen, "no readings found"
    for who in seen:
        words = readings.confirm_words(who)
        assert words == readings.YOURS or words == f"confirm with {' '.join(who.split())}", who
        assert "the architects" not in words, who


def test_the_line_is_the_answers_first_sentence():
    f = {"confirm_with": "the architects", "answer": "Only where the building is equipped with a 13D system. Table "
         "1006.2.1's note g sends it there."}
    assert readings.reading_line(f) == "Gordium's reading · yours to confirm: Only where the building is equipped " \
                                       "with a 13D system"
    assert readings.first_sentence("No. It is a drafting remark (\"could\", \"if\").") == "No"
    assert readings.first_sentence("One sentence without a stop") == "One sentence without a stop"
    assert readings.first_sentence("Of §325-8A(2). Then more.") == "Of §325-8A(2)"


def _rule(rid, findings=(), answers=(), kind="rule"):
    return {"id": rid, "kind": kind, "findings": list(findings), "answers": list(answers)}


READING = {"id": "r1", "kind": "reading", "question": "Q?", "answer": "Yes. Because.", "confirm_with": "the architects",
           "sources": [{"file": "a.pdf", "page": 3}]}


def test_a_reading_goes_on_its_own_rule_and_each_rule_it_also_decides():
    rules = [_rule("x.a", [dict(READING, also_decides=["x.b"])]), _rule("x.b"), _rule("x.c")]
    got = readings.on_rules(rules, lambda r: "§1")
    assert [g["text"] for g in got["x.a"]] == ["Gordium's reading · yours to confirm: Yes"]
    assert [g["text"] for g in got["x.b"]] == ["Gordium's reading (§1) · yours to confirm: Yes"]
    assert got["x.b"][0]["holder"] == "x.a" and got["x.b"][0]["source"] == {"file": "a.pdf", "page": 3}
    assert "x.c" not in got
    law = dict(READING, id="l1", kind="law")                     # the law's own words: not a reading
    assert readings.on_rules([_rule("x.a", [law])]) == {}


def test_an_answer_outranks_the_reading():
    """An answer that picks the reading shows as the answer, with who; one to the same question that picks anything
    else drops the reading's line (as model_measurement.interpretations.finding does)."""
    picks = {"question": "Q?", "answer": "Yes, we agree.", "answered_by": "Luke Evans", "answered_on": "2026-12-24",
             "reading": "r1"}
    got = readings.on_rules([_rule("x.a", [READING], [picks])])
    assert got["x.a"][0]["kind"] == "answer"
    assert got["x.a"][0]["text"] == "Yes, we agree. (answered by Luke Evans, 2026-12-24)"
    other = dict(picks, reading="r2")
    assert readings.on_rules([_rule("x.a", [READING], [other])]) == {}
    elsewhere = dict(picks, question="Another question?")
    assert readings.on_rules([_rule("x.a", [READING], [elsewhere])])["x.a"][0]["kind"] == "reading"


@pytest.mark.parametrize("also, problem", [
    (["x.zz"], "isn't a rule in this rulebook"),
    (["x.a"], "names its own rule"),
    (["x.f"], "a flag, not a rule"),
    (["x.b", "x.b"], "lists a rule twice"),
    ([], "non-empty list"),
    ("x.b", "non-empty list"),
])
def test_also_decides_names_other_rules_only(also, problem):
    rules = [_rule("x.a", [dict(READING, also_decides=also)]), _rule("x.b"), _rule("x.f", kind="flag")]
    got = readings.also_decides_problems(rules)
    assert any(problem in p for p in got), got
    assert readings.also_decides_problems([_rule("x.a", [dict(READING, also_decides=["x.b"])]), _rule("x.b")]) == []
    law = dict(READING, kind="law", also_decides=["x.b"])
    assert any("only a reading" in p for p in readings.also_decides_problems([_rule("x.a", [law]), _rule("x.b")]))


def test_also_decides_is_refused_outside_a_rule():
    """A definition's or a section label's reading has no rows of its own: also_decides there is refused."""
    from rule_format.rulebook import research_problems
    entry = {"findings": [dict(READING, also_decides=["x.b"], strength="strong")]}
    assert any("only a rule's reading" in p for p in research_problems(entry, Context({}, {}, set(), {})))
    assert not any("only a rule's reading" in p for p in research_problems({**entry, "kind": "rule"}, Context({}, {}, set(), {})))


@pytest.mark.parametrize("jurisdiction", JURISDICTIONS, ids=lambda j: j.name)
def test_every_rule_reading_reaches_its_rules_rows(jurisdiction):
    """Every reading a rule holds is on that rule's rows, and on each rule its also_decides names (none skipped:
    GOD-184 is for every reading, not one rule at a time), unless an answer replaces it."""
    for path in rulebook_paths(rules_folder(jurisdiction)):
        rules = (load(path) or {}).get("rules") or []
        got = readings.on_rules(rules)
        for r in rules:
            for f in r.get("findings") or []:
                if f.get("kind") != "reading" or any(a.get("question") == f.get("question")
                                                     for a in r.get("answers") or []):
                    continue
                for target in [r["id"]] + list(f.get("also_decides") or []):
                    assert (f["id"], r["id"]) in {(g["id"], g["holder"]) for g in got.get(target) or []}, \
                        (path.name, r["id"], f["id"], target)


def test_the_13d_reading_also_decides_table_1017_2s_row():
    """The audit (GOD-184): of the rules' readings, only 1006.2.2.6's settles another rule's result: a sprinklered
    (NFPA 13) R-3 takes Table 1017.2's 250 ft, not 1006.2.2.6's 125 ft. Every other reading settles its own rule."""
    state = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    rules = [r for p in rulebook_paths(rules_folder(state)) for r in (load(p) or {}).get("rules") or []]
    found = {(r["id"], f["id"]): f.get("also_decides") for r in rules for f in r.get("findings") or []
             if f.get("kind") == "reading"}
    assert found[("general.bc_1006_2_2_6_r3_r4_nfpa_13d", "nfpa_13d_installed")] == \
        ["general.bc_table_1017_2_a_e_f1_m_r_s1"]
    linked = {k for j in JURISDICTIONS for p in rulebook_paths(rules_folder(j)) for r in (load(p) or {}).get("rules") or []
              for f in r.get("findings") or [] if f.get("also_decides") for k in [(r["id"], f["id"])]}
    assert linked == {("general.bc_1006_2_2_6_r3_r4_nfpa_13d", "nfpa_13d_installed")}
    got = readings.on_rules(rules, lambda r: "1006.2.2.6")
    assert [g["text"] for g in got["general.bc_table_1017_2_a_e_f1_m_r_s1"]] == [
        "Gordium's reading (1006.2.2.6) · yours to confirm: Only where the building is equipped with a 13D system"]
    rules = copy.deepcopy(rules)                                 # revert the link: the row says nothing of it
    for r in rules:
        for f in r.get("findings") or []:
            f.pop("also_decides", None)
    assert "general.bc_table_1017_2_a_e_f1_m_r_s1" not in readings.on_rules(rules)
