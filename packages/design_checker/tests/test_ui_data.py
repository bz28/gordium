"""What the rebuilt results pane reads beyond today's fields (design_checker/ui_data.py, changes C1 to C9 of the UI
polish design, 2026-11-23): each pinned so it fails when its change is reverted. Words and data only: none of these
fields is a status, and the goldens prove no status, verdict or figure changed (docs/revit/checker_ui_data.md)."""

import json
import re

import pytest

from design_checker import code_scope, each_part, panel_data, present, ui_data
from rule_format import parts
from rule_format.rulebook import REPO

APARTMENT = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json"


# ---- C1: a cause names the field that answers it ------------------------------------------------------------

def test_a_building_measure_is_answered_by_the_fact_it_is_worked_out_from():
    assert code_scope.field_of("occupancy_group_i4") == "building.occupancy_groups"
    assert code_scope.field_of("other_occupancy_present") == "building.occupancy_groups"
    assert code_scope.field_of("sprinklered_903_3_1_1") == "building.sprinkler_system"
    assert code_scope.field_of("sprinklered_903_3_1_2") == "building.sprinkler_system"
    assert code_scope.field_of("space_occupant_load") is None
    # the one table: every measure building_measures gives is one field_of names, and the other way round
    given = code_scope.building_measures({"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13",
                                          "egress_balcony_increase_taken": False, "building_has_atrium": False,
                                          "assembly_fixed_seating": False, "special_egress_spaces": False,
                                          "merchandise_pads": False, "r2_sleeping_units": False,
                                          "emergency_escape_openings_1031": False,           # group 2's two
                                          "occupied_outdoor_areas": False,                   # group 3's
                                          "ambulatory_care_facility": False,                 # group 4's
                                          "corridors_within_dwelling_units": False,
                                          "emergency_voice_alarm_system": False,             # group 5a's
                                          "stories_above_grade_plane": 3, "townhouse_units": False,  # Chapter 9's
                                          "separate_means_of_egress": True,                  # part e's
                                          "high_rise_building": False,                       # Chapter 4 part b's
                                          "underground_building": False,
                                          "stages_or_platforms": False,                      # Chapter 4 part f's
                                          "aircraft_related_occupancy": False,
                                          "service_corridors": False,
                                          "assembly_spaces": False,                          # group 9h's
                                          "manual_fire_alarm_system": False,                 # the marks' PR B
                                          "standpipe_system": "class_iii",
                                          "nfpa_13r_heights_within": True,                   # 903.3.1.2's heights
                                          "smokeproof_enclosures": False,                    # the marks' PR C
                                          "discharge_level_separated_below": True,           # 1028.2's (routes)
                                          "discharge_vestibule_fire_partition": False,
                                          # the Existing Building Code's part c2: the work's facts
                                          "existing_building_method": "work_area", "alteration_level": "level_2",
                                          "change_of_occupancy": False, "shared_exits_or_corridors": True,
                                          "care_facility": False,                            # 308.5's (the audit)
                                          "construction_type": "VB",                         # Chapters 5 and 6's (B2)
                                          "special_height_area_provisions": False,           # and B3's
                                          "unwalled_covered_areas": False,                   # (part 2)
                                          # the where-provided features (2026-12-01)
                                          **{f: False for f in code_scope.WHERE_PROVIDED}})
    assert set(given) == set(code_scope.DERIVED)
    assert given["occupancy_group_i4"] is False and given["other_occupancy_present"] is True
    assert given["sprinklered_903_3_1_1"] is True and given["sprinklered_903_3_1_2"] is False


def test_two_measures_from_one_fact_are_one_ask_naming_its_field():
    causes = [{"kind": "mark", "key": f"fact:{m}", "words": f"{m}: not stated", "elements": [], "measure": m,
               "field": f"facts.{m}"} for m in ("occupancy_group_i4", "other_occupancy_present",
                                                 "sprinklered_903_3_1_1")]
    got = ui_data.asks_of({"status": present.REVIEW, "group": present.LAW_GROUP, "causes": causes}, {})
    assert [a["field"] for a in got] == ["building.occupancy_groups", "building.sprinkler_system"]
    assert [a["headline"] for a in got] == ["Set the occupancy group", "Set the sprinkler system"]
    assert all(a["kind"] == ui_data.MARK for a in got)


def test_a_row_asking_the_method_never_asks_the_alteration_level_too():
    """GOD-81: the alteration level is read only under the work area method, and Setup hides it while no method is
    stated, so a row still waiting on the method asks the method, never the level (answered first, a level stated with
    no method was set aside unread and the same row asked it again). Once the method is settled the level is asked; the
    row stays in review either way."""
    def cause(m):
        return {"kind": "mark", "key": f"fact:{m}", "words": f"{m}: not stated for the project", "elements": [],
                "measure": m, "field": f"facts.{m}"}
    item = {"status": present.REVIEW, "group": present.LAW_GROUP,
            "causes": [cause("work_area_method"), cause("alteration_level_3"), cause("change_of_occupancy")]}
    got = [a["field"] for a in ui_data.asks_of(item, {})]
    assert got == [ui_data.METHOD_FIELD, "building.change_of_occupancy"]
    # the method settled (Work area): the level asked
    item["causes"] = [cause("alteration_level_2_or_3"), cause("change_of_occupancy")]
    assert [a["field"] for a in ui_data.asks_of(item, {})] == [ui_data.LEVEL_FIELD, "building.change_of_occupancy"]


# ---- C2, C3, C5: one ask per clause, each with its kind, headline and elements ------------------------------

def _zoning(reason, needs=(), objects=(), item_id="R-3a.height"):
    """A zoning row in review whose reason is `reason` (a Said, as present makes it), its parts as data (`stops`)
    and its cause as present.zoning_causes gives it."""
    item = {"id": item_id, "status": present.REVIEW, "group": "building", "reason": reason, "needs": list(needs),
            "objects": list(objects), "stops": present.reason_parts(reason)}
    item["causes"] = present.zoning_causes(item)
    return item


SITE = {"buildings": [{"id": "w1", "name": 'LS New 6"', "problems": ["a building isn't a closed solid: LS New 6\""]},
                      {"id": "w2", "name": 'LS New 6"', "problems": []},
                      {"id": "w3", "name": 'LS New 6"', "problems": ["a building isn't a closed solid: LS New 6\""]},
                      {"id": "r1", "name": "Roof", "problems": []}]}


def _ctx():
    from model_measurement.places import measuring
    place = measuring("regulations/jurisdictions/new_york/ithaca_city")
    return {"site": SITE, "place": place, "open_ids": ui_data._open_ids(SITE, place), "rule_kinds": {}}


def test_a_reason_of_two_stops_is_two_asks_each_its_kind():
    from model_measurement.stops import joined, stop
    reason = joined([stop("open_solid", what='LS New 6"'), stop("corner_unknown")])
    got = ui_data.asks_of(_zoning(reason, objects=["w1", "w2", "w3", "r1"]), _ctx())
    assert [a["kind"] for a in got] == [ui_data.FIX_MODEL, ui_data.MARK]
    assert got[0]["elements"] == ["w1", "w3"]           # C5: the open solids called so, not w2 (closed)
    assert got[0]["why"] == stop("open_solid", what='LS New 6"')
    assert got[1]["field"] == "facts.corner_lot" and got[1]["why"] == stop("corner_unknown")
    assert got[1]["headline"] == "Is the lot on two streets? (Corner lot, §325-19C)"
    assert got[1]["elements"] == ["w1", "w2", "w3", "r1"]   # every ask carries the row's objects by default


def test_a_survey_and_an_open_question_are_their_own_kinds():
    from model_measurement.stops import joined, stop
    got = ui_data.asks_of(_zoning(joined([stop("not_surveyed"), stop("all_street")])), _ctx())
    assert [a["kind"] for a in got] == [ui_data.SURVEY, ui_data.OPEN_QUESTION]


def test_a_stop_rewritten_for_the_reader_keeps_its_code():
    # present's _user_text rewrites "an open question for the architects" (review round 1: the words no longer
    # matched any stop): the part keeps its code, its words are the rewritten ones
    from model_measurement.stops import joined, stop
    reason = present._user_text(joined([stop("not_surveyed"), stop("all_street")]))
    assert "open question for the architects" not in reason
    got = ui_data.asks_of(_zoning(reason), _ctx())
    assert [a["kind"] for a in got] == [ui_data.SURVEY, ui_data.OPEN_QUESTION]
    assert [a["why"] for a in got] == [p["words"] for p in present.reason_parts(reason)]


def test_a_stop_with_a_semicolon_of_its_own_is_one_ask():
    from model_measurement.stops import joined, stop
    readings = stop("readings_differ", question="which front yard is the primary one; how a corner lot is read")
    got = ui_data.asks_of(_zoning(joined([readings, stop("corner_unknown")])), _ctx())
    assert [(a["kind"], a["why"]) for a in got] == [(ui_data.OPEN_QUESTION, readings),
                                                   (ui_data.MARK, stop("corner_unknown"))]


def test_each_open_question_a_row_depends_on_is_one_ask_with_the_whole_question():
    from model_measurement.stops import reason_part
    reason = reason_part("depends", "Complies under every reading, but it depends on open questions: a; b, with c; confirm "
                  "with the zoning office", questions=["a", "b, with c"])
    got = ui_data.asks_of(_zoning(reason), _ctx())
    assert [(a["kind"], a["why"]) for a in got] == [(ui_data.OPEN_QUESTION, "a"), (ui_data.OPEN_QUESTION, "b, with c")]


def test_a_scope_reason_is_one_fix_of_the_model_with_the_rows_objects():
    from model_measurement.stops import reason_part
    reason = reason_part("scope", "Complies for the buildings measured; 2 objects touching the building aren't measured "
                  "(a porch or deck is part of the building, §325-18A) · Add to check…")
    got = ui_data.asks_of(_zoning(reason, objects=["o1", "o2"]), _ctx())
    assert [(a["kind"], a["elements"]) for a in got] == [(ui_data.FIX_MODEL, ["o1", "o2"])]


def test_each_fact_a_row_waits_on_is_its_own_ask():
    from model_measurement.stops import joined, stop
    reason = joined([stop("no_units"), stop("not_surveyed")])
    got = ui_data.asks_of(_zoning(reason, needs=["dwelling_units", "rooms_let_for_profit", "conversion"]), _ctx())
    assert [a.get("field") for a in got] == ["facts.dwelling_units", "facts.rooms_let_for_profit",
                                             "facts.conversion", None]
    assert got[0]["why"] == stop("no_units") and got[-1]["kind"] == ui_data.SURVEY


def test_a_rows_own_reason_is_by_its_code():
    from model_measurement.stops import reason_part
    got = ui_data.asks_of(_zoning(reason_part("flag", "A judgment call: a person decides (this rule is a flag).")), _ctx())
    assert [(a["kind"], a["headline"]) for a in got] == [(ui_data.DECIDE, ui_data.JUDGMENT)]
    got = ui_data.asks_of(_zoning("something no part was kept for"), _ctx())
    assert got[0]["kind"] == ui_data.DECIDE and got[0]["why"] == "something no part was kept for"


def test_a_row_not_in_review_has_no_asks():
    assert ui_data.asks_of({"status": present.COMPLIES, "group": "building"}, _ctx()) is None


@pytest.mark.parametrize("cause,kind,headline", [
    ({"kind": "mark", "key": "mark:space:space_occupant_load", "measure": "space_occupant_load",
      "words": "occupant load: stated by the architect (the space's occupant load), and Gordium has no mark for it "
               "in the model yet"}, ui_data.MEASURE,
     "Work out the occupant load by hand (a person's check)"),
    ({"kind": "measure_by_hand", "key": "gap:space:space_egress_through_locked_room",
      "words": "egress through locked room: Gordium doesn't measure this yet: measure it by hand"}, ui_data.MEASURE,
     "Review: does the path pass through a room that can be locked?"),
    ({"kind": "decide", "key": "flag", "words": panel_data.FLAG_WORDS}, ui_data.DECIDE, ui_data.JUDGMENT),
    ({"kind": "decide", "key": "question:q3", "words": "under either reading"}, ui_data.OPEN_QUESTION,
     "An open question about the law decides this"),
    ({"kind": "fix_model", "key": "rooms:a,b", "words": "2 rooms have no route to an exit: A, B"},
     ui_data.FIX_MODEL, "2 rooms have no route to an exit"),
])
def test_each_cause_has_its_kind_and_a_short_headline_and_keeps_its_words(cause, kind, headline):
    got, = ui_data.asks_of({"status": present.REVIEW, "group": present.LAW_GROUP,
                            "causes": [{"elements": ["e"], **cause}]}, {"rule_kinds": {}})
    assert (got["kind"], got["headline"]) == (kind, headline)
    assert got["why"] == cause["words"] and got["elements"] == ["e"]


