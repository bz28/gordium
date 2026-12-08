"""The address decides the codes (Ben's adjustment 6) and the check runs the code books chosen in Setup (Linear GOD-7):
design_checker/code_books.py, the checker's state-law-only path (check._check_state_law) and the worker's options by
address. Evals on the real permit models (test_data/permit_models: Buffalo, New York, recorded in Revit), worked from the
law and the settings, never from Gordium's output:

- Buffalo is in New York State and in no place Gordium has a zoning rulebook for, so a check of it runs the State's
  building codes alone: no district is needed, nothing of the City of Ithaca's zoning is checked or named, and zoning is
  one "not checked" line, never a pass (principle 4) and never a needs-review row per zoning rule.
- The egress answer doesn't depend on zoning: every egress line of the stand-in check (an Ithaca district given only so
  Gordium would check) is the same line, word for word, in the address's check.
- A book left out in Setup is never run: no line of its rules, one line saying it wasn't checked, and the design is
  never said to comply."""

import json

import pytest

from design_checker.__main__ import answer
from design_checker.check import check_description
from design_checker import code_books, present
from rule_format import check_sets
from rule_format.rulebook import REPO

MODELS = REPO / "test_data/permit_models"
STATEWIDE = "regulations/jurisdictions/new_york/new_york_statewide"
ITHACA = "regulations/jurisdictions/new_york/ithaca_city"
RC, BC, EB = "new_york/new_york_state", "new_york/new_york_state_building", "new_york/new_york_state_existing_building"


def _request(name: str) -> dict:
    return json.loads((MODELS / name / "revit_request_after_setup.json").read_text(encoding="utf-8"))


def _in_buffalo(facts: dict, address: str) -> dict:
    """The recorded facts as the add-in sends them now: the address, no stand-in district, no jurisdiction named."""
    return {**{k: v for k, v in facts.items() if k not in ("jurisdiction", "zone")}, "address": address}


def _law_lines(view: dict) -> dict:
    return {i["id"]: (i["status"], i.get("reason"), i.get("name")) for i in view["items"] if i["group"] == present.LAW_GROUP}


def test_a_buffalo_check_runs_the_state_law_alone_with_no_district_and_never_names_ithaca():
    d = _request("288_linwood_ave")
    out = check_description(d["site"], _in_buffalo(d["facts"], "288 Linwood Ave, Buffalo, NY 14209"), None, None,
                            interior=None)
    v = out["view"]
    assert "Ithaca" not in json.dumps(v) and "Ithaca" not in json.dumps(out["summary"])
    assert [s["key"] for s in v["sections"]][0] == "zoning"
    zoning = v["sections"][0]
    assert zoning["title"] == "Local zoning" and zoning["state"] == present.NOT_CHECKED
    assert zoning["summary"].startswith("Gordium has no zoning rulebook")
    # one zoning line, not checked: never a zoning rule's row, never a pass
    others = [i for i in v["items"] if i["group"] != present.LAW_GROUP]
    assert [(i["id"], i["status"]) for i in others] == [(code_books.ZONING_ID, present.NOT_CHECKED)]
    # ... listed under the Zoning topic (the check set of a place's own rules), never left to "Other results" while
    # the Zoning topic says "No results" (live eval of this model)
    assert others[0]["check_set"] == check_sets.mapping()["places"] == "zoning"
    assert out["rows"] == [] and out["measurements"] == {}
    assert v["state"] != present.COMPLIES
    assert v["summary"].startswith("Local zoning: not checked · ")
    assert [b["key"] for b in v["code_books"]] == [RC, BC, EB]            # no zoning book where Gordium has none
    assert v["code_books"][1]["title"] == "2025 Building Code of New York State (BCNYS)"


def test_a_place_with_no_zoning_never_says_the_design_complies_even_when_every_rule_checked_complies():
    v = {"items": [code_books.zoning_item({}, STATEWIDE)]}
    lines = [{"id": "r1", "group": present.LAW_GROUP, "status": present.COMPLIES, "law_short": "Egress"}]
    assert present.state(v["items"] + lines) == present.REVIEW
    assert present.summary(v["items"] + lines) == "Local zoning: not checked · Egress: 1 complies"


@pytest.mark.parametrize("model, address", [("288_linwood_ave", "288 Linwood Ave, Buffalo, NY 14209"),
                                            ("365_connecticut", "365 Connecticut St, Buffalo, NY 14213")])
