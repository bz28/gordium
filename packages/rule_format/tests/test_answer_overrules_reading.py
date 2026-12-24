"""An answer that overrules Gordium's reading (GOD-198). Plain code, no AI.

A rule's formula is written to Gordium's reading. When the architects or the City answer the reading's question and
the answer doesn't pick that very reading (`reading: <the finding's id>`), the formula may now be wrong: every row
the reading decides needs review, its reason the answer and the reading, never the formula's pass (principle 4).
"""

import copy
import dataclasses
import datetime

import pytest

from rule_format import parts, readings
from rule_format.rulebook import REPO, Context, _rule_problems, load, outcome

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
TABLE = "general.bc_table_1017_2_a_e_f1_m_r_s1"
R13D = "general.bc_1006_2_2_6_r3_r4_nfpa_13d"

READING = {"id": "flat_roof", "question": "Is a low-slope roof flat?", "kind": "reading",
           "answer": "A roof under 2 in 12 is measured as flat, to its top. More words.", "sources": [],
           "confirm_with": "the City zoning office"}
RULE = {"id": "r.height", "kind": "rule", "applies_when": "stories >= 1", "check": "height_of_building <= 35",
        "findings": [READING]}
ALLOWED = {"stories": "number", "height_of_building": "number"}     # their kinds, as a proposed measure's
PASS, FAIL, NA = ({"stories": 2, "height_of_building": 30}, {"stories": 2, "height_of_building": 40},
                  {"stories": 0, "height_of_building": 30})


def _answer(**more) -> dict:
    return {"question": READING["question"], "answer": "No: measure it as pitched.", "answered_by": "jane_doe",
            "answered_on": "2026-12-24", **more}


def test_the_rule_without_an_answer_keeps_its_formulas_results():
    assert [outcome(RULE, v, ALLOWED) for v in (PASS, FAIL, NA)] == ["pass", "fail", "not_applicable"]
    assert readings.overruled(RULE) is None


@pytest.mark.parametrize("answer", [
    _answer(),                                    # no `reading`: code can't tell it agrees, so it overrules
    _answer(reading="pitched_roof"),              # picks another reading
])
def test_an_answer_that_does_not_pick_the_reading_puts_every_result_in_review(answer):
    """The pin (GOD-198): a pass on the reading is never taken once an answer overrules it, and neither is a fail or
    a not applicable (the reading can be what sets a rule aside)."""
    rule = {**RULE, "answers": [answer]}
    assert [outcome(rule, v, ALLOWED) for v in (PASS, FAIL, NA)] == ["needs_review"] * 3


def test_an_answer_that_picks_the_reading_keeps_the_formulas_results():
    rule = {**RULE, "answers": [_answer(reading="flat_roof")]}
    assert [outcome(rule, v, ALLOWED) for v in (PASS, FAIL, NA)] == ["pass", "fail", "not_applicable"]
    assert readings.overruled(rule) is None


def test_an_answer_to_another_question_changes_nothing():
    rule = {**RULE, "answers": [_answer(question="Something else?")]}
    assert outcome(rule, PASS, ALLOWED) == "pass"


def test_a_reading_with_no_id_is_overruled_by_any_answer():
    """A reading without an id can't be picked, so no answer can say it agrees."""
    rule = {**RULE, "findings": [{k: v for k, v in READING.items() if k != "id"}], "answers": [_answer(reading="x")]}
    assert outcome(rule, PASS, ALLOWED) == "needs_review"


def test_the_reason_names_the_answer_and_the_reading_never_the_formulas_result():
    why = readings.overruled({**RULE, "answers": [_answer()]})
    assert why == ("jane_doe answered the question Gordium's reading settles, on 2026-12-24: \"No: "
                   "measure it as pitched.\" Gordium's rule is still written to its reading (\"A roof under 2 in 12 "
                   "is measured as flat, to its top\"), so its result isn't taken until Gordium's rule is updated to "
                   "the answer.")
    assert "redrawn" not in why and "pass" not in why.lower() and "complies" not in why.lower()


