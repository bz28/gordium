"""A part's measures given as named readings (decisions 6 and 8 of docs/decisions/2026-11-20_route_measurement.md):
parts.rows decides a rule under every combination of the readings it reads, question by question, as the checker's
zoning readings are (design_checker/check.py readings_of): pass only if every combination passes, fail only if every
one fails, else needs review naming the readings. A part with no readings is decided exactly as before."""

import copy

import pytest

from rule_format import parts
from rule_format.rulebook import REPO, Context, load

MAINE = REPO / "regulations/jurisdictions/maine/maine_state"
RULES = MAINE / "5_building_code_rules/drafted/general.yaml"
NEW_DAY_CARE = {"nfpa_day_care_occupancy": True, "day_care_existing": False, "sprinklered_9_7": False,
                "sprinkler_supervised_9_7": False}
Q7 = "door_ends_dead_end"


@pytest.fixture(scope="module")
def maine():
    return {r["id"]: r for r in load(RULES)["rules"]}, Context.for_jurisdiction(MAINE).allowed()


def dead_end(*lengths):
    return {"corridor": [{"id": "c", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": v, "named": {Q7: a}} for v, a in zip(lengths, ("without_door", "with_door"))]}}]}


def outcome(rule, given, values, allowed):
    got = parts.rows(rule, given, values, allowed)
    return got[0]["outcome"], got[0]["reason"]


def test_one_reading_passing_and_one_failing_needs_review_naming_them(maine):
    rules, allowed = maine
    result, why = outcome(rules["general.nfpa_16_2_5_2_dead_end"], dead_end(30.0, 5.0), NEW_DAY_CARE, allowed)
    assert result == "needs_review"                                   # 30 > 20 fails, 5 passes (test 8)
    assert why == ("whether a door into a room with another way out ends a dead end is an open question (question 7): "
                   "under one reading it complies (the door ends the dead end), under the other it doesn't comply "
                   "(the door doesn't end it)")      # it fails there: said so, never "or can't be told"
    assert parts.is_reading_words(why)


def test_a_reading_that_doesnt_pass_is_said_as_what_it_gives():
    """The 2026-12-21 correctness audit: a story that complies under every construction type read "under either
    reading it doesn't comply or can't be told" while no reading failed. Each reading's own result is said: "can't
    be told" where none fails, "doesn't comply" where all fail, both only where both happen; and without the
    results, as before (never kinder)."""
    both = [{Q7: "with_door"}, {Q7: "without_door"}]
    head = ("whether a door into a room with another way out ends a dead end is an open question (question 7): under "
            "either reading it ")
    tail = " (the door ends the dead end; the door doesn't end it)"
    assert parts.reading_words(both, [], both, None, ["needs_review", "needs_review"]) == head + "can't be told" + tail
    assert parts.reading_words(both, [], both, None, ["fail", "fail"]) == head + "doesn't comply" + tail
    assert parts.reading_words(both, [], both, None, ["fail", "needs_review"]) == (
        head + "doesn't comply or can't be told" + tail)
    assert parts.reading_words(both, [], both) == head + "doesn't comply or can't be told" + tail
    assert parts.reading_words(both, [], both, None, ["fail"]) == head + "doesn't comply or can't be told" + tail
    assert parts.is_reading_words(head + "can't be told" + tail)


def test_both_readings_passing_pass_and_both_failing_fail(maine):
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    assert outcome(rule, dead_end(18.0, 5.0), NEW_DAY_CARE, allowed)[0] == "pass"
    assert outcome(rule, dead_end(30.0, 25.0), NEW_DAY_CARE, allowed)[0] == "fail"


def test_a_part_with_no_readings_is_decided_as_before(maine):
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    plain = {"corridor": [{"id": "c", "measures": {"corridor_dead_end_length": 30.0}}]}
    assert outcome(rule, plain, NEW_DAY_CARE, allowed) == ("fail", None)
    # a value given wins over readings of it (the readings are only for a measure with no value)
    both = dead_end(5.0, 5.0)
    both["corridor"][0]["measures"]["corridor_dead_end_length"] = 30.0
    assert outcome(rule, both, NEW_DAY_CARE, allowed)[0] == "fail"


def test_readings_that_cant_be_read_need_review(maine):
    rules, allowed = maine
    bad = dead_end(30.0, 5.0)
    bad["corridor"][0]["readings"]["corridor_dead_end_length"][0]["value"] = "thirty"
    assert outcome(rules["general.nfpa_16_2_5_2_dead_end"], bad, NEW_DAY_CARE, allowed)[0] == "needs_review"


def areas(inside_story, outer_story, inside_storage, outer_storage):
    return {"story": [{"id": "L1", "measures": {}, "readings": {
        "story_building_area": [{"value": inside_story, "named": {"story_area_face": "inside"}},
                                {"value": outer_story, "named": {"story_area_face": "outer_faces"}}],
        "story_accessory_area": [{"value": inside_storage, "named": {"accessory_area_face": "inside"}},
                                 {"value": outer_storage, "named": {"accessory_area_face": "outer_faces"}}]}}]}


def test_15_the_10_percent_rule_is_worked_under_all_four_pairs_of_readings(maine):
    """Test 15: 508.2.1's check (made a rule here: the IBC's is a flag until its copy is verified) with both areas
    as readings. Story 5000 sf inside, 5151 to the outer faces; storage 490 inside, 535.811 to its outer faces
    (test 9): two pairs pass, two fail (the outer storage over the inside story among the fails): needs review.
    Storage 490 / 500: all four pass (500 <= 500.0, 10 percent of the inside story). 520 / 540: all four fail."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.ibc_508_2_1_accessory_area"])
    rule["kind"] = "rule"
    result, why = outcome(rule, areas(5000, 5151, 490, 535.811), {}, allowed)
    assert result == "needs_review"
    # the story's area is researched to Gordium's reading (GOD-140): said to confirm, its source with it; the storage
    # room's area is still the open question 3
    assert why.startswith("whether a storage room's area is measured inside its walls or to their outer faces is an "
                          "open question (question 3); whether a story's area is measured inside its exterior walls "
                          "or to their outer faces: Gordium's reading, to confirm, the story's area is measured inside "
                          "its walls (ICC's commentary on 202 AREA, BUILDING")
    assert ": it complies if " in why
    assert ("it doesn't comply if the storage rooms' area is measured to the walls' outer faces and the "
            "story's area is measured inside its walls") in why
    assert "_" not in why and " = " not in why and parts.is_reading_words(why)
    assert outcome(rule, areas(5000, 5151, 490, 500), {}, allowed)[0] == "pass"
    assert outcome(rule, areas(5000, 5151, 520, 540), {}, allowed)[0] == "fail"


def test_15_the_rule_as_a_flag_still_needs_review_whatever_the_readings(maine):
    rules, allowed = maine
    assert outcome(rules["general.ibc_508_2_1_accessory_area"], areas(5000, 5151, 490, 500), {},
                   allowed)[0] == "needs_review"


def test_two_values_under_one_answer_need_review(maine):
    rules, allowed = maine
    twice = dead_end(5.0, 6.0)
    for r in twice["corridor"][0]["readings"]["corridor_dead_end_length"]:
        r["named"] = {Q7: "with_door"}                              # one answer, two values: not worked out
    assert outcome(rules["general.nfpa_16_2_5_2_dead_end"], twice, NEW_DAY_CARE, allowed)[0] == "needs_review"


# --- a measure standing on Gordium's reading (route note decision 1a, amended 2026-11-21: `confirm`) -----------------

SPRINKLERED_NEW = {**NEW_DAY_CARE, "sprinklered_9_7": True, "sprinkler_supervised_9_7": True}
WORDS = "Gordium's reading · confirm with the architects: a closet ... (cl through k; open question 11)"


def story_with(confirm, **measures):
    part = {"id": "L1", "measures": measures}
    if confirm is not None:
        part["confirm"] = confirm
    return {"story": [part]}


def row_of(rule, given, values, allowed):
    return parts.rows(rule, given, values, allowed)[0]


def test_a_fail_on_a_reading_to_confirm_keeps_its_reason_and_says_the_reading_in_its_own_field(maine):
    """Review round 1: a fail's words go in the row's `confirm`, never in its `reason` (which stays empty, so the
    line keeps its comparison)."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_3_1_common_path_sprinklered"]
    row = row_of(rule, story_with({"common_path_of_travel_occupied": WORDS}, common_path_of_travel_occupied=140.0),
                 SPRINKLERED_NEW, allowed)
    assert (row["outcome"], row["reason"], row["confirm"]) == ("fail", None, [WORDS])


def test_a_pass_on_a_reading_to_confirm_is_never_a_pass(maine):
    """Review round 2 (principle 4): a figure that complies only under Gordium's reading needs review until the
    reading is confirmed, said so, as the checker does for a has-none reading (each_part.check_parts)."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_3_1_common_path_sprinklered"]
    row = row_of(rule, story_with({"common_path_of_travel_occupied": WORDS}, common_path_of_travel_occupied=40.0),
                 SPRINKLERED_NEW, allowed)
    assert row["outcome"] == "needs_review"
    assert row["reason"] == "complies only if this reading is confirmed: " + WORDS
    assert parts.rule_result([row]) == "needs_review"


def test_a_reading_to_confirm_is_said_only_for_the_measures_a_rule_reads_and_has(maine):
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_3_1_common_path_sprinklered"]
    # the words are for another measure: not said here
    row = row_of(rule, story_with({"egress_travel_distance": WORDS}, common_path_of_travel_occupied=40.0),
                 SPRINKLERED_NEW,
                 allowed)
    assert row["outcome"] == "pass" and "confirm" not in row
    # the measure isn't given: the row needs review for that, and no reading stands behind a value
    row = row_of(rule, story_with({"common_path_of_travel_occupied": WORDS}), SPRINKLERED_NEW, allowed)
    assert row["outcome"] == "needs_review" and "confirm" not in row
    # no `confirm`: as before
    row = row_of(rule, story_with(None, common_path_of_travel_occupied=40.0), SPRINKLERED_NEW, allowed)
    assert (row["outcome"], row["reason"]) == ("pass", None) and "confirm" not in row


def test_a_reading_to_confirm_holds_a_pass_under_every_named_reading(maine):
    """A measure given as named readings (a dead end's length, question 7) on a part whose figures stand on a reading to
    confirm (a change in level of 1/4 in or less walked): a pass under both readings is never a plain pass (the
    quarter-inch PR's round 2)."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    given = dead_end(18.0, 5.0)
    given["corridor"][0]["confirm"] = {"corridor_dead_end_length": WORDS}
    row = row_of(rule, given, NEW_DAY_CARE, allowed)
    assert row["outcome"] == "needs_review"
    assert row["reason"] == "complies only if this reading is confirmed: " + WORDS
    # both failing: a fail, the reading said beside it
    given = dead_end(30.0, 25.0)
    given["corridor"][0]["confirm"] = {"corridor_dead_end_length": WORDS}
    row = row_of(rule, given, NEW_DAY_CARE, allowed)
    assert row["outcome"] == "fail" and row["confirm"] == [WORDS]


def test_a_rule_that_doesnt_apply_says_no_reading(maine):
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_3_1_common_path_sprinklered"]
    row = row_of(rule, story_with({"common_path_of_travel_occupied": WORDS}, common_path_of_travel_occupied=40.0),
                 NEW_DAY_CARE, allowed)
    assert row["outcome"] == "not_applicable" and "confirm" not in row   # unsprinklered: the 100-ft rule doesn't apply


def test_a_figure_given_as_readings_standing_on_a_reading_to_confirm_is_never_a_pass(maine):
    """A story's storage area counting a room by the use Gordium read from its function (model_measurement/routes/
    room_use.py) is given as two readings (inside its walls, to their outer faces): the reading to confirm reaches it
    as it reaches a plain figure. All four pairs pass: held for the reading, said; all four fail: a fail, the reading
    said beside it; the words for another measure: not said, the pass stands (before, a figure given as readings never
    showed its reading and passed on it)."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.ibc_508_2_1_accessory_area"])
    rule["kind"] = "rule"
    said = "the room uses read from their Functions (s, Use: Accessory storage ...)"
    given = areas(5000, 5151, 490, 500)
    given["story"][0]["confirm"] = {"story_accessory_area": said}
    row = row_of(rule, given, {}, allowed)
    assert (row["outcome"], row["reason"]) == ("needs_review", "complies only if this reading is confirmed: " + said)
    given = areas(5000, 5151, 520, 540)
    given["story"][0]["confirm"] = {"story_accessory_area": said}
    row = row_of(rule, given, {}, allowed)
    assert (row["outcome"], row["confirm"]) == ("fail", [said])
    given = areas(5000, 5151, 490, 500)
    given["story"][0]["confirm"] = {"story_building_area_not_read_here": said}
    assert row_of(rule, given, {}, allowed)["outcome"] == "pass"


# --- a figure standing on the architect's statement (route note decision 1b: `architect_stated`) ----------------

LEFT_OUT = "measured leaving out 1 space marked not occupied by the architect: abandoned"


def test_the_architects_statement_is_said_beside_the_row_and_never_holds_a_pass(maine):
    """Unlike Gordium's reading (`confirm`), the rooms the architect marks not occupied that a figure leaves out are
    the architect's own statement: a pass stays a pass, a fail a fail, each with the words beside it."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_3_1_common_path_sprinklered"]
    for value, outcome in ((40.0, "pass"), (140.0, "fail")):
        part = {"id": "L1", "measures": {"common_path_of_travel_occupied": value},
                "architect_stated": {"common_path_of_travel_occupied": LEFT_OUT}}
        row = row_of(rule, {"story": [part]}, SPRINKLERED_NEW, allowed)
        assert (row["outcome"], row["architect_stated"]) == (outcome, [LEFT_OUT])
        assert "confirm" not in row
    # words for a measure the rule doesn't read, or with no value behind them: not said
    part = {"id": "L1", "measures": {"common_path_of_travel_occupied": 40.0},
            "architect_stated": {"egress_travel_distance_occupied": LEFT_OUT}}
    assert "architect_stated" not in row_of(rule, {"story": [part]}, SPRINKLERED_NEW, allowed)
    part = {"id": "L1", "measures": {}, "architect_stated": {"common_path_of_travel_occupied": LEFT_OUT}}
    row = row_of(rule, {"story": [part]}, SPRINKLERED_NEW, allowed)
    assert row["outcome"] == "needs_review" and "architect_stated" not in row


RESTS = "Gordium's reading, to confirm: ... This count holds only if BCNYS 1016.2.1 (p.341) is met"


def test_a_figure_resting_on_another_requirement_is_said_beside_the_row_and_never_holds_a_pass(maine):
    """`rests_on` (the dwelling units on a story stand on 1016.2.1, a person's check shown in the same answer): a pass
    stays a pass and a fail a fail, each with the words beside it; words for a measure the row doesn't read, or with
    no value behind them, aren't said."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_3_1_common_path_sprinklered"]
    for value, outcome in ((40.0, "pass"), (140.0, "fail")):
        part = {"id": "L1", "measures": {"common_path_of_travel_occupied": value},
                "rests_on": {"common_path_of_travel_occupied": RESTS}}
        row = row_of(rule, {"story": [part]}, SPRINKLERED_NEW, allowed)
        assert (row["outcome"], row["rests_on"]) == (outcome, [RESTS])
        assert "confirm" not in row
    part = {"id": "L1", "measures": {"common_path_of_travel_occupied": 40.0},
            "rests_on": {"egress_travel_distance_occupied": RESTS}}
    assert "rests_on" not in row_of(rule, {"story": [part]}, SPRINKLERED_NEW, allowed)
    part = {"id": "L1", "measures": {}, "rests_on": {"common_path_of_travel_occupied": RESTS}}
    assert "rests_on" not in row_of(rule, {"story": [part]}, SPRINKLERED_NEW, allowed)


def test_a_mixed_result_says_its_open_question_in_words_never_a_tag(maine):
    """The reason an architect reads (the Revit pane's cause card and row): the question's own title and number
    from the open questions list (docs/decisions/2026-11-20_route_measurement.md), never "tag = answer"."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    # neither reading complies (one fails, one can't be told): said so, never "complies if none"
    both = [{Q7: "with_door"}, {Q7: "without_door"}]
    assert parts.reading_words(both, [], both) == (
        "whether a door into a room with another way out ends a dead end is an open question (question 7): under "
        "either reading it doesn't comply or can't be told (the door ends the dead end; the door doesn't end it)")
    # a tag the list doesn't have yet is still words
    assert parts.question_words(["some_new_question"]) == "“some new question” is an open question"
    assert "_" not in parts.reading_words([{"q_x": "a_b"}, {"q_x": "c"}], [{"q_x": "a_b"}], [{"q_x": "c"}])
    # every tag the route measuring names its readings by has its words and number
    from model_measurement.routes import areas, dead_ends
    for tag in (dead_ends.QUESTION, dead_ends.GAPS_QUESTION, areas.STORY_AREA_QUESTION, areas.ACCESSORY_AREA_QUESTION):
        assert {"question", "number", "answers"} <= set(parts.READING_QUESTIONS[tag])
    assert set(parts.READING_QUESTIONS[dead_ends.QUESTION]["answers"]) == {dead_ends.WITH, dead_ends.WITHOUT}
    assert set(parts.READING_QUESTIONS[dead_ends.GAPS_QUESTION]["answers"]) == {dead_ends.ADDED, dead_ends.NARROWER}
    assert outcome(rule, dead_end(30.0, 5.0), NEW_DAY_CARE, allowed)[0] == "needs_review"


def test_the_rules_own_review_is_said_only_where_it_holds_under_every_reading(maine):
    """A row needing review under every reading because the rule's own review_when holds whatever the answer says that
    reason, not the question (the story facts' merge, 2026-11-28: parts._own_reviews). An entry holding under only some
    readings never stands for the row: the question is said, as before (round 2 of its review: `any` for `all`)."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.nfpa_16_2_5_2_dead_end"])
    each = [{"when": "corridor_dead_end_length >= 30", "reason": "Held at 30 only."},
            {"when": "corridor_dead_end_length < 30", "reason": "Held at 25 only."}]
    result, why = outcome({**rule, "review_when": each}, dead_end(30.0, 25.0), NEW_DAY_CARE, allowed)
    assert result == "needs_review" and parts.is_reading_words(why), why
    both = each + [{"when": "corridor_dead_end_length > 1", "reason": "Held whatever the answer."}]
    assert outcome({**rule, "review_when": both}, dead_end(30.0, 25.0), NEW_DAY_CARE, allowed) == \
        ("needs_review", "Held whatever the answer.")


# --- what decides a row under the readings when a fact isn't stated (2026-11-30) -------------------------------------
# A row waiting on a missing fact as well as an open question said only the question ("under either reading it
# doesn't comply or can't be told"), so the architect was sent to answer a question that changes nothing. Day care,
# new, its sprinkler facts not stated: Table 16's dead-end limit is 20 ft, or 50 ft sprinklered and supervised.
DAY_CARE_UNSTATED = {"nfpa_day_care_occupancy": True, "day_care_existing": False}
SPRINKLER_FACTS = ["sprinklered_9_7", "sprinkler_supervised_9_7"]


def row_under(rule, given, values, allowed):
    got = parts.rows(rule, given, values, allowed)
    assert len(got) == 1
    return got[0]


def test_a_fact_that_decides_it_whatever_the_answer_is_said_never_the_question(maine):
    """30 ft or 25 ft: both over 20, both within 50, so the answer to question 7 changes nothing; the sprinkler facts
    decide (unsprinklered fails, sprinklered and supervised needs review under 16-219's flat 20 ft). The row says
    them, never the question: reason None (a row waiting on missing values, said by each_part.line from `waits_on`),
    the facts in the order the rule reads them. Its result is the same as before: needs review."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    row = row_under(rule, dead_end(30.0, 25.0), DAY_CARE_UNSTATED, allowed)
    assert (row["outcome"], row["reason"]) == ("needs_review", None)
    assert row[parts.WAITS_ON] == SPRINKLER_FACTS and parts.QUESTION_FIRST not in row
    # and they do decide it: stated, the row is settled the same way under either answer
    assert row_under(rule, dead_end(30.0, 25.0), {**DAY_CARE_UNSTATED, "sprinklered_9_7": False},
                     allowed)["outcome"] == "fail"


def test_a_fact_and_the_question_both_deciding_it_are_both_said(maine):
    """60 ft or 30 ft: unsprinklered both fail (the question changes nothing), sprinklered and supervised 30 needs
    review and 60 fails (it does): the facts are said first, the question after them (each_part.line)."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    row = row_under(rule, dead_end(60.0, 30.0), DAY_CARE_UNSTATED, allowed)
    assert row["outcome"] == "needs_review" and parts.is_reading_words(row["reason"])
    assert row[parts.WAITS_ON] == SPRINKLER_FACTS and parts.QUESTION_FIRST not in row
    # with every fact stated it is the question alone, said as before
    row = row_under(rule, dead_end(30.0, 5.0), NEW_DAY_CARE, allowed)
    assert parts.is_reading_words(row["reason"]) and parts.WAITS_ON not in row


def test_the_question_first_where_it_decides_it_whatever_the_facts_and_alone_where_they_change_nothing(maine):
    """Review round 2. 30 ft or 5 ft: 5 complies at every sprinkler setting, 30 never does, so the question decides
    it whatever the facts: said first (QUESTION_FIRST), the facts after it (30 fails or needs review on them).
    60 ft or 5 ft: 5 complies and 60 fails at every setting, so the facts change nothing: the question alone, as
    before this fix (the formula can't be read at the root, `5 <= (50 if ... else 20)` being unknown there, so only
    the settings tell)."""
    rules, allowed = maine
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    row = row_under(rule, dead_end(30.0, 5.0), DAY_CARE_UNSTATED, allowed)
    assert parts.is_reading_words(row["reason"]) and row[parts.WAITS_ON] == SPRINKLER_FACTS
    assert row[parts.QUESTION_FIRST] is True
    row = row_under(rule, dead_end(60.0, 5.0), DAY_CARE_UNSTATED, allowed)
    assert row["outcome"] == "needs_review" and parts.is_reading_words(row["reason"])
    assert parts.WAITS_ON not in row and parts.QUESTION_FIRST not in row
    assert row["reason"] == row_under(rule, dead_end(60.0, 5.0), NEW_DAY_CARE, allowed)["reason"]


def test_the_question_is_said_to_change_nothing_only_where_every_setting_was_tried(maine):
    """A number not stated can't be tried at every value, so the question is never left out on it, even where it
    changes nothing in fact (30 or 25 ft against a limit that is the same either way): words, never a guess."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.nfpa_16_2_5_2_dead_end"]) | {
        "check": "corridor_dead_end_length <= 20 or stories > 2", "review_when": []}
    row = row_under(rule, dead_end(30.0, 25.0), NEW_DAY_CARE, allowed)
    assert row["outcome"] == "needs_review" and parts.is_reading_words(row["reason"])
    assert row[parts.WAITS_ON] == ["stories"]
    # a cap on the trials, reached, leaves the question said too
    import rule_format.parts as module
    old, module.MAX_WAIT_TRIALS = module.MAX_WAIT_TRIALS, 2
    try:
        row = row_under(rules["general.nfpa_16_2_5_2_dead_end"], dead_end(30.0, 25.0), DAY_CARE_UNSTATED, allowed)
    finally:
        module.MAX_WAIT_TRIALS = old
    assert parts.is_reading_words(row["reason"]) and row[parts.WAITS_ON] == ["sprinklered_9_7"]


def test_the_question_comes_first_where_it_decides_it_whatever_the_facts(maine):
    """Two open questions, four combinations: one complies (10 ft), one fails (30 ft) whatever the facts, so the
    questions decide it however they turn out: said first, the fact after it (QUESTION_FIRST)."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.nfpa_16_2_5_2_dead_end"]) | {
        "check": "corridor_dead_end_length <= 20 or (corridor_dead_end_length <= 25 and sprinklered_9_7)",
        "review_when": []}
    given = {"corridor": [{"id": "c", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": v, "named": {Q7: a, "q_other": b}} for v, a, b in
        ((10.0, "with_door", "x"), (30.0, "with_door", "y"), (22.0, "without_door", "x"), (22.0, "without_door", "y"))
    ]}}]}
    row = row_under(rule, given, DAY_CARE_UNSTATED, allowed)
    assert row["outcome"] == "needs_review" and parts.is_reading_words(row["reason"])
    assert row[parts.WAITS_ON] == ["sprinklered_9_7"] and row[parts.QUESTION_FIRST] is True


def test_the_walk_stops_where_the_rules_own_outcome_does(maine):
    """parts._stop gives part_outcome's own result wherever it stops at no missing value (one order of reading the
    rule for both: a fact the outcome never reads is never said)."""
    rules, allowed = maine
    from rule_format.rulebook import _kinds
    rule = rules["general.nfpa_16_2_5_2_dead_end"]
    kinds = _kinds(allowed, parts.measure_kinds("corridor"))
    for length in (5.0, 25.0, 30.0, 60.0):
        for facts in ({}, {"sprinklered_9_7": False}, {"sprinklered_9_7": True},
                      {"sprinklered_9_7": True, "sprinkler_supervised_9_7": True}):
            values = {**DAY_CARE_UNSTATED, **facts, "corridor_dead_end_length": length}
            missing, got = parts._stop(rule, values, kinds)
            assert got == parts.part_outcome(rule, values, allowed)
            assert (missing is None) == (got != "needs_review" or facts.get("sprinkler_supervised_9_7") is True)


def test_a_formula_that_cant_be_worked_out_at_a_setting_never_drops_the_question(maine):
    """Review round 1: an if-else is worked out both ways while its test is unknown, so a branch a fact would set
    aside (a division by a width of 0) can fail to be worked out only until that fact is stated. Such a setting is
    never taken as settled: the question is still said (stated, both facts no, the question decides it)."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.nfpa_16_2_5_2_dead_end"]) | {
        "applies_when": "nfpa_day_care_occupancy", "review_when": [{"when": "sprinklered_9_7", "reason": "r"}],
        "check": "corridor_dead_end_length <= ((corridor_dead_end_least_width / corridor_width) "
                 "if sprinkler_supervised_9_7 else 20)"}
    given = dead_end(30.0, 5.0)
    given["corridor"][0]["measures"] = {"corridor_width": 0.0, "corridor_dead_end_least_width": 4.0}
    row = row_under(rule, given, DAY_CARE_UNSTATED, allowed)
    assert row["outcome"] == "needs_review" and parts.is_reading_words(row["reason"]), row
    assert row[parts.WAITS_ON] == ["sprinklered_9_7"] and parts.QUESTION_FIRST not in row
    stated = row_under(rule, given, {**DAY_CARE_UNSTATED, "sprinklered_9_7": False,
                                     "sprinkler_supervised_9_7": False}, allowed)
    assert parts.is_reading_words(stated["reason"]) and "under one reading it complies" in stated["reason"]


def test_the_facts_past_a_number_not_stated_are_named_too(maine):
    """Review round 2: a number fact can't be tried at every value, so the walk stopped there and the fact the rule
    reads past it went unnamed (here `existing_change_of_use`, which decides it once there are 3 stories). It is
    tried at a few values only to find those facts (parts._samples: 0, the formulas' numbers and one more); the
    question is still said (a walk past a number is never complete)."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.nfpa_16_2_5_2_dead_end"]) | {
        "review_when": [{"when": "stories > 2 and not existing_change_of_use", "reason": "r"}]}
    sprinklered = {**DAY_CARE_UNSTATED, "sprinklered_9_7": True, "sprinkler_supervised_9_7": True}
    row = row_under(rule, dead_end(60.0, 30.0), sprinklered, allowed)
    assert row["outcome"] == "needs_review" and parts.is_reading_words(row["reason"])
    assert row[parts.WAITS_ON] == ["stories", "existing_change_of_use"]
    assert parts._samples(rule)[:3] == (0, 2, 3)


def test_a_listed_text_fact_is_tried_at_each_of_its_values(maine):
    """Review round 3: a text fact with a short list of allowed values is tried at each, so the question can be found
    to change nothing on it: 30 or 25 ft complies only where the use is "one", either way (reason None)."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.nfpa_16_2_5_2_dead_end"]) | {
        "check": "corridor_dead_end_length <= 20 or use == \"one\"", "review_when": []}
    listed = {**allowed, "use": {"one", "two", "three"}}
    row = row_under(rule, dead_end(30.0, 25.0), NEW_DAY_CARE, listed)
    assert (row["outcome"], row["reason"], row[parts.WAITS_ON]) == ("needs_review", None, ["use"])


