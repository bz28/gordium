"""The codes in force at a place's addresses (codes_in_force.py: the Revit Setup form's Codes view, GOD-6): every book
New York's law lists, in the law's order, each Gordium has marked as checked in part and every other one named as not
checked yet; never a law the place inherits left off the list; the options command adds them only when asked."""
import io
import json

import pytest

from design_checker import code_books, codes_in_force
from design_checker.__main__ import serve
from rule_format.place import place
from rule_format.rulebook import REPO, STATE_SETTINGS, load

ITHACA = "regulations/jurisdictions/new_york/ithaca_city"
NY = REPO / "regulations/jurisdictions/new_york/new_york_state"

# 19 NYCRR 1219.2(a)(1)-(8): each 2025 book and the Part that incorporates it (https://dos.ny.gov/19-nycrr-part-1219,
# read 2026-12-01), and the Energy Code, Part 1240; typed here from the law, never from the data file
LAW = {
    "2025 Residential Code of New York State (RCNYS)": "19 NYCRR Part 1220",
    "2025 Building Code of New York State (BCNYS)": "19 NYCRR Part 1221",
    "2025 Plumbing Code of New York State (PCNYS)": "19 NYCRR Part 1222",
    "2025 Mechanical Code of New York State (MCNYS)": "19 NYCRR Part 1223",
    "2025 Fuel Gas Code of New York State (FGCNYS)": "19 NYCRR Part 1224",
    "2025 Fire Code of New York State (FCNYS)": "19 NYCRR Part 1225",
    "2025 Property Maintenance Code of New York State (PMCNYS)": "19 NYCRR Part 1226",
    "2025 Existing Building Code of New York State (EBCNYS)": "19 NYCRR Part 1227",
    "Energy Conservation Construction Code of New York State": "19 NYCRR Part 1240",
}


def test_every_book_of_the_law_is_listed_once_with_its_part_in_the_order_of_the_parts():
    books = [c for c in codes_in_force.codes(ITHACA) if c["part"] is not None]
    assert {c["title"]: c["part"] for c in books} == LAW and len(books) == len(LAW)
    parts = [int(c["part"].rsplit(" ", 1)[1]) for c in books]
    assert parts == sorted(parts) == [1220, 1221, 1222, 1223, 1224, 1225, 1226, 1227, 1240]    # 1219.1's order


def test_ithaca_zoning_first_then_the_books_gordium_has_in_part_and_the_rest_not_yet():
    got = codes_in_force.codes(ITHACA)
    # the zoning is checked in part (the rules of the lot's district and its charts), never said as checked whole
    assert got[0]["title"] == "City of Ithaca Code, Chapter 325 Zoning" and got[0]["gordium"] == "checks_part"
    assert got[0]["covers"].startswith("Every lot in City of Ithaca:")
    assert all(c["gordium"] != "checks" for c in got)
    assert got[0]["by"] == "City of Ithaca" and got[0]["url"].startswith("https://")
    status = {c["title"]: c["gordium"] for c in got}
    assert {t for t, s in status.items() if s == "checks_part"} == {
        "City of Ithaca Code, Chapter 325 Zoning", "2025 Residential Code of New York State (RCNYS)", "2025 Building Code of New York State (BCNYS)",
        "2025 Existing Building Code of New York State (EBCNYS)"}
    assert all(s in codes_in_force.STATUSES for s in status.values())
    # what Gordium checks of each is its law's own results title, the words its results are headed with
    rcnys = next(c for c in got if c["title"].startswith("2025 Residential"))
    assert rcnys["checks"] == load(NY / STATE_SETTINGS)["results_title"] == "Egress (NY State Residential Code 2025)"
    assert all(c["checks"] is None and c["url"] is None for c in got if c["gordium"] == "not_yet")
    assert all(c["covers"].strip() for c in got)


def test_a_book_is_checked_exactly_when_the_place_inherits_its_folder():
    inherited = {f"{f.parent.name}/{f.name}" for f in place(ITHACA).inherits}
    books = codes_in_force.books(NY)
    assert {b["folder"] for b in books if "folder" in b} == inherited
    for b, c in zip(books, [c for c in codes_in_force.codes(ITHACA) if c["part"]]):
        assert c["title"] == b["title"] and (c["gordium"] == "checks_part") == ("folder" in b)


def test_a_law_the_place_inherits_that_the_list_doesnt_name_is_a_problem_never_left_out(monkeypatch):
    real = codes_in_force.books
    monkeypatch.setattr(codes_in_force, "books",
                        lambda f: [b for b in real(f) if b.get("folder") != "new_york/new_york_state_existing_building"])
    with pytest.raises(codes_in_force.CodesProblem, match="new_york_state_existing_building"):
        codes_in_force.codes(ITHACA)
    # the options command still gives the districts, and says why it has no list
    answer = codes_in_force.codes_answer(ITHACA)
    assert answer["codes"] is None and "new_york_state_existing_building" in answer["codes_problem"]


