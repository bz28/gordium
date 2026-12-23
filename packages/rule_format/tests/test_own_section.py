"""A state law's rule lists its own quote first (rule_format/own_section.py), so the results pane, the By code view,
the check sets and the spreadsheet export, which cite a rule by its first quote, name the rule's own section (the
2026-12-21 correctness audit: "Ramp slope (BCNYS 1012.2)" showed "1012.1 Scope")."""

import pytest

from rule_format.labels import load_pieces
from rule_format.own_section import bare, own_index, title_section
from rule_format.rulebook import load, rulebook_paths, rules_folder, state_folders


@pytest.mark.parametrize("title, want", [
    ("Ramp slope (BCNYS 1012.2)", "1012.2"),
    ("Corridor rating, R (BCNYS Table 1020.2)", "Table 1020.2"),
    ("A story's one exit, S (BCNYS Table 1006.3.4(2))", "Table 1006.3.4(2)"),
    ("Exterior bearing walls' rating by type of construction (BCNYS Table 601)", "Table 601"),
    ("Escape opening into a patio cover: unenclosed (BF103.2)", "BF103.2"),
    ("Existing house, room in an addition: ceiling height (BO106.1, R313.1)", "BO106.1"),
    ("Table 1017.2 note a: sections that change the distance (BCNYS)", "Table 1017.2"),
    ("Three exits from 501-1,000 occupants, four above (BCNYS 1006.2.1.1)", "1006.2.1.1"),
    ("Outside landing drop at required egress door (1 1/2 or 8 1/4 in)", None),   # no section: a count, a fraction
    (None, None),
])
def test_title_section(title, want):
    assert title_section(title) == want


def test_own_index():
    assert own_index("Ramp slope (BCNYS 1012.2)", ["1012.1", "1012.2"]) == 1
    assert own_index("Ramp slope (BCNYS 1012.2)", ["1012.2", "1012.1"]) == 0
    # a cited law's section carries its book's name (design_checker.egress._sections)
    assert own_index("Dead ends (RCNYS R1.1)", ["", "BCNYS R1.1"]) == 1
    # a table's own section is the one it is printed in: its text says what the rows are for
    assert own_index("A story's one exit, S (BCNYS Table 1006.3.4(2))",
                     ["1006.3.3", "Table 1006.3.3", "1006.3.4", "Table 1006.3.4(2)"]) == 2
    assert own_index("Corridor rating, R (BCNYS Table 1020.2)", ["1020.2", "Table 1020.2"]) == 0
    # a sibling's section is never the rule's own (1019.3 is no 1019.1)
    assert own_index("Exit access stairways enclosed (BCNYS 1019.3)", ["1019.1", "1019.2"]) is None
    assert own_index("No section here", ["1019.1"]) is None
    assert bare("BCNYS Table 1020.2") == "Table 1020.2"


def _sections() -> dict:
    """{file: [(page, first, last, section)]} of every state law's sections files."""
    out = {}
    for folder in state_folders():
        for path in sorted((folder / "2_extracted_text").glob("*.sections.jsonl")):
            header, pieces = load_pieces(path)
            out.setdefault(header["file"], [(pg, a, b, pid.partition(":")[0]) for pid, piece in pieces.items()
                                            for pg, a, b in piece["lines"]])
    return out


def test_every_state_rule_lists_its_own_quote_first():
    """Every rule of every state law whose title names a section one of its quotes is in lists that quote first
    (fails on revert: 23 Building Code rules listed a parent's or a sibling's quote first, 1012.2's the 1012.1
    scope sentence)."""
    spans = _sections()

    def section(s):
        lines = s.get("lines") if isinstance(s.get("lines"), list) else []
        return next((pid for pg, a, b, pid in spans.get(s.get("file"), ()) if lines and pg == s.get("page")
                     and a <= lines[0] <= b), "")

    wrong, seen = [], 0
    for folder in state_folders():
        for book in rulebook_paths(rules_folder(folder)):
            for rule in load(book).get("rules") or []:
                sources = [s for s in rule.get("sources") or [] if isinstance(s, dict)]
                k = own_index(rule.get("title"), [section(s) for s in sources])
                seen += k is not None
                if k:
                    wrong.append(f"{rule['id']}: its own quote is number {k + 1}")
    assert seen > 1000                       # the scan reached the rulebooks (the Building Code alone has over 1,000)
    assert not wrong, wrong