def test_the_question_comes_first_where_two_answers_differ_before_any_fact_even_past_a_number(maine):
    """Review round 3: 10 ft complies and 30 ft fails before any fact is set, so the questions decide it whatever
    the facts, though the walk stops at a number (stories) for the third and fourth combinations: question first."""
    rules, allowed = maine
    rule = copy.deepcopy(rules["general.nfpa_16_2_5_2_dead_end"]) | {
        "check": "corridor_dead_end_length <= 20 or (corridor_dead_end_length <= 25 and stories < 3)",
        "review_when": []}
    given = {"corridor": [{"id": "c", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": v, "named": {Q7: a, "q_other": b}} for v, a, b in
        ((10.0, "with_door", "x"), (30.0, "with_door", "y"), (22.0, "without_door", "x"), (22.0, "without_door", "y"))
    ]}}]}
    row = row_under(rule, given, NEW_DAY_CARE, allowed)
    assert parts.is_reading_words(row["reason"]) and row[parts.WAITS_ON] == ["stories"]
    assert row[parts.QUESTION_FIRST] is True



def test_a_rows_readings_are_each_said_once_and_as_given_otherwise():
    """parts.said_once (review round 4 of the quarter-inch PR): figures' words joined "S; L" beside "L" alone are said
    "S", "L", never "S; L; L"; a reading holding "; " in its own words is never cut up; words sharing no reading are
    said as given, in order (the checker's answers otherwise unchanged)."""
    from rule_format.parts import said_once
    s, l = "S (a; b)", "L (c; d)"
    assert said_once([f"{s}; {l}", f"{s}; {l}", l]) == [s, l]
    assert said_once([l, f"{s}; {l}"]) == [l, s]
    assert said_once(["B", "A", "B"]) == ["B", "A"]
    assert said_once([s]) == [s]
    assert said_once([]) == []


