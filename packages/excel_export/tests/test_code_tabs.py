"""The building code tabs: one tab per chapter checked, one row per clause, "Yes" under Non-conforming? only for a
measured fail, "No" only when every line complies, a value that needs review never written as a number, and every
line of the check on exactly one row (or on the summary tab)."""

import copy
import sys

import openpyxl
import pytest
import yaml

from excel_export import code_tabs as C
from rule_format.rulebook import REPO

sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
from test_measure import FACTS, box, lot  # noqa: E402

RANCH = REPO / "test_data/interior_houses/1_ranch_compliant/house.yaml"
SITE = {"units": "ft", "lot": lot([(0, 0), (60, 0), (60, 110), (0, 110)]),
        "buildings": [box(10, 25, 40, 75, 0, 30)], "problems": []}
RCNYS = "2025 Residential Code of New York State (RCNYS)"


@pytest.fixture(scope="module")
def sill_too_high(tmp_path_factory):
    """test_egress.py's worked example, as the report writes it: the ranch, a new house, with Bedroom 1's escape window
    raised so its sill is 48 in (R319.2.3 allows 44 in at most)."""
    from design_checker.check import check_site
    house = yaml.safe_load(RANCH.read_text(encoding="utf-8"))
    house["building"] = {"existing_building_work": False, **(house.get("building") or {})}
    w1 = next(o for o in house["openings"] if o["id"] == "w1")
    w1["frame"] = {"left": 0, "right": 26, "bottom": 48, "top": 84}
    path = tmp_path_factory.mktemp("ranch") / "report.xlsx"
    got = check_site(copy.deepcopy(SITE), dict(FACTS), report_path=path, interior=house)
    assert got["report_error"] is None
    return {"wb": openpyxl.load_workbook(path), "view": got["view"], "which_code": got["which_code"]}


def _rows(ws):
    rows = list(ws.iter_rows(values_only=True))
    top = next(n for n, r in enumerate(rows) if list(r[:5]) == C.HEADERS)
    out = []
    for r in rows[top + 1:]:
        if not r[0]:
            break
        out.append(dict(zip(C.HEADERS, r)))
    return out


def test_the_failing_escape_window_is_a_yes_on_its_chapters_tab(sill_too_high):
    wb = sill_too_high["wb"]
    assert wb.sheetnames[:2] == ["Zoning worksheet", C.SUMMARY] and "RCNYS Ch 3" in wb.sheetnames
    ws = wb["RCNYS Ch 3"]
    assert ws["A1"].value.startswith(RCNYS + ": Chapter 3")
    assert (ws["C5"].value, ws["D5"].value) == ("Code:", RCNYS)
    (row,) = [r for r in _rows(ws) if r["Clause"].startswith("R319.2.3 ")]
    assert row["Non-conforming?"].splitlines()[0] == "Yes"
    assert row["Non-conforming?"].splitlines()[1] == "Bedroom 1 › Window 1: sill height 48 in, needs ≤ 44 in"
    assert "R319.2.3" in row["Notes"] and "44 inches" in row["Notes"]
    yes = [(ws.title, r["Clause"]) for name in wb.sheetnames if name.startswith("RCNYS")
           for r in _rows(wb[name]) if str(r["Non-conforming?"]).startswith("Yes")]
    assert yes == [("RCNYS Ch 3", row["Clause"])]          # the one measured fail, and nothing else


def test_every_line_of_the_check_is_on_exactly_one_row(sill_too_high):
    view = sill_too_high["view"]
    data = C.code_tabs(view, sill_too_high["which_code"])
    placed = [i for law in data["laws"] for ch in law["chapters"] for r in ch["rows"] for i in r["items"]]
    placed += [g["id"] for g in data["general"]]
    assert sorted(placed) == sorted(i["id"] for i in view["items"] if i.get("law"))
    assert len(placed) == len(set(placed))


def test_no_means_every_line_complies_and_yes_means_a_measured_fail(sill_too_high):
    data = C.code_tabs(sill_too_high["view"])
    by_id = {i["id"]: i for i in sill_too_high["view"]["items"]}
    for law in data["laws"]:
        for ch in law["chapters"]:
            for r in ch["rows"]:
                statuses = {by_id[i]["status"] for i in r["items"]}
                first = r["non_conforming"].splitlines()[0]
                assert (first == "Yes") == ("does_not_comply" in statuses), r
                if first == "No":
                    assert statuses <= {"complies", "not_applicable"}, r


