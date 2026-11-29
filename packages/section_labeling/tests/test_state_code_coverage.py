"""The coverage of a book only partly brought in (New York's Residential Code, kept outside the repo): every line of
the pages read is a piece, furniture, or a named part not brought in; and without the book (CI) the report is still
checked, from the sections file's line counts."""

from section_labeling import coverage
from section_labeling.__main__ import extracted_rows, read_labels
from rule_format.labels import load_pieces
from rule_format.rulebook import CODE_CACHE_ENV, REPO

NY = REPO / "regulations/jurisdictions/new_york/new_york_state"
BOOK = "gov.ny.residential.2025.pdf"
CUT = NY / "2_extracted_text/gov.ny.residential.2025.sections.jsonl"


def _rows(pages):
    return [{"file": "b.pdf"}, *({"page": p, "line": n, "text": ""} for p, count in pages.items()
                                for n in range(1, count + 1))]


def test_a_line_of_a_part_not_brought_in_is_accounted_for_only_when_named():
    header = {"file": "b.pdf", "furniture": [[1, 1]], "problems": [], "line_counts": {"1": 4},
              "outside": [[1, 4, 4, "R317"]]}
    pieces = {"R318": {"id": "R318", "title": "MEANS OF EGRESS", "lines": [[1, 2, 3]]}}
    assert coverage.line_problems(_rows({1: 4}), header, pieces) == []
    header["outside"] = []
    assert coverage.line_problems(_rows({1: 4}), header, pieces) == ["p.1 line 4: in no piece"]


def test_without_the_book_the_report_is_rebuilt_from_line_counts_and_matches_the_committed_one(monkeypatch, tmp_path):
    monkeypatch.setenv(CODE_CACHE_ENV, str(tmp_path / "no_cache"))
    rows = extracted_rows(NY, BOOK)
    assert rows[0].get("no_text") is True and all(r["text"] == "" for r in rows[1:])
    header, pieces = load_pieces(CUT)
    assert len(rows) - 1 == sum(header["line_counts"].values())
    report = coverage.report(rows, header, pieces, read_labels(NY, BOOK), **coverage.law_counts(NY, BOOK))
    assert "problems cutting the book:** 0 ✓" in report and "unlabeled 0" in report
    assert "- **Rules in the rulebook**" in report and "- **Read a second time**" in report     # its counts too
    assert report == (NY / "6_coverage_report/gov.ny.residential.2025.md").read_text(encoding="utf-8")


def test_the_model_codes_requirement_verbs_put_a_reference_on_the_review_list():
    # review round 5: ICC books require with "shall comply", "shall be provided", "shall meet" (R319.7, R318.7.10)
    piece = {"id": "R319.7", "title": "Alterations", "lines": [[1, 1, 3]]}
    for text, word in (("Alterations of existing basements shall comply with Appendix BO.", "shall comply"),
                       ("Stairways shall be provided with illumination.", "shall be provided"),
                       ("Stair treads and risers shall meet the requirements of this section.", "shall meet"),
                       ("Doors shall be permitted to swing over stairs.", "shall be permitted")):
        rows = [{"file": "b.pdf"}, {"page": 1, "line": 1, "text": text}]
        assert coverage.requirement_words(rows, piece) == [word]


