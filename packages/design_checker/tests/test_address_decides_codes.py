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
    return {_line_key(i): (i["status"], i.get("reason"), i.get("name")) for i in view["items"]
            if i["group"] == present.LAW_GROUP}


def _line_key(item: dict) -> tuple:
    """(its law, its id without the "#<law>" a check adds where two laws give the same id): the Building Code's "not
    checked yet" line is "egress.not_checked_yet#new_york/new_york_state_building" beside the house code's, and
    "egress.not_checked_yet" where it runs alone (Chapters 5 and 6, B1)."""
    law = item.get("law_key")
    return law, item["id"].removesuffix(f"#{law}") if law else item["id"]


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
    assert left[0]["name"] == "2025 Residential Code of New York State (RCNYS): left out by you, not checked"
    # every other line is the full check's, exactly: the full check less the lines of the books left out (the interior
    # drawing's problems, numbered in turn, are the full check's less those only a book left out raised)
    # (the lines of the whole check, which law covers the building and the drawing's problems, are numbered by the laws
    # that ran: compared by what they say)
    shared = ("egress.code_scope", "egress.interior#")
    left_out = {_line_key(i) for i in full["items"] if i.get("law_key") in (RC, EB) and not i["id"].startswith(shared)}
    mine = {k: x for k, x in _law_lines(v).items() if not k[1].startswith(code_books.LEFT_OUT_ID.rstrip("#"))}
    whole = {k: x for k, x in _law_lines(full).items() if k not in left_out}
    assert left_out
    assert {k: x for k, x in mine.items() if not k[1].startswith(shared)} == \
        {k: x for k, x in whole.items() if not k[1].startswith(shared)}
    assert {x for k, x in mine.items() if k[1].startswith(shared)} <= {x for k, x in whole.items() if k[1].startswith(shared)}
    assert v["state"] != present.COMPLIES
    assert v["summary"].endswith("· 2025 Residential Code of New York State (RCNYS): left out by you, not checked · "
                                 "2025 Existing Building Code of New York State (EBCNYS): left out by you, not checked")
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
    facts = {**d["facts"], "address": "288 Linwood Ave, Buffalo, NY 14209"}       # Ithaca named, a Buffalo ZIP code
    with pytest.raises(ValueError, match="14209, which isn't one of City of Ithaca's: look the address up again"):
        check_description(d["site"], facts, None, None, interior=None)
    with pytest.raises(ValueError, match="New York City has its own building code"):
        check_description(d["site"], _in_buffalo(d["facts"], "1 Main St, Brooklyn, NY 11201"), None, None, interior=None)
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
    assert "Look" not in got["place"]["no_zoning_words"]                  # 14209 is no zoning place's ZIP code
    assert got["zones"] == [] and got["district_uses"] == {} and list(got["uses"].items()) == STATE_USES
    assert "other_building" in got["building_code_uses"]                    # a use the Building Code covers (101.2)
    assert [(c["key"], c["gordium"]) for c in got["codes"] if c["key"]] == [(RC, "checks_part"), (BC, "checks_part"),
                                                                             (EB, "checks_part")]
    assert not any("Ithaca" in json.dumps(c) for c in got["codes"])
    # the City only from its own parcel map: the host names it (a Look up that found the lot), with the address
    ithaca = answer({"cmd": "options", "jurisdiction": ITHACA, "address": "408 Franklin St, Ithaca, NY 14850",
                     "codes": True})["result"]
    assert ithaca["place"]["jurisdiction"] == ITHACA and ithaca["place"]["zoning"] is True and ithaca["zones"]
    assert ithaca["codes"][0]["key"] == "zoning"
    # the same address with no place named: the State's codes alone, never the City's from its words, and the form
    # told how the City's zoning is checked (its ZIP code is the Town of Ithaca's too)
    words = answer({"cmd": "options", "address": "408 Franklin St, Ithaca, NY 14850", "codes": True})["result"]
    assert words["place"]["jurisdiction"] == STATEWIDE and words["zones"] == []
    assert "look its address up in Gordium's Project details" in words["place"]["no_zoning_words"]
    # no address: no place assumed (Ben, 2026-12-08: never the City of Ithaca by default); the form is told to ask
    # for the address, and lists no district and no code as checked until it is typed
    for none in ({"cmd": "options", "address": "", "codes": True}, {"cmd": "options", "codes": True}):
        blank = answer(none)["result"]
        assert blank["place"]["jurisdiction"] is None and blank["place"]["name"] is None
        assert blank["place"]["why"].startswith("Address: needed to know which codes apply")
        assert blank["zones"] == [] and blank["codes"] is None and blank["codes_problem"] == blank["place"]["why"]
    nyc = answer({"cmd": "options", "address": "1 Main St, Brooklyn, NY 11201", "codes": True})
    assert nyc["ok"] and nyc["result"]["place"]["jurisdiction"] is None and nyc["result"]["zones"] == []
    assert nyc["result"]["codes"] is None and nyc["result"]["codes_problem"].startswith("New York City")
    # no state and ZIP code: asked for, never a place (Ben, 2026-12-08)
    asked = answer({"cmd": "options", "address": "106 Ithaca Rd, Ithaca, NY", "codes": True})["result"]
    assert asked["place"]["jurisdiction"] is None and "with its town, state and ZIP code" in asked["codes_problem"]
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
    """Review round 2: a stale place (one saved for an earlier address) never checks an address whose ending names
    another state, or a state and ZIP code that disagree, as the place named."""
    d = _request("288_linwood_ave")
    for address in ("10 Elm St, Portland, ME 04101", "1 Main St, Ithaca, MI 48847", "1 Main St, Ithaca, NY 14201",
                    "1 Main St, Ithaca, NY 06830", "1 Main St Ct 14850"):
        with pytest.raises(ValueError, match="check the address|a state Gordium doesn't check yet|isn't one of"):
            check_description(d["site"], {**d["facts"], "address": address}, None, None, interior=None)
    # an address with no state and ZIP code (a Rhino test lot's) leaves the place named: its parcel map's, not its words
    assert check_description(d["site"], {**d["facts"], "address": "106 Ithaca Rd"}, None, None,
                             interior=None)["view"]["sections"][0]["title"] == "Zoning (City of Ithaca)"


