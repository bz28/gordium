"""The "has none" statements a host held back (`has_none_held`, GOD-223): words only, never a claim. Optional (left
out: as before); a malformed entry is one of the description's problems, never dropped unsaid; the measured output
gives each part kind whose statement isn't used, held back or refused, with why (`has_none_unused`)."""

import copy

import pytest

from model_measurement.interior import UNUSED, measure
from model_measurement.interior import has_none

WHY = 'generic model "Box" may be a stair, ramp or ladder'


def house(**more):
    d = {"format": "gordium.interior/1", "units": "in",
         "rooms": [{"id": "b", "name": "Bedroom", "sleeping": True, "floor": [[0, 0], [120, 0], [120, 120], [0, 120]],
                    "floor_elevation": 0, "ceiling_height": 96}],
         "openings": [], "doors": [], "stairs": [], "guards": []}
    d.update(more)
    return d


def test_a_kind_held_back_is_said_with_why_and_never_claimed():
    got = measure(house(has_none_held=[{"kind": "ramp", "why": WHY}]))
    assert got[UNUSED] == {"ramp": WHY}
    assert got["parts"].get("ramp") is None and "ramp" not in got["has_none"]     # never a claim: still not read
    assert not any("held back" in p for p in got["problems"])


def test_left_out_nothing_is_held_and_the_output_is_as_before():
    plain = measure(house())
    assert UNUSED not in plain
    assert has_none.held(house()) == ({}, [])


def test_the_parts_are_the_same_with_or_without_it():
    plain, held = measure(house()), measure(house(has_none_held=[{"kind": "ramp", "why": WHY},
                                                                {"kind": "basement", "why": "a room isn't read"}]))
    assert {k: v for k, v in held.items() if k != UNUSED} == plain
    assert held[UNUSED] == {"ramp": WHY, "basement": "a room isn't read"}


def test_a_sleeping_loft_held_back_names_both_its_part_kinds():
    assert measure(house(has_none_held=[{"kind": "sleeping_loft", "why": WHY}]))[UNUSED] == \
        {"sleeping_loft": WHY, "loft_room": WHY}


@pytest.mark.parametrize("held, said", [
    ({"kind": "ramp"}, "entry #1 of the statements held back"),
    ({"kind": "ramp", "why": "  "}, "entry #1 of the statements held back"),
    ({"kind": "ramp", "why": WHY, "source": "x"}, "entry #1 of the statements held back"),
    ({"why": WHY}, "entry #1 of the statements held back"),
    ("ramp", "entry #1 of the statements held back"),
    ({"kind": "porch", "why": WHY}, "not a kind the model can say it has none of"),
])
def test_a_malformed_entry_is_a_problem_never_dropped_unsaid(held, said):
    got = measure(house(has_none_held=[held]))
    assert UNUSED not in got
    assert any(said in p for p in got["problems"]), got["problems"]


def test_not_a_list_is_a_problem():
    got = measure(house(has_none_held={"kind": "ramp", "why": WHY}))
    assert UNUSED not in got and any("can't be read" in p and "has_none_held" in p for p in got["problems"])


def test_a_kind_held_twice_is_a_problem_and_not_said():
    got = measure(house(has_none_held=[{"kind": "ramp", "why": WHY}, {"kind": "ramp", "why": "another"}]))
    assert UNUSED not in got and any("held back 2 times" in p for p in got["problems"])


def test_a_kind_held_and_claimed_is_a_problem_and_the_claim_is_read_as_given():
    claim = {"kind": "ramp", "source": "none drawn: A-2"}
    got = measure(house(has_none=[claim], has_none_held=[{"kind": "ramp", "why": WHY}]))
    assert any("also that it held that statement back" in p for p in got["problems"])
    assert "ramp" in got["has_none"] and UNUSED not in got
    assert got["parts"]["ramp"] == measure(house(has_none=[claim]))["parts"]["ramp"]


def test_a_claim_the_measuring_refuses_is_said_as_not_used_too():
    claim = {"kind": "ramp", "source": "none drawn: A-2"}
    got = measure(house(has_none=[claim, copy.deepcopy(claim)]))
    assert got[UNUSED]["ramp"].startswith("the model says 2 times that the house has no ramps")


@pytest.mark.parametrize("extra", [
    {"has_none_held": [{"kind": "patio_cover", "why": "a roof may be one"}]},
    {"has_none_held": [{"kind": "deck_porch_or_cantilever_over_escape_opening", "why": "a deck may be one"}]},
    {"has_none": [{"kind": "patio_cover", "source": " "}]},                 # refused, no has_none_held at all
    {"has_none": [{"kind": ["ramp"], "source": "A-2"}], "has_none_held": [{"kind": "ramp", "why": "x"}]}])
def test_kinds_with_no_part_rows_and_odd_claims_never_stop_the_measuring(extra):
    # review round 1 of GOD-223: patio covers and porches have openings, not part rows (KINDS' `parts`), and a claim
    # whose kind isn't a string is the claim's own problem: each measured, never a crash
    from model_measurement.interior import measure
    d = house(**extra)
    got = measure(d)
    assert isinstance(got["problems"], list)
    assert set(got.get("has_none_unused") or {}) <= {"ramp"}


def test_a_refusals_words_on_the_rows_drop_the_shared_tail():
    from model_measurement.interior import has_none
    d = house(has_none=[{"kind": "ramp", "source": "A-2"}, {"kind": "ramp", "source": "A-4"}])
    why = has_none.unused(d)["ramp"]
    assert why and not why.endswith(has_none.TAKEN_TAIL) and "it isn't taken" not in why