# ---- C10: a person's check is a decision or the code's words to check, by section --------------------------

def _flag_row(*quotes, why=None):
    return {"status": present.REVIEW, "group": present.LAW_GROUP,
            "detail": {"quotes": [{"text": q, "where": "BCNYS"} for q in quotes]},
            "reason": why or ui_data.PERSON_CHECKS + "the doors are labelled"}


def _person_ask(key="reason:r1"):
    return {"kind": ui_data.DECIDE, "key": key, "headline": "Review this: a person decides it",
            "why": ui_data.PERSON_CHECKS + "the doors are labelled", "elements": ["e"]}


WHERE_716 = {"document": "2025 Building Code of New York State (BCNYS)", "file": "gov.ny.building.2025.pdf",
             "chapter": "7", "chapter_title": "FIRE AND SMOKE PROTECTION FEATURES", "section": "716",
             "section_title": "Opening Protectives", "piece": "716.1", "piece_title": "General"}


@pytest.mark.parametrize("quote,term", [
    ("Fire doors shall be labelled and installed in accordance with NFPA 80.", None),
    ("Projections shall be of any approved material.", "approved"),
    ("APPROVED by the fire code official", "approved"),                       # case and its first term
    ("The rail shall be adequate in strength.", "adequate"),
    ("arranged a reasonable distance apart", "reasonable"),
    ("shall be sufficiently open to the exterior", "sufficiently"),
    ("prevent the passage of flame and hot gases sufficient to ignite cotton waste", None),   # a fire test's line
    ("unapproved materials", None),                                            # whole words only
    ("where practical, the exits shall be approved", "where practical"),       # the table's order, not the text's
    ("the occupant load shall be assigned by the building official", "building official"),
    # the code's stock phrases that leave nothing to judgment (review round 1)
    ("Fire door assemblies shall be labeled by an approved agency.", None),
    ("equipped throughout with an approved automatic sprinkler system", None),
    ("Test reports shall be furnished to the building official on request.", None),
    ("the required capacity of each door opening shall be sufficient for the occupant load thereof", None),
    ("the occupant load factor as determined by Equation 4-1", None),
    # as printed: a word split at a line's end, and the agency said with what it does (review round 2)
    ("not protected by an approved auto- matic sprinkler system", None),
    ("a certificate of inspection furnished by an approved testing agency", None),
    ("materials sprin- klers approved for that use", "approved"),
    # a stock phrase beside a real judgment still leaves the judgment
    ("labeled by an approved agency; frames shall be approved for the intended application", "approved"),
    ("subject to acceptance of the building official", "building official"),
])
def test_a_judgment_is_the_first_term_of_the_table_the_rules_quoted_words_say(quote, term):
    assert ui_data.judgment_term(_flag_row(quote)) == term


def test_a_person_check_is_the_codes_words_by_section_or_a_decision_by_its_words():
    plain = ui_data.person_check(_person_ask(), _flag_row("Fire doors shall be labelled."), WHERE_716)
    assert plain == {**_person_ask(), "kind": ui_data.CONFIRM, "headline": ui_data.CONFIRM_HEADLINE,
                     "key": "confirm:gov.ny.building.2025.pdf:7:716", "topic": "Chapter 7 · 716 Opening Protectives"}
    # another rule of the same section asks the same: one card
    other = ui_data.person_check(_person_ask("reason:r2"), _flag_row("Fire windows shall be labelled."), WHERE_716)
    assert other["key"] == plain["key"] and other["topic"] == plain["topic"]
    # a judgment stays a decision, one per rule, worded as one
    judged = ui_data.person_check(_person_ask(), _flag_row("of any approved material"), WHERE_716)
    assert judged == {**_person_ask(), "headline": "Decide what the code's “approved” asks here"}
    # a section not known: still the code's words to check, on its own card
    alone = ui_data.person_check(_person_ask(), _flag_row("Fire doors shall be labelled."), None)
    assert alone == {**_person_ask(), "kind": ui_data.CONFIRM, "headline": ui_data.CONFIRM_HEADLINE}
    # anything else is as it was: a flag of the zoning's, a review condition, another kind
    for ask in ({**_person_ask(), "why": panel_data.FLAG_WORDS},
                {**_person_ask(), "key": "review_when:x", "why": "the heights aren't in the model: a person checks."},
                {**_person_ask(), "kind": ui_data.MEASURE}):
        assert ui_data.person_check(ask, _flag_row("approved"), WHERE_716) == ask


def test_the_apartments_person_checks_are_a_checklist_by_section_and_a_few_decisions(apartment):
    from design_checker import egress
    flag_why = egress.FLAG_WHY.split("{")[0]
    assert flag_why == ui_data.PERSON_CHECKS
    # a flag waiting on a blank Setup fact asks that fact instead (test_a_flag_waiting_on_a_blank_fact_asks_it)
    checks = [i for i in apartment["view"]["items"] if i["status"] == present.REVIEW
              and str(i.get("reason") or "").startswith(flag_why) and not i.get("waiting_facts")]
    assert len(checks) > 100
    sections, decided = {}, 0
    for i in checks:
        mine = [a for a in i["asks"] if a["why"].startswith(flag_why)]
        assert len(mine) == 1, i["id"]
        a = mine[0]
        if a["kind"] == ui_data.DECIDE:
            decided += 1
            assert a["headline"] == ui_data.DECIDE_TERM.format(term=ui_data.judgment_term(i)), i["id"]
            continue
        assert a["kind"] == ui_data.CONFIRM and ui_data.judgment_term(i) is None, i["id"]
        where = i["in_code"]
        assert a["key"] == f"confirm:{where['file']}:{where['chapter']}:{where['section']}", i["id"]
        assert a["topic"] == f"Chapter {where['chapter']} · {where['section']} {where['section_title']}", i["id"]
        sections.setdefault(a["key"], set()).add(a["topic"])
    # a checklist: far fewer cards than results, each section one name; the decisions a small part
    assert all(len(t) == 1 for t in sections.values())
    assert len(sections) < (len(checks) - decided) / 4 and 0 < decided < len(checks) / 4
    # the code's stock phrases as printed (a word split at a line's end, the agency said with what it does) leave
    # these to check, not to decide (review round 2)
    kinds = {i["rule"].split(".")[-1]: a["kind"] for i in checks for a in i["asks"] if a["why"].startswith(flag_why)}
    waiting = {i["rule"].split(".")[-1]: i for i in apartment["view"]["items"] if i.get("waiting_facts")}
    for rule in ("bc_716_2_9_2_oversized_doors", "bc_1006_2_2_3_refrigerated_rooms", "bc_716_2_9_labeled_assemblies"):
        if rule in waiting:        # waiting on a blank Setup fact (special egress spaces): its words, once it applies
            assert ui_data.judgment_term(waiting[rule]) is None, rule
            continue
        assert kinds.get(rule) == ui_data.CONFIRM, (rule, kinds.get(rule))


def test_a_flag_waiting_on_a_blank_fact_asks_it(apartment):
    """The needs-review audit (docs/audits/2026-11-29_needs_review_audit.md): the apartment as sent states no
    occupancy group, so Section 407's flags (Group I-2 hospitals) wait on it; each asks the occupancy group, the one
    question that settles them, never the code's words to confirm (352 of the apartment's rows read so). A flag
    whose applies_when is worked out (it applies, or no fact it reads is blank) keeps its person's check; the status
    never moves."""
    from design_checker import egress
    flag_why = egress.FLAG_WHY.split("{")[0]
    items = {i["id"]: i for i in apartment["view"]["items"]}
    i2 = items["egress.general.bc_407_1_group_i2"]
    assert i2["status"] == present.REVIEW and str(i2["reason"]).startswith(flag_why)
    assert i2["waiting_facts"] == ["occupancy_group"]
    assert [(a["kind"], a["field"], a["headline"]) for a in i2["asks"]] == [
        (ui_data.MARK, "building.occupancy_groups", "Set the occupancy group")]
    waiting = [i for i in items.values() if i.get("waiting_facts")]
    assert len(waiting) > 300
    for i in waiting:
        assert i["status"] == present.REVIEW, i["id"]
        # one ask per field (two measures of one fact, 903.3.1.1's and 903.3.1.2's systems, are one question)
        assert [a.get("field") for a in i["asks"]] == list(dict.fromkeys(code_scope.field_of(m)
                                                                         for m in i["waiting_facts"])), i["id"]
        assert all(a["kind"] == ui_data.MARK and a["field"].startswith(("building.", "has_none: ")) for a in i["asks"]),             i["id"]
    # a flag with no applies_when, or one worked out, is the code's words to check as before
    assert not items["egress.general.bc_716_2_9_labeled_assemblies"].get("waiting_facts")


def test_a_flag_waits_only_on_blank_facts_a_question_answers():
    from design_checker import egress
    allowed = {"occupancy_group": set(code_scope.GROUPS) | {code_scope.MIXED}, "assembly_spaces": "boolean",
               "high_rise_building": "boolean", "space_occupant_load": "number"}
    rule = {"applies_when": 'occupancy_group in ["A-1", "mixed"] or assembly_spaces'}
    assert egress._waiting_facts(rule, {}, allowed) == ["assembly_spaces", "occupancy_group"]
    assert egress._waiting_facts(rule, {"occupancy_group": "R-2"}, allowed) == ["assembly_spaces"]
    assert egress._waiting_facts(rule, {"assembly_spaces": True}, allowed) == []          # it applies (Kleene)
    assert egress._waiting_facts(rule, {"occupancy_group": "R-2", "assembly_spaces": False}, allowed) == []
    assert egress._waiting_facts({}, {}, allowed) == []                                    # no applies_when
    # a blank fact no Setup question answers: the person's check stays as it was
    assert egress._waiting_facts({"applies_when": "high_rise_building or space_occupant_load > 50"}, {}, allowed) == []
    item = {"id": "egress.x", "law_short": "Egress", "reason": "r", "waiting_facts": ["occupancy_group"]}
    assert [(c["kind"], c["key"], c["field"]) for c in present.law_causes(item)] == [
        (panel_data.MARK, "fact:occupancy_group", "building.occupancy_groups")]
    assert [c["kind"] for c in present.law_causes({**item, "waiting_facts": []})] == [panel_data.DECIDE]