def test_a_rule_named_by_its_book_counts_for_its_section_never_for_a_table_it_quotes():
    """Maine's state folder holds two books, so its rules are named by book first (general.ibc_1016_1_...): the book
    word is no part of a piece number. A rule written for a section never counts for a table it quotes (review round
    1: the occupant-load rules quote Table 7.3.1.2's day-care row only, and the table read as checked); a table
    counts only by a rule named for it."""
    pieces = {"1016.1": {"id": "1016.1", "title": "Travel distance limitations", "lines": [[1, 1, 5]]},
              "Table 1016.1": {"id": "Table 1016.1", "title": "TABLE 1016.1", "kind": "table", "lines": [[1, 6, 9]]},
              "1014.3": {"id": "1014.3", "title": "Common path", "lines": [[1, 10, 12]]},
              "Table 1015.1": {"id": "Table 1015.1", "title": "TABLE 1015.1", "kind": "table", "lines": [[1, 13, 14]]}}
    labels = {pid: {"label": "rule"} for pid in pieces}
    src = lambda a, b: {"file": "b.pdf", "page": 1, "lines": [a, b]}
    rules = [{"id": "general.ibc_1016_1_travel", "sources": [src(1, 2), src(7, 7), src(10, 10)]},
             {"id": "general.nfpa_1014_3_common_path", "sources": [src(6, 6)]}]       # names 1014.3, quotes only a table
    got = coverage.rules_for_pieces("b.pdf", pieces, labels, rules)
    assert got == {"1016.1": ["general.ibc_1016_1_travel"], "Table 1016.1": [], "1014.3": [], "Table 1015.1": []}
    rules.append({"id": "general.ibc_table_1016_1_other_rows", "sources": [src(6, 6)]})
    assert coverage.rules_for_pieces("b.pdf", pieces, labels, rules)["Table 1016.1"] == \
        ["general.ibc_table_1016_1_other_rows"]
    # New York's names (r318_...) carry no book word and are read as before
    assert coverage.rules_for_pieces("b.pdf", {"R318.2": {"id": "R318.2", "title": "x", "lines": [[1, 1, 1]]}},
                                     {"R318.2": {"label": "rule"}}, [{"id": "general.r318_2_door",
                                                                     "sources": [src(1, 1)]}]) == \
        {"R318.2": ["general.r318_2_door"]}


def test_the_report_counts_each_books_own_second_reading_and_never_says_agree_unread():
    """Review round 1 of the counts PR: a law with one second-reading file per book (Maine's) has each book's own
    counted (rulebook.verification_files, the validator's list); a book never read a second time (not_verified) says
    so and never "agree"; and a piece with no second reading recorded is never counted as agreeing."""
    maine = REPO / "regulations/jurisdictions/maine/maine_state"
    nfpa = coverage.law_counts(maine, "gov.law.nfpa.101.2012.pdf")
    line = coverage.counted(None, None, nfpa["verification"])[0]
    assert line.startswith("- **Read a second time** (`text_verification.gov.law.nfpa.101.2012.yaml`): 143 pieces")
    assert "all agree but 2" in line
    ibc = coverage.counted(None, None, coverage.law_counts(maine, "icc.ibc.2009.pdf")["verification"])[0]
    assert ibc.startswith("- **Not read a second time**") and "agree" not in ibc
    some = {"document": "x.pdf", "pieces": {"1": {"numbers": ["1"], "second_reading": "agrees"},
                                            "2": {"numbers": ["2"], "second_reading": "differs"},
                                            "3": {"numbers": ["3"]}}}
    said = coverage.counted(None, None, some)[0]
    assert "all agree" not in said and "1 agree, 1 differ" in said and "1 with no second reading recorded: 3" in said
    assert coverage.law_counts(REPO / "regulations/jurisdictions/new_york/ithaca_city", "x.pdf") == {}   # a place
    # review round 2 (P3): a rulebook quoting two books says each book's own share, so the IBC's report (every IBC
    # requirement a flag) never reads as holding NFPA 101's rules
    rules = coverage.law_counts(maine, "icc.ibc.2009.pdf")
    ibc_line = coverage.counted(rules["rulebook"], rules["rules"], None, "icc.ibc.2009.pdf")[0]
    nfpa_line = coverage.counted(rules["rulebook"], rules["rules"], None, "gov.law.nfpa.101.2012.pdf")[0]
    assert "; quoting icc.ibc.2009.pdf: 0 rules and " in ibc_line
    assert "; quoting gov.law.nfpa.101.2012.pdf: 18 rules and " in nfpa_line
    ny = coverage.law_counts(REPO / "regulations/jurisdictions/new_york/new_york_state_building", "gov.ny.building.2025.pdf")
    assert "quoting" not in coverage.counted(ny["rulebook"], ny["rules"], None, "gov.ny.building.2025.pdf")[0]