@pytest.mark.parametrize("bad", [5, None, "x", [5], [{"question": 5}]])
def test_malformed_answers_never_crash(bad):
    assert outcome({**RULE, "answers": bad}, PASS, ALLOWED) in ("pass", "needs_review")


# ---- the real rulebook: each part's rows, and another rule's rows (also_decides) -----------------------------------

@pytest.fixture(scope="module")
def book():
    return {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]}


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


def _with_answer(rule: dict, **more) -> dict:
    rule = copy.deepcopy(rule)
    f = next(x for x in rule["findings"] if x.get("id") == "nfpa_13d_installed")
    rule["answers"] = [{"question": f["question"], "answer": "No: the 125 ft holds in every Group R-3.",
                        "answered_by": "jane_doe", "answered_on": "2026-12-24", **more}]
    return rule


def _story_rows(rule, ctx, group="R-3", system="nfpa_13d", travel=100.0):
    values = {"occupancy_group": group, "sprinklered_903_3_1_3": system == "nfpa_13d",
              "sprinklered_903_3_1_1": system == "nfpa_13", "assembly_fixed_seating": False,
              "special_egress_spaces": False}
    story = {"id": "L1", "measures": {"egress_travel_distance": travel, "story_assembly_seating_possible": False}}
    return parts.rows(rule, {"story": [story]}, values, ctx.allowed())


def test_each_part_row_of_the_readings_own_rule_needs_review_with_the_answer(book, ctx):
    """1006.2.2.6's own rows (an R-3 with 13D, 100 ft: passes on the formula) need review once the answer overrules
    the reading, the "none" row too, with nothing left from the formula that would settle it."""
    assert {r["outcome"] for r in _story_rows(book[R13D], ctx)} == {"pass"}
    rule = _with_answer(book[R13D])
    for got in (_story_rows(rule, ctx), parts.rows(rule, {"story": []}, {"occupancy_group": "R-3"}, ctx.allowed())):
        assert got and all(r["outcome"] == "needs_review" and r["overruled"] for r in got)
        assert all("\"No: the 125 ft holds in every Group R-3.\"" in r["reason"] for r in got)
        assert not any(k in r for r in got for k in ("bound_facts", parts.WAITS_ON, "confirm"))
    # an answer that picks the reading keeps the formula's pass
    assert {r["outcome"] for r in _story_rows(_with_answer(book[R13D], reading="nfpa_13d_installed"), ctx)} == {"pass"}


def test_the_readings_on_other_rules_are_overruled_where_their_when_holds(book, ctx):
    """1006.2.2.6's reading also decides Table 1017.2's row where an R-3 or R-4 has no 13D system: overruled there,
    never on a store's row (its `when` is False there), and the section is named."""
    rules = [book[TABLE], _with_answer(book[R13D])]
    got = readings.overruled_on(rules, lambda r: "1006.2.2.6")
    (entry,) = got[TABLE]
    assert entry["why"].startswith("jane_doe answered the question Gordium's reading (1006.2.2.6) "
                                   "settles, on 2026-12-24")
    kinds = ctx.kinds() | {k: frozenset(v) if not isinstance(v, str) else v for k, v in ctx.allowed().items()}
    r3 = {"occupancy_group": "R-3", "sprinklered_903_3_1_3": False}
    assert readings.overrules(got[TABLE], r3, kinds) == entry["why"]
    assert readings.overrules(got[TABLE], {"occupancy_group": "M", "sprinklered_903_3_1_3": False}, kinds) is None
    assert readings.overrules(got[TABLE], {"occupancy_group": "R-3", "sprinklered_903_3_1_3": True}, kinds) is None
    assert readings.overrules(got[TABLE], None, kinds) == entry["why"]            # no values: never missed
    # an answer that picks the reading overrules nothing
    assert readings.overruled_on([book[TABLE], _with_answer(book[R13D], reading="nfpa_13d_installed")]) == {}


def test_an_answer_never_makes_the_rules_worked_examples_fail(book, ctx):
    """The examples test the formula as written (readings.formula_only): the answer shows on the rows instead, so a
    rulebook with an answer still validates and publishes."""
    ctx = dataclasses.replace(ctx, reviewers=set(ctx.reviewers) | {"jane_doe"})
    rule = _with_answer(book[R13D])
    assert not [p for p in _rule_problems(rule, "general", ctx) if "example" in p]
    assert readings.formula_only(rule).get("answers") is None and rule["answers"]