# Every address cold review rounds 3 to 11 found placed in the wrong place by reading its words (a town, a unit, a
# compass word, a state's code). Under the rule that replaced the reading (Ben, 2026-12-08), none of them is placed
# by its words: with no place named (the Revit add-in before a Look up finds the lot), each is asked for with its
# town, state and ZIP code; none is ever the City of Ithaca.
ROUNDS_3_TO_11 = [
    # round 3
    "200 Main St, Buffalo, NY", "1 Main St, Town of Ithaca, NY", "1 Main St, Lansing, NY", "350 5th Ave, NY, NY",
    # rounds 4 and 5: a town that isn't the place's own, with or without a comma
    "350 5th Ave, Manhattan", "1 Main St, Brooklyn", "1 Main St, Lansing", "1 Main St, Cayuga Heights",
    "1 Main St, Village of Lansing", "1 Main St, Ithaca Town", "1 Main St, Buffalo", "1 Main St Brooklyn",
    "1 Main St Lansing", "1 Main St East Ithaca", "1 Main St South Ithaca", "1 Main St N Ithaca", "1 Broadway Brooklyn",
    "350 Broadway Manhattan", "1 Cascadilla Park Lansing", "1 The Commons Buffalo", "1 Main East Ithaca", "Brooklyn",
    "Lansing", "Cayuga Heights", "East Ithaca", "Town of Ithaca",
    # round 7
    "1 Brooklyn", "1 Bronx", "1 Lansing", "1 Dryden", "1 Main St Richmond Hill", "1 Richmond Hill",
    "1 Main St Rock Hill", "1 Main St Union Square", "1 Main St, Apt 2 Lansing", "1 Main St, Unit 3 Brooklyn",
    "1 Main St, Suite 100 Brooklyn", "1 Main St, Lansing, Apt 2", "1 Main St, Brooklyn, Apt 2", "1 Main St, Brooklyn 2",
    "1 Main St, #2 Brooklyn", "1 Main St, Lansing Apt 2", "1 Cayuga St N Ithaca",
    # round 8
    "1 Main St Rochester, Apt 2", "1 Main St Brooklyn, 2nd Floor", "1 Main St Town of Ithaca, Apt 2",
    "1 Main St Cayuga Heights, Ithaca", "1 Main St Apt 2 Rochester, Ithaca", "1 Brooklyn, Apt 2", "Rochester, Apt 2",
    "1 Richmond Hill, Apt 2",
    # round 9
    "1 Main St, E Ithaca", "1 Main St, W. Ithaca", "1 Main St Apt 2 E Ithaca", "1 Main St #2 E. Ithaca",
    "1 Main St Apt 2 S. Ithaca, Apt 3", "1 Judd Falls E Ithaca", "1 Main N Ithaca", "1 Main St Ste PA",
    "1 Main St Rear CT", "1 Main St Fl", "1 Main St, NYC10001", "1 Main St Brooklyn11201",
    # round 10
    "1 Main St, Rear E Ithaca", "1 Main St Rear E Ithaca", "1 Main St, Office E Ithaca", "1 Main St, Rear NE Ithaca",
    "1 Cayuga St N, Rear E Ithaca", "1 Main St, Apt E Ithaca", "1 Main St, Unit E. Ithaca", "1 Main St, Apt NE Ithaca",
    "No. Ithaca", "1 Main St, Apt PA",
    # round 11 (and its sweep's 2,645 left: "1 Main St CT" and its kind)
    "1 Main St, Ithaca, FL, Apt 2", "1 Main St Ithaca FL Apt 2", "1 Main St, FL, Apt 2", "1 Main St Apt 2 FL",
    "1 Main St Ste 100 Fl", "1 Main St Ste NE", "1 Main St Ithaca apt NE", "1 Main St, T/O Ithaca",
    "1 Main St, Apt 2, T/O Ithaca", "1 Broadway Lansing Ithaca", "1 Main Town Ithaca", "1 Main St CT", "1 Main St, CT",
    "1 Cornell St, #B", "1 Main St, Fl 2, Ithaca", "1 Main St, Upper, Ithaca", "1 The Commons Ithaca",
    # the streets the rounds kept as streets: no state and ZIP code, so asked for too
    "106 Ithaca Rd", "5 Highland Ct", "1 Main St, Ithaca", "106 Ithaca Rd Ithaca", "1 Cayuga St N", "1 Broadway",
    "400 Mitchell St Apt 2 Ithaca", "1 Main St, No. 2, Ithaca",
]