@pytest.mark.parametrize("bad", [{"books": []}, {"books": [{"title": "X", "part": "Y"}]},
                                 {"books": [{"title": "X", "part": "Y", "covers": "Z", "extra": 1}]},
                                 {"books": [{"title": "X", "part": "Y", "covers": "Z"}] * 2}])
def test_a_list_that_isnt_whole_is_refused(tmp_path, bad):
    (tmp_path / codes_in_force.FILE).write_text(json.dumps(bad), encoding="utf-8")
    with pytest.raises(codes_in_force.CodesProblem):
        codes_in_force.books(tmp_path)


def test_options_adds_the_codes_only_when_asked():
    """The Rhino plugin's options (no "codes") is answered exactly as before (its recorded sessions replay the same);
    the Revit form's (with "codes": true) carries them, and which lot facts each book reads (GOD-109's facts_read: the
    form's step 4 asks only those), nothing else."""
    lines = [json.dumps({"id": 1, "cmd": "options", "jurisdiction": ITHACA}),
             json.dumps({"id": 2, "cmd": "options", "jurisdiction": ITHACA, "codes": True})]
    out = io.StringIO()
    serve(io.StringIO("\n".join(lines) + "\n"), out)
    plain, asked = [json.loads(line) for line in out.getvalue().splitlines()]
    assert plain["ok"] and asked["ok"]
    assert not {"codes", "codes_problem", "facts_read"} & set(plain["result"])
    assert asked["result"]["codes"] == codes_in_force.codes(ITHACA)
    assert asked["result"]["facts_read"] == code_books.facts_read(ITHACA)
    assert {k: v for k, v in asked["result"].items() if k not in ("codes", "facts_read")} == plain["result"]


def test_each_book_gordium_checks_says_its_edition_and_why_it_is_in_force_from_its_source():
    """The Setup form's "Code that governs" says the edition and its basis from the data, never words of its own (Ben,
    2026-12-06): each book Gordium checks carries its source's edition and in-force line; a book it doesn't check carries
    neither. Expected values typed from the law (19 NYCRR 1220.2 and 1221.1 as amended, DOS notice of 2025-12-02: the
    2025 books in force since 2025-12-31), never read from the data file."""
    got = {c["title"]: c for c in codes_in_force.codes(ITHACA)}
    for title in ("2025 Residential Code of New York State (RCNYS)", "2025 Building Code of New York State (BCNYS)",
                  "2025 Existing Building Code of New York State (EBCNYS)"):
        assert got[title]["edition"] == "2025", title
        assert "2025-12-31" in got[title]["in_force"], title
        assert "\n" not in got[title]["in_force"] and "  " not in got[title]["in_force"]
    assert "19 NYCRR §1220.2" in got["2025 Residential Code of New York State (RCNYS)"]["in_force"]
    assert all(c["edition"] is None and c["in_force"] is None for c in got.values() if c["gordium"] == "not_yet")


def test_a_source_with_no_edition_or_in_force_gives_none_never_words_of_its_own():
    assert codes_in_force._edition({}) == (None, None)
    assert codes_in_force._edition({"edition": 2009, "in_force": "  In force\n  since then.  "}) == ("2009", "In force since then.")
    assert codes_in_force._edition({"edition": "2012", "in_force": "   "}) == ("2012", None)


def test_each_book_gordium_checks_says_which_buildings_a_check_runs_it_for_in_its_laws_own_words():
    """GOD-21's code books screen ticks each book from the building's facts: the words it reads are each law's own
    state.yaml `scope` and `runs_for`, the very words the check reads (code_scope.decide, existing_work.runs), never a
    list kept beside them."""
    got = codes_in_force.codes(ITHACA)
    for c in got:
        if c["key"] in (None, "zoning"):
            assert c["scope"] is None and c["runs_for"] is None, c["title"]
            continue
        settings = load(REPO / "regulations/jurisdictions" / c["key"] / STATE_SETTINGS)
        assert c["scope"] == settings.get("scope") and c["runs_for"] == settings.get("runs_for"), c["title"]
    by = {c["title"]: (c["scope"], c["runs_for"]) for c in got if c["key"] not in (None, "zoning")}
    # typed from the law (RCNYS R101.2, BCNYS 101.2, EBCNYS 101.2): the two codes that split buildings, and the book of
    # work on an existing building
    assert by == {"2025 Residential Code of New York State (RCNYS)": ("residential_code", None),
                  "2025 Building Code of New York State (BCNYS)": ("building_code", None),
                  "2025 Existing Building Code of New York State (EBCNYS)": (None, "existing_building_work")}