def test_a_blank_measure_whose_fact_is_stated_keeps_its_person_check():
    """Review round 1 of the waiting-facts PR: a 13R system stated with 903.3.1.2's limits not all known, or assembly
    spaces stated no beside a room that may be an assembly use, leave their measures blank though the fact is stated:
    the row never asks the stated fact again ("not stated for the project"), it keeps its person's check."""
    from design_checker import egress
    from design_checker.__main__ import answer
    req = json.loads(APARTMENT.read_text(encoding="utf-8"))
    req["interior"]["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r",
                                   "stories_above_grade_plane": 3, "assembly_spaces": False,
                                   "assembly_fixed_seating": False}
    req["interior"]["rooms"][0]["function"] = "exercise_room"
    got = answer(req)
    assert got["ok"], got.get("error")
    items = {i["id"]: i for i in got["result"]["view"]["items"]}
    flag_why = egress.FLAG_WHY.split("{")[0]
    for rid in ("egress.general.bc_1009_3_2_stairway_width", "egress.general.bc_1030_1_1_bleachers"):
        i = items[rid]
        assert i["status"] == present.REVIEW and not i.get("waiting_facts"), rid
        assert not any(a.get("field") in ("building.sprinkler_system", "building.assembly_spaces") for a in i["asks"]), rid
        assert any(a["why"].startswith(flag_why) for a in i["asks"]), rid
    # review round 2: a blank that is itself an answer (standpipes in part of the building), and a value Gordium can't
    # read (the code choice's row asks to correct it), keep the person's check too
    req = json.loads(APARTMENT.read_text(encoding="utf-8"))
    req["interior"]["building"] = {"occupancy_groups": "R2", "sprinkler_system": "nfpa_13"}
    got = answer(req)
    items = {i["id"]: i for i in got["result"]["view"]["items"]}
    for rid in ("egress.general.bc_905_4_2_standpipe_interconnection", "egress.general.bc_907_2_9_1_group_r2_fire_alarm",
                "egress.general.bc_407_1_group_i2"):
        i = items[rid]
        assert i["status"] == present.REVIEW and not i.get("waiting_facts"), rid
        assert any(a["why"].startswith(flag_why) for a in i["asks"]), rid
    # each fact whose blank is an answer pinned alone (round 3): its measure blank waits on no question
    for fact, measure in (("standpipe_system", "standpipe_any_class"),
                          ("manual_fire_alarm_system", "manual_fire_alarm_system")):
        assert fact in code_scope.BLANK_IS_AN_ANSWER
        assert egress._waiting_facts({"applies_when": f"not {measure}"}, {}, {measure: "boolean"}) == [], fact
    # but not the smokeproof enclosures (GOD-11's eval, 2026-12-15): their Some is sent as itself, stated, so a blank
    # one is unanswered and asked; Some (stated) is never asked again
    assert "smokeproof_enclosures" not in code_scope.BLANK_IS_AN_ANSWER
    spe = ({"applies_when": "not smokeproof_enclosures"}, {}, {"smokeproof_enclosures": "boolean"})
    assert egress._waiting_facts(*spe) == ["smokeproof_enclosures"]
    assert egress._waiting_facts(*spe, {"smokeproof_enclosures"}) == []
    allowed = {"sprinklered_903_3_1_2": "boolean", "nfpa_13r_stated": "boolean", "group_r_alone": "boolean"}
    rule = {"applies_when": "not sprinklered_903_3_1_2"}
    assert egress._waiting_facts(rule, {}, allowed) == ["sprinklered_903_3_1_2"]                 # nothing stated
    assert egress._waiting_facts(rule, {}, allowed, {"sprinkler_system"}) == []                  # the system stated


def test_a_blank_smokeproof_line_is_asked_and_some_is_a_persons_check():
    """GOD-11's eval of 2026-12-15 (finding C3): on the twelve-unit building 909.20's fifteen rows and 1023.12.1-2 (their
    applies_when "smoke_control_system or smokeproof_enclosures or underground_building or high_rise_building or
    aircraft_related_occupancy") waited on the building checklist's two blank lines, Smoke control and Smokeproof
    enclosures, but asked neither (a smokeproof blank was read as Some), so the pane filed them under "Gordium doesn't
    check these yet". Blank, each such row asks both facts (the checklist's lines), never a person's check; Some
    (sent as "some": stated) asks nothing again and keeps the person's check; neither ever passes or is met on Some,
    and Some is no longer a Setup question (it is stated)."""
    from design_checker import egress
    from design_checker.__main__ import answer
    both, spe = ["smoke_control_system", "smokeproof_enclosures"], ["smokeproof_enclosures"]
    rows = {"egress.general.bc_909_20_smokeproof_enclosures": both, "egress.general.bc_909_20_4_stair_pressurization": both,
            "egress.general.bc_1023_12_1_smokeproof_termination": spe, "egress.general.bc_1023_12_2_smokeproof_access": spe}
    three = {"underground_building": False, "high_rise_building": False, "aircraft_related_occupancy": False}
    flag_why = egress.FLAG_WHY.split("{")[0]

    def check(smokeproof, spared=three):
        req = json.loads(APARTMENT.read_text(encoding="utf-8"))
        req["interior"]["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r",
                                       "stories_above_grade_plane": 3, **spared,
                                       **({} if smokeproof is None else {"smokeproof_enclosures": smokeproof})}
        got = answer(req)
        assert got["ok"], got.get("error")
        return got["result"], {i["id"]: i for i in got["result"]["view"]["items"]}

    result, items = check(None)
    for rid, facts in rows.items():
        i = items[rid]
        assert i["status"] == present.REVIEW, rid
        assert i.get("waiting_facts") == facts, rid
        assert {a.get("field") for a in i["asks"]} == {f"building.{f}" for f in facts}, rid
        assert not any(a["why"].startswith(flag_why) for a in i["asks"]), rid      # no person's check: a question
    assert {"smoke_control_system", "smokeproof_enclosures"} <= set(result["setup_facts"])
    result, items = check("some")
    for rid in rows:
        i = items[rid]
        assert i["status"] == present.REVIEW and not i.get("waiting_facts"), rid
        assert not any(a.get("field") == "building.smokeproof_enclosures" for a in i["asks"]), rid
        assert any(a["why"].startswith(flag_why) for a in i["asks"]), rid
    assert "smokeproof_enclosures" not in result["setup_facts"]
    # Some never meets 1023.12's requirement to provide them where a section may require them (All does: met as stated)
    req1023 = "egress.general.bc_1023_12_smokeproof_enclosures"
    assert check("some", {})[1][req1023]["status"] == present.REVIEW
    assert check(True, {})[1][req1023]["status"] == present.MET
    assert "smokeproof_enclosures" not in code_scope.building_measures({"smokeproof_enclosures": "some"})
    assert code_scope._given({"smokeproof_enclosures": "some"}) == ({"smokeproof_enclosures": "some"}, [])
    assert code_scope._given({"smokeproof_enclosures": "Some"})[1]                    # another word: can't be read


# ---- C4: plain names for measures ---------------------------------------------------------------------------

def test_a_measure_is_said_by_its_plain_name():
    w = lambda m, k=None: each_part._words({"for_each": k}, m)
    assert w("occupancy_group_i4") == "occupancy group (whether Group I-4)"
    assert w("sprinklered_903_3_1_1") == "sprinkler system (NFPA 13)"
    assert w("space_occupant_load", "space") == "occupant load"
    assert w("moe_door_latched", "means_of_egress_door") == "door latched"
    assert w("space_egress_through_locked_room", "space") == "egress through locked room"
    assert w("opening_net_clear_area", "emergency_escape_opening") == "net clear area"


def test_no_two_measures_a_rule_may_read_are_said_alike():
    building = list(code_scope.DERIVED)
    for kind, entry in parts.registry().items():
        names = list(entry["measures"]) + building
        said = [each_part._words({"for_each": kind}, m) for m in names]
        assert len(set(said)) == len(said), (kind, sorted(s for s in said if said.count(s) > 1))


# ---- C8, C9 -------------------------------------------------------------------------------------------------

def test_a_rule_name_leaves_the_law_and_section_to_in_code():
    item = {"rule": "general.bc_1006_2_1_two_exits", "group": present.LAW_GROUP, "code": {"section": "1006.2.1"}}
    rule = {"title": "Two exits over 10 occupants or a 75-ft common path, I-4 (BCNYS 1006.2.1)"}
    assert ui_data.rule_name(item, rule) == "Two exits over 10 occupants or a 75-ft common path, I-4"
    # a bracket that isn't its section stays
    assert ui_data.rule_name(item, {"title": "Exits (two or more)"}) == "Exits (two or more)"
    assert ui_data.rule_name({"rule": "R-3a.height", "group": "building", "name": "Building height"}, {}) == \
        "Building height"
    assert ui_data.rule_name({"rule": None, "group": "building", "name": "x"}, {}) is None


def test_a_limit_not_worked_out_says_what_it_depends_on():
    rule = {"check": "lot_area >= 3000 * dwelling_units"}
    item = {"required": "—", "measure": "lot_area"}
    assert ui_data.limit_words(item, rule, {"lot_area": 9000}) == "Limit depends on dwelling units"
    assert ui_data.limit_words(item, rule, {"lot_area": 9000, "dwelling_units": 4}) is None
    assert ui_data.limit_words({**item, "required": "12,000 sf"}, rule, {}) is None


# ---- the four-unit apartment's real Revit request, end to end ------------------------------------------------

@pytest.fixture(scope="module")
def apartment():
    from design_checker.__main__ import answer
    got = answer(json.loads(APARTMENT.read_text(encoding="utf-8")))
    assert got["ok"], got.get("error")
    return got["result"]


def test_every_row_in_review_has_its_asks_and_no_other_row_has_any(apartment):
    items = apartment["view"]["items"]
    assert any(i["status"] == present.REVIEW for i in items)
    for i in items:
        if i["status"] != present.REVIEW:
            assert "asks" not in i, i["id"]
            continue
        assert i["asks"], i["id"]
        for a in i["asks"]:
            # a project question's headline is the question's own words (the high-rise and underground questions
            # quote their whole definitions: review round 1 of Chapter 4 part b), shown by every row it settles
            assert a["kind"] in ui_data.KINDS and a["headline"] and (
                len(a["headline"]) <= 100 or a["headline"] == ui_data.FIELD_HEADLINES.get(a.get("field"))), (i["id"], a)
            assert isinstance(a["why"], str) and a["why"], (i["id"], a)


def test_the_apartments_occupancy_and_sprinkler_asks_name_their_project_fields(apartment):
    fields = [a.get("field") for i in apartment["view"]["items"] for a in i.get("asks") or []]
    assert fields.count("building.occupancy_groups") >= 20 and fields.count("building.sprinkler_system") >= 20
    assert not any(f and f.startswith(("facts.occupancy_group", "facts.sprinklered", "facts.other_occupancy"))
                   for f in fields)
    # today's cause field is as it was: the add-in on main reads what it read before
    old = [c.get("field") for i in apartment["view"]["items"] for c in i.get("causes") or []]
    assert "facts.occupancy_group_i4" in old


def test_the_same_model_fix_on_several_doors_or_rooms_is_one_card(apartment):
    """Needs-review audit of 2026-12-01: the apartment's door type gives no Fire Rating, so each of its doors' rows
    asked "Fix the model" on a card of its own (101 such cards; 51 with the same fix one card). An ask's key leaves
    the part's own name out (panel_data.same_fix): one card per fix, naming every door or room it is about, each row's
    why still naming its own part whole; the cause keeps its own key."""
    # each model-fix ask with the cause it came from: the one whose words are its why (a row may have fewer asks than
    # causes, so never paired by position: review round 2)
    asks = []
    for i in apartment["view"]["items"]:
        for a in i.get("asks") or []:
            if a["kind"] == ui_data.FIX_MODEL and a["key"].startswith("model:"):
                c, = [c for c in i.get("causes") or [] if c["key"].startswith("model:") and c["words"] == a["why"]]
                asks.append((i["id"], a, c))
    doors = [(rid, a, c) for rid, a, c in asks if a["key"].startswith("model:means_of_egress_door:moe_door_fire_rating_hours:")]
    assert len(doors) >= 8 and len({a["key"] for _, a, _ in doors}) == 1, sorted({a["key"] for _, a, _ in doors})
    assert len({e for _, a, _ in doors for e in a["elements"]}) == len(doors)       # one card, every door named
    assert len({a["why"] for _, a, _ in doors}) == len(doors)                       # each why its own door's
    assert len({c["key"] for _, _, c in doors}) == len(doors)                       # the causes keep their own keys
    shared = {a["key"] for _, a, _ in asks if panel_data.PART in a["key"]}
    assert shared and len({a["key"] for _, a, _ in asks}) < len({c["key"] for _, _, c in asks})
    for key in shared:     # every why on a shared card is the card's reason with its own part's name in it
        said = re.escape(key.split(":", 3)[3]).replace(re.escape(panel_data.PART), "(.+)")
        for rid, a, _ in asks:
            if a["key"] == key:
                assert re.fullmatch(r".+ not measured: " + said, a["why"], re.S), (rid, a["why"], key)


def test_the_open_walls_are_named_by_id(apartment):
    request = json.loads(APARTMENT.read_text(encoding="utf-8"))
    ids = {b["id"] for b in request["site"]["buildings"]}
    walls = [a for i in apartment["view"]["items"] for a in i.get("asks") or [] if a["key"].startswith("stop:open_solid")]
    assert walls and all(a["elements"] and set(a["elements"]) <= ids for a in walls)
    assert all(a["kind"] == ui_data.FIX_MODEL for a in walls)


def test_no_engineer_key_in_the_apartments_words(apartment):
    text = json.dumps([[i.get("reason"), i.get("detail", {}).get("line"), [c["words"] for c in i.get("causes") or []]]
                       for i in apartment["view"]["items"]], ensure_ascii=False)
    # every building measure, not a fixed few, so the next one added can't slip through (PR #181 review round 8)
    from design_checker import each_part
    keys = {*code_scope.DERIVED, "space_occupant_load", "space_is_exit"}
    for key in sorted(keys):
        said = key.replace("_", " ")
        if each_part.MEASURE_NAMES.get(key, "").startswith(said):
            continue                         # its plain name begins with the same words ("merchandise pads (...)")
        assert said not in text, key
    assert "sprinklered 903" not in text