@pytest.mark.parametrize("address", ROUNDS_3_TO_11)
def test_an_address_s_words_never_place_it_and_one_with_no_state_and_zip_code_is_asked_for(address):
    with pytest.raises(ValueError, match="type the address with its town, state and ZIP code"):
        code_books.place_of({"address": address})
    place = answer({"cmd": "options", "address": address, "codes": True})["result"]["place"]
    assert place["jurisdiction"] is None and "with its town, state and ZIP code" in place["problem"]


@pytest.mark.parametrize("address", ROUNDS_3_TO_11)
def test_with_a_state_and_zip_code_the_same_words_are_the_state_s_codes_never_the_city_s(address):
    """The same words ending "NY 14850" (the City's ZIP code, and the Town of Ithaca's): the State's codes alone, local
    zoning said not checked, and how the City's is checked said (Look up). Ending "NY 11201" (Brooklyn): refused."""
    p = code_books.place_of({"address": address + ", NY 14850"})
    assert p.key == "new_york/new_york_statewide" and not p.has_zoning
    item = code_books.zoning_item({"address": address + ", NY 14850"}, p)
    assert item["name"] == "Local zoning: not checked" and "look its address up in Gordium's Project details" in item["reason"]
    with pytest.raises(ValueError, match="New York City has its own building code"):
        code_books.place_of({"address": address + ", NY 11201"})


