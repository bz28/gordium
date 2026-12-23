"""Chapter 3's labels (2025 Building Code of New York State, occupancy classification and use: its plan is
docs/decisions/2026-12-22_ny_building_chapter_3.md): a piece that states a requirement is never labeled reference,
since a reference piece is never listed as "not checked yet"; and the raised note letters of Section 307's tables
never run into their numbers.
"""

import json
import re

import yaml

from rule_format.rulebook import REPO

NY = REPO / "regulations" / "jurisdictions" / "new_york" / "new_york_state_building"
LABELS = yaml.safe_load((NY / "3_section_labels" / "gov.ny.building.2025.yaml").read_text(encoding="utf-8"))["labels"]
PIECES = {p["id"]: p for p in map(json.loads, (NY / "2_extracted_text" / "gov.ny.building.2025.sections.jsonl")
                                  .read_text(encoding="utf-8").splitlines()[1:])}
CHECKED = {"rule", "flag"}


def _chapter_3(pid: str) -> bool:
    section = pid.removeprefix("Table ").split(".")[0]
    return section.isdigit() and len(section) == 3 and section[0] == "3"


def test_the_chapter_is_brought_in_whole_and_every_piece_is_labeled():
    sections = {str(n) for n in range(301, 313)}
    assert sections <= set(PIECES)
    assert {"Table 307.1(1)", "Table 307.1(2)", "Table 307.1.1"} <= set(PIECES)
    chapter = [p for p in PIECES if _chapter_3(p)]
    assert len(chapter) == 100                     # 95 brought in on 2026-12-22, and 308.5 to 308.5.4 before
    assert [p for p in chapter if p not in LABELS] == []
    # a section's heading is not for checking; nothing else in the chapter is
    assert {p for p in chapter if LABELS[p]["label"] == "not_for_checking"} == sections


def test_only_the_scope_and_the_pointer_to_subordinate_uses_are_reference():
    """Every other section classifies a building or sends it to a section it must comply with: a person's check
    (flag) or a threshold code can check (rule), listed as not checked yet until it has a rule."""
    reference = {p for p in PIECES if _chapter_3(p) and LABELS[p]["label"] == "reference"}
    assert reference == {"301.1", "302.2"}


def test_the_thresholds_code_can_check_are_rules():
    for pid, words in {"303.1.1": "less than 50 persons", "303.1.2": "less than 50 persons",
                       "303.1.4": "less than 100", "305.1.1": "less than 100"}.items():
        assert LABELS[pid]["label"] == "rule", pid
        assert words in LABELS[pid]["reason"], pid
    assert LABELS["Table 307.1(1)"]["label"] == "rule" and LABELS["Table 307.1(2)"]["label"] == "rule"


def test_a_definition_that_also_limits_is_a_flag():
    """HIGHER EDUCATION LABORATORY's definition also says what its chemicals may be used for ("shall be limited
    to"): a requirement, so never a reference."""
    label = LABELS["202:higher_education_laboratory"]
    assert label["label"] in CHECKED
    assert "shall be limited to" in label["sources"][0]["quote"]


def test_a_section_that_sends_a_use_to_another_section_is_checked():
    """"shall comply with Section 412.2" is a requirement even in a one-line section."""
    for pid in ("303.1.5", "304.2", "304.3", "304.4", "305.3", "306.2.1", "309.3", "311.2.1", "311.2.2", "311.3.1",
                "312.2", "312.3"):
        assert LABELS[pid]["label"] in CHECKED, pid


def test_the_hazard_tables_keep_every_number_a_note_letter_or_a_ring_ran_into():
    """Tables 307.1(1) and 307.1(2) print a raised footnote letter after many numbers; the plain text ran them
    together ("120d"), which hides the number. Table 307.1.1 prints two flash points' degree sign as a letter-like
    ring ("140ºF"), which hid them too (found by the second reading). sources.yaml brought_in.misread puts each right
    by line, so both readings hold the numbers (the book's text itself is kept outside the repo)."""
    sources = yaml.safe_load((NY / "1_source_documents" / "sources.yaml").read_text(encoding="utf-8"))
    misread = next(d for d in sources["documents"] if d["file"] == "gov.ny.building.2025.pdf")["brought_in"]["misread"]
    fixes = [e for line, entries in misread.items() if line.split()[0] in {"p.73", "p.74", "p.75"} for e in entries]
    assert len(fixes) == 40 and all(e["printed"].count("[fn") > e["ocr"].count("[fn") for e in fixes)
    assert [e["printed"] for line in ("p.76 line 14", "p.76 line 20") for e in misread[line]] == ["140°F", "200°F"]
    read = yaml.safe_load((NY / "text_verification.yaml").read_text(encoding="utf-8"))["pieces"]
    for pid, numbers in {"Table 307.1(1)": ["120", "330", "13,200", "3,300"], "Table 307.1(2)": ["810", "150", "20"],
                         "Table 307.1.1": ["140", "200"]}.items():
        assert read[pid]["second_reading"] == "agrees", pid
        assert read[pid]["numbers"] == read[pid]["second_reading_numbers"], pid
        assert [n for n in numbers if n not in read[pid]["numbers"]] == [], pid
    assert (len(read["Table 307.1(1)"]["numbers"]), len(read["Table 307.1(2)"]["numbers"]),
            len(read["Table 307.1.1"]["numbers"])) == (206, 43, 19)


