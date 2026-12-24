"""A Building Code rule set aside, said in the architect's words, and the per-group rules of a building of two or more
groups (design_checker/set_aside.py). Europa's restaurant (Groups A-2, F-1 and S-2, PR #409's goldens) showed both:
"Not applicable: occupancy_group in [...] and (sprinklered_903_3_1_1 or ...) is not so, as stated (...)" on 37 rows,
and 903.2.1.2's Group A-2 sprinklers, Table 1017.2's rows and others reading "not applicable" to a building with a
Group A-2 portion, because two or more groups make the building's one group "mixed"."""

import copy
import json
import re
import sys

import pytest

from design_checker import code_scope, egress, present, set_aside, ui_data
from rule_format.rulebook import REPO, _kinds

sys.path.insert(0, str(REPO / "packages/design_checker/tests"))
from test_plain_checker_words import problems  # noqa: E402
from test_ui_data import APARTMENT, _ctx, class_problems  # noqa: E402

# the Building Code's measures as its rules read them (its proposed measures: the groups, the systems...)
KINDS = _kinds(next(law for law in egress.laws("regulations/jurisdictions/new_york/ithaca_city")["laws"]
                    if law["scope"] == code_scope.BUILDING)["kinds"])
ENGINEERS = re.compile(r"\b[a-z][a-z0-9]*(?:_[a-z0-9]+)+\b|\b(?:None|True|False)\b|\w\s=\s\w|\[|\]")


def _values(**building) -> dict:
    """The law's values for a building block, as egress._law_values gives them."""
    return {**code_scope.building_measures(building), set_aside.GIVEN: code_scope._given(building)[0]}


# ---- the words: what was stated, never the formula ----------------------------------------------------------------

@pytest.mark.parametrize("when, building, want", [
    # Table 803.13's sprinklered rows: the groups don't decide it (mixed is listed), the system does
    ('occupancy_group in ["A-1", "A-2", "mixed"] and (sprinklered_903_3_1_1 or sprinklered_903_3_1_2)',
     {"occupancy_groups": ["A-2", "F-1", "S-2"], "sprinkler_system": "none"},
     "Not applicable, as you stated: the building has no sprinkler system (Gordium: Sprinkler system)"),
    # 903.2.5.2: a group fact worked out from the groups, said as the groups and what they mean here
    ('group_h_present and occupancy_group in ["H-5", "mixed"]', {"occupancy_groups": ["A-2", "F-1", "S-2"]},
     "Not applicable, as you stated: the building's groups are A-2, F-1 and S-2, none of them Group H "
     "(Gordium: Occupancy groups)"),
    ('occupancy_group == "I-2"', {"occupancy_groups": ["A-2", "B"]},
     "Not applicable, as you stated: the building's groups are A-2 and B, none of them Group I-2 "
     "(Gordium: Occupancy groups)"),
    ('occupancy_group == "I-2"', {"occupancy_groups": ["R-2"]},
     "Not applicable, as you stated: the building is Group R-2, not Group I-2 (Gordium: Occupancy groups)"),
    # a family listed whole is said by its letter
    ('occupancy_group in ["H-1", "H-2", "H-3", "H-4", "H-5"]', {"occupancy_groups": ["R-2"]},
     "Not applicable, as you stated: the building is Group R-2, not Group H (Gordium: Occupancy groups)"),
    ("nfpa_13r_stated", {"sprinkler_system": "nfpa_13"},
     "Not applicable, as you stated: the building's sprinkler system is NFPA 13 (Gordium: Sprinkler system)"),
    # two facts, each deciding it: both said, in the marks' order
    ("care_facility or occupancy_group_i4", {"occupancy_groups": ["B"], "care_facility": False},
     "Not applicable, as you stated: the building is Group B, not Group I-4 (Gordium: Occupancy groups); "
     "Care facility: No"),
])
def test_a_rule_set_aside_says_what_was_stated(when, building, want):
    got = set_aside.words(when, _values(**building), KINDS)
    assert got == want
    assert not ENGINEERS.search(got), got


def test_what_the_model_shows_is_never_said_as_stated():
    """A fact whose value isn't the statement's own (a No the model contradicts, set aside; a Yes it shows) is named
    by its mark in a neutral sentence, never "as you stated" (nor "what the model shows": it may not be the model)."""
    values = _values(occupancy_groups=["B"], care_facility=False)
    values["care_facility"] = True                     # as the rooms showing care would make it
    got = set_aside.words("not care_facility", values, KINDS)
    assert got == "Not applicable to the building's facts as Gordium has them: Care facility"
    assert not ENGINEERS.search(got)