def test_the_town_of_ithaca_is_the_state_s_codes_with_local_zoning_not_checked():
    """The Town of Ithaca shares the City's 14850 but has its own zoning code: with no City lot found, the State's
    codes alone, and its zoning one "not checked" line (Ben, 2026-12-08: that is correct)."""
    p = code_books.place_of({"address": "1001 Hanshaw Rd, Ithaca, NY 14850"})
    assert p.key == "new_york/new_york_statewide"
    assert code_books.zoning_item({}, p)["status"] == present.NOT_CHECKED


def test_a_saved_place_stands_for_its_own_zip_codes_and_never_for_another():
    """A place named (its own parcel map's) with the address's ZIP code one of its own: it stands, the words unread."""
    # (review of 000e13026: an ending with a comma or dots after it crashed the check and the options)
    for address in ("408 Franklin St, Ithaca, NY 14850", "1 Main St, Lansing, NY 14850", "106 Ithaca Rd",
                    "408 Franklin St, Ithaca, NY 14850,", "408 Franklin St, Ithaca, NY 14850.."):
        assert code_books.place_of({"jurisdiction": ITHACA, "address": address}).key == "new_york/ithaca_city"
    for address in ("408 Franklin St, Ithaca, NY 14882", "1 Main St, Brooklyn, NY 11201", "1 Main St, Floral Park, NY 11001",
                    "288 Linwood Ave, Buffalo, NY 14209,"):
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


def test_a_book_unticked_alone_keeps_a_design_from_complying():
    """Linear GOD-7 item 4: unticking a book in Setup never lets the verdict say "complies". Every other line complying,
    the one "not checked" line of the book left out (or of zoning left out) still makes the answer needs review."""
    passed = {"id": "egress.r310.1", "rule": "r310.1", "group": present.LAW_GROUP, "status": present.COMPLIES,
              "law_key": BC}
    assert present.state([passed]) == present.COMPLIES                         # the control: nothing left out
    law = {"key": EB, "title": "2025 Existing Building Code of New York State", "short": "EBCNYS"}
    left = code_books.left_out_item(law, "2025 Existing Building Code of New York State (EBCNYS)")
    assert left["status"] == present.NOT_CHECKED
    assert present.state([passed, left]) == present.REVIEW


# The Setup form's Use choices at an address with no zoning rulebook (Buffalo), typed from the two books' own words
# (RCNYS 2025 R101.2 items 1 to 4, p.24; BCNYS 2025 202's definitions, 308.5 and 406.4, 907.2.11.8, Table 1006.3.4(1)), each with the id
# the code choice reads, never from Gordium's output: the client-model eval of 2026-12-08 found Ithaca's zoning chart
# ("Urban beverage producer") offered there.
STATE_USES = [("one_family_detached", "Detached one-family dwelling"),
              ("one_family_detached_zero_lot_line", "Detached one-family dwelling on a zero lot line"),
              ("two_family", "Detached two-family dwelling"),
              ("one_family_semi_detached", "Semi-detached one-family dwelling (one of a pair sharing a wall)"),
              ("one_family_attached", "Townhouse unit"), ("bed_and_breakfast_inn", "Bed and breakfast"),
              ("multiple_family", "Apartment building (Group R-2 dwelling units)"),
              ("hotel_motel", "Hotel or motel"), ("dormitory", "Dormitory"),
              ("fraternity_sorority_group_house", "Fraternity or sorority house"),
              ("restaurant_or_tavern", "Restaurant or tavern (a drinking or dining establishment)"),
              ("hospital_or_sanitarium", "Hospital or psychiatric hospital"), ("nursing_home", "Nursing home"),
              ("adult_day_care_facility", "Adult day care"), ("nursery_school_or_child_day_care", "Child day care"),
              ("parking_garage", "Public parking garage"), ("motor_vehicle_sales_and_service", "Motor vehicle repair or service (a repair garage)"),
              ("other_building", "Any other building")]


