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
    assert label != "not set" and "3 spot grades" in label, label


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