# ---- the words, on made-up lines --------------------------------------------------------------------------------------

def _line(n, status, proposed="", required="", sign="", reason=None, open_=None, piece="1010.1.1"):
    return {"id": f"general.door_width@d{n}", "rule": "general.door_width", "rule_name": "Door clear width",
            "name": f"Level 1 › D{n} · Door clear width", "element": f"Level 1 › D{n}", "status": status,
            "proposed": proposed, "required": required, "sign": sign, "reason": reason, "open": open_,
            "law": "Egress (NY State Building Code 2025)", "law_key": "new_york/new_york_state_building",
            "in_code": {"document": "2025 Building Code of New York State (BCNYS)", "chapter": "10",
                        "chapter_title": "MEANS OF EGRESS", "section": "1010", "piece": piece, "piece_title": "Size of doors"},
            "detail": {"quotes": [{"text": "The required capacity of each door opening shall be sufficient",
                                   "where": "1010.1.1, BCNYS, PDF p.330"}]}}


def test_a_clause_with_a_fail_and_a_review_says_yes_then_also_needs_review():
    lines = [_line(1, "does_not_comply", "30 in", "32 in", "≥"), _line(2, "complies", "36 in", "32 in", "≥"),
             _line(3, "needs_review", "31 in", "32 in", "≥", "Level 1 › D3: the door's leaf isn't read",
                   {"measures": ["door clear width"]})]
    row = C.clause_row("1010.1.1 Size of doors", lines)
    assert row["non_conforming"].splitlines() == ["Yes", "Level 1 › D1: 30 in (≥ 32 in required)",
                                                  "Also needs review: not known yet: door clear width"]
    assert "Level 1 › D2: 36 in" in row["proposed"] and "31 in" not in row["proposed"]
    assert "1 line not settled: no value written" in row["proposed"]
    assert row["required"] == "Door clear width: ≥ 32 in"
    assert row["notes"] == "“The required capacity of each door opening shall be sufficient” (1010.1.1, BCNYS, PDF p.330)"


@pytest.mark.parametrize("status,first", [("complies", "No"), ("does_not_comply", "Yes"), ("needs_review", "Needs review"),
                                          ("not_checked", "Not checked yet"), ("met_as_stated", C.MET_WORDS),
                                          ("not_applicable", "Not applicable"), ("waiting", "Needs review")])
def test_each_status_in_words(status, first):
    row = C.clause_row("1010.1.1 Size of doors", [_line(1, status, "33 in", "32 in", "≥", "Level 1 › D1: why")])
    assert row["non_conforming"].startswith(first)
    if status not in ("complies", "does_not_comply"):
        assert "33 in" not in row["proposed"] + row["non_conforming"]     # never a number for an unsettled value


def test_a_long_list_is_cut_with_a_count_never_silently():
    lines = [_line(n, "does_not_comply", "30 in", "32 in", "≥") for n in range(20)]
    row = C.clause_row("1010.1.1 Size of doors", lines)
    assert row["non_conforming"].splitlines()[0] == "Yes"
    assert row["non_conforming"].splitlines()[-1] == "and 8 more (each on the Check tab)"


def test_a_short_reason_takes_off_the_parts_name_and_says_a_person_decides():
    assert C.short_reason({"element": "Level 1", "reason": "Level 1: no rooms"}) == "no rooms"
    assert C.short_reason({"reason": "A person checks this (Gordium doesn't decide it): walls' ratings"}) == \
        "a person checks this (Gordium doesn't decide it)"
    assert C.short_reason({"open": {"measures": ["a", "b", "a"]}}) == "not known yet: a, b"