def test_a_doors_readings_say_their_figures_the_least_down_the_most_up():
    """The live re-check of #520, finding 4: the pane named a door's two readings but never their numbers. The reason
    says each reading's load, the least rounded down and the most up (never kinder than it is)."""
    a = {"door_occupants_with_other_stories": "own_story_least"}
    b = {"door_occupants_with_other_stories": "with_other_stories_most"}
    words = parts.reading_words([a, b], [a], [b], {id(a): {"moe_door_occupant_load": 0.0},
                                                    id(b): {"moe_door_occupant_load": 63.075}})
    assert ": 0.0 occupants" in words and ": 63.1 occupants" in words, words
    words = parts.reading_words([a, b], [a], [b], {id(a): {"moe_door_occupant_load": 49.96},
                                                    id(b): {"moe_door_occupant_load": 50.01}})
    assert ": 49.9 occupants" in words and ": 50.1 occupants" in words, words


def test_a_question_researched_to_gordiums_reading_is_said_to_confirm_with_its_figures():
    """GOD-140 (docs/research/2026-12-21_floor_area_readings.md): the story's area face and a room's own occupant load
    are Gordium's readings, said to confirm with their source and each reading's figure, never as an open question of
    the law; a story's 1004.5.1 increase is a fact not stated. Each is still a reading the row is worked under (a
    pass only under both): words only."""
    a = [{"story_area_face": "inside"}, {"story_area_face": "outer_faces"}]
    shown = {id(a[0]): {"story_building_area": 4205.0}, id(a[1]): {"story_building_area": 4336.5}}
    why = parts.reading_words(a, [a[0]], [a[1]], shown)
    assert why.startswith("whether a story's area is measured inside its exterior walls or to their outer faces: "
                          "Gordium's reading, to confirm, the story's area is measured inside its walls (")
    assert "Oregon's interpretation 05-02" in why and "open question" not in why
    assert "(the story's area is measured inside its walls: 4,205.0 sq ft)" in why
    assert "(the story's area is measured to the walls' outer faces: 4,336.5 sq ft)" in why
    assert parts.is_reading_words(why) and "_" not in why and "; " not in why.split(": under")[0]
    b = [{"occupant_load_area": "room_area"}, {"occupant_load_area": "grossed_up_or_increased"}]
    why = parts.reading_words(b, [b[0]], [b[1]], {id(b[0]): {"space_occupant_load": 8.5},
                                                   id(b[1]): {"space_occupant_load": 11.9}})
    assert "Gordium's reading, to confirm, the room's own area" in why and "8.5 occupants" in why
    assert "11.9 occupants" in why and parts.is_reading_words(why)
    c = [{"occupant_load_increase": "as_table"}, {"occupant_load_increase": "increased"}]
    why = parts.reading_words(c, [c[0]], [c[1]])
    assert why.startswith("whether the design takes 1004.5.1's increased occupant load (up to one occupant per 7 sq "
                          "ft) isn't stated: under one reading it complies")
    assert parts.is_reading_words(why)