def test_every_building_measure_has_a_plain_name_and_every_asked_fact_a_headline():
    # PR #181 review round 8: a measure added to DERIVED without a name read "sprinklered 903 3 1 3" to the architect
    from design_checker import each_part
    assert set(code_scope.DERIVED) <= set(each_part.MEASURE_NAMES), set(code_scope.DERIVED) - set(each_part.MEASURE_NAMES)
    names = [each_part.MEASURE_NAMES[m] for m in code_scope.DERIVED]
    assert all("_" not in n for n in names)
    for field in {code_scope.field_of(m) for m in code_scope.DERIVED}:
        assert field in ui_data.FIELD_HEADLINES, field


def test_every_rule_row_has_its_place_in_its_document(apartment):
    rows = [i for i in apartment["view"]["items"] if i.get("rule")]
    assert rows and all("in_code" in i for i in rows), [i["id"] for i in rows if "in_code" not in i][:5]
    two = next(i for i in rows if i["rule"] == "general.bc_1006_2_1_two_exits")
    assert {k: two["in_code"][k] for k in ("chapter", "chapter_title", "section", "section_title", "piece")} == {
        "chapter": "10", "chapter_title": "MEANS OF EGRESS", "section": "1006",
        "section_title": "Number of Exits and Exit Access Doorways", "piece": "1006.2.1"}
    assert two["rule_name"] == "Two exits over 10 occupants or a 75-ft common path, I-4"
    use = next(i for i in rows if i["rule"] == "R-3a.use")
    assert (use["in_code"]["chapter"], use["in_code"]["chapter_title"], use["in_code"]["section"]) == \
        ("II", "Zoning Districts", "325-8")


def test_every_rule_row_has_its_check_set_and_the_view_lists_them(apartment):
    """Each row of a rule carries the check set its rule is in, the same placement `python -m rule_format` validates
    (rule_format/check_sets.py), and the view carries the sets and presets; a place's own line of what it doesn't check
    yet is in the place's set, and the apartment has some; any other row of no rule has none (the pane always shows it). Words only: no status is read from it (docs/decisions/2026-11-29_check_sets.md)."""
    _check_sets_hold(apartment)
    two = next(i for i in apartment["view"]["items"] if i.get("rule") == "general.bc_1006_2_1_two_exits")
    assert two["check_set"] == "occupant_load_and_exits"
    gaps = [i for i in apartment["view"]["items"] if i["id"].startswith(("gap.", "release."))]
    assert gaps and all(i["check_set"] == "zoning" and i["status"] == "not_checked" for i in gaps)
    assert [p["key"] for p in apartment["view"]["check_sets"]["presets"]] == [
        "schematic_design", "design_development", "construction_documents"]


# the twelve-unit test building's rows carry their check sets too: test_twelve_unit_eval.py's
# test_the_rows_have_their_check_sets, on that module's one check of it (merge train 2026-11-30: since its stair rooms
# are read, a check of its own here took 219 s on CI)


def _check_sets_hold(result):
    from rule_format import check_sets
    rows, problems = check_sets.placements()
    assert problems == []
    placed = {(r["folder"], r["id"]): r["set"] for r in rows}
    items = result["view"]["items"]
    ruled = [i for i in items if i.get("rule")]
    assert ruled and all(i.get("check_set") for i in ruled), [i["id"] for i in ruled if not i.get("check_set")][:5]
    for i in ruled:
        folder = "new_york/ithaca_city" if i.get("group") != present.LAW_GROUP else i["law_key"]
        assert i["check_set"] == placed[(folder, i["rule"])], i["id"]
    # a place's own line of what it doesn't check yet is the place's topic (the calm pane, 2026-12-07: zoning's "not
    # checked yet" lines stood under "Other results" with Zoning off); any other row of no rule has none
    from design_checker.ui_data import PLACE_GAPS
    gaps = [i for i in items if not i.get("rule") and i.get("group") != present.LAW_GROUP and i["id"].startswith(PLACE_GAPS)]
    assert all(i.get("check_set") == check_sets.mapping()["places"] for i in gaps), [i["id"] for i in gaps][:5]
    assert all("check_set" not in i for i in items if not i.get("rule") and i not in gaps)
    assert {i["check_set"] for i in ruled if i.get("group") != present.LAW_GROUP} == {"zoning"}
    assert result["view"]["check_sets"] == check_sets.catalog()


def test_a_check_set_is_never_a_status(apartment):
    """The same answer with every check_set taken out is the answer as before: the field is beside the others,
    never read for a verdict (the goldens prove it on every case: their only difference is the new fields)."""
    from design_checker.__main__ import answer
    again = answer(json.loads(APARTMENT.read_text(encoding="utf-8")))["result"]
    for i in again["view"]["items"]:
        i.pop("check_set", None)
    again["view"].pop("check_sets", None)
    before = json.loads(json.dumps(apartment))
    for i in before["view"]["items"]:
        i.pop("check_set", None)
    before["view"].pop("check_sets", None)
    assert again == before


def test_the_contents_list_every_chapter_and_never_hide_a_rows_section(apartment):
    books = {b["key"]: b for b in apartment["view"]["contents"]}
    assert list(books)[0] == "zoning"
    bc = books["new_york/new_york_state_building"]
    chapters = [c for c in bc["chapters"] if c["kind"] == "chapter"]
    assert [c["number"] for c in chapters] == [str(n) for n in range(1, 36)]
    egress = next(c for c in chapters if c["number"] == "10")
    assert egress["coverage"] == "rules" and egress["counts"]["not_brought_in"] == 2   # section group 7f: 1014 and 1015; 7c: 1011 (in parts); 9a: 1003 and 1012 brought in (20 before); 9b: 1008 and 1013; 9c: 1009; 9d: 1019 (1018 left the count with 1018.4, round 1 of 2026-11-23); 9e: 1021, 1022 and 1023; 9f: 1024 and 1025; 9g: 1026 to 1029
    sections = {s["number"]: s for s in egress["sections"]}
    assert sections["1018"]["whole"] is True and sections["1019"]["whole"] is True   # group 9d review round 1
    assert all(sections[s]["whole"] is True for s in ("1021", "1022", "1023", "1024", "1025", "1026", "1027", "1028", "1029"))   # groups 9e to 9g
    assert sections["1006"]["coverage"] == "rules" and sections["1006"]["whole"] is False
    assert sections["1017"]["whole"] is True and sections["1014"]["coverage"] == "flag"   # handrails: 7f's flags
    assert sections["1015"]["whole"] is True and sections["1015"]["coverage"] == "rules"   # guards, windows: 7f's
    assert sections["1011"]["coverage"] == "rules" and sections["1011"]["whole"] is True   # group 7c's stairs; GOD-132
    # brought in the rest, and its follow-up 1011.5.4.1 (nonuniform height risers), so Section 1011 is whole
    assert sections["1010"]["coverage"] == "rules" and sections["1010"]["whole"] is True   # group 6a: 1010.1, 1010.1.1;
    # GOD-132: 1010.3 to 1010.5.4 (PDF page 330 and its neighbours) brought in, Section 1010 is whole
    # brought in part by part to their ends (1020.1 to 1020.7, 1005.1 to 1005.7.3...): all of them, never "the rest of
    # 1020" said left out (the pane's chapters, 2026-12-02)
    assert all(sections[s]["whole"] is True for s in ("1005", "1007", "1020", "1031"))
    # every row's section is in its book's contents, never as not brought in
    listed = {(b["key"], s["number"]): s for b in apartment["view"]["contents"] for c in b["chapters"]
              for s in c["sections"]}
    for i in apartment["view"]["items"]:
        if "in_code" in i:
            key = i.get("law_key") if i["group"] == present.LAW_GROUP else "zoning"
            got = listed.get((key, i["in_code"]["section"]))
            assert got is not None and got["coverage"] in ("rules", "flag"), (i["id"], i["in_code"], got)


def test_the_apartments_limits_not_worked_out_say_what_they_depend_on(apartment):
    by = {i["id"]: i for i in apartment["view"]["items"]}
    assert "dwelling units" in by["R-3a.lot_area_multiple_family"]["limit_words"]
    assert all(i.get("required") == "—" for i in by.values() if "limit_words" in i)


def test_a_pick_is_the_architects_to_state_and_a_tax_map_row_needs_a_survey():
    from model_measurement.stops import stop
    got, = ui_data.asks_of(_zoning(stop("no_main_building"), objects=["b1", "b2"]), _ctx())
    assert (got["kind"], got["headline"], got["elements"]) == (ui_data.MARK, "Pick the main building", ["b1", "b2"])
    from model_measurement.stops import reason_part
    item = _zoning(reason_part("tax_map", "Lot lines are from the tax map (±2'-0\"): at worst 35'-0\" against 35'-0\" · Pick "
                        "survey lot lines…"), objects=["lot"])
    got, = ui_data.asks_of(item, _ctx())
    assert (got["kind"], got["elements"]) == (ui_data.SURVEY, ["lot"])


def test_a_headline_from_the_measurings_words_leaves_its_figures_to_the_why():
    from model_measurement.stops import stop
    clause = stop("ground_off_building", ground="0.0", bottom="2.25", top="40.25")
    got, = ui_data.asks_of(_zoning(clause), _ctx())
    assert got["headline"] == "The ground level doesn't meet the buildings" and got["why"] == clause


# ---- the class pin: over every golden answer and the apartment's ---------------------------------------------

def _expected(part: dict, ctx: dict) -> list[tuple]:
    """(kind, field or None, why) each part of a row's reason must have an ask for, by its code."""
    code, words = part["code"], part["words"]
    if code in ui_data.NO_ASK_PARTS:            # it says when to answer; the parts after it ask
        return []
    if code in ui_data.SURVEY_STOPS or code == "tax_map":
        return [(ui_data.SURVEY, None, words)]
    if code in ui_data.OPEN_STOPS or code == "readings":
        return [(ui_data.OPEN_QUESTION, None, words)]
    if code == "depends" and (part.get("params") or {}).get("questions"):
        return [(ui_data.OPEN_QUESTION, None, q) for q in part["params"]["questions"]]
    facts = ui_data._stop_facts(code, ctx)
    if facts:
        return [(ui_data.MARK, f"facts.{f}", None) for f in facts]
    if code in ("open_solid", "scope"):
        return [(ui_data.FIX_MODEL, None, words)]
    return [(None, None, words)]


def class_problems(view: dict, ctx: dict) -> list[str]:
    """What breaks the class of rules the asks keep (review round 1): every row in review has asks; each part of its
    reason has an ask of the kind its code calls for; no ask's why is a piece of words (only a whole part's words, a
    whole question, the whole reason or a cause's words); every element its cause names is in some ask."""
    out = []
    for i in view.get("items") or []:
        if i.get("status") != present.REVIEW:
            continue
        asks = i.get("asks") or []
        if not asks:
            out.append(f"{i['id']}: no asks")
            continue
        parts = i.get("stops") or []
        whole = {p["words"] for p in parts} | {str(q) for p in parts for q in (p.get("params") or {}).get("questions")
                                               or []} | {str(i.get("reason") or "")} | \
            {c.get("words") for c in i.get("causes") or []}
        out += [f"{i['id']}: a why that is a piece of words: {a['why'][:80]!r}" for a in asks if a["why"] not in whole]
        for p in parts:
            for kind, field, why in _expected(p, ctx):
                if not any((kind is None or a["kind"] == kind) and (field is None or a.get("field") == field)
                           and (why is None or a["why"] == why) for a in asks):
                    out.append(f"{i['id']}: {p['code']} has no {kind or 'ask'} ask ({field or why!r:.80})")
        picks = [a["key"] for a in asks if a["key"].startswith("pick:") or
                 (a["key"].startswith("stop:") and a["key"].split(":")[1] in ui_data._pick_keys())]
        out += [f"{i['id']}: a pick asked twice or under its stop: {picks}" for _ in [0]
                if len(picks) != len(set(picks)) or any(k.startswith("stop:") for k in picks)]
        out += [f"{i['id']}: a field no host description has: {a['field']}" for a in asks
                if a["kind"] == ui_data.MARK and a.get("field") and a["field"] not in _known_fields()]
        specific = [p["code"] for p in parts if p["code"] not in ("words", "review", "unsettled", "use_detail")]
        scope_facts = (i.get("code_scope") or {}).get("ask_facts") if isinstance(i.get("code_scope"), dict) else None
        if all(a["headline"] == "A person decides this: see why" for a in asks) and (specific or scope_facts):
            out.append(f"{i['id']}: only the generic ask, though it says {specific or scope_facts}")
        # a card made because the asks couldn't be worked out (ui_data._fallback_asks: a crash): never in an answer
        out += [f"{i['id']}: a fallback card (its asks weren't worked out)" for a in asks
                if a.get(ui_data.FALLBACK) or str(a.get("key") or "").startswith(ui_data.FALLBACK_KEY)]
        seen = [(a["kind"], a["headline"]) for a in asks]
        out += [f"{i['id']}: two asks alike: {k}" for k in dict.fromkeys(seen) if seen.count(k) > 1]
        if parts and "".join(p.get("sep", "") + p["words"] for p in parts) != str(i.get("reason") or ""):
            out.append(f"{i['id']}: its stops aren't its reason")
        out += [f"{i['id']}: a stop's words kept without its code: {p['words'][:80]!r}" for p in parts
                if p["code"] == "words" and _a_stops_words(p["words"])]
        asked = {e for a in asks for e in a.get("elements") or []}
        out += [f"{i['id']}: {e} of its cause is in no ask" for c in i.get("causes") or []
                for e in c.get("elements") or [] if e not in asked]
    return out


