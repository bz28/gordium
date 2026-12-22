"""Chapters 11 and 12's labels (2025 Building Code of New York State, accessibility and interior environment: their plan
is docs/decisions/2026-12-22_ny_building_chapters_11_12.md): a piece that states a requirement is never labeled
reference, since a reference piece is never listed as "not checked yet"; every number was read a second time; and no
note still says a section of theirs isn't brought in.
"""

import json
import re

import yaml

from rule_format.rulebook import REPO

NY = REPO / "regulations" / "jurisdictions" / "new_york" / "new_york_state_building"
PLAN = REPO / "docs" / "decisions" / "2026-12-22_ny_building_chapters_11_12.md"
LABELS = yaml.safe_load((NY / "3_section_labels" / "gov.ny.building.2025.yaml").read_text(encoding="utf-8"))["labels"]
PIECES = {p["id"]: p for p in map(json.loads, (NY / "2_extracted_text" / "gov.ny.building.2025.sections.jsonl")
                                  .read_text(encoding="utf-8").splitlines()[1:])}
TABLES = {f"Table {t}" for t in ("1105.1.1", "1106.2(1)", "1106.2(2)", "1108.6.1.1", "1109.2.2.1", "1109.2.7.1", "1109.3",
                                 "1110.16.1", "1111.4.9.1", "1202.3")}


def _chapter(pid: str) -> str | None:
    """"11" for 1103.2.2 and Table 1106.2(1), None for a definition."""
    section = pid.removeprefix("Table ").split(".")[0]
    return section[:-2] if section.isdigit() else None


CHAPTERS = [p for p in PIECES if _chapter(p) in ("11", "12")]
DEFINITIONS = [p for p, e in LABELS.items() if p.startswith("202:") and PLAN.name in " ".join(e["notes"].split())]


def _read() -> dict:
    return yaml.safe_load((NY / "text_verification.yaml").read_text(encoding="utf-8"))["pieces"]


def test_the_chapters_are_brought_in_whole_and_every_piece_is_labeled():
    sections = {str(n) for n in (*range(1101, 1113), *range(1201, 1212))}
    assert sections <= set(PIECES)
    assert {p for p in CHAPTERS if p.startswith("Table ")} == TABLES
    assert (len(CHAPTERS), len(DEFINITIONS)) == (339, 28)
    assert [p for p in CHAPTERS if p not in LABELS] == []
    # a section's heading is not for checking; nothing else in the chapters is
    assert {p for p in CHAPTERS if LABELS[p]["label"] == "not_for_checking"} == sections


def test_only_the_scope_sentences_are_reference():
    """Every other section is a requirement or an exemption: a rule or a flag, listed as not checked yet."""
    assert {p for p in CHAPTERS if LABELS[p]["label"] == "reference"} == \
        {"1101.1", "1103.2", "1103.2.1", "1201.1", "1206.1"}


def test_each_chapter_has_its_topic():
    topic = {"11": "accessibility", "12": "interior_environment"}
    assert [p for p in CHAPTERS if LABELS[p]["topic"] != topic[_chapter(p)]] == []


def test_counts_shares_and_dimensions_are_rules_and_every_table_is():
    assert [t for t in TABLES if LABELS[t]["label"] != "rule"] == []
    for pid, words in {"1103.2.2": "300 square feet", "1105.1": "60 percent", "1108.6.2.2.1": "20 percent",
                       "1202.5.1": "4 percent", "1204.2": "8 percent", "1208.1": "7 feet",
                       "1208.2": "7 feet 6 inches"}.items():
        assert LABELS[pid]["label"] == "rule", pid
        assert words in " ".join(LABELS[pid]["reason"].split()), pid


