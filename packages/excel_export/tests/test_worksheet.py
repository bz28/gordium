"""The zoning worksheet tab: the City's form word for word (read from the filed PDF itself), and Gordium's answers in
it never kinder than the check: "Non-conforming" only for a measured fail, a value that needs review never a number,
no line of the check left off the sheet, and no column left blank unless Gordium measured it and it conforms."""

import re

import openpyxl
import pdfplumber
import pytest
from openpyxl import Workbook

from excel_export import add_to, worksheet as W
from rule_format.place import plugin_place
from rule_format.rulebook import REPO

FORM = REPO / "regulations/jurisdictions/new_york/ithaca_city/forms/Noah_Demarest_Zoning_Worksheet .v  2017.pdf"
TOP = W.TABLE_TOP


def _norm(text) -> str:
    return " ".join(str(text or "").replace("-\n", "-").split())


# ---- the form, word for word ----------------------------------------------------------------------------------------

# typed by hand from the City's form (the 2017 worksheet), each as it is printed
TYPED_NUMBERS = ["2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12", "13", "14/15", "16"]
TYPED_TITLES = ["Use", "Accessory Use", "Off-Street Parking", "Off-Street Loading", "Lot Area (Sq. Feet)",
                "Lot Width (Feet)", "Number of Stories", "Height in Feet", "% of Lot Coverage", "Front Yard", "Side Yard",
                "Other Side Yard", "Rear yard: % of depth or number of feet, whichever is less",
                "Minimum Building Height"]
TYPED_ROWS = ["Proposed Condition and/or Use", "District Regulation for Proposed", "Note Non-Conforming Condition",
              "Proposed Condition and/or Use", "District Regulation for Proposed",
              "Note Non-Conforming Conditions for Proposal"]
TYPED_HEADER = ["Appeal Number:", "Use District:", "Applicant:", "Application Type:", "Address:", "Date:", "Owner:"]


@pytest.fixture(scope="module")
def form():
    """The form's table and text, read from the PDF filed in the repo (never from this package's own constants)."""
    page = pdfplumber.open(FORM).pages[0]
    table = page.extract_tables()[0]
    return {"numbers": [c for c in table[0][1:] if c], "titles": [_norm(c) for c in table[1][1:] if c],
            "rows": [_norm(r[0]) for r in table[2:10] if r[0]], "corner": [_norm(table[0][0]), _norm(table[1][0])],
            "text": page.extract_text()}


@pytest.fixture(scope="module")
def rear_yard_short(tmp_path_factory):
    """Scenario 02 (the goldens' R-1b house whose rear yard is 6 in. short), checked with a report as the worker
    writes it: the workbook and the check's own view."""
    from design_checker import scenarios
    from design_checker.check import check_site
    site, facts, extras = scenarios.site(scenarios.load(scenarios.FOLDER / "02_rear_yard_six_inches_short.yaml"))
    path = tmp_path_factory.mktemp("s02") / "report.xlsx"
    got = check_site(site, {**facts, "address": "1 Test St, Ithaca, NY"}, report_path=path, extras=extras)
    assert got["report_error"] is None
    return {"wb": openpyxl.load_workbook(path), "view": got["view"]}


def test_the_typed_form_is_the_pdfs_own_words(form):
    """The hand-typed copy above against the PDF filed in the repo: same numbers, titles and row labels."""
    assert form["numbers"] == TYPED_NUMBERS
    assert form["titles"] == TYPED_TITLES
    assert form["rows"] == TYPED_ROWS
    assert form["corner"] == ["Column Number", "Column Title"]
    text = _norm(form["text"])
    assert text.startswith("City of Ithaca Board of Zoning Appeals Worksheet")
    assert all(label in text for label in TYPED_HEADER) and "BZA-" in text