# ---- two or more groups: a group of its own stated is never "not applicable" -----------------------------------

def test_a_rule_for_a_stated_group_reaches_it_and_one_for_none_of_them_does_not():
    values = _values(occupancy_groups=["A-2", "B"])
    assert values["occupancy_group"] == code_scope.MIXED
    assert set_aside.groups_reached('occupancy_group in ["A-2"]', values, KINDS) == ["A-2"]
    assert set_aside.groups_reached('occupancy_group in ["A-1", "A-2", "B", "E"]', values, KINDS) == ["A-2", "B"]
    assert set_aside.groups_reached('occupancy_group == "I-2"', values, KINDS) == []
    assert set_aside.groups_reached('occupancy_group in ["H-1", "H-2"]', values, KINDS) == []
    # a rule "mixed" already reaches applies: nothing to move; one building group: nothing to move
    assert set_aside.groups_reached('occupancy_group in ["A-2", "mixed"]', values, KINDS) == []
    assert set_aside.groups_reached('occupancy_group in ["A-2"]', _values(occupancy_groups=["B"]), KINDS) == []
    # set aside by another stated fact whatever the group: stays set aside
    with_system = _values(occupancy_groups=["A-2", "B"], sprinkler_system="none")
    assert set_aside.groups_reached('occupancy_group in ["A-2"] and sprinklered_903_3_1_1', with_system, KINDS) == []
    # a fact not stated beside it: may reach it, so reached (never "not applicable" on what isn't known)
    assert set_aside.groups_reached('occupancy_group in ["A-2"] and sprinklered_903_3_1_1', values, KINDS) == ["A-2"]
    why = set_aside.reached_why(values, ["A-2"])
    assert why.startswith(ui_data.PERSON_CHECKS) and "two or more groups as you stated them (A-2 and B)" in why
    assert "reaches Group A-2 among them" in why and "Section 508" in why and "1004.4" in why
    assert not ENGINEERS.search(why), why


@pytest.fixture(scope="module")
def mixed():
    """The four-unit apartment's Revit request, its groups stated A-2 and B (a building of two or more groups), and
    once I-2 and B: the worker's whole answer, every surface the pane reads."""
    from design_checker.__main__ import answer
    out = {}
    for groups in (["A-2", "B"], ["I-2", "B"]):
        request = json.loads(APARTMENT.read_text(encoding="utf-8"))
        request = copy.deepcopy(request)
        request["interior"]["building"] = {**(request["interior"].get("building") or {}), "occupancy_groups": groups}
        got = answer(request)
        assert got["ok"], got.get("error")
        out[tuple(groups)] = got["result"]
    return out


PER_GROUP = ("general.bc_903_2_1_2_group_a2_sprinklers",       # Group A-2, for each space
             "general.bc_table_1017_2_a_e_f1_m_r_s1",          # Table 1017.2's row for A, each story
             "general.bc_table_1017_2_b")                      # and its row for B


def test_a_building_of_a2_and_b_never_reads_its_groups_rules_not_applicable(mixed):
    got = mixed[("A-2", "B")]
    results = got["egress"]["results"]
    for rule in PER_GROUP:
        assert results[rule] == "needs_review", rule
        rows = [i for i in got["view"]["items"] if i.get("rule") == rule]
        assert rows and all(i["status"] == present.REVIEW for i in rows), rule
        assert any("reaches Group" in i["reason"] for i in rows), rule
    reached = [i for i in got["view"]["items"]
               if "two or more groups as you stated them (A-2 and B)" in (i.get("reason") or "")]
    assert reached and {i["rule"] for i in reached} >= set(PER_GROUP)
    # a Group H rule, and Table 1020.2 note a's Group I-2: none of the stated groups, so still not applicable
    for rule in ("general.bc_903_2_5_1_group_h_sprinklers", "general.bc_table_1017_2_h1",
                 "general.bc_table_1020_2_note_a_group_i2"):
        assert results[rule] == "not_applicable", rule
    note_a, = [i for i in got["view"]["items"] if i.get("rule") == "general.bc_table_1020_2_note_a_group_i2"]
    assert note_a["status"] == present.NOT_APPLICABLE
    assert note_a["reason"] == ("Not applicable, as you stated: the building's groups are A-2 and B, none of them "
                                "Group I-2 (Gordium: Occupancy groups)")
    # every row the move made keeps the pane's rules: an ask for each, in plain words
    assert not class_problems({"items": reached}, _ctx())
    # (the words the move wrote: a cause's own words, as before it, are each_part's and occupant_load's)
    assert not problems({"view": {"items": [{"reason": i["reason"], "asks": [a for a in i["asks"] if a["why"] in i["reason"]]}
                                            for i in reached]}})


