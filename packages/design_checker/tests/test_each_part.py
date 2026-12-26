"""The checker's rows for rules for each part (design_checker/each_part.py): each part named, and the design's one
answer the same as present.state's over zoning and part rows together.

Every rule here is SYNTHETIC (rule_format/tests/test_parts.py): made-up text, never the building code.
"""

import copy
import importlib.util
from pathlib import Path

import pytest

from design_checker import each_part, present

_spec = importlib.util.spec_from_file_location(
    "synthetic_parts", Path(__file__).parents[2] / "rule_format/tests/test_parts.py")
synthetic = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(synthetic)
AREA, RISER, ALLOWED = synthetic.AREA, synthetic.RISER, synthetic.ALLOWED
opening, house = synthetic.opening, synthetic.house
ZONING = {"use": "one_family_detached"}
ZONING_ITEM = {"id": "R-1b.rear_yard", "rule": "R-1b.rear_yard", "name": "Rear yard", "group": "building",
               "status": present.COMPLIES}     # the zoning rows: all complying


def checked(given, rules=(AREA, RISER)):
    return each_part.check_parts([copy.deepcopy(r) for r in rules], given, ZONING, ALLOWED)


def design(got):
    return present.state([ZONING_ITEM] + got["items"])


def test_the_panel_names_the_one_bad_bedroom():
    got = checked(house(opening("w1", "br1", name="Window 1"), opening("w5", "br2", area=5.1, name="Window 5"))
                  | {"stair": [{"id": "s1", "name": "Stair 1", "measures": {"stair_riser_height": 8.5}}]})
    lines = {i["status"]: [] for i in got["items"]}
    for i in got["items"]:
        lines[i["status"]].append(i["reason"])
    assert lines[present.FAILS] == ["Bedroom 2 › Window 5: net clear area 5.1 sq ft, needs ≥ 5.7 sq ft",
                                    "Stair 1: riser height 8.5 in, needs ≤ 8.25 in"]
    assert lines[present.COMPLIES] == ["Bedroom 1 › Window 1: SYNTHETIC escape opening area: complies"]
    assert got["results"] == {AREA["id"]: "fail", RISER["id"]: "fail"}
    assert design(got) == present.FAILS
    assert [i["name"] for i in got["items"] if i["status"] == present.FAILS] == ["Bedroom 2 › Window 5", "Stair 1"]


def test_a_bedroom_with_no_window_never_passes():
    got = checked(house(opening("w1", "br1")) | {"stair": []})
    fails = [i for i in got["items"] if i["status"] == present.FAILS]
    assert [i["reason"] for i in fails] == ["Bedroom 2: no emergency escape opening"]
    assert design(got) == present.FAILS


def test_a_missing_measurement_needs_review_and_says_which():
    got = checked(house(opening("w1", "br1", height=None), opening("w2", "br2")) | {"stair": []})
    review = [i["reason"] for i in got["items"] if i["status"] == present.REVIEW]
    assert review == ["Bedroom 1 › w1: net clear height not measured (or not usable)"]
    assert design(got) == present.REVIEW


def test_parts_not_read_need_review():
    got = checked({"stair": []})                    # the bedrooms and openings weren't read
    assert design(got) == present.REVIEW
    assert any("aren't read yet" in i["reason"] for i in got["items"])


def test_interior_not_started_is_one_counted_item_never_a_pass():
    got = checked(None)
    assert [(i["id"], i["status"]) for i in got["items"]] == [(each_part.INTERIOR_NOT_STARTED, present.REVIEW)]
    assert design(got) == present.REVIEW
    assert got["rows"] == [] and set(got["results"].values()) == {"needs_review"}
    assert each_part.check_parts([], None, ZONING, ALLOWED)["items"] == []    # no per-part rules: nothing to say


def test_all_good_complies_and_not_applicable_rows_are_left_out():
    got = checked(house(opening("w1", "br1"), opening("w2", "br2")) | {"stair": []})
    assert design(got) == present.COMPLIES
    assert got["results"] == {AREA["id"]: "pass", RISER["id"]: "not_applicable"}
    assert all(i["rule"] != RISER["id"] for i in got["items"])          # no stairs: not applicable, not shown


@pytest.mark.parametrize("given", [
    house(opening("w1", "br1"), opening("w1", "br2")),
    house(opening("w1", "br1"), opening("w2", "br9")),
    house(opening("w1", "br1", area=float("nan")), opening("w2", "br2")),
    house(opening("w1", "br1", area=-6), opening("w2", "br2")),
    house(opening("w1", "br1", area="big"), opening("w2", "br2")),
    {"sleeping_room": [{"id": "br1"}], "emergency_escape_opening": "w1"},
])
def test_the_design_never_complies_with_a_doubtful_part(given):
    got = checked(given | {"stair": []})
    assert design(got) in (present.REVIEW, present.FAILS)
    # the design's answer is the per-rule answers' most cautious: never kinder than any rule's
    assert got["results"][AREA["id"]] in ("needs_review", "fail")


def test_every_row_that_counts_is_an_item():
    """No row is dropped on the way to the panel: each pass, fail and needs-review row is one item."""
    got = checked(house(opening("w1", "br1"), opening("w2", "br2", area=1), {"id": "w3", "within": "br9"})
                  | {"stair": [{"id": "s1", "measures": {}}]})
    counted = [r for r in got["rows"] if r["outcome"] != "not_applicable"]
    assert len(got["items"]) == len(counted) == 4
    assert [i["status"] for i in got["items"]] == [each_part.STATUS[r["outcome"]] for r in counted]
    assert len({i["id"] for i in got["items"]}) == 4


