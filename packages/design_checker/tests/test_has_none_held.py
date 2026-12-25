"""A "has none" statement not used (GOD-223), through the whole egress check: held back by the host
(`has_none_held`) or refused by the measuring, its kind's rows say so and why. Words only: every status, count and card is the same with or
without it (whose a row is to settle stays the blockers' own).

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


SAID = f'; the "no ramps" statement isn\'t used: {WHY}'


def _without(x, said):
    """The answer with a held statement's words taken out (and the description's fingerprint, another request's)."""
    if isinstance(x, str):
        return x.replace(said, "")
    if isinstance(x, list):
        return [_without(v, said) for v in x]
    if isinstance(x, dict):
        return {k: _without(v, said) for k, v in x.items() if k not in ("interior_sha256", "has_none_unused")}
    return x


def test_a_statement_held_back_is_said_on_its_rows_and_they_stay_whose_they_were(found):
    got, plain = run(found, {**house(), "has_none_held": HELD}), run(found, house())
    items, before = _ramp_items(got), {i["id"]: i for i in _ramp_items(plain)}
    assert items and all(i["status"] == "needs_review" for i in items)
    for i in items:
        assert i["reason"] == f"Ramps: the ramps aren't read yet{SAID}", i
        # whose it is to settle is the blockers' (a ramp drawn is Gordium's to read, a link the architect's to load):
        # never moved on the words alone (review round 1: never "fix the model" where the model is fine)
        assert i["open"] == before[i["id"]]["open"] == {"gordium": "not_read", "kinds": ["ramp"]}
        assert [c["kind"] for c in i["causes"]] == [c["kind"] for c in before[i["id"]]["causes"]]
    for r in (r for r in got["rows"] if r["rule"] in RAMP_RULES):
        assert r["outcome"] == "needs_review" and WHY in r["reason"]


def test_without_it_the_rows_are_as_before(found):
    got = run(found, house())
    for i in _ramp_items(got):
        assert i["reason"] == "Ramps: the ramps aren't read yet"
        assert i["open"] == {"gordium": "not_read", "kinds": ["ramp"]}


def test_held_back_changes_words_only_never_a_status_a_count_or_a_card(found):
    # the whole answer, the held words taken out, is the plain one's: every status, count, summary line and card
    plain, held = run(found, house()), run(found, {**house(), "has_none_held": HELD})
    assert _statuses(held) == _statuses(plain)
    assert _without(held, SAID) == _without(plain, SAID)


def test_a_claim_the_measuring_refuses_is_said_on_its_rows_too(found):
    claim = {"kind": "ramp", "source": SOURCE}
    got = run(found, house(claim, copy.deepcopy(claim)))
    for i in _ramp_items(got):
        assert i["status"] == "needs_review"
        assert i["reason"] == ('Ramps: the ramps aren\'t read yet; the "no ramps" statement isn\'t used: '
                               "the model says 2 times that the house has no ramps"), i["reason"]
        assert i["open"] == {"gordium": "not_read", "kinds": ["ramp"]}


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
    assert got == {**ramp, "reason": f'A person checks this. "{code_scope.RAMPS_TICK}" is ticked, but isn\'t used: {WHY}.',
                   egress.HELD_ITEM_KEY: {code_scope.RAMPS: WHY}}
    # its card says the tick isn't used, never "not stated for the project" (it is ticked)
    from design_checker import present
    card = present.law_causes({**got, "group": present.LAW_GROUP})
    assert [c["key"] for c in card] == [f"fact:{code_scope.RAMPS}"] and card[0]["kind"] == "mark"
    assert card[0]["words"].endswith(f": ticked, but isn't used: {WHY}") and "not stated" not in card[0]["words"]
    plain = present.law_causes({**ramp, "group": present.LAW_GROUP})
    assert plain[0]["words"].endswith(": not stated for the project")
    assert egress._held_words(copy.deepcopy(other), {"ramp": WHY}) == other
    assert egress._held_words(copy.deepcopy(ramp), None) == ramp
    assert egress._held_words(copy.deepcopy(ramp), {"stair": WHY}) == ramp