def test_the_reason_quotes_once_and_keeps_the_answers_own_full_stop():
    """Review round 1: quotes inside the answer or the reading turn single (never quotes in quotes), and the answer
    keeps its own punctuation inside its quotes ("U.S." stays whole); an answer with none gets a full stop."""
    rule = {**RULE, "findings": [{**READING, "answer": 'Gordium reads "flat" as under 2 in 12. More.'}],
            "answers": [_answer(answer='Use "13D" per U.S.')]}
    why = readings.overruled(rule)
    assert (': "Use \'13D\' per U.S." Gordium\'s rule is still written to its reading ("Gordium reads \'flat\' as '
            'under 2 in 12")') in why, why
    assert ': "No: measure it as pitched." ' in readings.overruled({**RULE, "answers": [_answer(
        answer="No: measure it as pitched")]})


def test_an_answer_a_slip_away_from_a_readings_question_is_refused(book, ctx):
    """GOD-198 review round 2: an answer is matched to its reading by its question, word for word, so one whose
    question is a slip of a reading's (a space, a case, a misspelt word) would leave the formula's result standing
    unseen: refused. So is a
    question answered twice (the row shows one answer; its reason must quote that one)."""
    from rule_format.rulebook import _answer_problems
    ctx = dataclasses.replace(ctx, reviewers=set(ctx.reviewers) | {"jane_doe"})
    rule = _with_answer(book[R13D], answered_on=datetime.date(2026, 12, 24))      # a date, as YAML reads one
    assert _answer_problems(rule["answers"], ctx, rule) == []
    for slip in (rule["answers"][0]["question"] + " ", rule["answers"][0]["question"].lower(), rule["answers"][0]["question"].replace("e", "a", 1)):
        typo = {**rule["answers"][0], "question": slip}
        assert any("near miss" in p for p in _answer_problems([typo], ctx, rule)), slip
    # a different question a word or more apart (review round 5: difflib's likeness refused these) stands
    for other in ("Which side yard is measured to the porch?", "Is the rear yard measured to the porch?"):
        assert _answer_problems([{**rule["answers"][0], "question": other}], ctx,
                                {**rule, "findings": [{"kind": "reading", "id": "f",
                                                       "question": "Is the side yard measured to the porch?"}]}) == []
    # an open question answered leaves the entry's list: an answer to a question it no longer asks stands
    other = {**rule["answers"][0], "question": "Does the fire chief need to see the plans?"}
    assert _answer_problems([other], ctx, rule) == []
    twice = [rule["answers"][0], {**rule["answers"][0], "answer": "Yes."}]
    assert any("answered twice" in p for p in _answer_problems(twice, ctx, rule))


def test_overruled_ids_take_every_rule_a_reading_decides_whatever_its_when(book):
    rules = [book[TABLE], _with_answer(book[R13D])]
    assert readings.overruled_ids(rules) == {TABLE, R13D}
    assert readings.overruled_ids([book[TABLE], book[R13D]]) == set()


def test_the_drafting_eval_reads_examples_by_the_formula_alone(book, ctx):
    """GOD-198 review round 2: a drafted rule carrying an answer gives its examples' verdicts as written."""
    from rule_drafting import book_eval
    rule = book[R13D]
    for ex in rule["examples"]:
        assert book_eval.verdicts([_with_answer(rule)], ex, ctx.allowed()) == book_eval.verdicts([rule], ex,
                                                                                                ctx.allowed())


@pytest.mark.parametrize("answer, said", [("He said 'yes.'", "\"He said 'yes.'\""), ('He said "yes."', "\"He said 'yes.'\""),
                                          ("Is it? “no.”", "\"Is it? “no.”\"")])
def test_an_answer_ending_in_a_quote_keeps_one_full_stop(answer, said):
    """Review round 3: an answer that ends inside its own quotes isn't given a second full stop."""
    assert f": {said} Gordium's rule" in readings.overruled({**RULE, "answers": [_answer(answer=answer)]})