_FIELDS = []


def _known_fields() -> set:
    """Every field a host's description has, read from where it is defined, never copied: the Revit add-in's own
    fields (every "building.…", "facts.…" and "kind[].flag" its C# names, and every whole list a mark's Feeds names
    as the pane matches it: stairs, guards, buildings, unknown_spaces), the stated facts the start box and the rows'
    Enter… ask for (host_core.facts.STATED_FACTS), the building block's facts (code_scope.FACTS) and the site's own
    questions (ui_data.SITE_STOPS)."""
    if not _FIELDS:
        import re
        from design_checker.host_core.facts import STATED_FACTS
        found = set()
        for cs in (REPO / "apps/revit_addin/src").rglob("*.cs"):
            if "obj" not in cs.parts:
                found |= set(re.findall(r'"((?:building|facts)\.[a-z0-9_]+|[a-z]+\[\]\.[a-z0-9_]+)"',
                                        cs.read_text(encoding="utf-8")))
                # a whole list a mark feeds, the first word of a part of its Feeds as CauseCards.Fields reads it
                # ("stairs (sent only when Yes)": stairs, Gordium: These are all the stairs)
                # and a "no ..." tick's has_none kind, whole (CauseCards.Fields: the ramp rows ask "has_none: ramp")
                found |= set(re.findall(r'NoneTick\(\s*"[^"]+",\s*"[0-9a-f-]+",\s*"(has_none: \w+)"',
                                        cs.read_text(encoding="utf-8")))
                for feeds in re.findall(r'MarkBinding\.\w+,\s*\[[^\]]*\],\s*"([^"]+)"', cs.read_text(encoding="utf-8")):
                    found |= {w for w in (p.split(" ")[0] for p in feeds.split(", ")) if re.fullmatch(r"[a-z_]+", w)}
                    # and a list's field after the first, as CauseCards.Fields reads every part ("facts.use (on
                    # Project Information), rooms[].use (on a Room)": rooms[].use, Gordium: Use on a Room)
                    found |= {w for w in (p.split(" ")[0] for p in feeds.split(", "))
                              if re.fullmatch(r"[a-z]+\[\]\.[a-z0-9_]+", w)}
                    # a fact, as the questions card finds its mark (ProjectQuestions.FieldFor): the whole Feeds, or its
                    # first word with a space after it ("facts.use (on Project Information), ...": facts.use, Gordium:
                    # Use, which a dotted name missed before)
                    first = feeds if " " not in feeds else feeds.split(" ")[0]
                    if re.fullmatch(r"(?:building|facts)\.[a-z0-9_]+", first):
                        found.add(first)
        found |= {f"facts.{k}" for k in STATED_FACTS} | {f"building.{k}" for k in code_scope.FACTS}
        found |= {f"facts.{f}" for facts in ui_data.SITE_STOPS.values() for f in facts}
        _FIELDS.append(found)
    return _FIELDS[0]


def _a_stops_words(words: str) -> bool:
    """Whether words are exactly a measuring stop's (its template, each blank any text): a stop whose code was lost."""
    from model_measurement.stops import PATTERNS
    return any(rx.match(words) for rx in PATTERNS.values())


def _views(answer):
    if isinstance(answer, dict):
        if isinstance(answer.get("items"), list) and any(isinstance(x, dict) and "status" in x
                                                         for x in answer["items"]):
            yield answer
        for v in answer.values():
            yield from _views(v)
    elif isinstance(answer, list):
        for v in answer:
            yield from _views(v)


# goldens whose class-rule breaks are known, pinned exactly instead of scanned to none (each break, its element ids
# as "an element": how many): a new one fails, and so does one fixed, until this is updated. Europa's two Revit
# requests (PR #409) broke the rules where the Ithaca goldens never go, all fixed since (the restaurant's wording PR):
# two asks alike ("A person decides this: see why") on a door's swing and a story's single exit (a KeyError: the work
# area's mark had no headline), and asks naming a field no host description has (the interior's rooms: now the model's
# fix; the stair nosings under a floor opening: now a check by hand). None is known now: every golden is scanned.
KNOWN_BREAKS: dict = {}


def test_every_golden_answers_asks_keep_the_class_rules():
    from design_checker import goldens
    _, answers = goldens.stored()
    ctx = _ctx()
    found, problems = 0, []
    for name, answer in answers.items():
        if name in KNOWN_BREAKS:
            continue
        for view in _views(answer):
            found += 1
            problems += [f"{name}: {p}" for p in class_problems(view, ctx)]
    assert found >= 200 and not problems, (len(problems), problems[:10])


def test_the_goldens_with_known_breaks_break_exactly_those():
    from collections import Counter
    from design_checker import goldens
    _, answers = goldens.stored()
    ctx = _ctx()
    assert set(KNOWN_BREAKS) <= set(answers)
    got = {n: dict(Counter(re.sub(r"@-/[^:]+:", "@an element:", p) for view in _views(answers[n])
                           for p in class_problems(view, ctx))) for n in KNOWN_BREAKS}
    assert got == KNOWN_BREAKS


def test_the_apartments_asks_keep_the_class_rules(apartment):
    assert not class_problems(apartment["view"], _ctx())


@pytest.mark.parametrize("folder", ["ithaca_city", "new_york_state", "new_york_state_building"])
def test_every_brought_in_piece_lands_in_a_section_of_its_contents(folder):
    from design_checker import contents
    from rule_format.labels import load_pieces
    root = REPO / "regulations/jurisdictions/new_york" / folder
    book, = contents._folder_books(root, folder, {})
    listed = {r["number"] for r in book["rows"] if r.get("kind") == "section"}
    _, pieces = load_pieces(next((root / "2_extracted_text").glob("*.sections.jsonl")))
    lost = [pid for pid, piece in pieces.items() if piece.get("kind") not in ("front_matter", "editors_note")
            and contents.section_of_piece(pid) not in listed]
    assert not lost, lost[:10]
    # the RCNYS's appendices: their pieces are in their own sections (BF101, BO103), never dropped
    if folder == "new_york_state":
        assert contents.section_of_piece("BF101.2") == "BF101" and "BF101" in listed


def test_which_code_governs_asks_for_the_fact_its_ask_names():
    from design_checker import goldens
    _, answers = goldens.stored()
    view = answers["deep_run/r2_316_e_falls_st/check_as_drawn"]["view"]
    row = next(i for i in view["items"] if i["id"].endswith(".code_scope") and i["status"] == present.REVIEW)
    assert row["code_scope"]["ask_facts"] == ["separate_means_of_egress"]
    assert [(a["kind"], a.get("field")) for a in row["asks"]] == [(ui_data.MARK, "building.separate_means_of_egress")]


def test_a_use_and_group_that_disagree_ask_to_correct_one_with_why():
    """GOD-12 item 4: a house use with Group A-1 asks again on every check (the two facts disagree, so no book is
    decided). Each of its asks says so in its headline, never "Set the building's use" over a use already set, and
    carries the decision's reason as its why; a use alone missing, or a decided book, has no such headline."""
    got = code_scope.decide({"use": "one_family_detached"}, {"occupancy_groups": ["A-1"]})
    assert got["code"] is None and set(got["ask_facts"]) == {"use", "occupancy_groups"}
    assert got["ask_headline"] == code_scope.USE_GROUP_CONFLICT == "Correct the use or the occupancy group: they disagree"
    item = {"id": "x.code_scope", "status": present.REVIEW, "group": present.LAW_GROUP, "code_scope": got,
            "reason": got["why"], "causes": []}
    asks = ui_data.asks_of(item, _ctx())
    assert {a["field"] for a in asks} == {"facts.use", "building.occupancy_groups"}
    assert all(a["headline"] == code_scope.USE_GROUP_CONFLICT for a in asks), [a["headline"] for a in asks]
    assert all("occupancy groups stated (A-1)" in a["why"] for a in asks)
    # no conflict, no such headline: the use missing asks to set it; R-3 decides the Residential Code
    missing = code_scope.decide({}, {"occupancy_groups": ["A-1"]})
    assert missing["code"] is None and "ask_headline" not in missing
    plain = ui_data.asks_of({**item, "code_scope": missing, "reason": missing["why"]}, _ctx())
    assert all(a["headline"] != code_scope.USE_GROUP_CONFLICT for a in plain)
    assert "ask_headline" not in code_scope.decide({"use": "one_family_detached"}, {"occupancy_groups": ["R-3"]})
    decided = code_scope.decide({"use": "one_family_detached"}, {"follows_building_code": True})
    assert decided["code"] is not None and "ask_headline" not in decided


def test_every_use_conflict_asks_to_correct_one_of_the_two_never_to_set_it():
    """Review round 1 of GOD-12 PR 5: each other fact the use must agree with (the units of the whole building, the
    dwelling units, townhouse units) asks, when it disagrees, "Correct the use or the …: they disagree" on every
    fact it names, never each fact's own "Set …" over a fact already set. Review round 2: so does an ADU stated with
    none on the parcel ("Correct the ADU or the ADUs on the parcel")."""
    cases = [
        ({"use": "one_family_attached", "attached_units_in_building": 1}, {}, code_scope.USE_UNITS_CONFLICT, "use"),
        ({"use": "one_family_detached", "attached_units_in_building": 3}, {}, code_scope.USE_UNITS_CONFLICT, "use"),
        ({"use": "one_family_detached", "dwelling_units": 3}, {}, code_scope.USE_DWELLING_UNITS_CONFLICT, "use"),
        ({"use": "one_family_detached"}, {"townhouse_units": True}, code_scope.USE_TOWNHOUSE_CONFLICT, "use"),
        ({"use": "one_family_detached", "accessory_dwelling_unit": True, "adus_on_parcel": 0}, {},
         code_scope.ADU_COUNT_CONFLICT, "accessory_dwelling_unit"),
        # review round 3: a bed and breakfast dwelling stated beside "no conversion"; townhouse units without a separate
        # means of egress
        ({"use": code_scope.BED_AND_BREAKFAST, "conversion": False}, {"bed_and_breakfast": True},
         code_scope.BNB_CONFLICT, "bed_and_breakfast"),
        ({"use": "one_family_attached", "attached_units_in_building": 3}, {"townhouse_units": True, "separate_means_of_egress": False},
         code_scope.EGRESS_CONFLICT, "separate_means_of_egress"),
    ]
    assert code_scope.BNB_CONFLICT == "Correct the bed and breakfast or the facts it disagrees with: they disagree"
    assert code_scope.EGRESS_CONFLICT == "Correct the separate means of egress or the townhouse units: they disagree"
    assert code_scope.ADU_COUNT_CONFLICT == "Correct the ADU or the ADUs on the parcel: they disagree"
    for values, building, headline, first in cases:
        got = code_scope.decide(values, building)
        assert got["code"] is None and got.get("ask_headline") == headline, (values, building, got.get("ask_headline"), got["why"])
        assert first in got["ask_facts"] and len(got["ask_facts"]) == 2, got["ask_facts"]
        assert headline.startswith("Correct the ") and headline.endswith(": they disagree")
        item = {"id": "x.code_scope", "status": present.REVIEW, "group": present.LAW_GROUP, "code_scope": got,
                "reason": got["why"], "causes": []}
        asks = ui_data.asks_of(item, _ctx())
        assert asks and all(a["headline"] == headline for a in asks), [a["headline"] for a in asks]


