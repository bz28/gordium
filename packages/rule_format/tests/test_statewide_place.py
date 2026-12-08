"""The address decides the codes (Ben's adjustment 6; Linear GOD-7): the registry's state-wide place, New York State
outside every place Gordium has a zoning rulebook for, and place_for_address. Since Ben's decision of 2026-12-08 an
address's words never place a lot: only its strict ending, a state's two letters and a 5-figure ZIP code, decides the
state-wide place, and a place with zoning is decided only by its own parcel map (design_checker.code_books.place_of).
Expected values are worked from that rule and the sources: New York's ZIP codes (USPS: 005, 06390, 100-149), New York
City's (NYC Department of Health's UHF ZIP code table: 100-104, 111-114, 116, 11004, 11005; Executive Law 383: its own
codes), and the ZIP codes shared across the city line (11001, 11040: Nassau and Queens)."""

import copy

import pytest
import yaml

from rule_format.place import (NoStateZip, NotCovered, OtherState, place, place_for_address, places, state_zip,
                               statewide_places, statewide_problems, statewide_use_problems, zoning_places_for_zip)
from rule_format.rulebook import REPO, jurisdictions, law_folders, load

STATEWIDE = REPO / "regulations/jurisdictions/new_york/new_york_statewide"
NY_LAW = ["new_york/new_york_state", "new_york/new_york_state_building", "new_york/new_york_state_existing_building"]


@pytest.mark.parametrize("address", [
    "288 Linwood Ave, Buffalo, NY 14209", "422 Auburn Ave, Buffalo, NY 14213", "10 Ithaca St, Buffalo, NY 14207",
    "12 Main St, Lansing, NY 14850", "1 Main St, Town of Ithaca, NY 14850", "5 Main St Lansing NY 14850",
    # the City's own addresses too: its words never place a lot in the City (only its parcel map does)
    "408 Franklin St, Ithaca, NY 14850", "106 Ithaca Rd Ithaca NY 14850", "120 N Cayuga St\r\nIthaca, NY 14850",
    "401 E State St, Ithaca, NY 14850-1234, USA", "401 E State St, Ithaca, NY, 14850", "x, ny 14850.",
    "1 Main St NY 14201",                                                    # no town: the ZIP code is New York's
    "20 Middle Neck Rd, Great Neck, NY 11021",                               # Nassau County: the Uniform Code
    "1 Main St, Mineola, NY 11501", "1 Main St, Inwood, NY 11096",          # USPS sorts 110 and 115 by Queens: Nassau
    "1 Main St, Fishers Island, NY 06390", "1 Main St, Yonkers, NY 10704",
])
def test_an_address_ending_with_new_york_and_its_zip_code_is_the_state_s_codes_alone(address):
    assert place_for_address(address).key == "new_york/new_york_statewide"


@pytest.mark.parametrize("blank", [None, "", "   ", "Enter address here", "enter address here", "\n"])
def test_no_address_is_no_place(blank):
    assert place_for_address(blank) is None


@pytest.mark.parametrize("address", [
    "350 5th Ave, New York, NY 10118", "30-10 Steinway St, Astoria, NY 11103", "Glen Oaks, NY 11004",
    "1 Main St, Floral Park, NY 11005", "1 Main St, Kew Gardens Hills, NY 11367", "1 Main St, Bronx, NY 10463",
    "1 Main St, Staten Island, NY 10314", "1 Main St, Brooklyn, NY 11201", "1 Main St, Far Rockaway, NY 11691",
    "1 Main St, Jamaica, NY 11432", "1 Main St, Buffalo, NY 10001"])       # the ZIP code decides, never the town
def test_new_york_city_is_refused_by_its_zip_code(address):
    with pytest.raises(NotCovered, match="New York City has its own building code"):
        place_for_address(address)


@pytest.mark.parametrize("address", ["1 Main St, Floral Park, NY 11001", "1 Main St, New Hyde Park, NY 11040"])
def test_a_zip_code_shared_with_new_york_city_is_refused(address):
    with pytest.raises(NotCovered, match="shared by New York City"):
        place_for_address(address)


@pytest.mark.parametrize("address", ["10 Elm St, Portland, ME 04101", "14201 Elm St, Dallas, TX 75201",
                                     "10 Elm St, New London, CT 06320", "1 Main St, Ithaca, MI 48847",
                                     "1 Main St, Ithaca, NY 90210", "1 Elm St, Dallas, TX 14201",
                                     "1 Main St, Ithaca, MI 14850", "1 Main St Ct 14850", "1 Main St, Ithaca, NY 06830",
                                     "1 Main St, Ithaca, FL 33101"])
def test_another_state_or_a_state_and_zip_code_that_disagree_is_refused(address):
    with pytest.raises(OtherState, match="check the address|a state Gordium doesn't check yet"):
        place_for_address(address)