@pytest.mark.parametrize("kind, words", [("basement", "basements"), ("sleeping_loft", "sleeping lofts"),
                                         ("ships_ladder", "ship's ladders")])
def test_a_row_also_waiting_on_a_part_not_sent_gains_no_card_and_names_the_ticks_own_kind(found, kind, words):
    # review round 2: a house sending no openings, a tick held back: its rows wait on the openings too, so their
    # reason no longer ends "aren't read yet"; still no card of its own (panel_data), and the statement named is the
    # tick's ("no sleeping lofts", never "no loft rooms")
    def bare(**more):
        d = house()
        d.pop("openings", None)
        return {**d, **more}
    held = [{"kind": kind, "why": WHY}]
    said = f'the "no {words}" statement isn\'t used: {WHY}'
    plain, got = run(found, bare()), run(found, bare(has_none_held=held))
    reasons = [i["reason"] for i in got["items"] if said in (i.get("reason") or "")]
    assert reasons, kind
    assert _without(got, "; " + said) == _without(plain, "; " + said)
    assert not any('"no loft rooms"' in r for r in reasons)


def test_a_why_with_no_words_is_a_problem_never_said():
    from model_measurement.interior import has_none
    assert has_none.held({"has_none_held": [{"kind": "ramp", "why": " . "}]})[0] == {}


# ---- the Building Code's ramp rows, through the whole worker (GOD-223; moved from the twelve-unit eval, which checked
# the real building twice, 256 s on CI): a three-unit multiple dwelling is held to the Building Code (BCNYS 101.2), whose
# 1012 ramp rows wait on the "no ramps" tick. Zoning off: the check here is egress's alone.

BUILDING_WHY = 'generic model "Ramp Box" may be a stair, ramp or ladder'
BUILDING_SAID = f' "Gordium: This house has no ramps" is ticked, but isn\'t used: {BUILDING_WHY}.'


@pytest.fixture(scope="module")
def building_answers():
    """The plain and the held answers of one small Building Code building, as the Revit add-in sends them."""
    from design_checker.__main__ import answer
    import test_worker_interior as worker
    facts = {**worker.FACTS, "use": "multiple_family", "dwelling_units": 3, "zoning_off": True}

    def check(interior):
        reply = answer(json.loads(json.dumps({"id": 1, "cmd": "check_site", "protocol": "1.5", "site": worker.SITE,
                                              "facts": facts, "interior": interior})))
        assert reply["ok"], json.dumps(reply)[:2000]
        return reply["result"]
    return check(house()), check({**house(), "has_none_held": [{"kind": "ramp", "why": BUILDING_WHY}]})


def test_a_building_code_ramp_tick_held_back_is_said_on_its_rows_and_nowhere_else(building_answers):
    plain, held = building_answers
    assert any(s["key"] == "new_york/new_york_state_building" for s in held["sections"])   # the Building Code's
    said = [i for i in held["view"]["items"] if BUILDING_WHY in (i.get("reason") or "")]
    assert said and all(i["status"] == "needs_review" for i in said)
    assert all("1012" in i["id"] for i in said), [i["id"] for i in said]
    assert not any(BUILDING_WHY in (i.get("reason") or "") for i in plain["view"]["items"])


def test_a_building_code_ramp_tick_held_back_changes_words_only_never_a_status_a_count_or_a_card(building_answers):
    # the whole answer, with the held words taken out, is the plain one's: every status, count, ask, card and what each
    # row waits on (its card says ticked, never "not stated")
    plain, held = building_answers
    assert sorted((i["id"], i.get("status")) for i in held["view"]["items"]) == \
        sorted((i["id"], i.get("status")) for i in plain["view"]["items"])

    def without(x):
        if isinstance(x, str):
            return x.replace(BUILDING_SAID, "").replace(f": ticked, but isn't used: {BUILDING_WHY}",
                                                        ": not stated for the project")
        if isinstance(x, list):
            return [without(v) for v in x]
        if isinstance(x, dict):            # the request's fingerprint, and the held words it carries
            return {k: without(v) for k, v in x.items() if k not in ("interior_sha256", "has_none_unused")}
        return x
    assert without(held) == without(plain)