def test_the_line_names_only_a_comparison_the_check_needs():
    """Inside `or` / `not` a comparison alone isn't the reason: the line falls back to the rule's title."""
    rule = copy.deepcopy(RISER) | {"check": "not (stair_riser_height > 7.75 or stair_tread_depth < 10)"}
    got = each_part.check_parts([rule], {"stair": [{"id": "s1", "name": "Stair 1",
                                                    "measures": {"stair_riser_height": 7, "stair_tread_depth": 9}}]},
                                ZONING, ALLOWED)
    assert [i["reason"] for i in got["items"]] == ["Stair 1: SYNTHETIC stair riser"]
    both = copy.deepcopy(RISER) | {"check": "stair_riser_height <= 8.25 and (stair_tread_depth >= 9 and stories <= 3)"}
    got = each_part.check_parts([both], {"stair": [{"id": "s1", "name": "Stair 1",
                                                    "measures": {"stair_riser_height": 7, "stair_tread_depth": 8}}]},
                                ZONING | {"stories": 2}, ALLOWED)
    assert [i["reason"] for i in got["items"]] == ["Stair 1: tread depth 8 in, needs ≥ 9 in"]


def test_rows_about_no_part_and_unusable_values_are_worded_plainly():
    assert each_part.label({"part": None, "within": None, "name": None}) == "Parts"
    assert each_part.label({"part": "stair", "within": None, "name": None}) == "Stairs"
    for bad in (-3, "6", True):
        got = checked(house(opening("w1", "br1", area=bad), opening("w2", "br2")) | {"stair": []})
        assert [i["reason"] for i in got["items"] if i["status"] == present.REVIEW] == \
            ["Bedroom 1 › w1: net clear area not measured (or not usable)"], bad


def test_a_rule_without_an_id_or_title_never_crashes_or_shares_an_answer():
    no_id = {k: v for k, v in RISER.items() if k not in ("id", "title")}
    good = copy.deepcopy(RISER) | {"id": None}
    stairs = {"stair": [{"id": "s1", "measures": {"stair_riser_height": 9}}]}
    got = each_part.check_parts([no_id, dict(good, check="stair_riser_height <= 10")], stairs, ZONING, ALLOWED)
    assert got["results"] == {"rule #1": "fail", "rule #2": "pass"}
    assert design(got) == present.FAILS


def test_lines_name_a_missing_building_measure_and_read_a_mirrored_limit():
    rule = copy.deepcopy(AREA) | {"check": "opening_net_clear_area >= (5 if stories > 1 else 4)"}
    got = each_part.check_parts([rule], house(opening("w1", "br1"), rooms=("br1",)), ZONING, ALLOWED)
    assert [i["reason"] for i in got["items"]] == ["Bedroom 1 › w1: stories not measured (or not usable)"]
    mirrored = copy.deepcopy(AREA) | {"check": "5.7 <= opening_net_clear_area"}
    got = each_part.check_parts([mirrored], house(opening("w1", "br1", area=5.1), rooms=("br1",)), ZONING, ALLOWED)
    assert [i["reason"] for i in got["items"]] == ["Bedroom 1 › w1: net clear area 5.1 sq ft, needs ≥ 5.7 sq ft"]


def test_two_rules_with_one_id_give_the_more_cautious_answer():
    a = copy.deepcopy(AREA) | {"check": "opening_net_clear_area >= 100"}
    b = copy.deepcopy(AREA)
    for order in ([a, b], [b, a]):
        got = each_part.check_parts(order, house(opening("w1", "br1"), rooms=("br1",)), ZONING, ALLOWED)
        assert got["results"] == {AREA["id"]: "fail"}


def test_an_applies_when_that_isnt_text_gives_a_review_row():
    got = each_part.check_parts([copy.deepcopy(RISER) | {"applies_when": ["x"]}],
                                {"stair": [{"id": "s1", "measures": {"stair_riser_height": 7}}]}, ZONING, ALLOWED)
    assert [i["status"] for i in got["items"]] == [present.REVIEW]


def test_a_part_proven_to_fail_says_what_was_not_measured():
    rule = synthetic.HEADROOM
    got = each_part.check_parts([copy.deepcopy(rule)], {"stair": [{"id": "s1", "name": "Stair 1",
                                                                   "measures": {"stair_headroom": 70}}]},
                                ZONING, ALLOWED)
    assert [(i["status"], i["reason"]) for i in got["items"]] == [
        (present.FAILS, "Stair 1: SYNTHETIC stair headroom: does not comply whatever the riser height (not measured)")]


def test_one_proof_for_parts_and_zoning_rows(monkeypatch):
    """Review round 4: parts.rows and the checker's zoning rows (check.fails_whatever) take the 2026-10-21 proof from
    one function, rulebook.unknown_settings: switched off there, both stop proving the fail."""
    from design_checker import check
    from rule_format import rulebook
    assert check.unknown_settings is rulebook.unknown_settings
    stair = {"stair": [{"id": "s1", "measures": {"stair_headroom": 70}}]}
    zoning = {"id": "z", "kind": "rule", "check": "front_yard >= 25 + building_height"}
    measured = {"front_yard": {"value": 20}}
    assert each_part.check_parts([synthetic.HEADROOM], stair, ZONING, ALLOWED)["rows"][0]["outcome"] == "fail"
    assert check.fails_whatever(zoning, measured, ALLOWED) is not None
    monkeypatch.setattr(rulebook, "unknown_settings", lambda *a: None)
    monkeypatch.setattr(check, "unknown_settings", rulebook.unknown_settings)
    assert each_part.check_parts([synthetic.HEADROOM], stair, ZONING, ALLOWED)["rows"][0]["outcome"] == "needs_review"
    assert check.fails_whatever(zoning, measured, ALLOWED) is None