def test_the_workbooks_header_column_titles_and_row_labels_are_the_forms_exactly(rear_yard_short, form):
    ws = rear_yard_short["wb"][W.SHEET]
    assert rear_yard_short["wb"].sheetnames[0] == W.SHEET and rear_yard_short["wb"].active.title == W.SHEET
    assert (ws["A1"].value, ws["H1"].value) == ("City of Ithaca", "Board of Zoning Appeals Worksheet")
    assert [ws.cell(row=r, column=1).value for r in range(3, 7)] == TYPED_HEADER[:4]
    assert [ws.cell(row=r, column=8).value for r in range(3, 6)] == TYPED_HEADER[4:]
    assert [ws.cell(row=TOP, column=1).value, ws.cell(row=TOP + 1, column=1).value] == form["corner"]
    assert [ws.cell(row=TOP, column=c).value for c in range(2, 16)] == form["numbers"]
    assert [_norm(ws.cell(row=TOP + 1, column=c).value) for c in range(2, 16)] == form["titles"]
    assert [ws.cell(row=r, column=1).value for r in range(TOP + 2, TOP + 8)] == form["rows"]


def test_the_header_fills_only_the_address_and_the_district(rear_yard_short):
    """Address and Use District come from the check; the Appeal Number keeps the form's "BZA-"; the rest is blank."""
    ws = rear_yard_short["wb"][W.SHEET]
    assert [ws.cell(row=r, column=2).value for r in range(3, 7)] == ["BZA-", "R-1b", None, None]
    assert [ws.cell(row=r, column=9).value for r in range(3, 6)] == ["1 Test St, Ithaca, NY", None, None]


def test_the_measured_fail_is_the_only_non_conforming_condition(rear_yard_short):
    """Scenario 02: the rear yard (29'-6" against 30'-0") is non-conforming, in its own column; no other cell of the
    form says non-conforming; the measured values are the panel's; the existing condition is left to the architect."""
    ws = rear_yard_short["wb"][W.SHEET]
    column = {n: c for c, n in enumerate(TYPED_NUMBERS, start=2)}
    proposal, regulation, nc = TOP + 5, TOP + 6, TOP + 7
    assert ws.cell(row=nc, column=column["14/15"]).value == "Non-conforming: 29'-6\" (≥ 30'-0\" required)"
    assert ws.cell(row=proposal, column=column["14/15"]).value == "29'-6\""
    assert "25%/ 50 ft [fn16]" in ws.cell(row=regulation, column=column["14/15"]).value
    others = [ws.cell(row=nc, column=c).value or "" for c in range(2, 16) if c != column["14/15"]]
    assert not [v for v in others if "Non-conforming" in v]
    for n in ("6", "7", "8", "9", "11", "12", "13"):     # measured and conforming, nothing to note: blank, as on the form
        assert ws.cell(row=nc, column=column[n]).value is None, n
    # lot coverage complies on Gordium's reading of the law ("confirm with the City zoning office"): said as such
    assert ws.cell(row=nc, column=column["10"]).value == W.CONFORMS_AS_NOTED
    assert ws.cell(row=proposal, column=column["6"]).value == "7,200 sf"
    assert [ws.cell(row=r, column=c).value for r in (TOP + 2, TOP + 4) for c in range(2, 16)] == [None] * 28
    # the existing condition's District Regulation row: the chart's words, as on the form, never this lot's limit
    # (worked out for the proposed design: review round 1, finding 3)
    for c in range(2, 16):
        chart = [line for line in (ws.cell(row=regulation, column=c).value or "").splitlines()
                 if not line.startswith("This lot:")]
        assert (ws.cell(row=TOP + 3, column=c).value or "").splitlines() == chart
    assert "This lot: ≥ 30'-0" in ws.cell(row=regulation, column=column["14/15"]).value


def test_every_zoning_line_of_the_check_is_on_the_sheet(rear_yard_short):
    """Nothing the check said is left out: every zoning item is in a column of the form or listed under it."""
    view = rear_yard_short["view"]
    data = W.worksheet(view, {"zone": "R-1b"}, [i["rule"] for i in view["items"] if i.get("rule")])
    placed = [i for c in data["columns"] for i in c["items"]] + [r["id"] for r in data["other"]]
    zoning = [i["id"] for i in view["items"] if not i.get("law")]
    assert sorted(set(placed)) == sorted(zoning)


