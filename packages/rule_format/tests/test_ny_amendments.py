"""New York's own amendments to its Building Code and Existing Building Code (19 NYCRR §1221.2(e) and §1227.2(e), DOS's
rule text of the Amended Notice of Adoption, read 2026-12-17: each book's sources.yaml `notes`). They change only parts
no rule brings in: the Building Code's Figure 1608.2(5) (ground snow loads, Chapter 16) and Chapter 35's referenced
standards; the Existing Building Code's Chapter 16 referenced standards (ICC A117.1, ACI 562). A rule whose quote
reaches one of those parts must say so in its notes, so a person checking it reads the book as amended, not as printed."""

import re

import pytest

from rule_format.rulebook import REPO, load, rulebook_paths, rules_folder

NY = REPO / "regulations/jurisdictions/new_york"
BC, EBC = "gov.ny.building.2025.pdf", "gov.ny.existing.2025.pdf"
FOLDERS = [NY / "new_york_state", NY / "new_york_state_building", NY / "new_york_state_existing_building"]

# The Building Code's Chapter 35 entries §1221.2(e)(2) amends, by the names a quote would use (review round 1: matching
# "Chapter 35" alone let a quote naming a standard through). Entry (x), the Energy Code, is left out: a quote naming
# that code (the Existing Building Code's 302.2) points to the code itself, not to the Building Code's Chapter 35 entry.
BC_STANDARDS = (r"ACI 318|AISI S230|ALI ALCTV|APA PDS Supplement [24]|A17\.7|15 USC 8003|49 CFR Parts? 100|FEMA[- ]TB[- ]11"
                r"|NFPA 655|MH16\.3|TMS 216|AITC 200|ASHRAE 90\.1")


def _building_code(file, q):
    """Does the quote speak of the Building Code: quoted from it, or naming it (the Existing Building Code's 1006.2)."""
    return file == BC or "Building Code of New York State" in q or "of the Building Code" in q


# (the subdivision a rule must name, does a quote from this book reach what it amends). The Residential Code has its own
# Chapter 35 (not amended), so the Building Code's chapters count only where the quote speaks of the Building Code.
REACHES = [
    ("1221.2(e)", lambda file, q: _building_code(file, q) and bool(
        re.search(rf"\b1608\b|\bChapter 35\b|\bChapter 16 of the Building Code\b|\b(?:{BC_STANDARDS})", q)
        or (file == BC and re.search(r"\bChapter 16\b", q)))),
    ("1227.2(e)", lambda file, q: file == EBC and bool(re.search(r"\bICC A117\.1\b|\bACI 562\b"
                                                                 r"|\bChapter 16\b(?! of the Building Code)", q))),
]


def unnoted(rules: list[dict]) -> list[tuple[str, str]]:
    """(rule id, subdivision) for each rule whose quote reaches a part New York amends but whose notes don't name it."""
    out = []
    for r in rules:
        quotes = [(s.get("file"), " ".join(str(s.get("quote") or "").split())) for s in r.get("sources") or []]
        out += [(r["id"], sub) for sub, reaches in REACHES
                if any(reaches(f, q) for f, q in quotes) and sub not in str(r.get("notes") or "")]
    return out


def _rule(file, quote, notes=""):
    return {"id": "x", "sources": [{"file": file, "quote": quote}], "notes": notes}


@pytest.mark.parametrize("file,quote,sub", [
    (EBC, "shall satisfy the requirements of Sections 1608 and 1609 of the Building Code of New York State", "1221.2(e)"),
    (BC, "the ground snow load shown in Figure 1608.2(5)", "1221.2(e)"),
    (BC, "standards specified in Table 2506.2, Table 2507.2 and Chapter 35.", "1221.2(e)"),
    (BC, "The magnitudes of the loads specified in Chapter 16", "1221.2(e)"),
    (EBC, "as required by Chapter 16 of the Building Code of New York State", "1221.2(e)"),
    (EBC, "shall comply with ICC A117.1", "1227.2(e)"),
    (EBC, "in accordance with ACI 562", "1227.2(e)"),
    (EBC, "the standards listed in Chapter 16", "1227.2(e)"),
    (BC, "designed in accordance with ACI 318", "1221.2(e)"),
    (BC, "comply with NFPA 655", "1221.2(e)"),
    (BC, "Group R-3 buildings that meet the requirements of FEMA TB 11.", "1221.2(e)"),   # 1805.1.2.1's spelling
    (EBC, "Sections 1607 and 1608 of the Building Code of New York State", "1221.2(e)"),
])
def test_a_quote_reaching_an_amended_part_needs_the_amendment_in_its_notes(file, quote, sub):
    assert unnoted([_rule(file, quote)]) == [("x", sub)]
    assert unnoted([_rule(file, quote, f"amended by 19 NYCRR §{sub}")]) == []


@pytest.mark.parametrize("file,quote", [
    (BC, "comply with ICC A117.1"),            # §1221.2(e) leaves the Building Code's ICC A117.1 entry as printed
    (BC, "Section 1607.9"),
    (EBC, "Section 304.3.1 of this code"),
    ("gov.ny.residential.2025.pdf", "as specified in Chapter 35"),   # the house code's own Chapter 35, not amended
    (EBC, "comply with ACI 318"),              # §1227.2(e) amends only the Existing Building Code's A117.1 and ACI 562
])
def test_a_quote_reaching_nothing_amended_needs_no_note(file, quote):
    assert unnoted([_rule(file, quote)]) == []


def test_every_new_york_rule_reaching_an_amended_part_names_the_amendment():
    # 2026-12-17: the Existing Building Code's 1006.2 and 1006.4 send their reader to the Building Code's Section 1608,
    # whose Figure 1608.2(5) §1221.2(e)(1) amends
    rules = [r for f in FOLDERS for book in rulebook_paths(rules_folder(f)) for r in load(book).get("rules") or []]
    assert rules
    assert unnoted(rules) == []