def test_a_row_on_a_reading_to_confirm_keeps_its_comparison_and_title_and_says_the_reading():
    """Review round 1 of feat/route-readings: a story part's measure standing on Gordium's reading (`confirm`, the
    route code's served rooms) is said after the line; a fail keeps its comparison, a pass "<title>: complies"."""
    from rule_format.rulebook import REPO, Context, load
    from design_checker.each_part import check_parts
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    rule = next(r for r in load(maine / "5_building_code_rules/drafted/general.yaml")["rules"]
                if r["id"] == "general.nfpa_16_2_5_3_1_common_path_sprinklered")
    allowed = Context.for_jurisdiction(maine).allowed()
    values = {"nfpa_day_care_occupancy": True, "day_care_existing": False, "sprinklered_9_7": True,
              "sprinkler_supervised_9_7": True}
    words = "Gordium's reading · confirm with the architects: CLOSET through KITCHEN"
    for value, outcome, wanted in ((140.0, "fail", "100"),
                                   (40.0, "needs_review", "complies only if this reading is confirmed: ")):
        given = {"story": [{"id": "L1", "name": "Level 1", "measures": {"common_path_of_travel_occupied": value},
                            "confirm": {"common_path_of_travel_occupied": words}}]}
        got = check_parts([rule], given, values, allowed)
        row, = got["rows"]
        assert row["outcome"] == outcome and words in row["line"] and wanted in row["line"], row["line"]
        assert row["line"].count(words) == 1
        if outcome == "fail":
            assert "140" in row["line"]
        else:                    # review round 2: never a pass, never grouped under Complies
            assert got["results"][rule["id"]] == "needs_review"
            assert all(item["status"] != "complies" for item in got["items"])


def test_a_row_on_the_architects_not_occupied_mark_says_which_rooms_it_left_out_and_keeps_its_verdict():
    """Route note decision 1b: a story figure measured leaving out rooms the architect marks not occupied
    (`architect_stated`) says so in every row reading it, after the line; the verdict is the comparison's (a pass
    stays a pass: the architect's statement, not a reading of Gordium's); an IBC rule's row, reading the figure over
    every room, says nothing of it."""
    from rule_format.rulebook import REPO, Context, load
    from design_checker.each_part import check_parts
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    rules = {r["id"]: r for r in load(maine / "5_building_code_rules/drafted/general.yaml")["rules"]}
    allowed = Context.for_jurisdiction(maine).allowed()
    values = {"nfpa_day_care_occupancy": True, "day_care_existing": False, "sprinklered_9_7": False,
              "sprinkler_supervised_9_7": False, "sprinklered_903_3_1_1": True, "sprinklered_903_3_1_2": False}
    words = ("measured leaving out 2 spaces marked not occupied by the architect: SPRINKLERED ABANDONED SPACE (32), "
             "SPRINKLERED ABANDONED SPACE (33)")
    nfpa = rules["general.nfpa_16_2_6_2_point_in_room_to_exit"]
    for value, outcome in ((130.0, "pass"), (160.0, "fail")):
        given = {"story": [{"id": "L1", "name": "Level 1",
                            "measures": {"egress_travel_distance_occupied": value, "egress_travel_distance": value},
                            "architect_stated": {"egress_travel_distance_occupied": words}}]}
        got = check_parts([nfpa], given, values, allowed)
        row, = got["rows"]
        assert row["outcome"] == outcome and row["line"].count(words) == 1, row["line"]
        assert got["results"][nfpa["id"]] == outcome
        ibc, = check_parts([rules["general.ibc_1016_1_travel_distance"]], given, values, allowed)["rows"]
        assert words not in ibc["line"]


# --- what decides a row under an open question's readings when a fact isn't stated (2026-11-30) ----------------------

def _dead_end_rows(*lengths, values=None, rule=None):
    """Maine's Table 16 dead-end rule (16.2.5.2) on one corridor whose dead end is given as question 7's readings."""
    from rule_format.rulebook import REPO, Context, load
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    rule = rule or {r["id"]: r for r in load(maine / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.nfpa_16_2_5_2_dead_end"]
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": v, "named": {"door_ends_dead_end": a}} for v, a in zip(lengths, ("without_door", "with_door"))]},
        "not_measured": {"corridor_dead_end_length": "given as two readings for open question 7"}}]}
    got = each_part.check_parts([copy.deepcopy(rule)], given,
                                values or {"nfpa_day_care_occupancy": True, "day_care_existing": False},
                                Context.for_jurisdiction(maine).allowed())
    assert len(got["items"]) == 1
    return got["items"][0]


QUESTION_7 = "whether a door into a room with another way out ends a dead end is an open question (question 7)"


def test_a_fact_that_decides_it_whatever_the_answer_is_what_the_line_and_the_panel_say():
    """30 or 25 ft, the sprinkler facts not stated: the answer to question 7 changes nothing, so the line names the
    facts alone and the panel asks no question (it said only the question before: the architect answered the wrong
    one). The status is the same: needs review."""
    item = _dead_end_rows(30.0, 25.0)
    assert item["status"] == present.REVIEW
    # (the same words as any row waiting on these facts: each_part._missing_words, its line's own)
    assert item["reason"] == "Corridor 1: sprinklered 9 7, sprinkler supervised 9 7 not measured (or not usable)"
    assert not [c for c in item.get("causes") or [] if c["key"].startswith("question:")]
    assert [c["measure"] for c in item["causes"] if c.get("measure")] == ["sprinklered_9_7",
                                                                          "sprinkler_supervised_9_7"]