def test_a_by_hand_code_choice_stays_a_persons_to_decide():
    got = code_scope.decide({"use": "one_family_detached", "care_facility": True}, None)
    assert got["code"] is None and got["ask_facts"] == []


def test_a_looked_up_fact_asks_to_confirm_or_change_it():
    from model_measurement.stops import reason_part
    reason = reason_part("looked_up", "Complies on the looked-up lot area, which needs review: x · confirm it",
                         fact="lot_area", name="lot area")
    got, = ui_data.asks_of(_zoning(reason), _ctx())
    assert (got["kind"], got.get("field"), got["headline"]) == (ui_data.MARK, None,
                                                              "Confirm or change the looked-up lot area")
    # (no field: the looked-up lot, street or ground is changed in the site's own setup, no one fact; review round 3)


def test_the_pick_a_hint_and_a_stop_ask_for_is_one_ask():
    from model_measurement.stops import stop
    item = _zoning(stop("no_main_building"), objects=["b1"])
    item["hint"] = present.PICK_MAIN
    got = ui_data.asks_of(item, _ctx())
    assert [a["headline"] for a in got] == ["Pick the main building"]


def test_a_use_detail_rows_parts_are_still_its_reason():
    from model_measurement.stops import stop
    from design_checker.host_core.facts import USE_DETAILS_WHEN
    parts = [{"code": "use_detail", "params": {}, "words": USE_DETAILS_WHEN},
             {"code": "no_home_occupation", "params": {}, "words": stop("no_home_occupation"), "sep": ": "}]
    item = {"id": "x", "status": present.REVIEW, "group": "building", "needs": ["home_occupation"], "objects": [],
            "reason": f"{USE_DETAILS_WHEN}: {stop('no_home_occupation')}", "stops": parts, "causes": []}
    assert not class_problems({"items": [dict(item, asks=ui_data.asks_of(item, _ctx()))]}, _ctx())


def _code_choices():
    """decide() over a spread of facts: every use, with each building fact stated, unstated, wrong or set aside."""
    from itertools import product
    uses = ["one_family_detached", "two_family", "one_family_semi_detached", "one_family_attached",
            "multiple_family_dwelling", None, "not_a_use"]
    for use, egress, town, stories, units in product(uses, (None, True, False), (None, True, False),
                                                     (None, 2, 4, "x"), (None, 1, 2, "three")):
        building = {k: v for k, v in (("separate_means_of_egress", egress), ("townhouse_units", town),
                                      ("stories_above_grade_plane", stories)) if v is not None}
        yield code_scope.decide({"use": use, "dwelling_units": units}, building)


def test_a_code_choices_ask_facts_are_the_marks_its_ask_names():
    import re
    undecided = [got for got in _code_choices() if got["code"] is None]
    assert len(undecided) > 100
    for got in undecided:
        named = {k for k, m in code_scope.MARK.items() if re.search(re.escape(m) + r"(?![A-Za-z])", got["ask"] or "")}
        named -= {k for k in named for j in named if j != k and code_scope.MARK[k] in code_scope.MARK[j]}
        expected = set() if got["ask"] == code_scope.BY_HAND else named
        assert set(got["ask_facts"]) == expected, (got["ask"], got["ask_facts"])
    one = code_scope.decide({"use": "one_family_detached"}, {"separate_means_of_egress": False})
    assert one["ask_facts"] == ["separate_means_of_egress"]       # a house: never its townhouse units


def test_a_code_choice_on_facts_it_cant_read_asks_for_those_facts():
    got = code_scope.decide({"use": "one_family_detached"}, {"stories_above_grade_plane": -1})
    assert got["code"] is None and got["ask_facts"] == ["stories_above_grade_plane"]
    got = code_scope.decide({"use": "one_family_detached", "dwelling_units": "x"}, None)
    assert got["ask_facts"] == ["dwelling_units"]


def test_an_adu_pick_is_one_ask_under_the_hints_headline():
    from model_measurement.stops import stop
    for code in ("adu_not_found", "adu_is_main", "no_adu_building"):
        item = _zoning(stop(code), objects=["b1"])
        item["hint"] = present.PICK_ADU
        got = ui_data.asks_of(item, _ctx())
        assert [(a["key"], a["headline"]) for a in got] == [("pick:adu_building", present.PICK_ADU.rstrip("…"))], code


def _revit_marks() -> dict:
    """{fact key: its mark's label} from the Revit add-in's own Marks.cs: each MarkDefinition's label and the
    `building.`/`facts.` fields it feeds."""
    import re
    text = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
    out = {}
    for label, feeds in re.findall(r'new\(\s*"(Gordium: [^"]+)"[^;]*?\]\s*,\s*"([^"]+)"', text):
        for key in re.findall(r"(?:building|facts)\.([a-z0-9_]+)", feeds):
            out.setdefault(key, label)
    return out


def test_every_fact_the_code_choice_reads_has_the_mark_revit_shows_for_it():
    revit = _revit_marks()
    assert revit.get("stories") == "Gordium: Stories" and revit.get("use") == "Gordium: Use"
    # (not facts the architect states: what the host couldn't send, and the stamp "Check as stated" writes, GOD-264,
    # sent from its own mark, Gordium: Groups confirmed as stated, never a field)
    keys = (set(code_scope.READS) | set(code_scope.FACTS)) - {"facts_not_sent", code_scope.GROUPS_CONFIRMED}
    for k in sorted(keys):
        if k in revit:
            assert code_scope.MARK.get(k) == revit[k], (k, code_scope.MARK.get(k), revit[k])
        else:                        # no host has a mark for it: never one invented here
            assert k not in code_scope.MARK, k
    # every fact the code choice and the Building Code's rules read has its Revit mark (the BCNYS's balcony, atrium,
    # fixed seating, special egress spaces and merchandise pads were the last without one, PR feat/revit-fields-ch10)
    # group 4's two Building Code facts have no Revit mark yet (Table 1020.3's ambulatory care facility; whether
    # another level's occupants reach a corridor): asked for by name, never by a mark; their marks follow in the
    # Revit-fields work. Groups 2 and 3's facts have theirs (PR #194).
    # and this branch's own: corridors_within_dwelling_units (their marks follow in the Revit-fields work)
    # and this branch's own: emergency_voice_alarm_system (their marks follow in the Revit-fields work)
    # (groups 4 and 5's four have theirs too, the Revit-fields PR for them)
    # (the occupant-load ceiling's mezzanines and loads not by area, 2026-11-26, came with their own)
    # Chapter 4 part b's two (a high-rise, an underground building) have theirs too (the Chapter 4 marks PR)
    # Chapter 4 part f's three (a stage or platform, an aircraft-related occupancy, a service corridor) and section
    # group 9h's assembly_spaces have theirs too (docs/decisions/2026-11-28_revit_marks_building_facts.md, PR A): every
    # fact has its mark
    assert keys - set(revit) == set()
    assert code_scope.MARK["mezzanines"] == revit["mezzanines"] == "Gordium: Mezzanines"
    assert code_scope.MARK["loads_not_by_area"] == revit["loads_not_by_area"] == "Gordium: Loads not by area"
    for k in ("r2_sleeping_units", "emergency_escape_openings_1031", "occupied_outdoor_areas", "occupant_load_increased",
              "other_level_egress_into_corridors", "ambulatory_care_facility", "corridors_within_dwelling_units",
              "emergency_voice_alarm_system", "high_rise_building", "underground_building", "stages_or_platforms",
              "aircraft_related_occupancy", "service_corridors", "assembly_spaces", "manual_fire_alarm_system",
              "smokeproof_enclosures"):
        # a fact a rule reads as a measure is answered by its field (field_of); occupant_load_increased is read by the
        # occupant loads themselves, not as a measure
        assert code_scope.field_of(k) == (f"building.{k}" if k in code_scope.DERIVED else None), k
        assert code_scope.MARK[k] == revit[k], k
    for k in ("egress_balcony_increase_taken", "building_has_atrium", "assembly_fixed_seating", "special_egress_spaces",
              "merchandise_pads"):
        assert code_scope.field_of(k) == f"building.{k}" and code_scope.MARK[k] == revit[k], k


@pytest.mark.parametrize("key", code_scope.READS)
@pytest.mark.parametrize("how", ["not_sent", "set_aside", "unreadable_in_values", "unreadable_in_building"])
def test_a_fact_the_code_choice_cant_use_is_asked_for_by_its_mark(key, how):
    values, building = {"use": "one_family_detached"}, {}
    bad = "not a value" if key not in ("use",) else 12
    if how == "not_sent":
        building["facts_not_sent"] = [key]
    elif how == "set_aside":
        values[code_scope.SET_ASIDE] = {key: "stated twice, the two disagree"}
    elif how == "unreadable_in_values":
        values[key] = bad
    else:
        if key not in code_scope.FACTS:
            pytest.skip(f"{key} is no building fact: a building block can't send it")
        building[key] = bad
    got = code_scope.decide(values, building)
    assert got["code"] is None and got["ask"] != code_scope.BY_HAND, got
    assert key in got["ask_facts"], (got["ask"], got["ask_facts"])


def test_every_plain_measure_name_reads_inside_each_asks_headline():
    # PR #181 review round 9: a name that was a "whether" clause read "Fix the model so the whether the space is
    # itself an exit can be measured"; each name is a noun phrase, so every headline template reads
    from design_checker import each_part
    # story_first_above_or_below_grade's name is main's, read by the Revit add-in's saved answer: a to-do (PR #181)
    for measure, name in each_part.MEASURE_NAMES.items():
        if measure == "story_first_above_or_below_grade":
            continue
        assert not name.lower().startswith(("whether", "if ", "is ", "the ")), (measure, name)
    got = ui_data._from_cause({"kind": "fix_model", "key": "model:space:space_is_exit:x", "words": "w",
                               "measure": "space_is_exit"}, "space")["headline"]
    assert got == "Fix the model so the exit status (whether the space is itself an exit) can be measured"


def test_every_story_fact_a_story_exit_rule_reads_and_nothing_measures_is_a_question_in_words():
    """Group 2's review round 4 (P3, 2026-11-24): the story facts Tables 1006.3.4(1) and (2) read and no measuring
    gives (the story's place, its dwelling units) each ask a plain question, as the first story's does; their names
    read as whole clauses."""
    from design_checker import each_part
    for m in ("story_first_above_or_below_grade", "story_second_above_grade_plane",
              "story_fourth_or_higher_above_grade_plane", "story_dwelling_units"):
        cause = {"kind": "measure_by_hand", "key": f"gap:story:{m}", "measure": m, "words": f"{m}: not measured",
                 "elements": []}
        head = ui_data._from_cause(cause, "story")["headline"]
        assert head.startswith("Review:") and head.endswith("?") and "_" not in head, (m, head)
    for m in ("story_second_above_grade_plane", "story_fourth_or_higher_above_grade_plane"):
        assert "story above grade plane" in each_part.MEASURE_NAMES[m] and "(whether it is the" in each_part.MEASURE_NAMES[m]


def test_the_voice_alarm_ask_is_the_whole_buildings():
    # groups 4 and 5's Revit fields, review round 1: the lower capacity factors are for buildings equipped throughout
    assert "whole building" in ui_data.FIELD_HEADLINES["building.emergency_voice_alarm_system"]


def test_the_r2_sleeping_units_ask_never_reads_as_either_or_for_a_mixed_building():
    # group 2 facts' review rounds 1 and 2: one building-wide fact, so a building with both kinds leaves it blank (both
    # tables' rows need review); the words the architect reads say so, never "sleeping units (not dwelling units)"
    from design_checker import each_part
    assert "all sleeping units, all dwelling units, or both" in ui_data.FIELD_HEADLINES["building.r2_sleeping_units"]
    assert "every Group R-2 unit is a sleeping unit" in each_part.MEASURE_NAMES["r2_sleeping_units"]