@pytest.mark.parametrize("address", [
    "10 Elm St", "Buffalo", "350 5th Ave, New York", "288 Linwood Ave, Buffalo, NY", "1 Main St, Rochester, NY",
    "100 State St, Rochester, New York 14614", "106 Ithaca Rd, Ithaca, N.Y 14850", "401 E State St, 14850",
    "1 Main St, Buffalo 14201", "1 Main St CT", "1 Main St, Ithaca, NY 14850, Apt 2", "1 Main St St 14850",
    "1 Main St, Ithaca, NY 148501", "1 Main St, Ithaca, NY14850", "Brooklyn, NY"])
def test_an_address_without_a_state_s_two_letters_and_a_zip_code_at_its_end_is_asked_for(address):
    with pytest.raises(NoStateZip, match="with its town, state and ZIP code"):
        place_for_address(address)


def test_the_ending_read_is_exactly_the_state_and_the_zip_code():
    assert state_zip("1 Main St\nIthaca, NY 14850-1234\nUSA") == ("ny", "14850")
    assert state_zip("1 Main St, Ithaca, NY 14850 Apt 2") is None
    assert state_zip("1 Main St, Ithaca, NY 14850 ,") == state_zip("1 Main St, Ithaca, NY 14850..") == ("ny", "14850")
    assert [p.key for p in zoning_places_for_zip("14850")] == ["new_york/ithaca_city"]
    assert zoning_places_for_zip("14209") == [] and zoning_places_for_zip(None) == []


def test_the_state_wide_place_checks_new_york_s_law_alone_with_no_zoning():
    p = place(STATEWIDE)
    assert p.name == "New York State" and p.has_zoning is False
    assert [f"{f.parent.name}/{f.name}" for f in p.inherits] == NY_LAW
    assert all(book is not None for _, book in p.inherited_rulebooks())
    assert p.no_zoning_words.startswith("Gordium has no zoning rulebook for this address's town or city")
    # its use words are its own, in the codes' words, never a city's zoning chart (client-model eval of 2026-12-08)
    assert p.uses_folder == STATEWIDE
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
    bad = copy.deepcopy(good)
    bad["not_covered"][0]["words"] = ["brooklyn"]           # words are never read: refused, never seeming to refuse
    assert any(p.startswith("not_covered[0] needs exactly") for p in statewide_problems(STATEWIDE, bad))
    bad = copy.deepcopy(good)
    bad["addresses"]["state_words"] = ["new york"]
    assert any("names no state's two letters" in p for p in statewide_problems(STATEWIDE, bad))


def test_a_state_wide_place_s_use_words_quote_the_laws_it_inherits_word_for_word():
    """Its own uses.yaml (the Setup form's Use choices there): every source names a law the place inherits and quotes
    that law's book exactly, checked where the code cache holds the books (here every quote, or each listed as not
    checked: never passed); a use words file that names no law, a law not inherited, or a quote not in the book is
    refused, and a place with no use words at all is too."""
    problems, skipped = statewide_use_problems(STATEWIDE)
    assert problems == []
    entries = load(STATEWIDE / "4_term_definitions/uses.yaml")
    sources = [s for e in entries.values() for s in e["sources"]]
    assert {s["law"] for s in sources} == set(NY_LAW[:2])                   # the Residential and Building Codes
    assert len(skipped) in (0, len(sources))                                # every quote checked, or none (no cache)
    bad = copy.deepcopy(entries)
    bad["dormitory"]["sources"][0]["law"] = "new_york/ithaca_city"          # a zoning place's words: not inherited
    del bad["nursing_home"]["sources"][0]["law"]
    bad["hotel_motel"]["sources"][0]["quote"] = "907.2.11.8 Portable smoke alarms in hotels, motels, and dormitories."
    problems, skipped = statewide_use_problems(STATEWIDE, entries=bad)
    assert any(p.startswith("dormitory: source 1 names law 'new_york/ithaca_city', not one this place inherits")
               for p in problems)
    assert any(p.startswith("nursing_home: source 1 names law None") for p in problems)
    hotel = [p for p in problems if p.startswith("hotel_motel:")]
    if skipped:                                                             # no code cache here: listed, never passed
        assert hotel == [] and any(x.startswith("gov.ny.building.2025.pdf p.289") for x in skipped)
    else:
        assert hotel and "quote isn't at lines 58-58" in hotel[0]
    good = yaml.safe_load((STATEWIDE / "statewide.yaml").read_text(encoding="utf-8"))
    elsewhere = copy.deepcopy(good)
    elsewhere["use_words_from"] = "new_york/no_such_place"
    assert any(p.startswith("use_words_from 'new_york/no_such_place'") for p in statewide_problems(STATEWIDE, elsewhere))
    assert any(p.startswith("no use words") for p in statewide_problems(STATEWIDE.parent / "new_york_state", good))