# ---- the words, on made-up lines --------------------------------------------------------------------------------------

def _item(rule, status, proposed="", required="", sign="", reason=None, **more):
    return {"id": rule, "rule": rule, "name": rule.split(".")[-1].replace("_", " ").capitalize(), "status": status,
            "proposed": proposed, "required": required, "sign": sign, "reason": reason, "detail": {"quotes": []},
            **more}


# a pass with a reason (here "why not") is said as resting on it: a plain pass, with nothing to note, is blank
STATUSES = [("complies", W.CONFORMS_AS_NOTED), ("does_not_comply", "Non-conforming"), ("needs_review", "Needs review"),
            ("not_checked", "Not checked yet"), ("met_as_stated", W.MET_WORDS), ("not_applicable", "Not applicable")]


@pytest.mark.parametrize("status,said", STATUSES)
def test_non_conforming_is_said_only_for_a_measured_fail(status, said):
    item = _item("R-1b.height", status, proposed="38'-0\"", required="35'-0\"", sign="≤", reason="why not")
    data = W.worksheet({"items": [item]}, {"zone": "R-1b"}, ["R-1b.height"])
    (cell,) = [c for c in data["columns"] if c["number"] == "9"]
    assert cell["non_conforming"].startswith(said) if said else cell["non_conforming"] == ""
    assert ("Non-conforming" in cell["non_conforming"]) == (status == "does_not_comply")


@pytest.mark.parametrize("status", ["needs_review", "not_checked", "waiting", "something_new"])
def test_a_value_that_needs_review_is_never_written_as_a_number(status, tmp_path):
    """The panel may show a drawn value beside a review (a tax-map lot's area): the sheet writes the reason, never the
    number, and the cell Excel holds is text."""
    items = [_item("R-1b.lot_area_one_family_detached", status, proposed="9,000 sf", required="6,000 sf", sign="≥",
                   reason="the lot outline isn't from a survey"),
             _item("R-1b.front_yard", status, proposed="28'-6\"", required="25'-0\"", sign="≥", reason="corner lot?")]
    view = {"items": items, "header": {}}
    data = W.worksheet(view, {"zone": "R-1b"}, [i["rule"] for i in items])
    cells = {c["number"]: c for c in data["columns"]}
    for n, value in (("6", "9,000"), ("11", "28'-6")):
        assert value not in cells[n]["proposed"] and value not in cells[n]["regulation"]
        assert re.match(r"(Needs review|Not checked yet): ", cells[n]["proposed"]), cells[n]["proposed"]
        assert cells[n]["non_conforming"] in ("Needs review", "Not checked yet")
    wb = Workbook()
    add_to(wb, view, {"zone": "R-1b"}, [i["rule"] for i in items])
    path = tmp_path / "r.xlsx"
    wb.save(path)
    ws = openpyxl.load_workbook(path)[W.SHEET]
    for c in range(2, 16):
        cell = ws.cell(row=TOP + 5, column=c)
        assert cell.data_type == "s" and not isinstance(cell.value, (int, float))
    text = " ".join(str(c.value) for row in ws.iter_rows() for c in row if c.value is not None)
    assert "9,000" not in text and "28'-6" not in text


def test_a_column_gordium_has_no_rule_for_is_never_blank():
    """R-1b has no minimum building height rule: column 16 says so in words (a blank would read as conforming)."""
    data = W.worksheet({"items": [_item("R-1b.height", "complies", "30'-0\"", "35'-0\"", "≤")]}, {"zone": "R-1b"},
                       ["R-1b.height"])
    cells = {c["number"]: c for c in data["columns"]}
    assert cells["16"]["non_conforming"] == W.NO_RULE and cells["16"]["proposed"] == W.NO_RULE_SHORT
    assert cells["9"]["non_conforming"] == ""