def test_the_egress_answer_is_the_stand_in_check_s_line_for_line(model, address):
    d = _request(model)
    assert d["facts"]["jurisdiction"] == ITHACA and d["facts"].get("zone")      # recorded with an Ithaca stand-in
    stand_in = check_description(d["site"], d["facts"], None, None, interior=d["interior"])["view"]
    here = check_description(d["site"], _in_buffalo(d["facts"], address), None, None, interior=d["interior"])["view"]
    assert _law_lines(here) and _law_lines(here) == _law_lines(stand_in)
    assert [s for s in here["sections"][1:]] == [s for s in stand_in["sections"][1:]]
    # the stand-in district's zoning lines (Europa's one "does not comply" was its lot coverage) are gone, said as one
    assert [i["id"] for i in here["items"] if i["group"] != present.LAW_GROUP] == [code_books.ZONING_ID]
    assert not any(i["status"] == present.FAILS for i in here["items"] if i["group"] != present.LAW_GROUP)


def test_a_book_left_out_in_setup_is_never_run_and_is_said_not_checked():
    d = _request("288_linwood_ave")
    full = check_description(d["site"], _in_buffalo(d["facts"], "288 Linwood Ave, Buffalo, NY 14209"), None, None,
                             interior=d["interior"])["view"]
    facts = {**_in_buffalo(d["facts"], "288 Linwood Ave, Buffalo, NY 14209"), "code_books": [BC]}
    v = check_description(d["site"], facts, None, None, interior=d["interior"])["view"]
    run = {i.get("law_key") for i in v["items"] if i["group"] == present.LAW_GROUP and not i.get("code_not_checked")}
    assert run == {BC}                                                      # no line of a book left out
    left = [i for i in v["items"] if i.get("code_not_checked") and i["group"] == present.LAW_GROUP]
    assert [(i["law_key"], i["status"]) for i in left] == [(RC, present.NOT_CHECKED), (EB, present.NOT_CHECKED)]
    assert left[0]["name"] == "2025 Residential Code of New York State (RCNYS): not checked"
    # every other line is the full check's, exactly: the full check less the lines of the books left out (the interior
    # drawing's problems, numbered in turn, are the full check's less those only a book left out raised)
    # (the lines of the whole check, which law covers the building and the drawing's problems, are numbered by the laws
    # that ran: compared by what they say)
    shared = ("egress.code_scope", "egress.interior#")
    left_out = {i["id"] for i in full["items"] if i.get("law_key") in (RC, EB) and not i["id"].startswith(shared)}
    mine = {k: x for k, x in _law_lines(v).items() if not k.startswith(code_books.LEFT_OUT_ID)}
    whole = {k: x for k, x in _law_lines(full).items() if k not in left_out}
    assert left_out
    assert {k: x for k, x in mine.items() if not k.startswith(shared)} == \
        {k: x for k, x in whole.items() if not k.startswith(shared)}
    assert {x for k, x in mine.items() if k.startswith(shared)} <= {x for k, x in whole.items() if k.startswith(shared)}
    assert v["state"] != present.COMPLIES
    assert v["summary"].endswith("· 2025 Residential Code of New York State (RCNYS): not checked · "
                                 "2025 Existing Building Code of New York State (EBCNYS): not checked")
    assert [(b["key"], b["chosen"], b["ran"]) for b in v["code_books"]] == [(RC, False, False), (BC, True, True),
                                                                            (EB, False, False)]


def test_zoning_left_out_at_ithaca_checks_no_zoning_rule_and_says_so():
    d = _request("288_linwood_ave")                 # recorded with an Ithaca district: zoning runs where chosen
    facts = {**d["facts"], "code_books": [RC, BC, EB]}
    v = check_description(d["site"], facts, None, None, interior=None)["view"]
    others = [i for i in v["items"] if i["group"] != present.LAW_GROUP]
    assert [i["id"] for i in others] == [code_books.ZONING_ID]
    assert v["sections"][0]["title"] == "Zoning (City of Ithaca)" and v["sections"][0]["state"] == present.NOT_CHECKED
    assert "was left out of the code books chosen for this check" in others[0]["reason"]
    assert others[0]["check_set"] == "zoning"
    # with zoning chosen (or nothing said): the zoning rows, as before
    v = check_description(d["site"], d["facts"], None, None, interior=None)["view"]
    assert any(i["group"] != present.LAW_GROUP and i.get("rule") for i in v["items"])
    assert v["code_books"][0] == {"key": "zoning", "title": "City of Ithaca Code, Chapter 325 Zoning",
                                  "by": "City of Ithaca", "kind": "zoning", "chosen": True, "ran": True}


@pytest.mark.parametrize("books, words", [([], "no code book chosen"), (["zoning"], "names zoning, which Gordium "
                                          "doesn't check at New York State"), ("x", "must be a list")])