def test_one_tab_per_chapter_in_the_books_order():
    view = {"items": [_line(1, "complies", "36 in", "32 in", "≥"),
                      {**_line(2, "complies", "36 in", "32 in", "≥", piece="1003.2"),
                       "in_code": {**_line(2, "complies")["in_code"], "piece": "1003.2", "piece_title": "Ceiling height"}}],
            "contents": [{"key": "new_york/new_york_state_building", "chapters": [
                {"number": "10", "kind": "chapter", "sections": [
                    {"number": "1003", "coverage": "rules", "whole": True, "pieces": [{"id": "1003.2", "coverage": "rules"}]},
                    {"number": "1009", "title": "Accessible Means of Egress", "coverage": "not_brought_in", "pieces": []},
                    {"number": "1010", "coverage": "rules", "whole": True, "pieces": [{"id": "1010.1.1", "coverage": "rules"},
                                                                       {"id": "1010.1.2", "title": "Door swing",
                                                                        "coverage": "not_checked_yet"}]}]}]}]}
    data = C.code_tabs(view)
    (law,) = data["laws"]
    (ch,) = law["chapters"]
    assert C.tab_name(law["short"], ch) == "BCNYS Ch 10"
    assert [r["clause"] for r in ch["rows"]] == ["1003.2 Ceiling height", "1010.1.1 Size of doors"]
    assert ch["not_checked"] == ["1009 Accessible Means of Egress", "1010.1.2 Door swing"]



def test_the_rest_of_a_section_only_partly_brought_in_is_named_for_a_person():
    """Merge train 5: #383 brought in R302.3 only, so R302 was no longer "not brought in" and the tab's check-by-hand
    list lost the rest of R302 (exterior walls, garage separation, fireblocking). A section partly brought in (its
    "whole" False or missing) names its rest, as the pane does (ResultViews.Unchecked)."""
    view = {"items": [_line(1, "complies", "36 in", "32 in", "≥")],
            "contents": [{"key": "new_york/new_york_state_building", "chapters": [
                {"number": "10", "kind": "chapter", "sections": [
                    {"number": "1010", "coverage": "rules", "whole": True,
                     "pieces": [{"id": "1010.1.1", "coverage": "rules"}]},
                    {"number": "1011", "title": "Stairways", "coverage": "rules", "whole": False,
                     "pieces": [{"id": "1011.5", "coverage": "rules"}]},
                    {"number": "1012", "title": "Ramps", "coverage": "not_checked_yet",       # no "whole": partly
                     "pieces": [{"id": "1012.2", "title": "Slope", "coverage": "not_checked_yet"}]},
                    {"number": "1013", "title": "Exit Signs", "coverage": "not_brought_in", "pieces": []}]}]}]}
    (ch,) = C.code_tabs(view)["laws"][0]["chapters"]
    assert ch["not_checked"] == ["The rest of 1011 Stairways, if any: not checked by Gordium yet", "1012.2 Slope",
                                 "The rest of 1012 Ramps, if any: not checked by Gordium yet", "1013 Exit Signs"]
    # in the pane's words, never Gordium's own "brought in" (2026-12-02)
    assert not any("brought in" in line for line in ch["not_checked"])

def test_clauses_are_in_number_order_a_section_before_its_pieces():
    """Review round 1, finding 4: the contents list a section's own piece after its sub-pieces (1003: …, 1003.7, 1003,
    1003.1, 1003.3); the tab lists them by number, a table right after its clause."""
    pieces = ["1003.7", "1003.3.2", "1003.3", "Table 1006.2.1", "1006.2.1.1", "1006.2.1", "1003.10"]
    assert sorted(pieces, key=C._clause_order) == ["1003.3", "1003.3.2", "1003.7", "1003.10", "1006.2.1",
                                                   "Table 1006.2.1", "1006.2.1.1"]


def test_a_pass_that_rests_on_a_reading_says_no_as_noted():
    line = _line(1, "complies", "36 in", "32 in", "≥", "Gordium's reading · confirm with the code official: …")
    row = C.clause_row("1010.1.1 Size of doors", [line])
    assert row["non_conforming"] == "No, as noted (confirm): Gordium's reading · confirm with the code official: …"
    assert C.clause_row("1010.1.1 Size of doors", [dict(line, reason=None)])["non_conforming"] == "No"


def test_met_as_stated_beside_a_noted_pass_says_both():
    """Review round 2, finding 8: neither is a plain pass, and each is said."""
    met = _line(1, "met_as_stated")
    noted = _line(2, "complies", "36 in", "32 in", "≥", "Gordium's reading · confirm with the code official")
    words = C.clause_row("1010.1.1 Size of doors", [met, noted])["non_conforming"].splitlines()
    assert words == [C.MET_WORDS, "No, as noted (confirm): Gordium's reading · confirm with the code official"]