def test_a_fact_and_the_question_both_deciding_it_are_said_facts_first():
    """60 or 30 ft: unsprinklered both fail, sprinklered and supervised the question decides: the line says the facts,
    then the question; the panel keeps its question card, after the facts' cards."""
    item = _dead_end_rows(60.0, 30.0)
    assert item["status"] == present.REVIEW
    head, _, question = item["reason"].partition("; then ")
    assert head.startswith("Corridor 1: ") and "not measured" in head and QUESTION_7 not in head
    assert question.startswith(QUESTION_7 + ": under either reading"), item["reason"]
    keys = [c["key"] for c in item["causes"]]
    assert any(k.startswith("question:") for k in keys)
    assert max(i for i, k in enumerate(keys) if k.startswith("fact:")) < keys.index(
        next(k for k in keys if k.startswith("question:")))
    # every fact stated: the question alone, as before
    item = _dead_end_rows(30.0, 5.0, values={"nfpa_day_care_occupancy": True, "day_care_existing": False,
                                              "sprinklered_9_7": False, "sprinkler_supervised_9_7": False})
    assert item["reason"].startswith("Corridor 1: " + QUESTION_7 + ": under one reading it complies")


def _review_title(item):
    from design_checker import grouping
    got = grouping.lines([{**item, "group": present.LAW_GROUP}])
    (line,) = got[grouping.REVIEW_T]
    return line["title"]


def test_the_grouped_title_names_the_facts_and_the_question_never_the_readings_measure():
    """Review round 1: the results' grouped title (grouping._review_title, from each_part.unsettled) said, for a row
    the question changes nothing on, "to give: given as two readings for open question 7, existing change of use
    ..." (the readings' measure, and a fact the rule never reaches); for one both decide, only the question. Now:
    the facts the row waits on, and the question where it may still decide it."""
    title = _review_title(_dead_end_rows(30.0, 25.0))
    assert title == ("Corridor 1: 1 needs review: to give: sprinklered 9 7 not measured (or not usable), "
                     "sprinkler supervised 9 7 not measured (or not usable)")
    title = _review_title(_dead_end_rows(30.0, 5.0))
    assert title.startswith("Corridor 1: 1 needs review: " + QUESTION_7 + ": under either reading")
    assert title.endswith(" · to give: sprinklered 9 7 not measured (or not usable), sprinkler supervised 9 7 not "
                          "measured (or not usable)")


def test_the_question_is_said_first_where_it_decides_it_whatever_the_facts():
    """Two open questions: one combination complies, one fails whatever the sprinkler fact, so the questions decide
    it however the fact turns out: the line says them first, the fact after (parts.QUESTION_FIRST)."""
    from rule_format.rulebook import REPO, Context, load
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    rule = {r["id"]: r for r in load(maine / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.nfpa_16_2_5_2_dead_end"]
    rule = copy.deepcopy(rule) | {
        "check": "corridor_dead_end_length <= 20 or (corridor_dead_end_length <= 25 and sprinklered_9_7)",
        "review_when": []}
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": v, "named": {"door_ends_dead_end": a, "q_other": b}} for v, a, b in
        ((10.0, "with_door", "x"), (30.0, "with_door", "y"), (22.0, "without_door", "x"),
         (22.0, "without_door", "y"))]}}]}
    got = each_part.check_parts([rule], given, {"nfpa_day_care_occupancy": True, "day_care_existing": False},
                                Context.for_jurisdiction(maine).allowed())
    (item,) = got["items"]
    assert item["status"] == present.REVIEW
    assert item["reason"].startswith("Corridor 1: whether a door into a room with another way out ends a dead end "
                                     "and “q other” are open questions (question 7): ")
    assert item["reason"].endswith("; and sprinklered 9 7 not measured (or not usable)")
    # the pane's cards in the same order: the question's first, the fact's after it (review round 1)
    keys = [c["key"] for c in item["causes"]]
    assert keys[0].startswith("question:") and "fact:sprinklered_9_7" in keys[1:], keys