def test_a_choice_of_books_that_cant_be_used_is_refused_in_words(books, words):
    d = _request("288_linwood_ave")
    facts = {**_in_buffalo(d["facts"], "288 Linwood Ave, Buffalo, NY 14209"), "code_books": books}
    with pytest.raises(ValueError, match=words):
        check_description(d["site"], facts, None, None, interior=None)


def test_an_address_in_another_place_than_the_jurisdiction_named_is_refused():
    d = _request("288_linwood_ave")
    facts = {**d["facts"], "address": "288 Linwood Ave, Buffalo, NY 14209"}       # Ithaca named, a Buffalo address
    with pytest.raises(ValueError, match="is in New York State, but the facts name City of Ithaca"):
        check_description(d["site"], facts, None, None, interior=None)
    with pytest.raises(ValueError, match="New York City has its own building code"):
        check_description(d["site"], _in_buffalo(d["facts"], "Brooklyn, NY"), None, None, interior=None)
    # ... whatever place the facts name (review round 1: Ithaca named let a New York City address through)
    with pytest.raises(ValueError, match="New York City has its own building code"):
        check_description(d["site"], {**d["facts"], "address": "350 5th Ave, New York, NY 10118"}, None, None,
                          interior=None)
    with pytest.raises(ValueError, match="no jurisdiction given, and no address"):
        check_description(d["site"], {k: v for k, v in d["facts"].items() if k != "jurisdiction"}, None, None)


def test_the_options_answer_is_for_the_address_s_place():
    got = answer({"cmd": "options", "address": "288 Linwood Ave, Buffalo, NY 14209", "codes": True})["result"]
    assert got["place"] == {"jurisdiction": STATEWIDE, "name": "New York State", "zoning": False,
                            "address": "288 Linwood Ave, Buffalo, NY 14209", "why": None, "problem": None,
                            "no_zoning_words": got["place"]["no_zoning_words"]}
    assert got["zones"] == [] and got["district_uses"] == {} and got["uses"] == answer({"cmd": "options", "jurisdiction": ITHACA})["result"]["uses"]
    assert "multiple_family" in got["building_code_uses"]                   # a use the Building Code covers (101.2)
    assert [(c["key"], c["gordium"]) for c in got["codes"] if c["key"]] == [(RC, "checks_part"), (BC, "checks_part"),
                                                                             (EB, "checks_part")]
    assert not any("Ithaca" in json.dumps(c) for c in got["codes"])
    ithaca = answer({"cmd": "options", "address": "106 Ithaca Rd, Ithaca, NY", "codes": True})["result"]
    assert ithaca["place"]["jurisdiction"] == ITHACA and ithaca["place"]["zoning"] is True and ithaca["zones"]
    assert ithaca["codes"][0]["key"] == "zoning"
    # no address: no place assumed (Ben, 2026-12-08: never the City of Ithaca by default); the form is told to ask
    # for the address, and lists no district and no code as checked until it is typed
    for none in ({"cmd": "options", "address": "", "codes": True}, {"cmd": "options", "codes": True}):
        blank = answer(none)["result"]
        assert blank["place"]["jurisdiction"] is None and blank["place"]["name"] is None
        assert blank["place"]["why"].startswith("Address: needed to know which codes apply")
        assert blank["zones"] == [] and blank["codes"] is None and blank["codes_problem"] == blank["place"]["why"]
    nyc = answer({"cmd": "options", "address": "Brooklyn, NY", "codes": True})
    assert nyc["ok"] and nyc["result"]["place"]["jurisdiction"] is None and nyc["result"]["zones"] == []
    assert nyc["result"]["codes"] is None and nyc["result"]["codes_problem"].startswith("New York City")
    # an older host naming its jurisdiction gets the same answer as before, with its place said
    old = answer({"cmd": "options", "jurisdiction": ITHACA})["result"]
    assert old["place"]["jurisdiction"] == ITHACA and old["zones"] == ithaca["zones"]


def test_a_check_with_no_zoning_writes_the_workbook_with_no_zoning_sheet_and_no_ithaca(tmp_path):
    """Review round 2: the Revit add-in always asks for the workbook, and a check with no zoning crashed writing it."""
    from openpyxl import load_workbook
    d = _request("288_linwood_ave")
    out = check_description(d["site"], _in_buffalo(d["facts"], "288 Linwood Ave, Buffalo, NY 14209"),
                            tmp_path / "report.xlsx", None, interior=d["interior"])
    assert out["report_error"] is None and out["view"]["state"] != present.COMPLIES
    wb = load_workbook(tmp_path / "report.xlsx")
    words = " ".join(str(c.value) for ws in wb for row in ws.iter_rows() for c in row if c.value is not None)
    assert "Codes summary" in wb.sheetnames and "BCNYS Ch 10" in wb.sheetnames
    assert "Ithaca" not in words and "R-3a" not in words
    assert "Zoning: no worksheet. Gordium has no zoning rulebook for this address's town or city" in words