def test_a_column_whose_rules_dont_apply_says_not_applicable():
    data = W.worksheet({"items": []}, {"zone": "R-3a"}, ["R-3a.loading"], not_applicable=["R-3a.loading"])
    (cell,) = [c for c in data["columns"] if c["number"] == "5"]
    assert cell["non_conforming"].startswith("Not applicable") and cell["proposed"] == "Not applicable"


def test_a_fail_of_a_rule_no_column_holds_is_listed_under_the_form_as_non_conforming():
    fail = _item("R-1b.stream_setback", "does_not_comply", "12'-0\"", "20'-0\"", "≥")
    data = W.worksheet({"items": [fail]}, {"zone": "R-1b"}, ["R-1b.stream_setback"])
    (row,) = data["other"]
    assert row["non_conforming"] == "Non-conforming: 12'-0\" (≥ 20'-0\" required)"
    assert not any("Non-conforming" in c["non_conforming"] for c in data["columns"])


def test_a_fail_beside_a_review_in_one_column_says_both():
    items = [_item("R-3a.lot_area_multiple_family", "does_not_comply", "5,000 sf", "6,750 sf", "≥"),
             _item("R-3a.lot_area_each_primary_building", "needs_review", "5,000 sf", reason="two buildings?")]
    data = W.worksheet({"items": items}, {"zone": "R-3a"}, [i["rule"] for i in items])
    (cell,) = [c for c in data["columns"] if c["number"] == "6"]
    assert "Non-conforming: 5,000 sf (≥ 6,750 sf required)" in cell["non_conforming"]
    assert "Needs review" in cell["non_conforming"]
    assert "Lot area each primary building: Needs review: two buildings?" in cell["proposed"]


def test_the_wider_side_yard_is_the_forms_side_yard_and_the_narrower_its_other_side():
    """The chart's "one side minimum" is the larger number in every district, so it is the wider side's limit."""
    wider = _item("R-2b.side_yards", "complies", "12'-0\"", "10'-0\"", "≥", measure="side_yard_larger")
    narrower = _item("R-2b.side_yards", "does_not_comply", "4'-0\"", "5'-0\"", "≥", measure="side_yard_smaller")
    wider["id"], narrower["id"] = "R-2b.side_yards#east", "R-2b.side_yards#west"
    unknown = _item("R-2b.side_yards", "needs_review", reason="no lot")
    assert W.columns_of(wider) == ["12"] and W.columns_of(narrower) == ["13"]
    assert W.columns_of(unknown) == ["12", "13"]          # side not known: in both, never out of sight


CHARTS = "City of Ithaca Zoning Charts (April 2026)"
LAW = "City of Ithaca Code, Chapter 325 Zoning (full text)"


def _cell(text, where):
    return {"text": text, "where": f"{CHARTS}, {where}", "chart": True}


def _note(text, page, document=CHARTS):
    return {"text": text, "where": f"{document}, p.{page}, line 50", "chart": False}


def test_the_district_regulation_is_the_charts_own_cell_with_its_note():
    quotes = [_cell("Yard Dimensions · Rear (minimum, % of depth or feet, whichever is less) · R-1B: 25%/ 50 ft [fn16]",
                    "p.3, Yard Dimensions · Rear (minimum, % of depth or feet, whichever is less) · R-1B"),
              _cell("Yard Dimensions · Front (minimum) · R-1B: 25 ft", "p.3, Yard Dimensions · Front (minimum) · R-1B"),
              _note("(16) But not less than 20 ft.", 3)]
    item = _item("R-1b.rear_yard", "complies", "31'-0\"", "30'-0\"", "≥", detail={"quotes": quotes})
    assert W.regulation_cell("14/15", [item]) == "25%/ 50 ft [fn16]\nNote 16: But not less than 20 ft.\nThis lot: ≥ 30'-0\""
    item["status"] = "needs_review"      # a line still under review gives no limit for this lot
    assert W.regulation_cell("14/15", [item]) == "25%/ 50 ft [fn16]\nNote 16: But not less than 20 ft."