def test_a_flag_for_a_stated_group_is_a_persons_check(mixed):
    """Table 1020.2 note a, a flag for Group I-2 alone: in a building of I-2 and B it reaches the I-2 portion."""
    got = mixed[("I-2", "B")]
    note_a, = [i for i in got["view"]["items"] if i.get("rule") == "general.bc_table_1020_2_note_a_group_i2"]
    assert note_a["status"] == present.REVIEW and got["egress"]["results"][note_a["rule"]] == "needs_review"
    assert "reaches Group I-2 among them" in note_a["reason"]
    assert note_a["asks"] and not class_problems({"items": [note_a]}, _ctx())


# ---- review round 1: a certain fail kept, cards only for what can change a row, 13R said ------------------------

BUILDING_KINDS = next(law for law in egress.laws("regulations/jurisdictions/new_york/ithaca_city")["laws"]
                      if law["scope"] == code_scope.BUILDING)["kinds"]
RULES = {r.get("id"): r for law in egress.laws("regulations/jurisdictions/new_york/ithaca_city")["laws"]
         for r in law["rules"] if isinstance(r, dict)}
STATED = {"sprinkler_system": "nfpa_13", "special_egress_spaces": False, "other_level_egress_into_corridors": False,
          "ambulatory_care_facility": False, "corridors_within_dwelling_units": False}


def _corridor(rule_id, groups, **measures):
    from design_checker import each_part
    values = _values(occupancy_groups=groups, **STATED)
    got = each_part.check_parts([RULES[rule_id]], {"corridor": [{"id": "c1", "name": "C1", "measures": measures}]},
                                values, BUILDING_KINDS)
    row, = got["rows"]
    return row


# a story of 120: more than one exit surely required, so 1020.5's limit holds (a story that may have a single exit
# needs review, the citation audit, GOD-156)
DEAD_END = {"corridor_width": 60, "corridor_occupant_load": 10, "corridor_dead_end_length": 200,
            "corridor_dead_end_least_width": 44, "corridor_dead_end_through_door": False,
            "corridor_story_occupant_load": 120, "corridor_story_rooms_exit_directly_outside": False}


@pytest.mark.parametrize("rule_id, groups, measures", [
    ("general.bc_table_1020_3_corridor_width", ["A-2", "B"], {"corridor_width": 20, "corridor_occupant_load": 10}),
    ("general.bc_1020_5_dead_end_other_groups", ["A-2", "B"], DEAD_END),
])
def test_a_fail_under_every_stated_group_is_a_fail(rule_id, groups, measures):
    """1004.4: a means of egress serving several occupancies meets the more stringent of all, and each portion its own
    (508): a fail under each stated group's own requirement is certain, never hidden as needs review."""
    for g in groups:
        assert _corridor(rule_id, [g], **measures)["outcome"] == "fail", g
    row = _corridor(rule_id, groups, **measures)
    assert row["outcome"] == "fail" and row["groups_fail"] == groups
    assert "1004.4" in row["reason"] and "does not comply" in row["reason"].lower()
    assert "which rooms are which group" not in row["reason"]


def test_a_rule_not_failing_under_every_stated_group_stays_a_persons_check():
    # passes under each: never a pass (requirements can add up across groups)
    assert _corridor("general.bc_table_1020_3_corridor_width", ["A-1"], corridor_width=60,
                     corridor_occupant_load=10)["outcome"] == "pass"
    row = _corridor("general.bc_table_1020_3_corridor_width", ["A-2", "B"], corridor_width=60, corridor_occupant_load=10)
    assert row["outcome"] == "needs_review" and "groups_fail" not in row
    # a stated group the rule isn't for (R-2 beside B, Table 1020.2's A, B, E, F, M, S, U row): needs review
    row = _corridor("general.bc_table_1020_2_a_b_e_f_m_s_u", ["R-2", "B"], corridor_occupant_load=60,
                    corridor_fire_rating_hours=0)
    assert row["outcome"] == "needs_review" and row["groups_reached"] == ["B"]