def test_an_address_in_another_state_is_refused_even_with_a_place_named():
    """Review round 2: a stale place (the Revit add-in's options for an earlier address) never checks an address that
    names another state, or whose town and ZIP code disagree, as the place named."""
    d = _request("288_linwood_ave")
    for address in ("10 Elm St, Portland, ME 04101", "1 Main St, Ithaca, MI 48847", "1 Main St, Ithaca, NY 14201"):
        with pytest.raises(ValueError, match="check the address|a state Gordium doesn't check yet"):
            check_description(d["site"], {**d["facts"], "address": address}, None, None, interior=None)
    # an address naming no state (a Rhino test lot's) leaves the place named, as before
    assert check_description(d["site"], {**d["facts"], "address": "106 Ithaca Rd"}, None, None,
                             interior=None)["view"]["sections"][0]["title"] == "Zoning (City of Ithaca)"


@pytest.mark.parametrize("address", ["200 Main St, Buffalo, NY", "1 Main St, Town of Ithaca, NY", "1 Main St, Lansing, NY",
                                     "350 5th Ave, NY, NY", "5 Elm St, Brooklyn NY 11201 United States of America"])
def test_a_state_read_with_the_address_never_lets_the_place_named_stand(address):
    """Review round 3: only an address with no state at all leaves the place named in charge; one whose state was read
    but that names no town or ZIP code, or that is New York City, is refused (it was checked as the City of Ithaca)."""
    with pytest.raises(ValueError):
        code_books.place_of({"jurisdiction": ITHACA, "address": address})


@pytest.mark.parametrize("address", ["106 Ithaca Rd", "5 Highland Ct", "10 Oak La", "1 Main St, Ithaca",
                                     "106 Ithaca Rd Ithaca", "1 Cayuga St N", "106 Ithaca Rd, Apt 2",
                                     # a number and one word is a street ("1 Broadway"), and the place's own town
                                     # after a street with no street word is its own
                                     "1 Broadway", "1 The Commons Ithaca", "Ithaca",
                                     # round 7: street words in a row are the street's, and a town's name inside a
                                     # street's is no town
                                     "100 Spring Hill Rd", "1 E Hill Ter Ithaca", "106 Ithaca Rd, Apt 2, Ithaca",
                                     "1 Lansing Rd", "1 Brooklyn Ave",
                                     # round 8: a building's unit is never a town, with or without a comma
                                     "1 Cornell St, Apt. 3B", "1 Cornell St, Ste. 100", "1 Cornell St, Apt B",
                                     "1 Cornell St, #B", "1 Cornell St, Building C", "1 Cornell St, Rear",
                                     "100 W Seneca St #2", "400 Mitchell St Apt 2", "400 Mitchell St Apt 2 Ithaca",
                                     "1 Main St, , Ithaca,", "1 Cayuga St N Apt 2",
                                     "1 Cornell St, Apt E", "1 Main St, Apt 2-B", "110 1/2 Main St", "1 Dryden Rd Apt 2",
                                     # round 10: units starting with a letter, a floor, a number written "No."
                                     "1 Main St, Apt B12, Ithaca", "1 Main St Unit B2", "1 Main St, Ste A100", "1 Main St, #B12",
                                     "1 Main St, Fl 2, Ithaca", "1 Main St, 2nd Fl, Ithaca", "1 Main St, No. 2, Ithaca",
                                     "1 Main St, Rear", "1 Main St, Upper, Ithaca"])
def test_a_street_alone_leaves_the_place_named(address):
    """A Rhino test lot's address, typed with no state: its place named stands ("Ct" is Court, never Connecticut)."""
    assert code_books.place_of({"jurisdiction": ITHACA, "address": address}).key == "new_york/ithaca_city"


def test_a_compass_word_before_the_place_s_own_town_asks_for_the_comma_that_tells_them_apart():
    """Cold review round 7: "1 Cayuga St N Ithaca" was refused as a town "N Ithaca", with a Lansing example; the comma
    tells the street's compass word from a town ("East Ithaca")."""
    with pytest.raises(ValueError, match=r"Put a comma before the town.*1 Cayuga St N, Ithaca, \.\.\."):
        code_books.place_of({"jurisdiction": ITHACA, "address": "1 Cayuga St N Ithaca"})


