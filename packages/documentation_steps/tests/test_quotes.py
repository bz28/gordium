"""Every section cited is quoted in the code's own words, under that section's own heading."""
import os
import re
from pathlib import Path

import pytest
from documentation_steps import stage1, tables
from rule_format.rulebook import code_cache

# The code's text is copyrighted and kept outside the repo (regulations/.../new_york_state_building/1_source_documents/
# sources.yaml): chapters 1, 3 and 4 and Section 508 of the 2025 BCNYS as text files (ch1.txt, ch3.txt, ch4.txt, s508.txt)
# in $GORDIUM_DOCS_CODE_BOOK, else <code cache>/documentation_steps_code_book. Without them these tests are skipped.
BOOK = Path(os.environ.get("GORDIUM_DOCS_CODE_BOOK") or code_cache() / "documentation_steps_code_book")
if not (BOOK / "s508.txt").exists():
    pytest.skip(f"the code's text isn't here ({BOOK})", allow_module_level=True)


def plain(s):
    return re.sub(r"[^a-z0-9.]+", "", s.lower().replace("’", "").replace("'", ""))


TEXT = {c: (BOOK / f"ch{c}.txt").read_text(encoding="utf-8", errors="replace") for c in (1, 3, 4)}
TEXT[5] = (BOOK / "s508.txt").read_text(encoding="utf-8", errors="replace")          # Section 508 only


def body(section):
    """The section's words: from its heading to the next section's that isn't inside it."""
    text = TEXT[int(section[0])]
    # joined to one line: page furniture falls inside some lists
    text = re.sub(r"2025 BUILDING CODE OF NEW YORK STATE|OCCUPANCY CLASSIFICATION AND USE|\b102102166\b", " ", text)
    text = re.sub(r"\s+", " ", text)
    start = re.search(rf"(?<![\d.]){re.escape(section)} [A-Z]", text)
    assert start, f"no section {section}"
    end = None
    for m in re.finditer(r"(?<![\d.])(\d{3}(?:\.\d+)+) [A-Z]", text[start.end():]):
        if not m.group(1).startswith(section + "."):
            end = start.end() + m.start()
            break
    return text[start.start():end]


def every_row():
    d = tables._read("decisions")
    yield from d["hazard"] + d["assembly"]
    for t in d["tables"].values():
        yield from t
        yield from (row["instead"] for row in t if "instead" in row)


@pytest.mark.parametrize("section,quote", [(r["section"], r["quote"]) for r in every_row()] + [stage1.PURPOSE, stage1.CLARITY, stage1.EVERY_ROOM])
def test_quoted_word_for_word(section, quote):
    assert plain(quote) in plain(body(section)), f"not in {section}: {quote}"


def test_every_group_is_cited():
    for g, d in tables.groups().items():
        assert f"Group {g}" in body(d["section"]) or g in ("B", "E", "M", "U"), g


def test_load_factors_are_the_codes_second_reading():
    f = tables.load_factors()
    want = {"business": 150, "assembly_unconcentrated": 15, "assembly_concentrated": 7, "assembly_standing": 5, "classroom": 20, "vocational_shop": 50,
            "mercantile": 60, "commercial_kitchen": 200, "exercise_room": 50, "rink_pool": 50, "pool_deck": 15, "stage_platform": 15,
            "accessory_storage_mechanical": 300, "warehouse": 500, "residential": 200, "dormitory": 50, "library_reading_room": 50, "library_stack": 100,
            "locker_room": 50, "industrial": 100, "exhibit_gallery_museum": 30, "day_care": 35, "courtroom": 40, "outpatient": 100, "inpatient_treatment": 240}
    assert {k: f[k]["factor"] for k in want} == want


@pytest.mark.parametrize("key,quote", [(k, q) for k, q in tables._read("heights_areas")["quotes"].items() if k.startswith("508")])
def test_step3_quoted_word_for_word(key, quote):
    section = key.split()[0]
    assert plain(quote) in plain(body(section)), f"not in {section}: {quote}"


def test_table_508_4_is_the_codes():
    """Each row typed (its own cell and those after it) is a run of cells in the code's table, read with its notes'
    letters dropped and cells the page runs together ("NN", "12") parted."""
    text = TEXT[5][TEXT[5].index("TABLE 508.4"):TEXT[5].index("S = Buildings equipped")]
    cells = " ".join(c for c in re.sub(r"(?<=\d)[a-f]\b", "", text).split() if re.fullmatch(r"N|NP|\d|NN|\d\d", c))
    cells = " " + re.sub(r"\bNN\b", "N N", re.sub(r"\b(\d)(\d)\b", r"\1 \2", cells)) + " "
    for row, typed in tables._read("heights_areas")["separation_508_4"]["rows"].items():
        assert f" {typed} " in cells, row