def test_the_plan_never_says_a_marked_facts_revit_mark_is_still_to_come():
    # PR #195 review round 7: after PR #194 the plan still said groups 2 and 3's marks were a follow-up
    import re
    doc = (REPO / "docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md").read_text(encoding="utf-8")
    for sentence in re.split(r"(?<=[.;])\s", doc):
        if re.search(r"Revit mark\S* (is|are) a follow-up|marks? join group", sentence):
            named = [k for k in code_scope.MARK if k in sentence]
            assert not named, (named, sentence[:200])


def test_the_corridor_rating_card_names_the_unit_its_revit_mark_takes():
    # corridor asks review round 1 (P2): the card said "in hours" while the Revit mark it opens takes minutes, so an
    # architect typing 1 for one hour sent 1/60 hour; the card and the mark both say minutes
    import re
    text = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
    m = re.search(r'new\(\s*"(Gordium: [^"]+)", new\("[^"]+"\), MarkValueKind\.(\w+),\s*MarkBinding\.\w+, \[Rooms\], '
                  r'"rooms\[\]\.fire_rating_hours"', text)
    assert m and m.group(2) == "Integer" and "minutes" in m.group(1), m
    headline = ui_data.FIELD_HEADLINES["rooms[].fire_rating_hours"]
    assert "minutes" in headline and "in hours" not in headline


def test_a_door_whose_leaves_arent_given_is_asked_for_by_the_field_its_type_mark_answers():
    # the door-type mark (Revit's Gordium: Leaves, doors[].leaves): before it, "Mark the door leaves in the model", a
    # mark Revit didn't have; now the ask names the field, so the host's card opens its mark
    from model_measurement.routes.stops import STOPS
    why = "door leaves: " + STOPS["door_leaves_not_given"].format(name="D01")
    got = ui_data._from_cause({"kind": "mark", "key": "mark:means_of_egress_door:moe_door_leaves", "words": why,
                               "measure": "moe_door_leaves"}, "means_of_egress_door")
    assert (got["kind"], got["field"], got["key"]) == ("mark", "doors[].leaves", "field:doors[].leaves")
    assert got["headline"] == "Set each door type's leaves (a pair with a mullion: 1 only at the narrower leaf's clear width)"
    assert "no mark for it" not in STOPS["door_leaves_not_given"]


# ---- follow-up questions name the question they hang on (egress UI audit finding 8, 2026-11-26) -----------------

def test_every_follow_up_names_its_parent_and_the_walk_up_ends():
    """Each fact the setup asks only once another is answered (host_core.facts.ROW_ONLY_FACTS) names that one as its
    depends_on; every parent and child is a fact the setup knows; walking up from any follow-up ends (no cycle); and
    every follow-up of a yes/no question says which answer makes it moot (MOOT_WHEN), only follow-ups have one."""
    from design_checker.host_core.facts import ROW_ONLY_FACTS, STATED_FACTS
    assert set(ui_data.MOOT_WHEN) <= set(ROW_ONLY_FACTS)
    for child, parent in ROW_ONLY_FACTS.items():
        assert child in STATED_FACTS and parent in STATED_FACTS, (child, parent)
        got = ui_data.depends_on(f"facts.{child}")
        assert got["field"] == f"facts.{parent}", child
        if STATED_FACTS[parent][1] == "yes_no":
            assert child in ui_data.MOOT_WHEN and got["moot_if"] == ui_data.MOOT_WHEN[child], child
        else:
            assert "moot_if" not in got, child
        seen, at = {child}, parent
        while at in ROW_ONLY_FACTS:
            assert at not in seen, (child, at)
            seen.add(at)
            at = ROW_ONLY_FACTS[at]
    for field in ("facts.accessory_dwelling_unit", "facts.corner_lot", "building.occupancy_groups", None, 3):
        assert ui_data.depends_on(field) is None, field


def test_a_moot_answer_makes_every_rule_reading_the_follow_up_not_apply():
    """MOOT_WHEN is the law's, never a guess: for every Ithaca zoning rule that reads a follow-up fact (in its check,
    applies_when or review_when), the parent's moot answer makes the rule's applies_when false whatever else is
    unknown (three-valued: false and unknown is false). An ADU's size limit (§325-28) reads the attached ADU's floor
    area, so it is moot once the ADU is detached, not once it isn't."""
    import glob
    from rule_format import formula
    from rule_format.rulebook import Context, _kinds, load
    from design_checker.host_core.facts import ROW_ONLY_FACTS
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    kinds = _kinds(Context.for_jurisdiction(place).allowed())
    read = {}
    for f in glob.glob(str(place / "5_zoning_rules" / "*.yaml")):
        for r in load(f).get("rules") or []:
            texts = [r.get("check"), r.get("applies_when")] + [w.get("when") for w in r.get("review_when") or []]
            names = set().union(*(formula.names(t) for t in texts if isinstance(t, str)))
            for child in ui_data.MOOT_WHEN:
                if child in names:
                    read.setdefault(child, []).append(r)
    assert set(read) == set(ui_data.MOOT_WHEN), set(ui_data.MOOT_WHEN) ^ set(read)
    for child, rules in read.items():
        parent = ROW_ONLY_FACTS[child]
        for answer in ui_data.MOOT_WHEN[child]:
            for r in rules:
                assert isinstance(r.get("applies_when"), str), (child, r["id"])
                got = formula.evaluate(r["applies_when"], {parent: answer}, kinds)
                assert got is False, (child, answer, r["id"], r["applies_when"])


def test_the_trial_requests_adu_follow_ups_hang_on_is_there_an_adu(apartment):
    """Ben's trial request (the four-unit apartment, nothing answered): the questions card listed "Is the ADU
    detached?" and "In an existing building?" before "Is there an ADU?" was answered (the audit's finding 8). Each
    ask for them now names the question it hangs on, and the moot answer."""
    asks = [a for i in apartment["view"]["items"] for a in i.get("asks") or []]
    by_field = {}
    for a in asks:
        by_field.setdefault(a.get("field"), []).append(a)
    assert by_field.get("facts.adu_detached") and by_field.get("facts.adu_existing_building"), sorted(
        f for f in by_field if f)
    for a in by_field["facts.adu_detached"]:
        assert a["depends_on"] == {"field": "facts.accessory_dwelling_unit", "moot_if": [False]}
    for a in by_field["facts.adu_existing_building"]:
        assert a["depends_on"] == {"field": "facts.adu_detached", "moot_if": [False]}
    assert all("depends_on" not in a for a in by_field.get("facts.accessory_dwelling_unit") or [])
    from design_checker.host_core.facts import ROW_ONLY_FACTS
    follow = {f"facts.{k}" for k in ROW_ONLY_FACTS}
    assert all(("depends_on" in a) == (a.get("field") in follow) for a in asks)


def test_every_restatement_of_the_leaves_rule_carries_the_mullioned_pair():
    # door leaves review round 3: the card headline and the check's reason restated the rule as "1, or 2 for a pair
    # with no mullion", which read as 1 for a mullioned pair whose clear width is the wider leaf's (a false pass)
    from model_measurement.routes.stops import STOPS
    assert "narrower leaf" in ui_data.FIELD_HEADLINES["doors[].leaves"]
    assert "narrower leaf" in STOPS["door_leaves_not_given"]
    fmt = (REPO / "docs/interior/interior_description_format.md").read_text(encoding="utf-8")
    assert "narrower leaf" in next(line for line in fmt.splitlines() if line.startswith("| `leaves`"))


def test_a_door_whose_hardware_isnt_given_is_asked_for_by_the_field_its_mark_answers():
    # the door mark (Revit's Gordium: Hardware, doors[].hardware): before it, "Mark the ... in the model" with no mark
    # named; now the ask names the field, so the host's card opens its mark. A latch's electric lock not asked is
    # no mark's to give: it keeps the drawing's words
    from model_measurement.routes.stops import STOPS
    for stop in ("door_hardware_not_given", "door_hardware_not_read"):
        why = "hardware: " + STOPS[stop].format(name="D01", got="the text 'bar'")
        for m in ("moe_door_latched", "moe_door_panic_hardware", "moe_door_electric_lock"):
            got = ui_data._from_cause({"kind": "mark", "key": f"mark:means_of_egress_door:{m}", "words": why,
                                       "measure": m}, "means_of_egress_door")
            assert (got["kind"], got["field"], got["key"]) == ("mark", "doors[].hardware", "field:doors[].hardware"), m
            assert got["headline"] == ui_data.FIELD_HEADLINES["doors[].hardware"]
        assert "no mark for it" not in STOPS[stop]
    assert panel_data.field_of_why("moe_door_electric_lock", STOPS["door_electric_lock_not_asked"].format(name="D")) is None


def test_an_escape_openings_well_not_stated_is_asked_for_by_the_field_its_mark_answers_and_a_drawn_wells_isnt():
    from model_measurement.interior.openings import STATED_WELL, WELL_FIELDS
    from model_measurement.interior.stops import STOPS
    for measure, (field, mark) in WELL_FIELDS.items():
        why = STOPS["well_not_stated"].format(name="W1", what="it", mark=mark)
        got = ui_data._from_cause({"kind": "mark", "key": f"mark:emergency_escape_opening:{measure}", "words": why,
                                   "measure": measure}, "emergency_escape_opening")
        assert (got["kind"], got["field"]) == ("mark", field), measure
        assert got["headline"] == ui_data.FIELD_HEADLINES[field] and len(got["headline"]) <= 100
    assert set(WELL_FIELDS) >= {m for m, _, _, _ in STATED_WELL.values() if m}
    # a drawn well's own reason (a host that draws one) names no mark: never sent to a mark that isn't there
    drawn = STOPS["missing"].format(what="the area well's floor elevation")
    assert panel_data.field_of_why("area_well_depth", drawn) is None

def test_the_high_rise_question_asks_the_whole_definition():
    """Review round 1 of Chapter 4 part b: the question once left out 202's occupiable roof, so a building whose roof
    deck is the high part could be answered No and lose every Section 403 flag."""
    words = ui_data.FIELD_HEADLINES["building.high_rise_building"]
    assert "occupiable roof" in words and "lowest level of fire department vehicle access" in words
    assert "420 ft in building height" in words
    # the class: the underground question, too, in 405.1's own words
    words = ui_data.FIELD_HEADLINES["building.underground_building"]
    assert "floor level used for human occupancy" in words and "finished floor of the lowest level of exit discharge" in words



# ---- Europa's restaurant (PR #409's breaks, fixed) -------------------------------------------------------------

def test_every_mark_field_a_cause_names_has_a_headline():
    """Europa's 804.5.1.1 and 804.6.2 rows: the work area's mark (rooms[].in_work_area) had no headline, so the ask's
    KeyError left the whole row to the fallback, six "A person decides this: see why" alike on one row."""
    fields = set(panel_data.MEASURE_FIELDS.values()) | {f for f, _ in panel_data.STATED_FIELDS.values()}
    assert not fields - set(ui_data.FIELD_HEADLINES), fields - set(ui_data.FIELD_HEADLINES)
    cause = {"kind": "mark", "key": "mark:story:story_has_work_area", "words": "has work area: no room is drawn on L1",
             "elements": ["L1"], "measure": "story_has_work_area", "field": "rooms[].in_work_area"}
    got = ui_data._from_cause(cause, "story")
    assert (got["kind"], got["field"], got["key"]) == (ui_data.MARK, "rooms[].in_work_area", "field:rooms[].in_work_area")
    assert got["headline"] == ui_data.FIELD_HEADLINES["rooms[].in_work_area"] and "Gordium: Work area" in got["headline"]


def test_a_row_whose_asks_cant_be_worked_out_has_one_ask_with_its_whole_reason(monkeypatch):
    """Never one alike card per cause: one person's card, the row's whole reason its why, every cause's elements."""
    def boom(item, ctx):
        raise KeyError("no headline")
    monkeypatch.setattr(ui_data, "asks_of", boom)
    causes = [{"kind": "mark", "key": "fact:a", "words": "a: not stated", "elements": ["e1"]},
              {"kind": "fix_model", "key": "model:b", "words": "b: not measured", "elements": ["e2", "e1"]}]
    item = {"id": "egress.x", "status": present.REVIEW, "reason": "L1: a: not stated; b: not measured", "causes": causes}
    view = {"items": [item, {"id": "egress.y", "status": present.COMPLIES, "reason": "complies"}]}
    ui_data.add(view, rules_by_id={}, laws=[], site=None, values={})
    assert item["asks"] == [{"kind": ui_data.DECIDE, "key": "fallback:L1: a: not stated; b: not measured",
                             "headline": ui_data.FALLBACK_HEADLINE, "why": item["reason"], "elements": ["e1", "e2"],
                             "fallback": True}]
    assert "asks" not in view["items"][1]
    # marked as what it is, so a scan never takes a crash for a worked-out card (review round 1)
    assert class_problems({"items": [item]}, _ctx()) == ["egress.x: a fallback card (its asks weren't worked out)"]


