"""GOD-122: the Revit pane shows the checker's accuracy lines (the header's lot and grade), so each must be true of a
Revit check. A Revit request sends its grade as the site description's (apps/revit_addin SiteReader.Grade: the spot
grades the model has, else source "none"); the header's grade line is worked out from the facts the measuring is given
(site_json.for_measuring puts the description's points there). So "Grade: not set" is said exactly when the model sent
no spot grades, and a model with them says how many, never "not set"."""

import copy
import json
from pathlib import Path

from design_checker import present, site_json

REPO = Path(__file__).resolve().parents[3]
REQUEST = REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json"


def _measured_facts(grade: dict, facts: dict) -> dict:
    doc = copy.deepcopy(json.loads(REQUEST.read_text(encoding="utf-8"))["site"])
    doc["grade"] = grade
    _, measured, _ = site_json.for_measuring(site_json.to_site(doc), dict(facts), {})
    return measured


def test_a_revit_check_with_no_spot_grades_says_grade_not_set():
    facts = json.loads(REQUEST.read_text(encoding="utf-8"))["facts"]
    measured = _measured_facts({"source": "none", "points": []}, facts)
    assert "grade_points" not in measured
    assert present.grade_label(measured) == "not set"


def test_a_revit_check_with_spot_grades_says_how_many_never_not_set():
    facts = json.loads(REQUEST.read_text(encoding="utf-8"))["facts"]      # grade_from: finished_spots, as the add-in sends
    points = [[0.0, 0.0, 100.0], [40.0, 0.0, 100.5], [0.0, 60.0, 99.5]]
    measured = _measured_facts({"source": "finished_spots", "points": points}, facts)
    label = present.grade_label(measured)
    assert label != "not set" and "3 finished spot grades" in label, label    # GOD-218: "3 finished spot grades you placed (…)"


def test_the_header_says_no_draft_line():
    """GOD-122 (Ben, 2026-12-21): the draft notice is gone from the checker's header, everywhere it was shown."""
    assert not hasattr(present, "DRAFT")


def test_rhinos_status_box_has_no_draft_row_and_no_blank_row():
    """GOD-122 review round 1: with the draft line gone, a surveyed lot and a set grade gave the Rhino status box a blank
    second row; the panel's header unpacked three lines below it (a draft one among them) and crashed on two."""
    from design_checker.host_core import panel_words
    assert panel_words.status_second({"lot": "Lot lines: survey", "grade": "Grade: 6 spot grades (finished)"}) == []
    assert panel_words.status_second({"lot": "Lot lines: tax map, approximate (±2'-0\")", "grade": "Grade: not set"}) == [
        "Lot lines: tax map, approximate (±2'-0\") · Grade: not set"]
    assert panel_words.status_second({}) == []
    assert panel_words.panel_header({"lot": "Lot lines: survey", "grade": "Grade: not set"})["below"] == [
        "Lot lines: survey", "Grade: not set"]


def test_plain_spot_grades_are_the_existing_ground_never_said_finished():
    """GOD-122 review round 1: Revit's plain "Spot grades" (grade_from "spot", no grade_is: the add-in never sends one)
    are never said finished; the header said "3 spot grades (finished)" and the banner stayed silent. GOD-218 (#713) says
    them "not stated as finished" (until "Gordium: Spot grades are finished ground" says Yes), and the banner warns."""
    facts = json.loads(REQUEST.read_text(encoding="utf-8"))["facts"]
    points = [[0.0, 0.0, 100.0], [40.0, 0.0, 100.5], [0.0, 60.0, 99.5]]
    measured = _measured_facts({"source": "spot", "points": points}, {**facts, "grade_from": "spot"})
    assert present.grade_label(measured) == "3 spot grades (not stated as finished)"
    assert present.grade_label({**measured, "grade_is": "existing"}) == "3 spot grades (existing)"
    # Rhino states which it is: its words unchanged
    assert present.grade_label({**measured, "grade_is": "finished"}) == "3 spot grades (finished)"


def test_a_check_with_zoning_off_still_says_where_the_grade_came_from():
    """GOD-122 review round 1: with zoning off (the add-in's shipped state) every check took _check_state_law, whose
    header said no grade: the banner showed nothing, though the state books read the ground (Table 504.3, story places)."""
    from design_checker.__main__ import answer
    req = json.loads(REQUEST.read_text(encoding="utf-8"))
    req["facts"] = {**req["facts"], "zoning_off": True}
    got = answer(req)
    assert got.get("ok"), got
    header = got["result"]["view"]["header"]
    assert header["grade"] == "Grade: not set" and header["lot"] == ""


def test_plain_spot_grades_offer_the_way_to_set_the_grade():
    """GOD-122 review round 1 (addendum): with plain spot grades the header offered no "Set grade…", so nothing said
    how to state that the spots are finished, the fact height and stories wait on (GOD-206). Revit never draws the
    header's actions (they are Rhino commands): it says under the line what plain spot grades mean in Revit (Gordium
    can't tell they're finished: AccuracyWarnings.HowTo, pinned in AccuracyWarningsTests)."""
    facts = json.loads(REQUEST.read_text(encoding="utf-8"))["facts"]
    points = [[0.0, 0.0, 100.0], [40.0, 0.0, 100.5], [0.0, 60.0, 99.5]]
    measured = _measured_facts({"source": "spot", "points": points}, {**facts, "grade_from": "spot"})
    head = present.header(measured, {}, {}, {})
    assert head["grade"] == "Grade: 3 spot grades (not stated as finished)" and "Set grade…" in head["actions"]
    finished = present.header({**measured, "grade_is": "finished"}, {}, {}, {})
    assert finished["grade"] == "Grade: 3 spot grades (finished)" and "Set grade…" not in finished["actions"]