def test_two_questions_naming_one_figure_say_it_once_for_the_pair():
    """Review round 4 of #602: a gross room's four readings, under its own-area question and the increase's, each one
    figure; said once after both answers, so the grossed-up area never reads as 98.6 occupants, and the gross-up's
    words name no 1004.5.1 increase (round 3: the increase is its own question now)."""
    q, i = "occupant_load_area", "occupant_load_increase"
    combos = [({q: "room_area", i: "as_table"}, 3.45), ({q: "grossed_up_or_increased", i: "as_table"}, 4.5),
              ({q: "room_area", i: "increased"}, 98.57), ({q: "grossed_up_or_increased", i: "increased"}, 98.57)]
    answers = [a for a, _ in combos]
    shown = {id(a): {"space_occupant_load": v} for a, v in combos}
    words = parts.reading_words(answers, answers[:1], answers[1:], shown)
    assert words.count("3.5 occupants") == 1 and words.count("4.5 occupants") == 1, words
    assert "walls: 98.6" not in words and "the room's own area: 98.6" not in words, words
    assert "the room's own area and the occupants as Table 1004.5 counts them: 3.5 occupants" in words, words
    assert parts.READING_QUESTIONS[q]["answers"]["grossed_up_or_increased"] == (
        "its area grossed up by its share of the story's corridors, stairs and walls")


