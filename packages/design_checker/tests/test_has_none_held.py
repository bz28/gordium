"""A "has none" statement not used (GOD-223), through the whole egress check: held back by the host
(`has_none_held`) or refused by the measuring, its kind's rows say so and why, as the architect's model fix, never
"Gordium doesn't read this yet". Words only: every rule's status and every count is the same with or without it.

The rules are New York State's own rulebook, loaded the only way the checker loads it (through Ithaca)."""

import copy
import json

import pytest

from design_checker import egress
import sys as _sys  # noqa: E402
_sys.path.insert(0, str(__import__("pathlib").Path(__file__).parent))   # test_has_none's house beside this file
from test_has_none import ITHACA, RAMP_RULES, SOURCE, house, run  # noqa: E402

WHY = 'generic model "Box" may be a stair, ramp or ladder'
HELD = [{"kind": "ramp", "why": WHY}]


@pytest.fixture(scope="module")
def found():
    return egress.laws(ITHACA)


def _ramp_items(got):
    return [i for i in got["items"] if i.get("rule") in RAMP_RULES]


def _statuses(got):
    return got["results"], sorted((i["id"], i["status"]) for i in got["items"])


def test_a_statement_held_back_is_said_on_its_rows_as_the_architects_fix(found):
    got = run(found, {**house(), "has_none_held": HELD})
    items = _ramp_items(got)
    assert items and all(i["status"] == "needs_review" for i in items)
    for i in items:
        assert i["reason"] == f'Ramps: the ramps aren\'t read yet; the "no ramps" statement isn\'t used: {WHY}', i
        assert [c["kind"] for c in i["causes"]] == ["fix_model"], i["causes"]     # its one fix, never a card per measure
        assert WHY in i["causes"][0]["words"]
        assert i["open"]["gordium"] is None                                      # never folded as Gordium's gap
    for r in (r for r in got["rows"] if r["rule"] in RAMP_RULES):
        assert r["outcome"] == "needs_review" and WHY in r["reason"]


def test_without_it_the_rows_are_as_before(found):
    got = run(found, house())
    for i in _ramp_items(got):
        assert i["reason"] == "Ramps: the ramps aren't read yet"
        assert i["open"] == {"gordium": "not_read", "kinds": ["ramp"]}


def test_held_back_changes_words_only_never_a_status_or_a_count(found):
    plain, held = run(found, house()), run(found, {**house(), "has_none_held": HELD})
    assert _statuses(held) == _statuses(plain)
    assert len(held["rows"]) == len(plain["rows"])
    assert [(r["rule"], r["outcome"]) for r in held["rows"]] == [(r["rule"], r["outcome"]) for r in plain["rows"]]


def test_a_claim_the_measuring_refuses_is_said_on_its_rows_too(found):
    claim = {"kind": "ramp", "source": SOURCE}
    got = run(found, house(claim, copy.deepcopy(claim)))
    for i in _ramp_items(got):
        assert i["status"] == "needs_review"
        assert i["reason"].startswith('Ramps: the ramps aren\'t read yet; the "no ramps" statement isn\'t used: '
                                      "the model says 2 times that the house has no ramps"), i["reason"]
        assert [c["kind"] for c in i["causes"]] == ["fix_model"]


def test_a_malformed_entry_is_said_as_the_interior_drawing_needing_review(found):
    got = run(found, {**house(), "has_none_held": [{"kind": "ramp"}]})
    said = [i for i in got["items"] if "has_none_held" in json.dumps(i)]
    assert said and all(i["status"] == "needs_review" for i in said)
    for i in _ramp_items(got):                     # not said, so the rows are as without it
        assert i["reason"] == "Ramps: the ramps aren't read yet"


def test_a_building_row_waiting_on_the_ramps_says_why_the_tick_isnt_used_and_nothing_else_changes():
    # the Building Code's ramp rows wait on the "no ramps" tick (a Setup question): a held tick adds its why to their
    # reason, never to a row waiting on something else, and never changes what any waits on (GOD-223)
    from design_checker import code_scope
    ramp = {"id": "r", "status": "needs_review", "reason": "A person checks this.", "waiting_facts": [code_scope.RAMPS]}
    other = {"id": "o", "status": "needs_review", "reason": "A person checks this.", "waiting_facts": ["elevators"]}
    got = egress._held_words(copy.deepcopy(ramp), {"ramp": WHY + "."})
    assert got == {**ramp, "reason": f'A person checks this. The "no ramps" statement isn\'t used: {WHY}.'}
    assert egress._held_words(copy.deepcopy(other), {"ramp": WHY}) == other
    assert egress._held_words(copy.deepcopy(ramp), None) == ramp
    assert egress._held_words(copy.deepcopy(ramp), {"stair": WHY}) == ramp