def test_a_row_waiting_beside_an_open_question_is_never_folded_into_gordiums_gaps():
    """Review round 2: a row decided under an open question's readings whose only missing fact is one Gordium doesn't
    measure yet stays with the architect (its question with it), never folded into the measure-by-hand line, even
    where its readings come with no words of their own (each_part.unsettled's `not waits`)."""
    from rule_format.rulebook import REPO, Context, load
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    rule = {r["id"]: r for r in load(maine / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.nfpa_16_2_5_2_dead_end"]
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20 or corridor_width >= 100", "review_when": []}
    given = {"corridor": [{"id": "c", "name": "Corridor 1", "measures": {}, "readings": {"corridor_dead_end_length": [
        {"value": v, "named": {"door_ends_dead_end": a}} for v, a in ((30.0, "without_door"), (5.0, "with_door"))]},
        "not_measured": {"corridor_width": each_part.GORDIUM_GAPS[0]}}]}
    got = each_part.check_parts([rule], given, {"nfpa_day_care_occupancy": True, "day_care_existing": False},
                                Context.for_jurisdiction(maine).allowed())
    (item,) = got["items"]
    assert item["status"] == present.REVIEW and item["open"]["gordium"] is None, item["open"]
    assert item["open"]["notes"][0].startswith(QUESTION_7)


def test_a_line_never_crashes_on_a_waits_on_that_isnt_names():
    """Review round 2: a row's waits_on read as names only (as unsettled reads it), never a crash on anything else."""
    row = {"rule": "r", "part": "corridor", "id": "c", "name": "Corridor 1", "within": None, "outcome": "needs_review",
           "reason": None, "values": {}, "none": False, "unknown": [], "waits_on": [1, "sprinklered_9_7"]}
    assert each_part.line(row, {"id": "r", "for_each": "corridor", "check": "sprinklered_9_7"}, {}, {}) == \
        "Corridor 1: sprinklered 9 7 not measured (or not usable)"


def test_the_pane_has_a_card_for_every_fact_the_line_names():
    """Review round 3: four facts read one after another, the question changing nothing: the line names all four,
    the pane had cards for only the three panel_data.needed walks to. Now one for each the row waits on."""
    from rule_format.rulebook import REPO, load
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    rule = {r["id"]: r for r in load(maine / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.nfpa_16_2_5_2_dead_end"]
    rule = copy.deepcopy(rule) | {"applies_when": "nfpa_day_care_occupancy", "review_when": [], "check":
                                  "corridor_dead_end_length <= 20 or (sprinklered_9_7 and sprinkler_supervised_9_7 "
                                  "and existing_change_of_use and day_care_existing)"}
    item = _dead_end_rows(30.0, 25.0, values={"nfpa_day_care_occupancy": True}, rule=rule)
    assert item["status"] == present.REVIEW and "open question" not in item["reason"]
    named = ["sprinklered_9_7", "sprinkler_supervised_9_7", "existing_change_of_use", "day_care_existing"]
    assert [c["measure"] for c in item["causes"] if c.get("measure")] == named


def test_the_pane_asks_for_the_facts_in_the_lines_order():
    """Review round 4: the cards came in panel_data.needed's order (the check before the review conditions), the
    line in the rule's own (a review condition before the check). The facts the row waits on come first now, in
    the line's order."""
    from rule_format.rulebook import REPO, load
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    rule = {r["id"]: r for r in load(maine / "5_building_code_rules/drafted/general.yaml")["rules"]}[
        "general.nfpa_16_2_5_2_dead_end"]
    rule = copy.deepcopy(rule) | {"check": "corridor_dead_end_length <= 20 or sprinklered_9_7",
                                  "review_when": [{"when": "existing_change_of_use", "reason": "r"}],
                                  "applies_when": "nfpa_day_care_occupancy"}
    item = _dead_end_rows(30.0, 25.0, values={"nfpa_day_care_occupancy": True}, rule=rule)
    assert item["reason"] == ("Corridor 1: existing change of use, sprinklered 9 7 not measured (or not usable)")
    assert [c["measure"] for c in item["causes"] if c.get("measure")] == ["existing_change_of_use", "sprinklered_9_7"]


def test_a_waits_on_that_isnt_a_list_is_read_as_none():
    """Review round 4: a waits_on given as text is never read letter by letter."""
    row = {"rule": "r", "part": "corridor", "id": "c", "name": "Corridor 1", "within": None, "outcome": "needs_review",
           "reason": None, "values": {}, "none": False, "unknown": [], "waits_on": "sprinklered_9_7"}
    assert each_part.line(row, {"id": "r", "for_each": "corridor", "check": "sprinklered_9_7"}, {}, {}) == \
        "Corridor 1: sprinklered 9 7 not measured (or not usable)"


RISERS = {"kind": "rule", "id": "general.bc_1011_5_2_riser_height", "for_each": "stair", "review_when": [],
          "check": 'stair_riser_height - stair_riser_variation >= 4 and (stair_riser_height <= 7 or '
                   '(occupancy_group == "R-3" and stair_riser_height <= 7.75))'}
GROUPS = {"use": set(), "occupancy_group": {"R-2", "R-3", "B"}}


@pytest.mark.parametrize("group, riser, said", [
    ("R-2", 7.5, "riser height 7.5 in, needs ≤ 7 in"),        # Group R-3's 7 3/4 in isn't open to it
    ("R-3", 8.0, "riser height 8 in, needs ≤ 7.75 in"),       # the most lenient limit open to it
    ("R-3", 7.5, None),                                       # passes: nothing to say
    ("R-2", 3.0, None),                                       # fails the minimum, a sum: never a made-up limit
])
def test_a_fail_whose_limit_is_a_choice_says_the_limit_that_holds(group, riser, said):
    """2026-12-02: a riser fail said only its rule's title ("Stair risers 4 to 7 in (7 3/4 in in Group R-3)") while a
    door fail said its width and the limit. A check whose limit is an `or` of limits says the measure and the limit
    open to this part, never one a condition of it rules out."""
    values = {"stair_riser_height": riser, "stair_riser_variation": 0.0, "occupancy_group": group}
    assert each_part._choice_failing(RISERS, values, GROUPS) == said
    assert each_part._first_failing(RISERS, values, GROUPS) is None      # the concern's words are unchanged


def test_a_choice_of_limits_on_two_measures_is_never_said_as_one():
    rule = {**RISERS, "check": "stair_riser_height <= 7 or stair_tread_depth >= 11"}
    values = {"stair_riser_height": 7.5, "stair_tread_depth": 10.0}
    assert each_part._choice_failing(rule, values, GROUPS) is None


def test_a_choice_only_undecided_is_never_said_as_the_cause():
    """Review round 1: a door failing for its missing inside landing, its outside drop not measured, was said as
    "exterior outside drop None in, needs ≤ 8.25 in". Only a choice that definitely fails, on measured values, is
    worded; a riser with its group unknown isn't said against 7 in when Group R-3's 7 3/4 in might hold."""
    door = {"kind": "rule", "id": "general.r318_3_2_other_exterior_door_floor_elevation", "for_each": "exterior_door",
            "review_when": [],
            "check": "exterior_door_inside_landing and exterior_door_inside_drop <= 8.25 and ((exterior_door_outside_landing "
                     "and exterior_door_outside_drop <= 8.25) or (not exterior_door_outside_landing and "
                     "exterior_door_outside_stair_risers <= 2 and not exterior_door_swings_outward))"}
    values = {"exterior_door_inside_landing": False, "exterior_door_inside_drop": 7.0, "exterior_door_outside_landing": True,
              "exterior_door_outside_drop": None, "exterior_door_outside_stair_risers": None,
              "exterior_door_swings_outward": False}
    assert each_part._choice_failing(door, values, {"use": set()}) is None
    unknown = {"stair_riser_height": 7.5, "stair_riser_variation": 4.0}
    assert each_part._choice_failing(RISERS, unknown, GROUPS) is None


@pytest.mark.parametrize("check, values", [
    # RCNYS R318.7.6: an outdoor stair, a door at its top not swinging over it, no top landing: the cure is a landing,
    # never "riser count 4, needs ≤ 2"
    ("stair_top_landing or (stair_top_door and not stair_top_door_swings_over and not stair_exterior) or (stair_exterior "
     "and stair_top_door_exterior and stair_riser_count <= 2 and not stair_top_door_swings_over)",
     {"stair_top_landing": False, "stair_top_door": True, "stair_top_door_swings_over": False, "stair_exterior": True,
      "stair_top_door_exterior": True, "stair_riser_count": 4}),
    # BCNYS 1015.8: an F2006 device on a window 120 in above grade: an F2090 device or a 4 in sphere limit are open to
    # it, so never "needs ≥ 900 in"
    ("(not window_admits_4_in_sphere and ((not window_marked_escape and not window_room_sleeping and not window_room_basement) "
     "or window_sill_above_grade_least >= 900)) or window_fall_prevention_device_f2090 or (window_sill_above_grade_least >= "
     "900 and window_fall_prevention_device_f2006)",
     {"window_admits_4_in_sphere": True, "window_marked_escape": False, "window_room_sleeping": True,
      "window_room_basement": False, "window_sill_above_grade_least": 120.0, "window_fall_prevention_device_f2090": False,
      "window_fall_prevention_device_f2006": True}),
    # review round 3: an alternative open through two design changes (BCNYS Table 1020.2, Group R-2 corridor with no
    # sprinklers and no rating): never "corridor occupant load 24, needs ≤ 10"
    ("corridor_occupant_load <= 10 or ((sprinklered_903_3_1_1 or sprinklered_903_3_1_2) and corridor_fire_rating_hours "
     ">= 0.5) or (occupancy_group in [\"R-3\", \"R-4\"] and sprinklered_903_3_1_3 and corridor_fire_rating_hours >= 1)",
     {"corridor_occupant_load": 24, "sprinklered_903_3_1_1": False, "sprinklered_903_3_1_2": False,
      "sprinklered_903_3_1_3": False, "corridor_fire_rating_hours": 0.0, "occupancy_group": "R-2"}),
    # and RCNYS R318.3.2's side door with no outside landing and a 22.5 in drop: never "outside risers 3, needs ≤ 2"
    ("exterior_door_inside_landing and exterior_door_inside_drop <= 8.25 and ((exterior_door_outside_landing "
     "and exterior_door_outside_drop <= 8.25) or (not exterior_door_outside_landing and exterior_door_outside_stair_risers "
     "<= 2 and not exterior_door_swings_outward))",
     {"exterior_door_inside_landing": True, "exterior_door_inside_drop": 2.0, "exterior_door_outside_landing": False,
      "exterior_door_outside_drop": 22.5, "exterior_door_outside_stair_risers": 3, "exterior_door_swings_outward": False}),
    # review round 4: a limit that moves with the design (BCNYS 1020.5's 2.5 x the dead end's width; 50 ft with
    # sprinklers) is never one limit: no "needs ≤ 20 ft" where widening it complies
    ("corridor_dead_end_length <= 20 or corridor_dead_end_length < 2.5 * corridor_dead_end_least_width",
     {"corridor_dead_end_length": 25.0, "corridor_dead_end_least_width": 8.0}),
    ("corridor_dead_end_length <= (50 if occupancy_group in [\"B\", \"R-2\"] and sprinklered_903_3_1_1 else 20) or "
     "corridor_dead_end_length < 2.5 * corridor_dead_end_least_width",
     {"corridor_dead_end_length": 30.0, "corridor_dead_end_least_width": 10.0, "occupancy_group": "R-2",
      "sprinklered_903_3_1_1": False}),
])
def test_a_choice_a_design_yes_no_keeps_open_names_no_one_limit(check, values):
    """Review round 2: an alternative failing only on a yes/no the design can change (a top landing, a fall-prevention
    device) is a way to comply, so no one limit holds and the line keeps the rule's title; only a fact about the
    building (the occupancy group) closes an alternative."""
    kind = "stair" if check.startswith("stair") else "window" if check.startswith("(not window") else         "corridor" if check.startswith("corridor") else "exterior_door"
    rule = {"kind": "rule", "id": "x", "for_each": kind, "review_when": [], "check": check}
    allowed = {"use": set(), "occupancy_group": {"R-2", "R-3", "R-4"},
               **{k: "boolean" for k in ("sprinklered_903_3_1_1", "sprinklered_903_3_1_2", "sprinklered_903_3_1_3")}}
    assert each_part.part_outcome(rule, values, allowed) == "fail"          # a real fail, never a vacuous None
    assert each_part._choice_failing(rule, values, allowed) is None
    assert each_part._choice_failing(RISERS, {"stair_riser_height": 7.5, "stair_riser_variation": 0.0,
                                              "occupancy_group": "R-2"}, GROUPS) == "riser height 7.5 in, needs ≤ 7 in"


def test_a_riser_just_over_the_limit_never_reads_as_meeting_it():
    """2026-12-02: a 7.004 in riser read "riser height 7 in, needs ≤ 7 in"; the figure and its limit read apart."""
    values = {"stair_riser_height": 7.004, "stair_riser_variation": 0.0, "occupancy_group": "R-2"}
    assert each_part._choice_failing(RISERS, values, GROUPS) == "riser height 7.004 in, needs ≤ 7 in"
    simple = {"kind": "rule", "id": "x", "for_each": "stair", "review_when": [], "check": "stair_riser_height <= 7"}
    assert each_part._first_failing(simple, {"stair_riser_height": 7.004}, {"use": set()}) == "riser height 7.004 in, needs ≤ 7 in"



def test_an_amount_at_the_checkers_limit_says_so_and_the_line_uses_the_real_limit():
    """Skeptics, 2026-12-02: a strict limit failed at the checker's equality read "(0.0000005 ft over)" beside a figure
    under it; the amount line read its limit back from the table's rounded text."""
    from design_checker import check
    row = {"Table limit": "< 25", "Proposed": 24.9999995, "Units": "ft", "Requirement": "Height"}
    assert check._amount(row) == "Height 25 ft, needs < 25 ft (at the limit)"
    rule = {"id": "x", "check": "rear_yard >= 0.15 * lot_depth"}
    measured = {"rear_yard": {"value": 14.9999998}, "lot_depth": {"value": 100.000006}}
    row = {"Table limit": "≥ 15", "Proposed": 14.9999998, "Units": "ft", "Requirement": "Rear yard"}
    said = check._amount(row, rule, measured)
    # the real limit, read apart; the figure toward the fail side, so the shortfall reads at least as large as it is
    assert said == "Rear yard 14.999999 ft, needs ≥ 15.000001 ft (0.000002 ft short)", said


def test_a_shortfall_reads_the_difference_of_its_two_figures_in_every_golden():
    """Cold review: "Front yard 15 ft, needs ≥ 25 ft (1 ft short)" (10 ft): every "(N short/over)" in the stored goldens
    is the difference of the two figures written beside it."""
    import re
    from design_checker import goldens
    _, answers = goldens.stored()
    line = re.compile(r"(-?[\d,]+\.?\d*) ([a-z ]+?), needs [≥≤<>] (-?[\d,]+\.?\d*) [a-z ]+? \((-?[\d,]+\.?\d*) [a-z ]+? (?:short|over)\)")
    seen = 0

    def walk(x):
        if isinstance(x, dict):
            for v in x.values():
                yield from walk(v)
        elif isinstance(x, list):
            for v in x:
                yield from walk(v)
        elif isinstance(x, str):
            yield x
    for answer in answers.values():
        for text in walk(answer):
            for got, _, need, far in line.findall(text):
                f = lambda t: float(t.replace(",", ""))
                seen += 1
                assert abs(abs(f(got) - f(need)) - f(far)) < 1e-9, text
    assert seen > 50


def test_a_whole_number_shortfall_reads_whole():
    from design_checker import check
    row = {"Table limit": "≥ 25", "Proposed": 15, "Units": "ft", "Requirement": "Front yard"}
    said = check._amount(row, {"id": "x", "check": "front_yard >= 25"}, {"front_yard": {"value": 15}})
    assert said == "Front yard 15 ft, needs ≥ 25 ft (10 ft short)", said


def test_a_fraction_limit_reads_as_the_law_writes_it_on_a_fail_line():
    """The coordinator, 2026-12-02: 1/3 in a rule's formula is the law's own number: "needs ≥ 1/3", never "≥ 0.34"."""
    rule = {"kind": "rule", "id": "x", "for_each": "story", "review_when": [], "check": "exit_remoteness_ratio >= 1 / 3"}
    said = each_part._first_failing(rule, {"exit_remoteness_ratio": 0.3}, {"use": set()})
    assert said is not None and said.endswith("needs ≥ 1/3"), said


def test_the_remoteness_rule_reads_one_third_as_the_law_writes_it():
    """Cold review: the real path for 1/3 is 1007.1.1's remoteness rules, an "or" read by _choice_failing."""
    from design_checker import egress
    rules = {r.get("id"): r for law in egress.laws("regulations/jurisdictions/new_york/ithaca_city")["laws"]
             for r in law["rules"]}
    rule = rules["general.bc_1007_1_1_remoteness"]
    values = {"exit_remoteness_ratio": 0.3, "sprinklered_903_3_1_1": True, "sprinklered_903_3_1_2": False,
              "occupancy_group": "B"}
    allowed = {"use": set(), "occupancy_group": {"B"}, "sprinklered_903_3_1_1": "boolean",
               "sprinklered_903_3_1_2": "boolean"}
    said = each_part._choice_failing(rule, values, allowed)
    assert said is not None and said.endswith("0.3, needs ≥ 1/3"), said


def test_a_shortfall_beside_a_fraction_limit_is_worked_out_from_its_number():
    """Cold review: "Front yard 30 ft, needs ≥ 100/3 ft" crashed working out how far (float("100/3"))."""
    from design_checker import check
    row = {"Table limit": "≥ 33.34", "Proposed": 30.0, "Units": "ft", "Requirement": "Front yard"}
    said = check._amount(row, {"id": "x", "check": "front_yard >= 100 / 3"}, {"front_yard": {"value": 30.0}})
    assert said == "Front yard 30 ft, needs ≥ 100/3 ft (3.34 ft short)", said


def test_a_fraction_reads_as_the_law_writes_it_in_the_checker_line_and_the_permit_sheets():
    """Cold review round 2: the checker's first-failing line and the permit sheets were unpinned; the shortfall beside
    a fraction is never overstated by a whole step (0.034 short for 0.0333, never 0.04)."""
    from design_checker import check
    from permit_sheets import words
    said = check._first_failing({"id": "x", "check": "front_yard >= 100 / 3 and front_yard <= 50"},
                                {"front_yard": {"value": 30.0, "unit": "ft"}})
    assert said == "Front yard 30 ft, needs ≥ 100/3 ft", said
    assert words.required_and_proposed({"check": "exit_remoteness_ratio >= 1 / 3", "for_each": "story"},
                                       {"exit_remoteness_ratio": 0.3}) == ("1/3 min", "0.3")
    row = {"Table limit": "≥ 33.34", "Proposed": 33.3, "Units": "ft", "Requirement": "Front yard"}
    said = check._amount(row, {"id": "x", "check": "front_yard >= 100 / 3"}, {"front_yard": {"value": 33.3}})
    assert said == "Front yard 33.3 ft, needs ≥ 100/3 ft (0.034 ft short)", said


def test_an_if_else_limit_reads_the_branch_the_checker_takes():
    """Cold review rounds 3 and 4: the branch choosers (Maine's 1007.1.1: 1/3 where sprinklered, else 1/2) on each
    part's line, the permit sheets, the checker's first-failing line and its shortfall line (check._amount). The
    choice line (_choice_failing) gives up on a limit that moves with the design before it reads one."""
    from permit_sheets import words
    check = "exit_remoteness_ratio >= (1 / 3 if sprinklered_903_3_1_1 or sprinklered_903_3_1_2 else 1 / 2)"
    rule = {"kind": "rule", "id": "x", "for_each": "story", "review_when": [], "check": check}
    values = {"exit_remoteness_ratio": 0.3, "sprinklered_903_3_1_1": True, "sprinklered_903_3_1_2": False}
    allowed = {"use": set(), "sprinklered_903_3_1_1": "boolean", "sprinklered_903_3_1_2": "boolean"}
    said = each_part._first_failing(rule, values, allowed)
    assert said is not None and said.endswith("0.3, needs ≥ 1/3"), said
    assert words.required_and_proposed({"check": check, "for_each": "story"}, values, allowed) == ("1/3 min", "0.3")
    from design_checker import check as checker
    said = checker._first_failing({"id": "x", "check": "front_yard >= (100 / 3 if abuts_r1_district else 25) and front_yard <= 50"},
                                  {"front_yard": {"value": 30.0, "unit": "ft"}, "abuts_r1_district": {"value": True}})
    assert said == "Front yard 30 ft, needs ≥ 100/3 ft", said


def test_the_shortfall_line_reads_an_if_else_fraction_as_the_law_writes_it():
    """Cold review round 4: check._amount's chooser (through _real_need) was unpinned."""
    from design_checker import check as checker
    row = {"Table limit": "≥ 33.34", "Proposed": 30.0, "Units": "ft", "Requirement": "Front yard"}
    said = checker._amount(row, {"id": "x", "check": "front_yard >= (100 / 3 if abuts_r1_district else 25)"},
                           {"front_yard": {"value": 30.0}, "abuts_r1_district": {"value": True}})
    assert said == "Front yard 30 ft, needs ≥ 100/3 ft (3.34 ft short)", said


def test_a_pass_under_every_reading_says_the_figures_it_passes_at():
    """GOD-134: a dead end of 5 or 18 ft passes under either answer to question 7, and its line said only "complies",
    no figure. It says the least and the most it passes at; the status is the same (a pass)."""
    item = _dead_end_rows(18.0, 5.0, values={"nfpa_day_care_occupancy": True, "day_care_existing": False,
                                             "sprinklered_9_7": False, "sprinkler_supervised_9_7": False})
    assert item["status"] == present.COMPLIES
    assert item["reason"].endswith(": complies under every reading: corridor dead end length 5.0 to 18.0 ft"), item["reason"]
    assert item["detail"]["line"] == item["reason"]


def test_a_door_passing_at_its_least_and_its_most_says_both_occupant_loads():
    """GOD-134's door: 1010.1.2.1 asks the swing only at 50 or more, and a door swinging against egress serving 4.04
    occupants at its least and 9.71 at its most passes at both. Its line said "complies" with no number; it says
    "complies under every reading: 4.04 to 9.8 occupants" (the least down, the most up; 4.0 would be a whole number it
    isn't: the orchestrator's round 1, F1). Still a pass; at 40 to 60 the
    same door is in review, its words as before (the readings' figures said in the question's words)."""
    from rule_format.place import place
    from rule_format.published import frozen
    from rule_format.rulebook import REPO, joined_rulebook
    ithaca = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    folder, book = next((f, b) for f, b in place(ithaca).inherited_rulebooks() if f.name == "new_york_state_building")
    published = frozen(folder, book)
    rule = next(r for r in joined_rulebook(book, published["book"])["rules"]
                if r["id"] == "general.bc_1010_1_2_1_direction_of_swing")
    allowed = {**ALLOWED, **published["kinds"]}

    def door(least, most, swings_with_egress=False):
        given = {"means_of_egress_door": [{"id": "d1", "name": "Door 1", "measures": {
            "moe_door_swings_with_egress": swings_with_egress, "moe_door_swinging": True}, "readings": {"moe_door_occupant_load": [
                {"value": least, "named": {"door_occupants_served": "rooms_that_must_pass"}},
                {"value": most, "named": {"door_occupants_served": "rooms_that_may_pass"}}]}}]}
        got = each_part.check_parts([copy.deepcopy(rule)], given, {"occupancy_group": "B",
                                                                   "occupied_outdoor_areas": False}, allowed)
        assert len(got["items"]) == 1
        return got["items"][0]
    item = door(4.04, 9.71)
    assert item["status"] == present.COMPLIES
    assert item["reason"].startswith("Door 1: ") and item["reason"].endswith(
        ": complies under every reading: 4.04 to 9.8 occupants"), item["reason"]
    # the live eval of 2026-12-26, L2 (D20): an exterior door swinging out passes whatever its load, so 0.0 to 63.1
    # occupants beside "complies" said a figure past 1010.1.2.1's 50 it doesn't pass on: no figures
    item = door(0.0, 63.075, swings_with_egress=True)
    assert item["status"] == present.COMPLIES and item["reason"].endswith(": complies"), item["reason"]
    item = door(40.0, 60.0)
    assert item["status"] == present.REVIEW and "under every reading: " not in item["reason"]
    assert "40.0 occupants" in item["reason"] and "60.0 occupants" in item["reason"], item["reason"]