def test_a_definition_printed_only_in_roman_type_says_so():
    """Section 201.1 gives the defined meaning to italic words only, so a term no brought-in piece prints in italics
    is not "by the book's italics" (review round 1): its label's note says roman type."""
    used = {u.removeprefix("202:") for p in PIECES.values() for u in p.get("uses") or []}
    new = {pid for pid, e in LABELS.items() if pid.startswith("202:")
           and "2026-12-22_ny_building_chapter_3.md" in " ".join(e["notes"].split())}
    # 307.4 and 307.5 print "flammable or combustible liquids" in italics: the italics reader matches no shared phrase,
    # so FLAMMABLE LIQUID is in no `uses` though the book prints it in italics (review round 2)
    shared = "202:flammable_liquid"
    assert shared in new and "print in italics inside a shared phrase" in LABELS[shared]["notes"]
    roman = {pid for pid in new - {shared} if pid.removeprefix("202:") not in used}
    assert (len(new), len(roman)) == (30, 8)
    for pid in new - {shared}:
        assert ("roman type" in LABELS[pid]["notes"]) == (pid in roman), pid
        assert ("by the book's italics" in LABELS[pid]["notes"]) == (pid not in roman), pid


def test_words_read_as_numbers_are_flagged():
    """The number reader takes "by 10 in accordance with" as 10 inches and "living quarters" as a fraction; both
    readings go through it, so they agree on the error, and only a flag says so (review round 1)."""
    read = yaml.safe_load((NY / "text_verification.yaml").read_text(encoding="utf-8"))["pieces"]
    for pid, wrong in {"Table 307.1(1)": "10 inch", "Table 307.1(2)": "10 inch", "310.3": "quarters",
                       "310.4": "quarters"}.items():
        assert wrong in read[pid]["numbers"], pid
        assert any(f"'{wrong}' is no" in " ".join(flag.split()) for flag in read[pid]["flags"]), pid


def test_the_plan_links_only_files_that_exist_and_leaves_accumulatively_open():
    """Review round 1: the plan linked a file on an unmerged branch, and stated how the two increases combine
    ("shall be applied accumulatively") as fact, with no source."""
    plan = REPO / "docs" / "decisions" / "2026-12-22_ny_building_chapter_3.md"
    text = plan.read_text(encoding="utf-8")
    links = [x for x in re.findall(r"\]\(([^)#]+)", text) if not x.startswith("http")]
    assert links and [x for x in links if not (plan.parent / x).exists()] == []
    assert '"shall be applied accumulatively"' in text and "not settled here" in text and "multiply" not in text
    assert "space_occupant_load" in text and "None exists yet" not in text
    assert "part of 1 of its 16 pages" in text


def test_the_readme_lists_the_sections_chapter_3_cites_that_are_not_brought_in():
    """Review round 2: the README's Chapter 3 line named the Fire Code where 309.2 cites Table 414.2.5.1 and 311.1.2
    cites Section 413, and left out most of 412.4 (a residential aircraft hangar's height and area limits)."""
    readme = (NY / "README.md").read_text(encoding="utf-8")
    line = next(x for x in readme.splitlines() if x.startswith("- Chapter 3's (no rule reads them yet):"))
    for cited in ("406.3", "406.6", "406.7", "406.8", "411's other parts", "412.3", "412.4.3 to 412.4.5",
                  "413 (combustible storage: 311.1.2)", "Table 414.2.5.1", "309.2", "416", "423.5", "430", "P2904"):
        assert cited in line, cited
