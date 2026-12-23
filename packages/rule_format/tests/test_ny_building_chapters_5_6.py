"""New York's Building Code Chapters 5 and 6 (general building heights and areas; types of construction), brought in
whole and labeled before their rules (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, part B1): every piece cut,
labeled and read a second time, and nothing that calls them not brought in. Needs no code cache (the quotes and the
second reading are checked word for word by `python -m rule_format` where the cache is)."""

import json
import re

from rule_format.rulebook import REPO, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
SECTIONS = NY / "2_extracted_text/gov.ny.building.2025.sections.jsonl"
LABELS = NY / "3_section_labels/gov.ny.building.2025.yaml"
PLAN = REPO / "docs/decisions/2026-12-15_ny_building_chapters_5_6.md"
SOURCES = NY / "1_source_documents/sources.yaml"
CHAPTERS_5_6 = re.compile(r"(?:Table )?(?:50[1-9]|510|60[1-3])(?:\.\d+)*$")
# the pieces of Chapter 5 that had rules before B1 (508.2, brought in alone on 2026-11-21)
BEFORE = {"508.2", "508.2.1", "508.2.2", "508.2.3", "508.2.4"}


def _pieces():
    return [json.loads(line) for line in SECTIONS.read_text(encoding="utf-8").splitlines()[1:]]


def _rules():
    return load(RULEBOOK)["rules"]


def test_both_chapters_are_brought_in_whole_with_their_tables():
    ids = [p["id"] for p in _pieces() if CHAPTERS_5_6.match(p["id"])]
    for section in [*(str(n) for n in range(501, 511)), "601", "602", "603"]:
        assert section in ids, section                              # each section's heading is a piece
    tables = sorted(i for i in ids if i.startswith("Table "))
    assert tables == sorted(["Table 504.3", "Table 504.4", "Table 506.2", "Table 506.3.3", "Table 506.3.3.1",
                             "Table 508.4", "Table 509.1", "Table 601"])
    title = {p["id"]: p["title"] for p in _pieces()}["Table 601"]   # its number has no dot (icc_sections ICC_TABLE_TITLE)
    assert title == "FIRE-RESISTANCE RATING REQUIREMENTS FOR BUILDING ELEMENTS (HOURS)"


def test_the_plans_counts_are_the_datas():
    """Review round 1 (P3): the plan once said nine tables for its list of eight."""
    plan = PLAN.read_text(encoding="utf-8")
    tables = [p for p in _pieces() if CHAPTERS_5_6.match(p["id"]) and p["id"].startswith("Table ")]
    words = {8: "eight", 9: "nine"}
    assert f"with their {words[len(tables)]} tables" in plan
    sections = [p for p in _pieces() if CHAPTERS_5_6.match(p["id"]) and p["id"] not in BEFORE]
    assert f"{len(sections)} of Chapters 5 and 6" in plan


def test_a_pointer_to_a_law_not_brought_in_is_a_flag_and_a_live_work_units_egress_a_rule():
    """Review round 1 (P2): 508.5.4 (and 508.5.3) were labeled pointers, but they say a live/work unit's egress is
    designed and sized for the function each space serves, not for its Group R-2 (508.5.2): requirements whose
    numbers are Chapter 10's. And a requirement that only points at a law Gordium doesn't bring in (Chapter 11, the
    Mechanical Code) is a person's check, never a reference whose requirement would be read nowhere."""
    labels = load(LABELS)["labels"]
    assert labels["508.5.3"]["label"] == labels["508.5.4"]["label"] == "rule"
    assert labels["508.5.9"]["label"] == labels["508.5.10"]["label"] == "flag"
    # review round 2 (P2): a permission on a condition only a law not brought in states (2303.2, Chapter 15, the
    # Mechanical and Plumbing Codes, 1011.10) is a person's check too, as 602.4.4.2's CLT already was
    for pid in ("602.4.4.1", "602.4.3.4", "603.1.1", "603.1.2", "603.1.3", "508.5.5", "509.2"):
        assert labels[pid]["label"] == "flag", pid
    # review round 3 (P3): a rule partly a person's says which part (labeling guide, rule 2)
    for pid in ("507.8.1.1.1", "507.8.1.1.2"):
        assert "NFPA 30" in labels[pid]["reason"] and "person" in labels[pid]["reason"], pid
    pieces = {p["id"]: p for p in _pieces()}
    brought = {p["id"] for p in _pieces()}
    elsewhere = r"Chapter (?:11|15|29)\b|(?:Mechanical|Plumbing|Fire) Code|Section (?:2303|1011\.10|1607)"
    for pid, lab in labels.items():
        if not CHAPTERS_5_6.match(str(pid)) or lab["label"] != "reference":
            continue
        quote = " ".join(s["quote"] for s in lab["sources"])
        assert not re.search(r"shall (?:be designed|apply|comply|be permitted)[^.]*(?:" + elsewhere + ")", quote), pid
        # a reference's sections are brought in (a pointer to a law not brought in would point nowhere)
        named = re.findall(r"Sections? (\d{3,4}(?:\.\d+)*)", quote)
        assert all(n in brought or any(b.startswith(n + ".") for b in brought) for n in named), (pid, named)
    assert pieces  # the sections file read