# ---- a rule set aside only on a reading to confirm (GOD-215) -------------------------------------------------------

_ON_BELOW = {"id": "t.well", "kind": "rule", "for_each": "emergency_escape_opening", "applies_when": "opening_below_grade",
             "check": "area_well_area >= 9", "title": "well", "when_none": "not_applicable"}


def _opening(confirm=None, below=False, **more):
    p = {"id": "o", "name": "Window", "measures": {"opening_below_grade": below, **more}}
    if confirm:
        p["confirm"] = confirm
    return {"emergency_escape_opening": [p]}


def test_a_rule_set_aside_only_on_a_reading_needs_review_naming_it():
    from rule_format.parts import NA_ON_A_READING, rows
    got = rows(_ON_BELOW, _opening({"opening_below_grade": "Gordium's reading: X"}), {}, {})
    assert [(r["outcome"], r["reason"]) for r in got] == [("needs_review", NA_ON_A_READING + "Gordium's reading: X")]


def test_a_rule_set_aside_without_a_reading_stays_not_applicable():
    from rule_format.parts import rows
    assert [r["outcome"] for r in rows(_ON_BELOW, _opening(), {}, {})] == ["not_applicable"]
    # a reading on a measure the rule doesn't read changes nothing
    assert [r["outcome"] for r in rows(_ON_BELOW, _opening({"area_well_depth": "R"}), {}, {})] == ["not_applicable"]