def test_a_moved_rows_cards_ask_only_what_can_change_it(mixed):
    """903.2.1.2 in a building of A-2 and B: no answer but the groups takes it out of review, so no card asks the
    sprinkler system or a room's function (their words stay in its reason); its person's check card stays."""
    rows = [i for i in mixed[("A-2", "B")]["view"]["items"] if i.get("rule") == PER_GROUP[0]]
    assert rows
    for row in rows:
        kinds = [a["kind"] for a in row["asks"]]
        assert ui_data.MARK not in kinds and ui_data.FIX_MODEL not in kinds and ui_data.MEASURE not in kinds, row["asks"]
        assert any(a["headline"] == set_aside.REACHED_HEADLINE and a["why"] in row["reason"]
                   and "reaches Group A-2" in a["why"] for a in row["asks"]), row["asks"]
    said = [r for r in rows if "Once that is decided, it also needs: " in r["reason"]]
    assert said and any("sprinkler system" in r["reason"] for r in said)


def test_a_13r_system_903_3_1_2_does_not_count_is_said_why():
    """An R-2 building of five stories stated with NFPA 13R: 903.3.1.2 doesn't count it (four stories at most), and the
    Table 803.13 sprinklered rows say so, never "what the model shows"."""
    values = _values(occupancy_groups=["R-2"], sprinkler_system="nfpa_13r", stories_above_grade_plane=5)
    got = set_aside.words('occupancy_group in ["R-2", "mixed"] and (sprinklered_903_3_1_1 or sprinklered_903_3_1_2)',
                          values, KINDS)
    assert got == ("Not applicable, as you stated: the building's sprinkler system is NFPA 13R, which 903.3.1.2 doesn't "
                   "count above four stories above grade plane (Gordium: Sprinkler system; Gordium: Stories above grade "
                   "plane: 5)")
    assert not ENGINEERS.search(got) and "model" not in got


# ---- review round 2: the moved row's card, the fact that can set it aside, a fail said once --------------------

def test_a_moved_rows_card_is_the_groups_decision_never_a_judgment_word():
    """Table 1006.3.4(2)'s rows on Europa (A-2, F-1, S-2) once read "Decide what the code's “approved” asks here": the
    word from Table 1006.3.4(1)'s R-2 footnote in its quote. A moved row's card is the decision it is."""
    item = {"id": "x", "status": present.REVIEW, "detail": {"quotes": [{"text": "where approved by the code official"}]}}
    why = set_aside.reached_why(_values(occupancy_groups=["A-2", "B"]), ["A-2"])
    assert "Gordium can't tell yet which rooms are which group" in why and "marked" not in why
    got = ui_data.person_check({"kind": ui_data.DECIDE, "key": "k", "headline": "h", "why": why, "elements": []},
                               item, None)
    assert got["headline"] == set_aside.REACHED_HEADLINE and "approved" not in got["headline"]
    # a flag's own person's check still reads its quote's word
    flag = ui_data.person_check({"kind": ui_data.DECIDE, "key": "k", "headline": "h",
                                 "why": ui_data.PERSON_CHECKS + "x", "elements": []}, item, None)
    assert "approved" in flag["headline"]
    from design_checker import goldens
    _, answers = goldens.stored()
    rows = [i for i in answers["permit_models/365_connecticut/after_setup"]["view"]["items"]
            if str(i.get("rule")).startswith("general.bc_table_1006_3_4_2__")]
    assert rows and all(a["headline"] == set_aside.REACHED_HEADLINE for i in rows for a in i["asks"]
                        if a["why"].startswith(set_aside.REACHED_HEAD)), [i["asks"] for i in rows]


STORY = {"story_exit_count": 1, "story_occupant_load": 8, "egress_travel_distance": 40,
         "story_first_above_or_below_grade": False, "story_fourth_or_higher_above_grade": False}