def test_no_text_calls_chapter_5_or_6_not_brought_in():
    """Review round 1 (P2): two Chapter 7 notes still said "Chapter 5 and 706.8 aren't brought in" and "aren't
    brought in, nor Table 601" after B1 brought both chapters in. No rule's words (notes, example notes, review
    reasons) and no label reason calls Chapter 5 or 6, or a section or table of theirs, not brought in."""
    named = r"(?:Chapters? [56]\b|Tables? (?:50[4-9]|601)\b|\b(?:50[1-9]|510|60[1-3])(?:\.\d+)*\b)"
    negative = r"(?:isn'?t|aren'?t|not|nor)\b[^.;]{0,20}?brought in|brought in, nor|nor Table"
    def stale(text):
        out = []
        for clause in re.split(r"(?<=[;.])\s", " ".join(str(text).split())):
            if re.search(r"(?:Mechanical|Fire|Plumbing|Residential|Existing Building|Energy) Code", clause):
                continue                         # another book's section number ("its Section 603")
            if re.search(negative, clause) and re.search(named, clause.split("came in")[0]):
                # "1511 isn't brought in (Table 601 came in with Chapter 6, ...)": what came in is said so
                if not re.search(r"(?:came|brought) in with Chapters? [56]|came in on 2026-12-15", clause):
                    out.append(clause)
        return out
    bad = []
    for r in _rules():
        texts = [r.get("notes")] + [e.get("note") for e in r.get("examples") or []] + \
                [w["reason"] for w in r.get("review_when") or []]
        bad += [(r["id"], c) for t in texts if t for c in stale(t)]
    for pid, lab in load(LABELS)["labels"].items():
        bad += [(pid, c) for c in stale(lab.get("reason") or "")]
    assert not bad, bad
    readme = (NY / "README.md").read_text(encoding="utf-8")
    # round 3; 704.9 and 722.7 came in with Chapter 7 part f (2026-12-23), so the README's list no longer names them
    for named_elsewhere in ("NFPA 30", "907.5.2.1", "1705.15", "NFPA 80", "NFPA 70"):
        assert re.search(re.escape(named_elsewhere) + r"(?![\d.])", readme), named_elsewhere     # round 4: whole numbers
    assert stale("Chapter 5 and 706.8 aren't brought in.") and stale("aren't brought in, nor Table 601;")
    assert not stale("1511 isn't brought in (Table 601 came in with Chapter 6, not checked yet).")
    assert not stale("The Mechanical Code isn't brought in (its Section 603).")


def test_no_rule_note_starts_a_sentence_in_lower_case():
    """Review round 1 (P3): "Chapter 7 part c. the Mechanical Code isn't brought in" (and one in 1007.1.1's notes)."""
    bad = []
    for r in _rules():
        t = " ".join(str(r.get("notes", "")).split())
        bad += [(r["id"], m.group(0)) for m in re.finditer(r"[a-z0-9)]\. (?:the|a|an) \w+", t)]
    assert not bad, bad


def test_every_new_piece_is_read_a_second_time_and_its_tables_note_letters_are_put_right():
    tv = load(NY / "text_verification.yaml")["pieces"]
    new = [p["id"] for p in _pieces() if CHAPTERS_5_6.match(p["id"]) and p["id"] not in BEFORE]
    assert all(tv[pid]["second_reading"] == "agrees" for pid in new)
    misread = load(SOURCES)["documents"][0]["brought_in"]["misread"]
    # the raised note letters the text runs into Table 601's, 508.4's, 504.4's and 506.2's cells and row labels
    for line in ("p.154 line 16", "p.154 line 20", "p.154 line 32", "p.148 line 11", "p.148 line 16", "p.139 line 25",
                 "p.142 line 36", "p.156 line 28"):
        assert line in misread, line


def test_an_italic_note_claims_brought_in_only_for_a_definition_that_is():
    """Review round 2 (P2): 507.8.1.1.1's note said FLAMMABLE LIQUID was brought in; it isn't. Each term in capitals
    that a Chapter 5 or 6 italic note calls brought in is a piece of the sections file."""
    brought = {p["id"] for p in _pieces()}
    notes = load(SOURCES)["documents"][0]["brought_in"]["italic_not_defined"]
    checked = 0
    for pid, words in notes.items():
        if not (CHAPTERS_5_6.match(str(pid)) or str(pid) in ("202:closed_system", "202:open_system", "202:live_load",
                                                              "202:wall_load_bearing")):
            continue
        for why in words.values():
            for clause in re.split(r"(?<=[;.])\s", why):
                if "not brought in" in clause:
                    continue
                said = re.findall(r"([A-Z][A-Z/ ,-]{3,}[A-Z])(?: is| are)?(?: its terms?)?,? \((?:p\.\d+, lines? [\d-]+, )?brought in", clause)
                for a, b in re.findall(r"([A-Z][A-Z/ ,-]{3,}[A-Z]) and ([A-Z][A-Z/ ,-]{3,}[A-Z]) are its terms \(brought in", clause):
                    said += [a, b]
                for term in said:
                    slug = "202:" + re.sub(r"[^a-z0-9]+", "_", term.lower()).strip("_")
                    checked += 1
                    assert slug in brought, (pid, term)
    assert checked >= 8