def test_a_paragraph_of_the_law_is_never_taken_for_the_charts_note():
    """Review round 2, finding 1: Chapter 325's own "(16) ..." paragraph, quoted first, is not the chart's note 16:
    a note is the chart page's own."""
    quotes = [_note("(16) In each district, the number of additional feet may not exceed 10%.", 47, LAW),
              _cell("Yard Dimensions · Rear (minimum, % of depth or feet, whichever is less) · R-1B: 25%/ 50 ft [fn16]",
                    "p.3, Yard Dimensions · Rear (minimum, % of depth or feet, whichever is less) · R-1B"),
              _note("(16) But not less than 20 ft.", 3)]
    item = _item("R-1b.rear_yard", "needs_review", detail={"quotes": quotes})
    assert W.regulation_cell("14/15", [item]) == "25%/ 50 ft [fn16]\nNote 16: But not less than 20 ft."


def test_a_note_on_the_charts_heading_and_a_see_note_cell_carry_the_notes_words():
    """Review round 2, finding 6: "Maximum Building Height [fn10]" (its heading's note) and CBD's "see note 5"."""
    height = _item("R-1b.height", "needs_review", detail={"quotes": [
        _cell("Maximum Building Height · Height in feet · R-1B: 35 ft", "p.3, Maximum Building Height [fn10] · Height in feet · R-1B"),
        _note("(10) See §325-16.", 3)]})
    assert W.regulation_cell("9", [height]) == "35 ft\nNote 10: See §325-16."
    cbd = _item("CBD-60.height", "needs_review", detail={"quotes": [
        _cell("Maximum Building Height · Height in feet · Central Business: see note 5",
              "p.5, Maximum Building Height [fn3] · Height in feet · Central Business"),
        _note("(5) CBD-60: 60 feet; CBD-85: 85 feet.", 5), _note("(5) a note of another page", 3)]})
    assert W.regulation_cell("9", [cbd]) == "see note 5\nNote 5: CBD-60: 60 feet; CBD-85: 85 feet."


def test_a_column_by_use_quotes_the_proposed_uses_own_row():
    """Review round 2, finding 7: lot size is by use: the proposed use's own rows, else "Other use", never every row;
    a use's own "-" (not permitted) is kept."""
    rows = [("One-family dwelling, detached", "5,000 sf"), ("Multiple family dwelling, new construction", "6,000 sf"),
            ("Multiple family dwelling, by conversion", "7,000 sf"), ("Motel", "-"), ("Other use", "3,000 sf")]
    item = _item("R-3a.lot_area_multiple_family", "needs_review", detail={"quotes": [
        _cell(f"Minimum Lot Size · {r} · R-3A: {v}", f"p.3, Minimum Lot Size · {r} · R-3A") for r, v in rows]})
    assert W.regulation_cell("6", [item], use="Multiple family dwelling") == (
        "Multiple family dwelling, new construction: 6,000 sf\nMultiple family dwelling, by conversion: 7,000 sf")
    assert W.regulation_cell("6", [item], use="Business or professional office") == "Other use: 3,000 sf"
    assert W.regulation_cell("6", [item], use="Motel") == "Motel: -"
    # review round 3, finding 3: the chart's own spelling ("dweling") is still the use's row
    loading = _item("R-3a.loading", "needs_review", detail={"quotes": [
        _cell(f"Minimum Loading Requirement · {r} · R-3A: {v}", f"p.14, Minimum Loading Requirement · {r} · R-3A")
        for r, v in [("Multiple dweling with 25 + units", "1 space"), ("Nursing home, hospital, or sanitarium", "1 space")]]})
    assert W.regulation_cell("5", [loading], use="Multiple family dwelling") == "Multiple dweling with 25 + units: 1 space"


def test_met_as_stated_beside_a_noted_pass_says_both():
    """Review round 2, finding 8."""
    met = _item("R-1b.height", "met_as_stated")
    flat = _item("R-1b.height", "complies", "20'-0\"", "35'-0\"", "≤", note="assuming flat ground")
    assert W.non_conforming_cell([met, flat]) == f"{W.MET_WORDS}\n{W.CONFORMS_AS_NOTED}"