def test_a_moved_row_asks_the_fact_that_can_set_it_aside():
    """Table 1006.3.4(1)'s R-2 dwelling units row, one story, groups A-2 and R-2: stating the R-2 units are sleeping
    units sets it aside, so its card is asked (as for R-2 alone), never only the person's check."""
    from design_checker import each_part
    rule = RULES["general.bc_table_1006_3_4_1__r2_dwelling_units"]
    def check(**facts):
        values = _values(occupancy_groups=["A-2", "R-2"], **{**STATED, **facts})
        return each_part.check_parts([rule], {"story": [{"id": "p1", "name": "P1", "measures": dict(STORY)}]},
                                     values, BUILDING_KINDS)
    got = check()
    item, = got["items"]
    assert item["status"] == present.REVIEW and "reaches Group R-2" in item["reason"]
    asks = ui_data.asks_of({**item, "group": present.LAW_GROUP}, _ctx())
    assert any(a.get("field") == "building.r2_sleeping_units" for a in asks), asks
    assert check(r2_sleeping_units=True)["rows"][0]["outcome"] == "not_applicable"     # the answer moves it


def test_the_i4_dead_end_fails_only_where_i4_is_the_only_group():
    """Review rounds 1 and 2 of #609 (GOD-156, F3): the I-4 rule reaches every corridor of a building listing Group I-4,
    so in a building of Groups I-4 and R-2 (13R) an apartment corridor on a second story of 4 dwelling units, which may
    have a single exit (Table 1006.3.4(1), note a), where 1020.5 sets no limit, failed on the I-4 row's 20 ft. Its fail
    is certain only where Group I-4 is the building's only group; with another group it needs review. Alone, Group I-4
    still fails where Table 1006.3.4(2)'s Group I row ("10", first story only) makes two exits certain."""
    def row(groups, sprinklers, **story):
        values = _values(occupancy_groups=groups, **{**STATED, "sprinkler_system": sprinklers})
        from design_checker import each_part
        got = each_part.check_parts([RULES["general.bc_1020_5_dead_end"]], {"corridor": [
            {"id": "c1", "name": "C1", "measures": {"corridor_dead_end_length": 30, "corridor_dead_end_least_width": 5,
                                                    "corridor_story_rooms_exit_directly_outside": False, **story}}]},
            values, BUILDING_KINDS)["rows"]
        return got[0]["outcome"]
    second = {"corridor_story_occupant_load": 20, "corridor_story_first_above_or_below_grade": False,
              "corridor_story_dwelling_units": 4}
    # Groups I-4 and B with NFPA 13: the corridor may be the offices', where exception 2 gives 50 ft, so a 30 ft dead end
    # needs review on the I-4 row's 20 ft (with 13R it would fail under both groups: a fail the rule can't yet tell,
    # known and said in the PR, never a false one)
    assert row(["I-4", "B"], "nfpa_13", corridor_story_occupant_load=300) == "needs_review"
    for sprinklers in ("nfpa_13r", "nfpa_13"):
        assert row(["I-4", "R-2"], sprinklers, **second) == "needs_review", sprinklers
        assert row(["I-4"], sprinklers, **second) == "fail", sprinklers          # alone, off the first story
        assert row(["I-4"], sprinklers, corridor_story_occupant_load=11,
                   corridor_story_first_above_or_below_grade=True) == "fail", sprinklers   # over Group I's 10
        assert row(["I-4"], sprinklers, corridor_story_occupant_load=10,
                   corridor_story_first_above_or_below_grade=True) == "needs_review", sprinklers


def test_the_upper_story_reading_is_said_beside_a_fail_and_never_unmakes_a_pass():
    """Review round 3 of the #609 fixes: the measured "no" (no room exits directly outside) on Gordium's reading of
    1006.3.4 item 2 (routes.NO_WAY_OUT_READING) rests the corridor's figure on that reading. A long dead end on an upper
    office floor fails with the reading said beside it; a short one still passes (the reading can't change it)."""
    from design_checker import each_part
    from model_measurement.routes import NO_WAY_OUT_READING
    def row(length):
        corridor = {"id": "c1", "name": "C1", "measures": {
            "corridor_dead_end_length": length, "corridor_dead_end_least_width": 5, "corridor_story_occupant_load": 60,
            "corridor_story_rooms_exit_directly_outside": False, "corridor_story_first_above_or_below_grade": False,
            "corridor_story_second_above_grade_plane": True},
            "rests_on": {"corridor_story_rooms_exit_directly_outside": NO_WAY_OUT_READING}}
        values = _values(occupancy_groups=["B"], **{**STATED, "sprinkler_system": "none"})
        return each_part.check_parts([RULES["general.bc_1020_5_dead_end_other_groups"]], {"corridor": [corridor]},
                                     values, BUILDING_KINDS)["rows"][0]
    long, short = row(30), row(10)
    assert long["outcome"] == "fail" and NO_WAY_OUT_READING in long["rests_on"]
    assert short["outcome"] == "pass"