def test_a_reason_keeps_the_law_s_conditions():
    """Review round 1: reasons dropped a condition or an exception, or turned a cap on the requirement into one on the
    design, so a rule drafted from them would be wrong. Each reason keeps these words, and none of the wrong ones."""
    for pid, words, wrong in (
            ("1103.2.2", "raised courtroom stations", None), ("1104.3.1", "permanent partitions", None),
            ("1104.4", "a story with five or fewer occupants and no public use space", None),
            ("1105.1.1", "sum to less than 1", None), ("1106.2", "accessible passenger loading zone", None),
            ("1108.6.2.2.1", "existing structures", None),
            ("1108.6.3.2", "four or more sleeping units", "dwelling or sleeping"),
            ("1108.7.2", "where the unit has them", None), ("1109.2.4", "both 25 percent or less and 300 or fewer seats", None),
            ("1109.2.7", "Appendix Q (not brought in)", None), ("1109.2.9", "same services", None),
            ("1109.3.1", "needing no more than", "never more than"),
            ("1110.16.1", "only one is required", "not more than one where"),
            ("1111.4.9.1", "not designed for embarking", None), ("1112.4", "ticket office", None),
            # review round 2: more of the same
            ("1104.4", "above and below accessible levels", None), ("1104.4", "or other spaces Sections 1108 and 1109", None),
            ("1104.6", "the route may run beside it", None), ("1106.2", "1106.3 to 1106.5", None),
            ("1108.3", "impervious surface", None), ("1108.4", "outside the owner's control", "one by a number"),
            ("1108.6.2.3", "only one bedroom in each unit counts", None), ("1108.7.1.2", "the closest one", None),
            ("1108.7.5", "the closest ones", None), ("1110.2", "a room's only urinal", "one by a count"),
            ("1110.2.1", "only the ones those two uses require count", None), ("1112.1", "assigned to units", None),
            # round 4: an exception stated without its own condition
            ("1111.4.12.2", "only if the course's last hole is the last in the sequence", None),
            ("1110.2.3.3.1", "if one end is within 6 inches of a sidewall", None), ("1104.6", "in sight of", None),
            ("1202.5.1.1", "sunroom with thermal isolation", None), ("1202.5.1.1", "total floor area", None),
            ("1204.2.1", "sunroom with thermal isolation", None), ("1204.2.2", "porch that abuts", None),
            # review round 3
            ("1108.6.2.2", "every bedroom in a monastery or convent counts as a unit in the total", None),
            ("1109.2.9", "routes to the accessible seating", None),
            *((t, "or fraction of it", None) for t in ("Table 1106.2(1)", "Table 1106.2(2)", "Table 1108.6.1.1",
                                                       "Table 1109.2.2.1", "Table 1109.2.7.1", "Table 1111.4.9.1")),
            ("1206.2", "entrance doors excepted", None), ("1210.3.2", "whichever is greater", None)):
        reason = " ".join(LABELS[pid]["reason"].split())
        assert words in reason, pid
        assert wrong is None or wrong not in reason, pid


def test_a_pointer_into_a_book_gordium_does_not_hold_is_a_flag():
    """1102.1 and 1112.2 send to ICC A117.1, 1110.10 to Chapter 30, 1202.6 to other New York codes, 1211.1 to UL 8802:
    a person's check, never a reference whose requirement would be read nowhere."""
    for pid in ("1102.1", "1103.1", "1110.10", "1112.2", "1202.6", "1211.1"):
        assert LABELS[pid]["label"] == "flag", pid


def test_every_number_was_read_twice_and_the_numbers_read_wrongly_are_flagged():
    read = _read()
    ours = {p: read[p] for p in CHAPTERS + DEFINITIONS}
    assert [p for p, e in ours.items() if e["second_reading"] != "agrees"
            or e["numbers"] != e["second_reading_numbers"]] == []
    assert sum(len(e["numbers"]) for e in ours.values()) == 1097
    # both readings go through one number reader, so they agree on its errors; only a flag says so
    for pid in ("1108.7.1.2", "1108.7.5", "1204.2.1", "202:vapor_permeable", "1209.2"):
        assert read[pid]["flags"], pid