@pytest.mark.parametrize("address", ["350 5th Ave, Manhattan", "1 Main St, Brooklyn", "1 Main St, Lansing",
                                     # review round 5: any town that isn't the place's own, with or without a comma
                                     "1 Main St, Cayuga Heights", "1 Main St, Village of Lansing", "1 Main St, Ithaca Town",
                                     "1 Main St, Buffalo", "1 Main St Brooklyn", "1 Main St Lansing",
                                     # cold review of round 5: a compass word before a town is the town's ("East
                                     # Ithaca" is the Town's hamlet), and a street with no street word can't be told
                                     # from a town written after it, nor a town alone from a street
                                     "1 Main St East Ithaca", "1 Main St South Ithaca", "1 Main St N Ithaca",
                                     "1 Broadway Brooklyn", "350 Broadway Manhattan", "1 Cascadilla Park Lansing",
                                     "1 The Commons Buffalo", "1 Main East Ithaca", "Brooklyn", "Lansing",
                                     "Cayuga Heights", "East Ithaca", "Town of Ithaca",
                                     # round 7: a number and a town's name, a town whose name ends in a street word, and
                                     # a town beside a unit (figures hid it)
                                     "1 Brooklyn", "1 Bronx", "1 Lansing", "1 Dryden", "1 Main St Richmond Hill",
                                     "1 Richmond Hill", "1 Main St Rock Hill", "1 Main St Union Square",
                                     "1 Main St, Apt 2 Lansing", "1 Main St, Unit 3 Brooklyn", "1 Main St, Suite 100 Brooklyn",
                                     "1 Main St, Lansing, Apt 2", "1 Main St, Brooklyn, Apt 2", "1 Main St, Brooklyn 2",
                                     "1 Main St, #2 Brooklyn", "1 Main St, Lansing Apt 2",
                                     # round 8: a town in the first comma part, before a unit or the place's own name
                                     "1 Main St Rochester, Apt 2", "1 Main St Brooklyn, 2nd Floor",
                                     "1 Main St Town of Ithaca, Apt 2", "1 Main St Cayuga Heights, Ithaca",
                                     "1 Main St Apt 2 Rochester, Ithaca", "1 Brooklyn, Apt 2", "Rochester, Apt 2",
                                     "1 Richmond Hill, Apt 2",
                                     # round 9: a compass letter is never a unit letter before a town ("E Ithaca" is
                                     # the Town's hamlet), a unit word never takes a state's code, figures after a
                                     # town's name never hide it
                                     "1 Main St, E Ithaca", "1 Main St, W. Ithaca", "1 Main St Apt 2 E Ithaca",
                                     "1 Main St #2 E. Ithaca", "1 Main St Apt 2 S. Ithaca, Apt 3", "1 Judd Falls E Ithaca",
                                     "1 Main N Ithaca", "1 Main St Ste PA", "1 Main St Rear CT", "1 Main St Fl",
                                     "1 Main St, NYC10001", "1 Main St Brooklyn11201",
                                     # round 10: a unit word that never takes a letter ("Rear") leaves the letter to the
                                     # town, and a compass letter after a numbered one before a town is the town's
                                     "1 Main St, Rear E Ithaca", "1 Main St Rear E Ithaca", "1 Main St, Office E Ithaca",
                                     "1 Main St, Rear NE Ithaca", "1 Cayuga St N, Rear E Ithaca", "1 Main St, Apt E Ithaca",
                                     "1 Main St, Unit E. Ithaca", "1 Main St, Apt NE Ithaca", "No. Ithaca", "1 Main St, Apt PA"])
def test_a_town_written_with_no_state_that_isnt_the_place_named_is_refused(address):
    """Review round 4: an address with no state but a town that is New York City, or a town near Ithaca with its own
    law, was checked as the City of Ithaca named beside it."""
    with pytest.raises(ValueError):
        code_books.place_of({"jurisdiction": ITHACA, "address": address})


def test_a_state_wide_place_named_with_no_address_is_refused():
    """Review round 4: the state-wide place is an address's place; named with none it skipped the ZIP code rule."""
    with pytest.raises(ValueError, match="is checked by the project's address"):
        code_books.place_of({"jurisdiction": STATEWIDE})
    with pytest.raises(ValueError, match="is checked by the project's address"):
        code_books.place_of({"jurisdiction": STATEWIDE, "address": "106 Ithaca Rd"})
    assert code_books.place_of({"jurisdiction": STATEWIDE, "address": "288 Linwood Ave, Buffalo, NY 14209"}).key == \
        "new_york/new_york_statewide"