def test_a_columns_unshown_rule_is_named_in_words():
    """Review round 2, finding 9: the rule's title, never its id, when the titles are given."""
    data = W.worksheet({"items": [_item("R-3a.lot_area_multiple_family", "complies", "9,000 sf", "6,750 sf", "≥")]},
                       {"zone": "R-3a"}, {"R-3a.lot_area_multiple_family": "Lot size, multiple dwelling",
                                          "R-3a.lot_area_each_primary_building": "Each further primary building"})
    (cell,) = [c for c in data["columns"] if c["number"] == "6"]
    assert cell["non_conforming"] == "Not checked by Gordium: Each further primary building"


def test_the_place_is_the_one_whose_form_this_is():
    """The form is the City of Ithaca's: the plugin's place must be Ithaca for the worksheet's columns to be its chart's."""
    assert plugin_place().folder.name == "ithaca_city"


def test_an_export_that_cant_be_made_writes_no_report_and_keeps_the_check(tmp_path, monkeypatch):
    """A line of a shape the export doesn't know never takes the check down, nor leaves a report without its export:
    the check's answer stands, no report is written, and the report's error says why."""
    from design_checker import scenarios
    from design_checker.check import check_site

    def broken(*_, **__):
        raise KeyError("status")
    monkeypatch.setattr(W, "worksheet", broken)
    site, facts, extras = scenarios.site(scenarios.load(scenarios.FOLDER / "02_rear_yard_six_inches_short.yaml"))
    path = tmp_path / "report.xlsx"
    got = check_site(site, facts, report_path=path, extras=extras)
    assert got["report_error"].startswith("the Excel export couldn't be made: KeyError")
    assert not path.exists() and not list(tmp_path.iterdir())
    assert any(i["status"] == "does_not_comply" for i in got["view"]["items"])


def test_a_columns_rule_the_check_gave_no_line_is_said_never_read_as_conforming():
    """Every rule of the rulebook is a line of the check or set aside as not applicable; should one ever be neither,
    its column says so instead of a blank (conforming) cell."""
    data = W.worksheet({"items": [_item("R-3a.lot_area_multiple_family", "complies", "9,000 sf", "6,750 sf", "≥")]},
                       {"zone": "R-3a"}, ["R-3a.lot_area_multiple_family", "R-3a.lot_area_each_primary_building"])
    (cell,) = [c for c in data["columns"] if c["number"] == "6"]
    assert cell["non_conforming"] == "Not checked by Gordium: R-3a.lot_area_each_primary_building"


def test_a_pass_that_rests_on_a_reading_is_said_with_it_never_a_blank_cell(tmp_path):
    """Review round 1, finding 1: scenario 01's lot coverage complies on Gordium's reading of the law ("confirm with
    the City zoning office"), as the pane says it. The worksheet says it too, and its Non-Conforming cell isn't the
    blank of a plain pass."""
    from design_checker import scenarios
    from design_checker.check import check_site
    site, facts, extras = scenarios.site(scenarios.load(scenarios.FOLDER / "01_every_limit_at_the_line.yaml"))
    path = tmp_path / "report.xlsx"
    got = check_site(site, facts, report_path=path, extras=extras)
    (coverage,) = [i for i in got["view"]["items"] if i["rule"] == "R-1b.lot_coverage"]
    assert coverage["status"] == "complies" and "confirm with the City zoning office" in coverage["reason"]
    ws = openpyxl.load_workbook(path)[W.SHEET]
    col = 2 + TYPED_NUMBERS.index("10")
    assert "confirm with the City zoning office" in ws.cell(row=TOP + 5, column=col).value
    assert ws.cell(row=TOP + 7, column=col).value == W.CONFORMS_AS_NOTED


