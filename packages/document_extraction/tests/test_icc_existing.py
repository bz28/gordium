"""The 2025 Existing Building Code of New York State cut as ICC prints it (icc_sections.py, style ebcnys_2025): the
Building Code's print with its own footer, and its definitions under "SECTION 202—GENERAL DEFINITIONS"
(docs/decisions/2026-11-29_ny_existing_building_code.md, part a). Needs no code cache: the committed sections file
is read, and the style's patterns are tested on lines as the book prints them."""

import json

from document_extraction.icc_sections import STYLES
from rule_format.rulebook import REPO

STYLE = STYLES["ebcnys_2025"]
SECTIONS = (REPO / "regulations/jurisdictions/new_york/new_york_state_existing_building/2_extracted_text/"
            "gov.ny.existing.2025.sections.jsonl")


def test_its_footer_is_its_own_on_either_side_of_the_page():
    """p.16 prints the page number after the title, p.17 before it; the Building Code's footer is not this book's."""
    assert STYLE.footer.match("2025 EXISTING BUILDING CODE OF NEW YORK STATE 1")
    assert STYLE.footer.match("2 2025 EXISTING BUILDING CODE OF NEW YORK STATE")
    assert not STYLE.footer.match("2025 BUILDING CODE OF NEW YORK STATE 241")
    assert not STYLES["bcnys_2025"].footer.match("2025 EXISTING BUILDING CODE OF NEW YORK STATE 1")


def test_its_sections_and_parts_are_numbered_without_letters_and_tagged():
    assert STYLE.section.match("SECTION 202—GENERAL DEFINITIONS").groups() == ("202", "GENERAL DEFINITIONS")
    assert STYLE.numbered.match("[NY] 101.2 Scope. The provisions of this code").group(1) == "101.2"
    assert STYLE.numbered.match("[BS] 302.4.1 New structural members").group(1) == "302.4.1"


def test_general_definitions_is_a_section_of_definitions_here_and_nowhere_else():
    """The Existing Building Code titles its Section 202 "GENERAL DEFINITIONS"; the other books' sections of
    definitions keep their titles, and a section titled so in them stays an ordinary section."""
    assert "GENERAL DEFINITIONS" in STYLE.definitions_titles
    assert "GENERAL DEFINITIONS" not in STYLES["bcnys_2025"].definitions_titles
    assert "DEFINITIONS" in STYLES["bcnys_2025"].definitions_titles


def test_the_committed_cut_reads_its_definitions_and_no_running_head():
    """Part a's cut: the Section 202 definitions the brought-in sections use are pieces of their own, and no piece
    holds a page's running head (p.17's "SCOPE AND ADMINISTRATION", once in 101.2.1)."""
    rows = [json.loads(line) for line in SECTIONS.read_text(encoding="utf-8").splitlines()]
    pieces = {p["id"]: p for p in rows[1:]}
    assert not rows[0]["problems"]
    assert {"202:work_area", "202:alteration", "202:change_of_occupancy", "202:addition",
            "202:existing_building"} <= set(pieces)
    assert all(p["kind"] == "definition" for k, p in pieces.items() if k.startswith("202:"))
    assert pieces["101.2.1"]["lines"] == [[16, 46, 55]]
