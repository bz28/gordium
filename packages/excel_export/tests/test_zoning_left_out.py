"""The workbook writes the City's zoning worksheet only where the check ran the place's zoning (Ben, 2026-12-02: a
restaurant likely in Buffalo carried Ithaca's form for a zone given only so Gordium would check): a check whose zoning
wasn't checked (no zoning rulebook for the address's place, or zoning left out in Setup: design_checker/code_books.py)
or with no zoning section gets none, and Codes summary says why. The old stand-in lot fact (zone_stand_in) is gone:
the address decides the place now, so no zone stands in."""

from openpyxl import Workbook

from excel_export import NO_ZONING, add_to, code_tabs, worksheet, zoning_left_out
from model_measurement.project import fact_problems

ZONING = {"key": "zoning", "title": "Zoning (City of Ithaca)", "summary": "1 to review", "state": "needs_review"}
EGRESS = {"key": "new_york/new_york_state_building", "title": "Egress (NY State Building Code 2025)",
          "summary": "2 to review", "state": "needs_review"}
LOCAL = {"key": "zoning", "title": "Local zoning", "state": "not_checked",
         "summary": "Local zoning is not checked: Gordium has no zoning rulebook for this address's town or city. "
                    "Review the local zoning code yourself"}


def _summary_text(wb) -> str:
    return " ".join(str(c.value) for row in wb[code_tabs.SUMMARY].iter_rows() for c in row if c.value is not None)


def test_zoning_not_checked_gets_no_worksheet_and_says_why_in_its_own_words():
    view = {"items": [], "sections": [LOCAL, EGRESS]}
    wb = Workbook()
    wb.remove(wb.active)
    names = add_to(wb, view, {"address": "288 Linwood Ave, Buffalo, NY"}, [])
    assert worksheet.SHEET not in wb.sheetnames and names[0] == code_tabs.SUMMARY
    assert wb.active.title == code_tabs.SUMMARY
    assert ("Zoning: no worksheet. Local zoning is not checked: Gordium has no zoning rulebook for this address's town "
            "or city. Review the local zoning code yourself.") in _summary_text(wb)


def test_with_no_worksheet_the_tab_it_opens_on_says_the_checks_verdict_line():
    """Review round 3 of the calm exports: with no zoning worksheet the workbook opens on Codes summary, which gave only
    each law's own count ("Building code: 40 rules comply") under a check that needs review; it now says the check's
    verdict line (the export view's summary, present.export_line), as the worksheet and the Check tab's A1 do."""
    line = "Needs review: 1 rule waits on you"
    # no worksheet as the address decides it now (zoning not checked here), never the old stand-in zone (#456)
    view = {"items": [], "sections": [LOCAL, EGRESS], "summary": line}
    wb = Workbook()
    wb.remove(wb.active)
    add_to(wb, view, {"address": "288 Linwood Ave, Buffalo, NY"}, [])
    assert worksheet.SHEET not in wb.sheetnames
    assert wb.active.title == code_tabs.SUMMARY and line in _summary_text(wb)


def test_a_check_with_no_zoning_section_gets_no_worksheet():
    view = {"items": [], "sections": [EGRESS]}
    assert zoning_left_out(view, {"zone": "R-1b"}) == NO_ZONING
    wb = Workbook()
    wb.remove(wb.active)
    add_to(wb, view, {"zone": "R-1b"}, [])
    assert worksheet.SHEET not in wb.sheetnames and NO_ZONING in _summary_text(wb)


def test_the_places_own_zone_keeps_its_worksheet():
    view = {"items": [], "sections": [ZONING, EGRESS]}
    assert zoning_left_out(view, {"zone": "R-1b"}) is None
    wb = Workbook()
    wb.remove(wb.active)
    add_to(wb, view, {"zone": "R-1b"}, [])
    assert wb.sheetnames[0] == worksheet.SHEET and wb.active.title == worksheet.SHEET


def test_zone_stand_in_is_no_longer_a_lot_fact():
    assert fact_problems({"zone_stand_in": True}) == ["unknown lot fact 'zone_stand_in'"]