def test_a_plain_pass_stays_blank_and_a_noted_one_says_so():
    plain = _item("R-1b.front_yard", "complies", "30'-0\"", "25'-0\"", "≥")
    flat = _item("R-1b.height", "complies", "20'-0\"", "35'-0\"", "≤", note="assuming flat ground")
    assert W.non_conforming_cell([plain]) == ""
    assert W.non_conforming_cell([flat]) == W.CONFORMS_AS_NOTED
    assert W.proposed_cell([flat]) == "20'-0\" (assuming flat ground)"


def test_no_limit_for_this_lot_beside_a_line_still_under_review():
    """Review round 1, finding 2: a column with a settled line and one under review (which may wait on a limit still
    to be worked out) gives no "This lot:" limit; once both are settled on one limit, it does."""
    wider = _item("R-2b.side_yards", "complies", "12'-0\"", "10'-0\"", "≥", measure="side_yard_larger")
    waiting = _item("R-2b.side_yards", "needs_review", "", "12'-0\"", "≥", "height bonus?", measure="side_yard_larger")
    assert W.regulation_cell("12", [wider]) == "This lot: ≥ 10'-0\""
    assert "This lot:" not in W.regulation_cell("12", [wider, waiting])
    assert W.regulation_cell("12", [wider, waiting], this_lot=False) == ""


def test_a_by_use_column_never_quotes_another_uses_row():
    """Review round 4, finding 1: a church in R-3aa, whose parking rule quotes only the chart's Dormitory row ("-"):
    never "Dormitory: -" (which reads as no parking required), but that the chart has no row for the use. A dwelling's
    parking rows by sleeping rooms name no use, and stay."""
    dorm = _item("R-3aa.parking_other_uses", "needs_review", detail={"quotes": [
        _cell("Residential · Dormitory · R-3AA: -", "p.14, Residential · Dormitory · R-3AA")]})
    said = W.regulation_cell("4", [dorm], use="Church or related building")
    assert "Dormitory" not in said and said.startswith("No row of the chart for Church or related building")
    rooms = _item("R-3a.parking_dwelling_units", "needs_review", detail={"quotes": [
        _cell("Residential · First three bed or sleeping rooms per dwelling unit · R-3A: 1 space per dwelling unit",
              "p.14, Residential · First three bed or sleeping rooms per dwelling unit · R-3A")]})
    assert W.regulation_cell("4", [rooms], use="Multiple family dwelling") == (
        "First three bed or sleeping rooms per dwelling unit: 1 space per dwelling unit")


def test_a_fail_that_rests_on_gordiums_reading_says_so(tmp_path):
    """Review round 4, finding 3: scenario 05's coverage fails 1 sf over on Gordium's reading of what coverage counts
    ("confirm with the City zoning office"); the sheet says the reading with the fail, as the pane does."""
    from design_checker import scenarios
    from design_checker.check import check_site
    site, facts, extras = scenarios.site(scenarios.load(scenarios.FOLDER / "05_coverage_one_square_foot_over.yaml"))
    path = tmp_path / "report.xlsx"
    got = check_site(site, facts, report_path=path, extras=extras)
    (coverage,) = [i for i in got["view"]["items"] if i["rule"] == "R-1b.lot_coverage"]
    assert coverage["status"] == "does_not_comply"
    ws = openpyxl.load_workbook(path)[W.SHEET]
    col = 2 + TYPED_NUMBERS.index("10")
    assert "confirm with the City zoning office" in ws.cell(row=TOP + 5, column=col).value
    nc = ws.cell(row=TOP + 7, column=col).value
    assert nc.startswith("Non-conforming: ") and "rests on Gordium's reading: confirm" in nc


def test_a_pass_under_every_reading_stays_blank():
    """GOD-134's round 1: a pass with its figures under every reading after "complies" is a plain pass (blank), never
    "Conforms as noted"."""
    from rule_format import parts
    door = {**_item("general.bc_1010_1_2_1_direction_of_swing", "complies", "", "", ""),
            "reason": "Door 1: Door swings (BCNYS 1010.1.2.1): complies" + parts.UNDER_EVERY_READING + "4.0 to 9.8 occupants"}
    assert W.noted(door) == "" and W.non_conforming_cell([door]) == ""
