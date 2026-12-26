"""A building is never called a house (Linear GOD-164): the checker's noun agrees with the add-in's on every shared
case (test_data/building_words_cases.json, read by BuildingWordsTests.cs too), a has-none claim's words are said of the
building and nothing else in them is reworded, and no reason the routes give (they measure only buildings the Building
Code covers) says "house" outside a Revit tick's quoted name."""

import json
import re
from pathlib import Path

import pytest

from model_measurement import routes
from model_measurement.building_words import named, noun, of_building, outside_quotes
from model_measurement.routes.stops import STAIRS_TO_DO, STAIRS_TO_DO_MARKS, STOPS as ROUTE_STOPS

CASES = json.loads((Path(__file__).resolve().parents[3] / "test_data/building_words_cases.json").read_text(encoding="utf-8"))
HOUSE = re.compile(r"\bhouse\b", re.IGNORECASE)
# each host's ground tick as the host names it: Rhino's tick, and Revit's question (SpotGrades.FinishedQuestion)
HOST_TICKS = ("No regrading near the house", "Spot grades are the finished ground (no regrading near the house)")


@pytest.mark.parametrize("case", CASES["nouns"], ids=lambda c: str(c["use"]))
def test_the_noun_agrees_with_the_add_in_s(case):
    assert noun(case["use"]) == case["expected"]


@pytest.mark.parametrize("case", [c for c in CASES["cases"] if c.get("claim")], ids=lambda c: c["noun"])
def test_a_claim_s_words_agree_with_the_add_in_s(case):
    assert of_building(case["words"], case["noun"]) == case["expected"]


def test_a_claim_s_words_are_said_of_the_building_and_nothing_else_is_reworded():
    from model_measurement.interior import has_none
    said = has_none.words("basement")
    assert said == "the model says the house has no basements"
    assert of_building(said, "building") == "the model says the building has no basements"
    assert of_building(said, "house") == said
    # a room or level named by its own name stays as the model names it (review round 1, finding 3)
    named_room = "the model says the house has no basements, yet room Pool House on Carriage House Level is below"
    assert of_building(named_room, "building") == \
        "the model says the building has no basements, yet room Pool House on Carriage House Level is below"


def test_a_name_is_quoted():
    assert named("Gordium: This house has no ramps") == '"Gordium: This house has no ramps"'
    assert "house" not in outside_quotes('x "a house" y') and "x" in outside_quotes('x "a house" y')


@pytest.mark.parametrize("key", sorted(ROUTE_STOPS))
def test_no_route_reason_calls_the_building_a_house(key):
    assert not HOUSE.search(outside_quotes(ROUTE_STOPS[key])), key


def test_the_ways_and_the_stairs_to_do_name_each_tick_in_quotes():
    for words in [*routes.WAY_WORDS.values(), STAIRS_TO_DO]:
        assert not HOUSE.search(outside_quotes(words)), words
    for mark in STAIRS_TO_DO_MARKS:
        if "house" in mark:
            assert named(mark) in STAIRS_TO_DO, mark


@pytest.mark.parametrize("key", sorted(ROUTE_STOPS))
def test_a_host_s_tick_is_named_as_the_host_names_it(key):
    """A host's ground tick, wherever a reason names it, is quoted whole, never reworded into a box that isn't there
    (review round 3): Rhino's "No regrading near the house", or Revit's question in Project details (the add-in's
    SpotGrades.FinishedQuestion, GOD-218 PR 2), which a Revit-only reason (ground_spots_not_finished: Revit's plain
    spot grades) names alone. "regrading" is never said outside a host's quoted name."""
    words = ROUTE_STOPS[key]
    if re.search(r"regrading", words, re.IGNORECASE):
        assert any(named(tick) in words for tick in HOST_TICKS), key
        # each host a reason sends the architect to has its own tick named whole (skeptic, this round)
        if "Rhino" in words:
            assert named(HOST_TICKS[0]) in words, key
        if "Project details" in words:
            assert named(HOST_TICKS[1]) in words, key
        assert not re.search(r"regrading", outside_quotes(words), re.IGNORECASE), key