def test_a_plain_pass_is_no_and_a_reading_is_never_cut():
    """Review round 3, finding 1: a building-code pass's own line ("<part>: <rule>: complies") adds nothing, so a
    clause of plain passes says "No"; a reading on a fourth or later part is never cut silently."""
    plain = [_line(n, "complies", "36 in", "32 in", "≥", f"Level 1 › D{n}: Door clear width: complies") for n in range(1, 4)]
    assert C.clause_row("1010.1.1 Size of doors", plain)["non_conforming"] == "No"
    reads = [_line(n, "complies", "36 in", "32 in", "≥",
                   f"Level 1 › D{n}: Door clear width: complies (Gordium's reading {n}: confirm)") for n in range(1, 6)]
    said = C.clause_row("1010.1.1 Size of doors", plain + reads)["non_conforming"]
    assert said.startswith("No, as noted (confirm): ") and said.endswith("; and 2 more (each on the Check tab)")


def test_the_ranch_s_plain_passing_clauses_say_no(sill_too_high):
    """The real check: a clause whose every line is a plain pass says "No" (never "as noted" for nothing)."""
    data = C.code_tabs(sill_too_high["view"])
    by_id = {i["id"]: i for i in sill_too_high["view"]["items"]}
    rows = [r for law in data["laws"] for ch in law["chapters"] for r in ch["rows"]
            if {by_id[i]["status"] for i in r["items"]} == {"complies"}]
    assert rows and all(r["non_conforming"] == "No" for r in rows), [r["non_conforming"] for r in rows][:3]


def test_the_same_reading_on_many_parts_is_said_once_and_a_different_one_is_said():
    """Review round 3 (skeptics): the four-unit's 1006.2.1.1 holds one reading on its Level 1 parts and another on
    Level 2's; each is said, once, never cut behind the first three parts."""
    level1 = [_line(n, "complies", reason=f"Level 1 › D{n}: Three exits: complies (Gordium's reading, to confirm: the "
                                          f"stairs run on)") for n in range(1, 5)]
    level2 = [_line(9, "complies", reason="Level 2 › D9: Three exits: complies (Gordium's reading, to confirm: stacked "
                                          "in plan)")]
    said = C.clause_row("1006.2.1.1 Three or more exits", level1 + level2)["non_conforming"]
    assert said == ("No, as noted (confirm): Gordium's reading, to confirm: the stairs run on; Gordium's reading, to "
                    "confirm: stacked in plan")


def test_a_clause_not_applicable_says_each_reason_whole_once():
    """Review round 4, finding 2: no "Not applicable: Not applicable:", the "as stated (…)" ending never cut, and each
    part's different reason said."""
    long = ("Not applicable: occupancy group I-4 or a care facility is not so, as stated " + "x " * 120 +
            "(Gordium: Occupancy group)")
    lines = [_line(1, "not_applicable", reason=f"Level 1 › D1: {long}"),
             _line(2, "not_applicable", reason="Level 1 › D2: Not applicable: no stair here")]
    said = C.clause_row("1010.1.1 Size of doors", lines)["non_conforming"]
    assert said.startswith("Not applicable: occupancy group I-4") and "Not applicable: Not applicable" not in said
    assert said.endswith("(Gordium: Occupancy group); no stair here")


def test_the_summary_names_each_book_by_its_title_never_its_laws_egress_heading():
    """Live eval of four client models, 2026-12-08: the Codes summary headed the Building Code's line, and every one of
    its general lines' Code, "Egress (NY State Building Code 2025)", though the book holds smoke alarms, sprinklers and
    finishes. Each is named by the book's own title (its sources.yaml, read here), as the pane's code menu names it; the
    section's count words are untouched, and a building-wide line's name drops the law's short name."""
    key = "new_york/new_york_state_building"
    title = yaml.safe_load((REPO / "regulations/jurisdictions" / key / "1_source_documents/sources.yaml")
                           .read_text(encoding="utf-8"))["documents"][0]["title"]
    general = {"id": "egress.code_scope", "rule": None, "name": "Egress · Smoke alarms interconnected (907.2.11.5)",
               "status": "needs_review", "reason": "why", "law": "Egress (NY State Building Code 2025)",
               "law_short": "Egress", "law_key": key}
    section = {"key": key, "title": "Egress (NY State Building Code 2025)", "summary": "7 rules need review"}
    view = {"items": [general], "sections": [section], "code_books": [{"key": key, "title": title}]}
    data = C.code_tabs(view)
    assert data["sections"] == [{**section, "title": title}]
    assert data["general"][0]["law"] == title
    assert data["general"][0]["line"] == "Smoke alarms interconnected (907.2.11.5)"
    # an older answer with no code_books: the law's own heading, never a blank
    older = C.code_tabs({k: v for k, v in view.items() if k != "code_books"})
    assert older["sections"][0]["title"] == older["general"][0]["law"] == "Egress (NY State Building Code 2025)"


