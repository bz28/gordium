"""The construction type fact (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, B2): `building.construction_type`,
the type of construction as BCNYS 602 classifies it, stated by the architect (the Revit mark Gordium: Construction type
on Project Information), never worked out from the model. Optional: left blank, only the rules that read it need
review, and it never decides which book covers the building. Plain code, no AI."""

import re

import pytest
import yaml

from design_checker import code_scope
from rule_format.rulebook import REPO

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
MARKS = REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs"


@pytest.mark.parametrize("kind", code_scope.CONSTRUCTION_TYPES)
def test_each_type_as_602_names_it_reaches_the_rules(kind):
    assert code_scope.building_measures({"construction_type": kind})["construction_type"] == kind


def test_the_types_are_602s_and_table_601s_columns_every_one():
    assert code_scope.CONSTRUCTION_TYPES == ("IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT",
                                             "VA", "VB")
    # the book's own names for Type IV's four (602.4.1 to 602.4.4 headings) and Type V's (602.5)
    labels = yaml.safe_load((NY / "3_section_labels/gov.ny.building.2025.yaml").read_text(encoding="utf-8"))["labels"]
    quotes = " ".join(s["quote"] for k in ("602.4.1", "602.4.2", "602.4.3", "602.4.4") for s in labels[k]["sources"])
    for name in ("Type IV-A", "Type IV-B", "Type IV-C", "Type IV-HT"):
        assert name in quotes, name


@pytest.mark.parametrize("blank", [{}, None, {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r"}])
def test_a_blank_type_is_never_read_as_any_type(blank):
    assert "construction_type" not in code_scope.building_measures(blank)


@pytest.mark.parametrize("typed", ["Type VB", "V-B", "vb", "5B", "", "VC", 5, True, ["VB"]])
def test_a_type_typed_otherwise_is_never_read_as_one(typed):
    """Never read as the type nearest it: left out, so its rules need review (the add-in names it to correct)."""
    assert "construction_type" not in code_scope.building_measures({"construction_type": typed})


def test_the_type_never_decides_which_book_covers_the_building():
    values = {"use": "multiple_dwelling", "stories": 3, "dwelling_units": 12}
    without = code_scope.decide(values, {"occupancy_groups": ["R-2"]})
    for kind in ("VB", "IA", "not a type"):
        got = code_scope.decide(values, {"occupancy_groups": ["R-2"], "construction_type": kind})
        assert got["code"] == without["code"] and got["why"] == without["why"], kind
    assert "construction_type" in code_scope.NOT_FOR_DECIDING


def test_its_mark_feeds_it_and_lists_exactly_the_types():
    assert code_scope.FACTS["construction_type"] == "construction_type"
    assert code_scope.MARK["construction_type"] == "Gordium: Construction type"
    assert code_scope.field_of("construction_type") == "building.construction_type"
    text = MARKS.read_text(encoding="utf-8")
    assert '"Gordium: Construction type"' in text and '"building.construction_type"' in text
    table = re.search(r"class ConstructionTypeWords\s*\{(.*?)\n\}", text, re.S).group(1)
    assert re.findall(r'\("([^"]+)", "([^"]+)"\)', table) == [(k, k) for k in code_scope.CONSTRUCTION_TYPES]
    assert '(MoreThanOne, "mixed")' in table and code_scope.CONSTRUCTION_MIXED == "mixed"    # B3: more than one type


def test_the_measure_is_recorded_stated_and_a_classification():
    record = yaml.safe_load((NY / "5_building_code_rules/drafted/records/proposed_measures.yaml").read_text(
        encoding="utf-8"))["construction_type"]
    assert record["stated"] is True and record["fact"] == "classification" and record["unit"] == "text"
    assert tuple(record["values"]) == code_scope.CONSTRUCTION_ANSWERS == code_scope.CONSTRUCTION_TYPES + ("mixed",)


def test_setup_facts_tries_every_type_once_a_rule_reads_it():
    """Review round 1: the setup facts list (which facts can still settle a row) tries each of the twelve types."""
    from design_checker import setup_facts
    assert setup_facts.ANSWERS["construction_type"] == code_scope.CONSTRUCTION_TYPES


def test_more_than_one_type_is_stated_and_shown_as_such():
    """#493's live-eval to-do (B3): a building of more than one type is an answer of its own, read as stated (never
    unreadable, never one of the twelve), and the permit set's G-001 says so."""
    got, bad = code_scope._given({"construction_type": "mixed"})
    assert got == {"construction_type": "mixed"} and not bad
    from permit_sheets import building
    got = {"interior": {"building": {"construction_type": "mixed"}}, "laws": []}
    rows = {r[0]: r[1:] for r in building.project_data(got, {"title": "t"}, (False, ""))}
    assert rows["Construction type"] == ("more than one type (stated)", None)