def test_a_rule_set_aside_whatever_the_reading_stays_not_applicable():
    from rule_format.parts import rows
    rule = dict(_ON_BELOW, applies_when="opening_is_door and opening_below_grade")
    got = rows(rule, _opening({"opening_below_grade": "R"}, opening_is_door=False), {}, {})
    assert [r["outcome"] for r in got] == ["not_applicable"]
    got = rows(rule, _opening({"opening_below_grade": "R"}, opening_is_door=True), {}, {})
    assert [r["outcome"] for r in got] == ["needs_review"]


def test_a_pass_that_holds_whatever_the_reading_is_a_plain_pass_and_one_on_it_needs_review():
    from rule_format.parts import ON_A_READING, rows
    rule = dict(_ON_BELOW, applies_when=None, check="not opening_below_grade or opening_is_door")
    rule.pop("applies_when")
    got = rows(rule, _opening({"opening_below_grade": "R"}, opening_is_door=True), {}, {})
    assert [(r["outcome"], r["reason"]) for r in got] == [("pass", None)] and "confirm" not in got[0]
    got = rows(rule, _opening({"opening_below_grade": "R"}, opening_is_door=False), {}, {})
    assert [(r["outcome"], r["reason"]) for r in got] == [("needs_review", ON_A_READING + "R")]