def test_the_use_choices_where_no_zoning_is_checked_are_the_codes_words_never_a_zoning_chart():
    """Each use offered at a Buffalo address drives the code choice as the law reads it: R101.2's four dwellings are
    read further (a two-story detached house is the Residential Code's), every other one is the Building Code's (101.2:
    "every building or structure"); a use of a zoning chart is no longer one Gordium knows there (needs review, never a
    code); and every use that shows a where-provided feature or care is still offered, so a stated "no" beside it is
    read as before (never a quieter answer than Ithaca's list gave)."""
    from design_checker import code_scope
    got = answer({"cmd": "options", "address": "288 Linwood Ave, Buffalo, NY 14209"})["result"]
    assert list(got["uses"].items()) == STATE_USES
    ithaca = answer({"cmd": "options", "jurisdiction": ITHACA})["result"]["uses"]
    assert ithaca["urban_beverage_producer"] == "Urban beverage producer"            # Ithaca's list is unchanged
    assert not {"urban_beverage_producer", "light_hand_fabrication", "church"} & set(got["uses"])
    # nor while no place is known (no address yet, or one Gordium can't place): the same words, never a city's chart
    for nowhere in ({"cmd": "options", "address": ""}, {"cmd": "options", "address": "106 Ithaca Rd, Ithaca, NY"}):
        assert list(answer(nowhere)["result"]["uses"].items()) == STATE_USES
    dwellings = ["one_family_detached", "one_family_detached_zero_lot_line", "two_family", "one_family_semi_detached",
                 "one_family_attached", "bed_and_breakfast_inn"]
    assert got["building_code_uses"] == [u for u, _ in STATE_USES if u not in dwellings]
    uses, folder = list(got["uses"]), REPO / STATEWIDE
    drawn = {code_scope.STORIES_DRAWN: True}

    def code(values, building=None):
        return code_scope.decide({**drawn, **values}, building, uses=uses, place=folder)

    house = code({"use": "one_family_detached", "stories": 2})
    assert house["code"] == code_scope.RESIDENTIAL and house["why"].startswith("a detached one-family dwelling")
    assert code({"use": "two_family", "stories": 2}, {"separate_means_of_egress": True})["code"] == code_scope.RESIDENTIAL
    # a house on a zero lot line and a semi-detached pair are R101.2's dwellings too, never sent to the Building Code
    # for want of a choice (review round 4: Ithaca's list had them, the first state-wide list didn't)
    assert code({"use": "one_family_detached_zero_lot_line", "stories": 2})["code"] == code_scope.RESIDENTIAL
    assert code({"use": "one_family_semi_detached", "stories": 2},
                {"separate_means_of_egress": True})["code"] == code_scope.RESIDENTIAL
    row = {"use": "one_family_attached", "attached_units_in_building": 4}
    assert code(row, {"townhouse_units": True, "stories_above_grade_plane": 3})["code"] == code_scope.RESIDENTIAL
    assert code({"use": "bed_and_breakfast_inn", "stories": 2})["code"] is None          # R202's B&B dwelling asked
    for use in got["building_code_uses"]:
        said = code({"use": use, "stories": 2})
        assert said["code"] == code_scope.BUILDING, use
        assert got["uses"][use] in said["why"], use                                    # said in the codes' words
    assert code({"use": "urban_beverage_producer", "stories": 2})["code"] is None       # not a use here: needs review
    # a hotel's result line names the use as Setup offered it here, never Ithaca's words (review round 4)
    hotel = code_scope.lot_shows({"use": "hotel_motel"}, folder)["special_rooms_or_uses"]
    assert hotel == (True, "the building's stated use, Hotel or motel, is a hotel, motel or lodging house (907.2.11.8)")
    # a use that only may be a special use is named in the place's words too, never Ithaca's "sales and service"
    # (review round 5); at Ithaca, Ithaca's own words
    garage = code_scope.lot_shows({"use": "motor_vehicle_sales_and_service"}, folder)["special_rooms_or_uses"]
    assert garage == (False, "the building's stated use, Motor vehicle repair or service (a repair garage), is a motor "
                             "vehicle use (commercial vehicles?), which may be one of the uses Gordium: Special rooms or "
                             "uses lists")
    at_ithaca = code_scope.lot_shows({"use": "motor_vehicle_sales_and_service"}, REPO / ITHACA)["special_rooms_or_uses"]
    assert at_ithaca[1].startswith("the building's stated use, Motor vehicle sales and service, is a motor vehicle use")
    # an apartment building keeps the id the Setup form's Group R-2 and room-function suggestions read (review round 1)
    assert got["uses"]["multiple_family"].startswith("Apartment building")
    # the guards keep their ids: a lodging use surely, a special use maybe, a care use (code_scope's lists)
    assert set(code_scope.SPECIAL_USE_MAY) <= set(uses) and set(code_scope.LODGING_USES) <= set(uses)
    assert {"nursery_school_or_child_day_care", "adult_day_care_facility", "nursing_home",
            "hospital_or_sanitarium"} <= set(code_scope.CARE_LOT_USES) & set(uses)