def test_a_parts_line_keeps_its_parts_name_even_one_named_like_the_law():
    """Review round 1: only a law's own line (no part: no `element`) drops the law's short name; a part's line keeps
    its part's name, even a room named "Egress"."""
    from excel_export import topics
    own = {"name": "Egress · Smoke alarms interconnected", "law_short": "Egress"}
    part = {"name": "Egress · Ceiling height (R305.1)", "law_short": "Egress", "element": "Egress"}
    assert topics.item_name(own) == "Smoke alarms interconnected"
    assert topics.item_name(part) == "Egress · Ceiling height (R305.1)"


@pytest.mark.parametrize("view, item", [
    ({"check_sets": {"sets": 5}, "code_books": 7}, {"check_set": ["x"], "law_key": {"a": 1}}),
    ({"check_sets": [1], "code_books": [{"key": ["k"], "title": "T"}]}, {"check_set": None, "law_key": None}),
])
def test_names_of_an_odd_shape_never_stop_the_report(view, item):
    """Review round 2: a catalog or a key of an odd shape gives no name (the law's own words stand), never a crash."""
    from excel_export import topics
    sets, books = topics.set_names(view), topics.book_titles(view)
    assert sets == {} and books == {}
    assert topics.topic(item, {"x": "X"}, {"k": "K"}) is None
    assert topics.book(item["law_key"], {"k": "K"}, "Egress (law)") == "Egress (law)"


def test_a_pass_under_every_reading_is_a_plain_pass_never_as_noted():
    """GOD-134's round 1: a pass under every reading says its figures after "complies" ("complies under every reading:
    4.0 to 9.8 occupants"); certain under every reading, it is a plain "No", never "as noted (confirm)"."""
    from rule_format import parts
    line = "Level 1 › D1: Door swings (BCNYS 1010.1.2.1): complies" + parts.UNDER_EVERY_READING + "4.0 to 9.8 occupants"
    assert C.clause_row("1010.1.2.1 Direction of swing",
                        [_line(1, "complies", "", "", "", line)])["non_conforming"] == "No"


def test_a_noted_pass_under_every_reading_says_its_note_once():
    """The orchestrator's round 1, F2: a story's pass under every reading with a note after its figures ("…: complies
    under every reading: 12.0 to 30.0 occupants (the dwelling units are counted…)") listed each story's whole line,
    its part named; the note is said once, as for any noted pass."""
    from rule_format import parts
    note = "Gordium's reading, to confirm: the dwelling units are counted from the rooms"
    lines = [_line(n, "complies", "", "", "",
                   f"Level {n} › D{n}: Two exits (BCNYS Table 1006.3.4(1)): complies" + parts.UNDER_EVERY_READING
                   + f"{n}2.0 to {n}9.0 occupants ({note})") for n in (1, 2)]
    assert C.clause_row("1006.3.4 Single exits", lines)["non_conforming"] == f"No, as noted (confirm): {note}"


def test_a_sentence_after_a_passes_figures_is_never_cut_at_its_first_bracket():
    """The orchestrator's round 2, F4: a change of occupancy's "this pass stands" sentence after a pass's figures
    (existing_work.CH10_PASS) was cut at its first "(": the note lost its opening words and its brackets didn't pair.
    The whole sentence is kept, as on main without the figures."""
    from design_checker import existing_work
    from rule_format import parts
    kept = existing_work.CH10_PASS.format(way="to a higher hazard category", before="R-3", after="R-2",
                                          sections="1020.3")
    line = existing_work._with_kept("Level 1 › C1: Corridor capacity (BCNYS 1020.3): complies"
                                    + parts.UNDER_EVERY_READING + "corridor occupant load 0.0 to 21.1", kept)
    said = C.clause_row("1020.3 Corridor capacity", [_line(1, "complies", "", "", "", line)])["non_conforming"]
    assert "A change of occupancy to a higher hazard category (Existing Building Code Table 1011.5" in said, said
    assert said.count("(") == said.count(")"), said
