"""Met (as you stated) through the checker (docs/decisions/2026-11-30_met_as_stated.md): a Building Code flag whose
requirement a fact the architect states meets is its own result, quoting the statement; settled, counted apart, never a
pass, never the row that makes a check comply, and printed on permit sheets as the architect's statement."""

import pytest

from design_checker import code_scope, egress, grouping, present
from permit_sheets import words as sheet_words

ITHACA = "regulations/jurisdictions/new_york/ithaca_city"
R2_ALARM = "general.bc_907_2_9_1_group_r2_fire_alarm"


@pytest.fixture(scope="module")
def bcnys():
    found = egress.laws(ITHACA)
    return next(law for law in found["laws"] if law["scope"] == code_scope.BUILDING)


def _flag(law, rid):
    return next(r for r in law["rules"] if r["id"] == rid)


def _item(law, rid, building):
    out = {}
    item = egress._flag_item(law, _flag(law, rid), rid, code_scope.building_measures(building), law["kinds"], out)
    return item, out[rid]


def test_a_stated_system_is_met_as_stated_quoting_the_statement(bcnys):
    item, result = _item(bcnys, R2_ALARM, {"occupancy_groups": ["R-2"], "manual_fire_alarm_system": True})
    assert item["status"] == present.MET and result == "met_as_stated"
    assert item["reason"].startswith("Met (as you stated). You stated: Manual fire alarm system = Yes.")
    assert "complies" not in item["reason"].lower() and "not applicable" not in item["reason"].lower()
    assert item["met_as_stated"] == {"stated": ["Manual fire alarm system = Yes"]}
    assert item["mark"] == present.MARK[present.MET] != present.MARK[present.COMPLIES]
    # No, blank, or another group: never met
    for building, want in (({"occupancy_groups": ["R-2"], "manual_fire_alarm_system": False}, present.REVIEW),
                           ({"occupancy_groups": ["R-2"]}, present.REVIEW),
                           ({"occupancy_groups": ["B"], "manual_fire_alarm_system": True}, present.NOT_APPLICABLE)):
        assert _item(bcnys, R2_ALARM, building)[0]["status"] == want, building


def test_each_statement_is_quoted_in_the_marks_words(bcnys):
    said = {
        "general.bc_907_2_1_group_a_fire_alarm": ({"occupancy_groups": ["A-2"], "manual_fire_alarm_system": True},
                                                  ["Occupancy groups = A-2", "Manual fire alarm system = Yes"]),
        "general.bc_907_2_1_1_mixed_voice_alarm": ({"occupancy_groups": ["A-1", "B"], "emergency_voice_alarm_system": True},
                                                   ["Emergency voice/alarm system = Yes"]),
        "general.bc_1023_12_smokeproof_enclosures": ({"smokeproof_enclosures": True}, ["Smokeproof enclosures = All"]),
        "general.bc_903_2_11_3_buildings_55_feet": ({"occupancy_groups": ["B"], "sprinkler_system": "nfpa_13"},
                                                    ["Sprinkler system = NFPA 13"]),
    }
    for rid, (building, stated) in said.items():
        item, _ = _item(bcnys, rid, building)
        assert item["status"] == present.MET, rid
        assert item["met_as_stated"]["stated"] == stated, rid
        assert f"You stated: {'; '.join(stated)}." in item["reason"], rid


def test_never_met_without_the_statement_it_rests_on(bcnys, monkeypatch):
    """A met result whose statement can't be said is a person's check, never a silent "met"."""
    monkeypatch.setattr(code_scope, "stated_words", lambda names, values: [])
    item, _ = _item(bcnys, R2_ALARM, {"occupancy_groups": ["R-2"], "manual_fire_alarm_system": True})
    assert item["status"] == present.REVIEW and item["reason"].startswith("A person checks this")


def test_a_blank_fact_a_met_when_reads_is_still_asked(bcnys):
    """The Setup asks a blank fact that would settle the row, whether its applies_when or its met_when reads it
    (egress._waiting_facts reads both: rulebook.set_aside_when)."""
    values = code_scope.building_measures({"occupancy_groups": ["A-1", "B"]})
    rule = _flag(bcnys, "general.bc_907_2_1_1_mixed_voice_alarm")
    assert egress._waiting_facts(rule, values, bcnys["kinds"]) == ["emergency_voice_alarm_system"]


def _items(*statuses):
    return [{"id": f"i{n}", "group": present.LAW_GROUP, "status": s, "name": f"Rule {n}", "reason": "why"}
            for n, s in enumerate(statuses)]


def test_met_is_settled_but_never_the_row_that_makes_a_check_comply():
    assert present.state(_items(present.COMPLIES, present.MET)) == present.COMPLIES     # as not applicable: no change
    assert present.state(_items(present.MET)) == present.REVIEW                         # nothing Gordium checked
    assert present.state(_items(present.MET, present.REVIEW)) == present.REVIEW
    line = present._summary(_items(present.COMPLIES, present.COMPLIES, present.MET))
    assert line == "2 comply · 1 met (as you stated)"


def test_the_law_groups_name_it_apart_from_complies():
    items = _items(present.COMPLIES, present.MET, present.NOT_APPLICABLE)
    assert {grouping.tier(i) for i in items} == {grouping.COMPLIES_T}
    assert grouping.tier_title(grouping.COMPLIES_T, [present.COMPLIES]) == "Complies"
    assert grouping.tier_title(grouping.COMPLIES_T, [present.MET]) == "Met (as you stated)"
    assert grouping.tier_title(grouping.COMPLIES_T, [present.COMPLIES, present.NOT_APPLICABLE]) == \
        "Complies or not applicable"
    assert grouping.tier_title(grouping.COMPLIES_T, [present.COMPLIES, present.MET]) == "Complies or met (as you stated)"
    assert grouping.tier_title(grouping.COMPLIES_T, [present.MET, present.NOT_APPLICABLE, present.COMPLIES]) == \
        "Complies, met (as you stated) or not applicable"
    c = grouping.counts(items)
    assert (c["complies"], c["met"], c["not_applicable"]) == (1, 1, 1)
    assert grouping.summary(items) == "1 complies · 1 met (as you stated)"
    # a line holding both: the more cautious, met (the architect's word alone is never kinder than a pass)
    assert grouping._caution(present.MET) < grouping._caution(present.COMPLIES)
    # the law's folded heading counts every row under it (review round 1: met rows were left out of its count)
    law = [dict(i, id=f"law{n}", law_key="bc", law="NY Building Code", law_short="BC")
           for n, i in enumerate(items + _items(present.MET))]
    settled = [g for g in present.grouped(law) if g["title"].endswith("Complies, met (as you stated) or not applicable")]
    assert len(settled) == 1 and settled[0]["count"] == len(settled[0]["items"]) == 4


def test_permit_sheets_print_it_as_the_architects_statement():
    assert sheet_words.result_words(present.MET) == "MET (STATED BY THE ARCHITECT)"
    assert sheet_words.worst([present.MET, present.COMPLIES]) == present.MET
    assert sheet_words.worst([present.MET, present.NOT_APPLICABLE]) == present.MET
    assert sheet_words.worst([present.MET, present.REVIEW]) == present.REVIEW
    from permit_sheets.sheets import LOOK, _status_of_words
    assert _status_of_words("MET (STATED BY THE ARCHITECT)") == present.MET
    assert LOOK[present.MET] != LOOK[present.COMPLIES]