def test_a_fail_under_every_group_says_a_line_alike_once():
    # Group M, not R-2: a sprinklered R-2 story may have a single exit (Table 1006.3.4(1) note a), so 1020.5 may not
    # apply to it and its row needs review (the citation audit, GOD-156)
    row = _corridor("general.bc_1020_5_dead_end_other_groups", ["A-2", "B", "M"], **DEAD_END)
    assert row["outcome"] == "fail" and "as Group" not in row["reason"]
    assert row["reason"].count("Dead ends, every group but I-4") == 1
    row = _corridor("general.bc_table_1020_3_corridor_width", ["A-2", "B"], corridor_width=20, corridor_occupant_load=10)
    assert row["reason"].count("corridor width 20 in, needs ≥ 36 in") == 1


def test_a_fail_under_every_group_names_each_group_beside_its_own_figure():
    """Cold review round 3: with groups A-2, B and I-2, a 20 in corridor reads A-2's and B's 36 in apart from I-2's
    96 in; nothing pinned which group stood beside which figure."""
    row = _corridor("general.bc_table_1020_3_corridor_width", ["A-2", "B", "I-2"], corridor_width=20,
                    corridor_occupant_load=10)
    assert row["outcome"] == "fail", row
    assert "as Groups A-2 and B: corridor width 20 in, needs ≥ 36 in; as Group I-2: corridor width 20 in, needs ≥ 96 in" \
        in row["reason"], row["reason"]


SERVED = "Gordium's reading, to confirm: Office through Lobby"
TRAVEL = "Gordium's reading, to confirm: Stair 1 taken to run on between the stories by their rooms stacked in plan"


def _part_row(rule_id, groups, kind, part):
    from design_checker import each_part
    values = _values(occupancy_groups=groups, **STATED, assembly_fixed_seating=False, assembly_spaces=False)
    got = each_part.check_parts([RULES[rule_id]], {kind: [copy.deepcopy(part)]}, values, BUILDING_KINDS)
    return got["rows"][0], got["items"][0]


