"""Zoning turned off by the host (Linear GOD-109, Ben's decision of 2026-12-21: the Revit add-in's ZoningSwitch, off for
now; it sends the lot fact zoning_off). Evals on the real permit models recorded in Revit (test_data/permit_models),
worked from the decision and the law, never from Gordium's output:

- no zoning rule runs, at any place, even where a host names a place with zoning: one "Zoning: not checked" item, never
  a pass, never a needs-review row per zoning rule, never a pointer to the hidden Look up;
- every building-code line is the same line, word for word, as the check of the same address without the switch (the
  switch changes the zoning line's words, nothing else);
- the State's codes are still picked by the state and ZIP code alone, and a New York City project is still refused;
- the workbook has no zoning worksheet and says why in the same words."""

import json

import pytest

from design_checker import code_books, present
from design_checker.check import check_description
from model_measurement.project import fact_problems
from rule_format.rulebook import REPO

MODELS = REPO / "test_data/permit_models"
ITHACA = "regulations/jurisdictions/new_york/ithaca_city"


def _request(name: str) -> dict:
    return json.loads((MODELS / name / "revit_request_after_setup.json").read_text(encoding="utf-8"))


def _as_sent_off(facts: dict, address: str) -> dict:
    """The recorded facts as the add-in sends them with zoning off: the address (or just its state and ZIP code), no
    place a Look up found, no district, no lot facts of zoning's, and zoning_off."""
    drop = ("jurisdiction", "zone", "lot_surveyed", "corner_lot")
    return {**{k: v for k, v in facts.items() if k not in drop}, "address": address, "zoning_off": True}


def _law_lines(view: dict) -> dict:
    return {(i.get("law_key"), i["id"]): (i["status"], i.get("reason"), i.get("name")) for i in view["items"]
            if i["group"] == present.LAW_GROUP}


def _not_law(view: dict) -> list[dict]:
    return [i for i in view["items"] if i["group"] != present.LAW_GROUP]


@pytest.mark.parametrize("model, address", [("288_linwood_ave", "NY 14850"),
                                            ("288_linwood_ave", "109 E Seneca St, Ithaca, NY 14850"),
                                            ("365_connecticut", "365 Connecticut St, Buffalo, NY 14213")])
def test_zoning_off_is_one_not_checked_line_and_every_building_code_line_is_unchanged(model, address):
    d = _request(model)
    off = check_description(d["site"], _as_sent_off(d["facts"], address), None, None, interior=d["interior"])["view"]
    # the same address checked without the switch: the state-wide check Gordium already gave it
    on_facts = {k: v for k, v in _as_sent_off(d["facts"], address).items() if k != "zoning_off"}
    on = check_description(d["site"], on_facts, None, None, interior=d["interior"])["view"]
    assert _law_lines(off) and _law_lines(off) == _law_lines(on)
    assert off["sections"][1:] == on["sections"][1:]
    [zoning] = _not_law(off)
    assert (zoning["id"], zoning["name"], zoning["status"]) == (code_books.ZONING_ID, "Zoning: not checked",
                                                                present.NOT_CHECKED)
    assert off["sections"][0]["title"] == "Zoning" and off["sections"][0]["state"] == present.NOT_CHECKED
    assert off["state"] != present.COMPLIES                     # never said to comply while zoning wasn't checked
    text = json.dumps([zoning, off["sections"][0], off["summary"]])    # what the results say of zoning
    for hidden in ("Look", "Project details", "parcel map", "by hand", "R-3a", "Ithaca"):
        assert hidden not in text, hidden


def test_zoning_off_runs_no_zoning_rule_even_where_a_place_with_zoning_is_named():
    """Defence in depth: the add-in never names a place with zoning while zoning is off, but a host that did still
    gets no zoning rule run."""
    d = _request("288_linwood_ave")
    assert d["facts"]["jurisdiction"] == ITHACA and d["facts"]["zone"]
    v = check_description(d["site"], {**d["facts"], "zoning_off": True}, None, None, interior=None)["view"]
    assert [i["id"] for i in _not_law(v)] == [code_books.ZONING_ID]
    assert _not_law(v)[0]["name"] == "Zoning: not checked"
    assert not any(i["status"] == present.COMPLIES for i in _not_law(v))
    # without it: the zoning rows, as before (nothing deleted)
    v = check_description(d["site"], d["facts"], None, None, interior=None)["view"]
    assert any(i.get("rule") for i in _not_law(v))


def test_zoning_off_still_refuses_new_york_city_and_an_address_with_no_state_and_zip():
    d = _request("288_linwood_ave")
    with pytest.raises(ValueError, match="New York City has its own building code"):
        check_description(d["site"], _as_sent_off(d["facts"], "NY 11201"), None, None, interior=None)
    with pytest.raises(ValueError, match="state and ZIP code"):
        check_description(d["site"], _as_sent_off(d["facts"], "109 E Seneca St"), None, None, interior=None)


def test_zoning_off_must_be_yes_or_no():
    assert fact_problems({"zoning_off": True}) == []
    assert fact_problems({"zoning_off": "yes"}) == ["zoning_off must be yes or no (true / false)"]


def test_zoning_off_workbook_has_no_zoning_sheet_and_says_why(tmp_path):
    from openpyxl import load_workbook
    d = _request("288_linwood_ave")
    out = check_description(d["site"], _as_sent_off(d["facts"], "NY 14850"), tmp_path / "report.xlsx", None,
                            interior=d["interior"])
    assert out["report_error"] is None
    wb = load_workbook(tmp_path / "report.xlsx")
    words = " ".join(str(c.value) for ws in wb for row in ws.iter_rows() for c in row if c.value is not None)
    assert "Zoning: no worksheet. Gordium doesn't check zoning for now" in words
    assert "Ithaca" not in words and "R-3a" not in words and "Look" not in words


def test_facts_read_derives_each_book_s_facts_so_zoning_s_drop_out_where_zoning_isnt_a_book():
    """GOD-109 review (Revit check of #626): step 4 asks a lot fact only where a code book in use reads it. Derived
    from the rules and the code choice, never a hand list: New York State's books read no §325 fact."""
    from design_checker.__main__ import answer
    state = code_books.facts_read("regulations/jurisdictions/new_york/new_york_statewide")
    assert set(state) == {"new_york/new_york_state", "new_york/new_york_state_building",
                          "new_york/new_york_state_existing_building"}
    read = set().union(*map(set, state.values()))
    for building in ("use", "dwelling_units", "stories", "grade_from", "rooms_let_for_profit"):
        assert building in read, building
    for zoning in ("stream_near_lot", "stream_distance", "abuts_r1_district", "primary_buildings",
                   "primary_buildings_same_use", "primary_floor_area", "unrelated_persons", "zone", "lot_surveyed",
                   "corner_lot", "street_line"):
        assert zoning not in read, zoning
    ithaca = code_books.facts_read(ITHACA)
    assert "stream_near_lot" in ithaca["zoning"] and ithaca["new_york/new_york_state"] == state["new_york/new_york_state"]
    got = answer({"cmd": "options", "address": "NY 14850", "codes": True})["result"]
    assert got["facts_read"] == state
