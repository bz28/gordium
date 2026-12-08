"""The address decides the codes (Ben's adjustment 6; Linear GOD-7): the registry's state-wide place, New York State
outside every place Gordium has a zoning rulebook for, and place_for_address. Expected values are worked from the law
and the settings' own words: Buffalo, Rochester and Lansing are New York places Gordium has no zoning for (state law
alone); a street named Ithaca in Buffalo is Buffalo; New York City is under its own codes (Executive Law 383), never the
Uniform Code; an address in another state, or one with no town and state, is a plain error, never a place guessed."""

import copy

import pytest
import yaml

from rule_format.place import (NotCovered, UnknownPlace, place, place_for_address, places, statewide_places,
                               statewide_problems)
from rule_format.rulebook import REPO, jurisdictions, law_folders

STATEWIDE = REPO / "regulations/jurisdictions/new_york/new_york_statewide"
NY_LAW = ["new_york/new_york_state", "new_york/new_york_state_building", "new_york/new_york_state_existing_building"]


@pytest.mark.parametrize("address, key", [
    ("288 Linwood Ave, Buffalo, NY 14209", "new_york/new_york_statewide"),
    ("422 Auburn Ave, Buffalo, NY", "new_york/new_york_statewide"),
    ("1 Main St, Buffalo 14201", "new_york/new_york_statewide"),            # a New York ZIP code (142), no state word
    ("100 State St, Rochester, New York 14614", "new_york/new_york_statewide"),
    ("10 Ithaca St, Buffalo, NY 14207", "new_york/new_york_statewide"),     # a street named for Ithaca is not Ithaca
    ("12 Main St, Lansing, NY 14850", "new_york/new_york_statewide"),      # shares Ithaca's mail: another town
    ("1 Main St, Town of Ithaca, NY", "new_york/new_york_statewide"),      # the Town has its own zoning code
    ("106 Ithaca Rd, Ithaca, NY", "new_york/ithaca_city"),
    ("106 Ithaca Rd Ithaca NY 14850", "new_york/ithaca_city"),
    ("401 E State St, 14850", "new_york/ithaca_city"),                       # one of the City's ZIP codes
    ("401 E State St, Ithaca, NY 14850-1234, USA", "new_york/ithaca_city"),
    ("1 Brooklyn Ave, Buffalo, NY", "new_york/new_york_statewide"),         # a street named for a borough
    ("20 Middle Neck Rd, Great Neck, NY 11021", "new_york/new_york_statewide"),   # Nassau County: the Uniform Code
    ("1 Main St, Fishers Island, NY 06390", "new_york/new_york_statewide"),
])
def test_an_address_is_in_the_place_its_words_name(address, key):
    assert place_for_address(address).key == key


@pytest.mark.parametrize("blank", [None, "", "   ", "Enter address here", "enter address here"])
def test_no_address_is_no_place(blank):
    assert place_for_address(blank) is None


@pytest.mark.parametrize("address", ["350 5th Ave, New York, NY 10118", "Brooklyn, NY", "1 Main St, Queens, NY",
                                     "30-10 Steinway St, Astoria, NY 11103", "Glen Oaks, NY 11004"])
def test_new_york_city_is_refused_in_its_own_words(address):
    with pytest.raises(NotCovered, match="New York City has its own building code"):
        place_for_address(address)


@pytest.mark.parametrize("address", ["10 Elm St, Portland, ME 04101", "10 Elm St", "Buffalo",
                                     "14201 Elm St, Dallas, TX 75201",       # a house number is never a ZIP code
                                     "10 Elm St, New London, CT 06320",       # 063 is Connecticut but for 06390
                                     "1 NY Ave, Dallas, TX"])                 # a street named for the state
def test_an_address_gordium_cant_place_is_a_plain_error(address):
    with pytest.raises(UnknownPlace, match="add the town and state"):
        place_for_address(address)


def test_the_state_wide_place_checks_new_york_s_law_alone_with_no_zoning():
    p = place(STATEWIDE)
    assert p.name == "New York State" and p.has_zoning is False
    assert [f"{f.parent.name}/{f.name}" for f in p.inherits] == NY_LAW
    assert all(book is not None for _, book in p.inherited_rulebooks())
    assert p.no_zoning_words.startswith("Local zoning is not checked")
    assert p.uses_folder == REPO / "regulations/jurisdictions/new_york/ithaca_city"
    assert place("new_york/ithaca_city").has_zoning is True
    # never a place with law of its own: not one of places() (the Rhino plugin's one place stays Ithaca), nor a law folder
    assert [q.key for q in places()] == ["new_york/ithaca_city"]
    assert [q.key for q in statewide_places()] == ["new_york/new_york_statewide"]
    assert STATEWIDE not in jurisdictions() and STATEWIDE not in law_folders()


def test_a_state_wide_place_that_would_check_nothing_or_names_law_of_its_own_is_refused():
    good = yaml.safe_load((STATEWIDE / "statewide.yaml").read_text(encoding="utf-8"))
    assert statewide_problems(STATEWIDE, good) == []
    bad = copy.deepcopy(good)
    bad["inherits"] = []
    assert "inherits names no state law (a state-wide place checks the state law alone)" in statewide_problems(STATEWIDE, bad)
    bad = copy.deepcopy(good)
    bad["law"] = {"zoning_code": "x.pdf"}
    assert any(p.startswith("law: a state-wide place has no law of its own") for p in statewide_problems(STATEWIDE, bad))
    bad = copy.deepcopy(good)
    bad["inherits"] = ["new_york/no_such_law"]
    assert any("no state law folder there" in p for p in statewide_problems(STATEWIDE, bad))
    bad = copy.deepcopy(good)
    del bad["no_zoning_words"]
    assert "no no_zoning_words" in statewide_problems(STATEWIDE, bad)