def test_every_golden_rows_asks_are_worked_out_without_a_crash():
    """Every row in review of every stored golden: its asks worked out again (ui_data.asks_of) raise nothing and are
    no fallback card, so a crash like Europa's KeyError (a mark with no headline) can't hide behind the fallback."""
    import copy
    from design_checker import goldens
    _, answers = goldens.stored()
    ctx, crashes, rows = _ctx(), [], 0
    for name, answer in answers.items():
        for view in _views(answer):
            for item in view.get("items") or []:
                if item.get("status") != present.REVIEW:
                    continue
                rows += 1
                try:
                    ui_data.asks_of(copy.deepcopy(item), ctx)
                except Exception as e:                       # noqa: BLE001 (every crash, named)
                    crashes.append(f"{name}: {item.get('id')}: {e!r}"[:200])
                crashes += [f"{name}: {item.get('id')}: a fallback card" for a in item.get("asks") or []
                            if a.get(ui_data.FALLBACK)]
    assert rows > 1000 and not crashes, crashes[:10]


def test_rooms_not_sent_is_the_models_fix_never_a_field():
    """Europa sent no Rooms: no host has a "these are all the rooms" tick, so the card is the model's fix (place the
    Rooms), never a mark naming the field "rooms"; the Building Code routes' own words for it alike."""
    from design_checker import egress
    from model_measurement.interior.stops import Stop as InteriorStop
    from model_measurement.routes.floor import NO_ROOM_READ
    from model_measurement.routes.stops import Stop as RouteStop
    for why in (InteriorStop("not_read", what="rooms", key="rooms").reason,
                RouteStop("key_left_out", key="rooms", words=NO_ROOM_READ).reason):
        item = {"id": "egress.interior#1", "law_short": "Egress", "status": present.REVIEW,
                "reason": egress.INTERIOR_PROBLEM.format(why=why)}
        item["causes"] = present.law_causes(item)
        got, = ui_data.asks_of({**item, "group": present.LAW_GROUP}, _ctx())
        assert (got["kind"], got.get("field"), got["headline"]) == (
            ui_data.FIX_MODEL, None, present.LISTS_PLACED["rooms"]), why
    # the stairs keep their tick's field ("these are all the stairs")
    item = {"id": "egress.interior#2", "law_short": "Egress", "status": present.REVIEW,
            "reason": egress.INTERIOR_PROBLEM.format(why=InteriorStop("not_read", what="stairs", key="stairs").reason)}
    assert present.law_causes(item)[0]["field"] == "stairs"


def test_a_building_fact_no_host_states_is_checked_by_hand():
    """R318.7.2 exception 1's nosings under a floor opening: no mark or Setup question states it, so its card is a
    check by hand, never "Set the nosings under floor opening" on a field no pane has."""
    import yaml
    assert not panel_data.host_states("stair_nosings_under_floor_opening")
    assert panel_data.host_states("alteration_level_3") and panel_data.host_states("use")
    assert panel_data.host_states("dwelling_units") and panel_data.host_states("sprinklered_9_7")   # a facts file states it
    book = yaml.safe_load((REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/"
                                  "general.yaml").read_text(encoding="utf-8"))
    rule, = [r for r in book["rules"] if r["id"] == "general.r318_7_2_stair_floor_opening_headroom"]
    got = each_part.check_parts([rule], {"stair": [{"id": "S1", "name": "Stair 1", "measures": {}}]}, {}, {})
    item, = got["items"]
    assert item["status"] == present.REVIEW
    cause, = [c for c in item["causes"] if c.get("measure") == "stair_nosings_under_floor_opening"]
    assert cause["kind"] == panel_data.BY_HAND and "field" not in cause
    ask = ui_data._from_cause(cause, "stair")
    assert ask["kind"] == ui_data.MEASURE and ask["headline"] == ui_data.BY_HAND_QUESTIONS[
        "stair_nosings_under_floor_opening"] and "field" not in ask


def test_a_not_checked_yet_line_asks_in_a_short_headline():
    """B1 (Chapters 5 and 6): the Building Code's "not checked yet" line's ask headline was its reason up to the list,
    147 characters; it is said short, and the words it is known by are the line's own (egress.NOT_YET_WHY)."""
    from design_checker import egress
    assert egress.NOT_YET_WHY.startswith(ui_data.NOT_YET_HEAD) and len(ui_data.NOT_YET_HEADLINE) <= 100
    # review round 4: the ask itself, made from the line's own words (every law's line: the house code's too)
    for title in ("NY State Building Code 2025", "NY State Residential Code 2025"):
        words = egress.NOT_YET_WHY.format(title=title, short="egress", all="503.1, 504.3")
        ask = ui_data._from_cause({"kind": "measure_by_hand", "key": f"by_hand:{words}", "words": words}, None)
        # live eval of #492 (L5): a person's check by hand (the pane's Check by hand), never "Needs you · Measure"
        assert ask["kind"] == ui_data.DECIDE and ask["headline"] == ui_data.NOT_YET_HEADLINE, ask


def test_a_not_checked_yet_line_that_cant_list_its_sections_is_checked_by_hand_too():
    """Review round 1 of #492's eval fixes: the line's other wording (egress.NO_COVERAGE, the coverage list unreadable)
    is the same item, so the same Check by hand, never "Needs you · Measure"; known by the item, never by its words."""
    from design_checker import egress, present
    law = {"title": "Egress (NY State Building Code 2025)", "short": "Egress", "key": "new_york/new_york_state_building",
           "coverage_problem": "the coverage report can't be read", "not_checked_yet": []}
    item = egress._not_yet_items(law)[0]
    assert item["status"] == present.REVIEW and item["id"] == "egress.not_checked_yet"
    words = item["reason"]
    assert not words.startswith(ui_data.NOT_YET_HEAD)
    item["causes"] = [{"kind": "measure_by_hand", "key": f"by_hand:{words}", "words": words}]
    ask, = ui_data.asks_of(item, {})
    assert ask["kind"] == ui_data.DECIDE, ask
    assert ui_data.asks_of({**item, "id": "egress.other", "open": None}, {})[0]["kind"] == ui_data.MEASURE


def test_a_not_checked_yet_line_that_cant_list_its_sections_has_a_fixed_headline():
    """Review round 2 of #492's eval fixes: an exception in the coverage problem ("KeyError: 'pieces'") cut the
    headline at its ": "; the line's headlines are fixed, chosen by the item."""
    from design_checker import egress
    law = {"title": "Egress (NY State Building Code 2025)", "short": "Egress", "key": "new_york/new_york_state_building",
           "coverage_problem": "x.rules.yaml can't be read (KeyError: 'pieces')", "not_checked_yet": []}
    item = egress._not_yet_items(law)[0]
    words = item["reason"]
    item["causes"] = [{"kind": "measure_by_hand", "key": f"by_hand:{words}", "words": words}]
    ask, = ui_data.asks_of(item, {})
    assert (ask["kind"], ask["headline"]) == (ui_data.DECIDE, ui_data.NO_COVERAGE_HEADLINE), ask
    listed = egress._not_yet_items({**law, "coverage_problem": None,
                                    "not_checked_yet": [{"name": "General", "section": "503.1"}]})[0]
    listed["causes"] = [{"kind": "measure_by_hand", "key": f"by_hand:{listed['reason']}", "words": listed["reason"]}]
    assert ui_data.asks_of(listed, {})[0]["headline"] == ui_data.NOT_YET_HEADLINE


def test_a_not_checked_yet_line_is_known_by_its_id_or_by_its_sections_alone():
    """Review round 2 of #492's eval fixes: each half of the test alone; a twin's id ("#<law key>", egress.check's
    rename where two laws share an id) is the line too. Words that don't start as the line's do, so only the item
    tells."""
    from design_checker import present
    cause = {"kind": "measure_by_hand", "key": "by_hand:Check: these sections", "words": "Check: these sections"}
    base = {"status": present.REVIEW, "group": present.LAW_GROUP, "law_key": "new_york/new_york_state_building",
            "causes": [cause]}
    twin = {**base, "id": "egress.not_checked_yet#new_york/new_york_state_building", "open": None}
    by_sections = {**base, "id": "egress.something_else", "open": {"gordium": "sections", "sections": ["503.1"]}}
    by_id = {**base, "id": "egress.not_checked_yet", "open": None}
    for item in (twin, by_sections, by_id):
        assert ui_data.asks_of(item, {})[0]["kind"] == ui_data.DECIDE, item["id"]
    assert ui_data.asks_of({**base, "id": "egress.something_else", "open": None}, {})[0]["kind"] == ui_data.MEASURE


def test_the_building_codes_not_checked_yet_line_never_says_egress_for_its_heights_and_areas():
    """Live eval of #492 (L6): Chapters 5 and 6 are heights, areas and construction types, so the Building Code's line
    says Gordium never says the building complies (state.yaml complies_words); the house code's still says egress."""
    from design_checker import egress
    from rule_format.rulebook import REPO
    laws = {law["key"]: law for law in egress.laws(REPO / "regulations/jurisdictions/new_york/ithaca_city")["laws"]}
    building = laws["new_york/new_york_state_building"]
    assert building["complies_words"] == "the building"
    assert laws["new_york/new_york_state"]["complies_words"] is None
    line = egress._not_yet_items({**building, "coverage_problem": None,
                                  "not_checked_yet": [{"name": "General", "section": "503.1"}]})[0]
    assert "so it never says the building complies while any is left" in line["reason"], line
    house = egress._not_yet_items({**laws["new_york/new_york_state"], "coverage_problem": None,
                                   "not_checked_yet": [{"name": "General", "section": "R301.1"}]})[0]
    assert "so it never says egress complies" in house["reason"], house


def test_a_row_of_a_rule_for_each_part_says_how_it_is_fixed(apartment):
    """GOD-17: the pane groups a rule's repeated results and splits a group by Revit type or by level, from the rule's
    fixed_on (rule data, rule_format/fixed_on.py), and names what a group counts from the row's own part ({part, id,
    name}, never overwritten); display only, every other field as it was."""
    from rule_format import fixed_on
    items = apartment["view"]["items"]
    by_rule = {}
    for i in items:
        by_rule.setdefault(str(i.get("rule")).split(".", 1)[-1], []).append(i)
    for rule, part, tag in (("bc_1010_1_1_door_width", "means_of_egress_door", "type"),
                            ("bc_1010_1_2_1_direction_of_swing", "means_of_egress_door", "placement")):
        assert by_rule.get(rule), rule
        for i in by_rule[rule]:
            assert i["fixed_on"] == tag, rule
            assert i["part"] is None or i["part"]["part"] == part and i["part"]["id"], rule
    # a rule of no part (zoning's, a building's) carries none; a rule for each story none (nothing to split)
    assert all("fixed_on" not in i for i in items if i.get("group") != "law")
    stories = [i for i in items if isinstance(i.get("part"), dict) and i["part"].get("part") == "story"]
    assert stories and all("fixed_on" not in i for i in stories)
    assert {i.get("fixed_on") for i in items} <= {None, *fixed_on.VALUES}


def test_every_blocker_says_whose_fix_it_is_and_a_gordium_limit_is_never_a_fix_of_the_model(apartment):
    """GOD-18: each ask that blocks a row (a mark, a model fix, a survey, a measure) says "you" or "gordium" (the reviewed
    table, blockers.yaml); a Gordium limit's headline never tells the architect to fix or mark the model; a decision or
    a question of the law has none."""
    from design_checker import blockers
    seen = set()
    for i in apartment["view"]["items"]:
        for a in i.get("asks") or []:
            if a["kind"] in ("mark", "fix_model", "survey", "measure"):
                assert a.get("owner") in blockers.OWNERS, (i["id"], a["key"])
                seen.add(a["owner"])
                if a["owner"] == "gordium":
                    assert not a["headline"].startswith(("Fix the model", "Mark the")), (i["id"], a["headline"])
            else:
                assert "owner" not in a, (i["id"], a["key"])
    assert seen == {"you", "gordium"}