def test_the_wrapped_last_row_of_the_accessible_units_table_keeps_its_numbers():
    """Table 1108.6.1.1's last row wraps over two lines: 20 plus 1, 10 plus 1, 30 plus 2 for each 100 over 1,000."""
    assert _read()["Table 1108.6.1.1"]["numbers"][-18:] == [
        "501", "1,000", "2", "1", "3",                                               # 2, 1 and 3 percent of the total
        "20", "1", "100", "10", "1", "100", "30", "2", "100"] + ["1,000"] * 4       # "over 1,000", once a column and the label


def test_a_definition_not_printed_in_italics_says_so():
    """Section 201.1 gives the defined meaning to italic words only (Chapter 3's review round 1)."""
    roman = {"202:assistive_listening_system", "202:climate_zone", "202:dwelling_unit_or_sleeping_unit_multistory",
             "202:roof_ventilation", "202:vapor_retarder_class"}
    assert roman <= set(DEFINITIONS)
    assert {p for p in DEFINITIONS if "roman type" in " ".join(LABELS[p]["notes"].split())} == roman


def test_no_rule_note_still_says_a_section_of_these_chapters_is_not_brought_in():
    """Chapter 10's notes said "Chapter 11 ... aren't brought in" 31 times. Only this book's chapters: the Fire Code's
    1207 is another book's."""
    bad = []
    for path in sorted((NY / "5_building_code_rules").rglob("*.yaml")):
        if "existing" in path.name:
            continue
        for clause in re.split(r"(?<=[.;])\s", re.sub(r"\s+", " ", path.read_text(encoding="utf-8")).replace("''", "'")):
            said = re.search(r"(?:isn't|aren't|not) brought in", clause)
            if said and re.search(r"Chapter 1[12]\b|(?<![\d.])1[12](?:0\d|1[0-2])(?:\.\d+)*(?!\d)", clause[:said.start()]) \
                    and "Fire Code" not in clause and "ICC A117.1 isn't" not in clause:
                bad.append(clause[:200])
    assert bad == []


def test_the_plan_links_only_files_that_exist_and_leaves_the_attic_opening_open():
    text = PLAN.read_text(encoding="utf-8")
    links = [x for x in re.findall(r"\]\(([^)#]+)", text) if not x.startswith("http")]
    assert links and [x for x in links if not (PLAN.parent / x).exists()] == []
    assert "559 mm is 22 inches" in text and "never a pass" in text
    # review round 1: 1104.4 never mentions elevators, and two more sections cap the requirement
    assert "1104.4's stories that need no accessible route" in text and "1109.3.1" in text and "1110.16.1): a longer" in text


def test_the_plan_s_label_counts_are_the_labels():
    text = PLAN.read_text(encoding="utf-8")
    order = ("rule", "flag", "reference", "not_for_checking")
    for row, ids in {"Chapter 11, sections": [p for p in CHAPTERS if _chapter(p) == "11" and p not in TABLES],
                     "Chapter 11, tables": [p for p in TABLES if _chapter(p) == "11"],
                     "Chapter 12, sections": [p for p in CHAPTERS if _chapter(p) == "12" and p not in TABLES],
                     "Chapter 12, table": [p for p in TABLES if _chapter(p) == "12"],
                     "Definitions (Section 202)": DEFINITIONS}.items():
        counts = [sum(LABELS[p]["label"] == x for p in ids) for x in order]
        assert f"| {row} | " + " | ".join(map(str, counts)) + " |" in text, (row, counts)


def test_the_readme_lists_what_these_chapters_cite_that_is_not_brought_in():
    line = next(x for x in (NY / "README.md").read_text(encoding="utf-8").splitlines()
                if x.startswith("- Chapters 11 and 12's (no rule reads them yet):"))
    for cited in ("1202.5.2.1", "907.5.2.3.1", "1612.3", "Chapter 29", "Chapter 30", "Mechanical Code", "Plumbing Code", "Fire Code",
                  "Energy Conservation Construction Code", "ICC A117.1", "Appendix Q", "ASME A18.1", "ASCE 24", "ASHRAE 90.1", "NFPA 70",
                  "TMS 302", "UL 8802"):
        assert cited in line, cited