def test_a_buffalo_check_names_a_hotel_in_the_state_s_words_on_the_row_it_reaches():
    """Review round 5: the check itself passes the place to the words (egress.check: _law_values with the place's
    folder), not only code_scope.lot_shows when called directly. A hotel at a Buffalo address, stated Group R-2 with no
    special rooms or uses: the rows that read that No say the use as Setup offered it there, "Hotel or motel" (New York
    State's uses.yaml), never Ithaca's "Hotel, motel"."""
    import copy
    import re
    d = _request("288_linwood_ave")
    interior = copy.deepcopy(d["interior"])
    interior["building"] = {**interior["building"], "occupancy_groups": ["R-2"], "special_rooms_or_uses": False}
    facts = {**_in_buffalo(d["facts"], "288 Linwood Ave, Buffalo, NY 14209"), "use": "hotel_motel"}
    said = json.dumps(check_description(d["site"], facts, None, None, interior=interior)["view"])
    assert set(re.findall(r"the building's stated use, ([^,]+(?:, [^,]+)?), is a hotel", said)) == {"Hotel or motel"}
    assert "Hotel, motel" not in said


@pytest.mark.parametrize("left", [RC, BC, EB, code_books.ZONING])
def test_any_one_book_left_out_by_the_architect_never_lets_the_design_pass(left):
    """GOD-21: the architect may untick a book on the code books screen; its rules then say "left out by you, not
    checked", never pass. Each book left out alone, at Ithaca: the design is never said to comply, the book that would
    have run says so in one line, and no line of its rules is in the answer."""
    d = _request("288_linwood_ave")                     # recorded with an Ithaca district: every book can run here
    keys = [b["key"] for b in code_books.books(code_books.place_of(d["facts"]))]
    facts = {**d["facts"], "code_books": [k for k in keys if k != left]}
    v = check_description(d["site"], facts, None, None, interior=d["interior"])["view"]
    assert v["state"] != present.COMPLIES
    mine = [i for i in v["items"] if i.get("code_book") == left]
    ran = [i for i in v["items"] if not i.get("code_not_checked")
           and (i.get("law_key") == left or (left == code_books.ZONING and i["group"] != present.LAW_GROUP))]
    assert not ran                                       # none of its rules is run, so none can pass
    full = check_description(d["site"], d["facts"], None, None, interior=d["interior"])["view"]
    would = next(b["ran"] for b in full["code_books"] if b["key"] == left)
    if would:                                            # a book that would have run says it was left out by you
        assert len(mine) == 1 and mine[0]["status"] == present.NOT_CHECKED
        assert mine[0]["name"].endswith(": " + code_books.LEFT_OUT_SHORT)
        assert present.state(v["items"]) != present.COMPLIES