def test_a_row_moved_by_two_or_more_groups_keeps_the_reading_its_figures_stand_on():
    """Merge train 9 (skeptic B): a row moved by two or more groups was rebuilt from each group's own row, but without
    the reading its figures stand on (`confirm`, `rests_on`), so a fail under every group resting on Gordium's reading
    (a room served through another room) read as a certain "Does not comply", and a moved needs-review row lost it.
    Each keeps it, said beside its line, as a building of one group says it."""
    space = {"id": "s1", "name": "Office", "confirm": {"space_exit_count": SERVED, "space_common_path": SERVED},
             "measures": {"space_is_exit": False, "space_exit_count": 1, "space_occupant_load": 80,
                          "space_common_path": 120, "space_assembly_seating_possible": False}}
    for groups in (["A-2"], ["E"]):                   # each group alone: a fail, its reading said
        row, item = _part_row("general.bc_table_1006_2_1_a_e_m", groups, "space", space)
        assert row["outcome"] == "fail" and SERVED in row["line"], (groups, row)
    row, item = _part_row("general.bc_table_1006_2_1_a_e_m", ["A-2", "E"], "space", space)
    assert row["outcome"] == "fail" and row["groups_fail"] == ["A-2", "E"], row
    assert row["confirm"] == [SERVED] and SERVED in row["line"] and SERVED in item["reason"], row
    story = {"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": 400},
             "rests_on": {"egress_travel_distance": TRAVEL}}
    row, item = _part_row("general.bc_table_1017_2_a_e_f1_m_r_s1", ["A-2", "R-2"], "story", story)
    assert row["outcome"] == "needs_review" and row.get("groups_reached"), row
    assert row["rests_on"] == [TRAVEL] and TRAVEL in row["line"] and TRAVEL in item["reason"], row
    # a group's own row that passes on the reading (needs review, the reading in its reason): kept too (round 2)
    small = copy.deepcopy(space)
    small["measures"].update(space_occupant_load=20, space_common_path=50)
    row, item = _part_row("general.bc_table_1006_2_1_a_e_m", ["A-2"], "space", small)
    assert row["outcome"] == "needs_review" and SERVED in row["reason"], row
    row, item = _part_row("general.bc_table_1006_2_1_a_e_m", ["A-2", "B"], "space", small)
    assert row["outcome"] == "needs_review" and row["groups_reached"] == ["A-2"], row
    assert row["confirm"] == [SERVED] and SERVED in row["line"], row
    # a pass's reading is kept whole: real readings hold "; " in their own words (round 4, skeptic B)
    from design_checker import each_part
    from model_measurement.routes.floor import READING
    whole = READING.format(rooms="Closet through Office")
    assert "; " in whole
    got = each_part._readings_of([{"outcome": "needs_review", "reason": each_part.ON_A_READING + whole},
                                  {"outcome": "fail", "confirm": [whole]}])
    assert got == {"confirm": [whole]}, got
    other = READING.format(rooms="Store through Hall")
    got = each_part._readings_of([{"outcome": "needs_review", "reason": each_part.ON_A_READING + f"{whole}; {other}"},
                                  {"outcome": "fail", "confirm": [other, whole]}])
    assert got == {"confirm": [other, whole]}, got       # the fail's own list, the pass's joined text not again
    # a reading whose own words hold "; " outside brackets stays whole, beside a fail or alone (round 4, skeptic A)
    from model_measurement.routes.discharge_level import LOBBY_SHARED
    lobby = "Gordium's reading, to confirm: Stair A discharges" + LOBBY_SHARED.format(names="Lobby (3)")
    assert "; " in lobby
    for rows in ([{"outcome": "fail", "confirm": [lobby]}, {"outcome": "needs_review", "reason": each_part.ON_A_READING + lobby}],
                 [{"outcome": "needs_review", "reason": each_part.ON_A_READING + lobby}]):
        assert each_part._readings_of(rows) == {"confirm": [lobby]}, rows
    # a pass that joins the lobby reading with another, beside a fail that lists both: each said once, never the
    # joined text again (round 5, both skeptics)
    rows = [{"outcome": "fail", "confirm": [lobby, whole]},
            {"outcome": "needs_review", "reason": each_part.ON_A_READING + f"{lobby}; {whole}"}]
    assert each_part._readings_of(rows) == {"confirm": [lobby, whole]}, rows
    # a pass that joins more readings than the fail lists: only the new one is added, whole (round 5)
    rows = [{"outcome": "fail", "confirm": [whole]},
            {"outcome": "needs_review", "reason": each_part.ON_A_READING + f"{whole}; {lobby}"}]
    assert each_part._readings_of(rows) == {"confirm": [whole, lobby]}, rows
    rows = [{"outcome": "fail", "confirm": ["A"]}, {"outcome": "needs_review", "reason": each_part.ON_A_READING + "A; B"}]
    assert each_part._readings_of(rows) == {"confirm": ["A", "B"]}, rows


def test_a_level_change_reading_over_two_rooms_is_said_once_beside_another():
    """#433's level-change reading lists its rooms joined by "; " outside brackets (routes.LEVEL_READING). Joined with
    another reading in a group's pass, beside a fail that says both, it is said once, never twice (the merge of train
    9 into the quarter-inch PR; train 9's round 5 takes the pass apart only into readings already said); a reading in the pass not said elsewhere is still kept, whole."""
    from design_checker import each_part
    from model_measurement.routes import LEVEL_READING
    from model_measurement.routes.floor import READING
    level = LEVEL_READING.format(where="New Dining (11): a slab 1/4 in above; Kitchen (12): slab tops 1/8 in apart")
    other = READING.format(rooms="Store through Hall")
    both = sorted([level, other])
    passed = {"outcome": "needs_review", "reason": each_part.ON_A_READING + "; ".join(both)}
    got = each_part._readings_of([passed, {"outcome": "fail", "confirm": both}])
    assert got == {"confirm": both}, got
    got = each_part._readings_of([passed, {"outcome": "fail", "confirm": [level]}])
    assert got == {"confirm": [level, other]}, got          # `other` said nowhere else: kept, whole, never dropped
    got = each_part._readings_of([{"outcome": "needs_review", "reason": each_part.ON_A_READING + level}])
    assert got == {"confirm": [level]}, got
