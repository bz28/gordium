"""parts._stop_kept: _stop's answer kept by everything it is worked from (the rule's formula texts, whether it is a
flag, and the value, type and kind of each measure those texts name), so _waits works each distinct question once
(docs/decisions/2026-12-06_check_speed.md, kind 1: the very same answer). Pinned three ways: the kept answer equals
_stop's on every per-part rule of two rulebooks under many settings; the key tells apart every value formula.evaluate
tells apart and ignores only what it never reads; and _waits asks _stop once per distinct key (fails on revert)."""

import itertools

import pytest

from rule_format import parts
from rule_format.rulebook import REPO, Context, _kinds, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
MAINE = REPO / "regulations/jurisdictions/maine/maine_state"
BOOKS = [(NY / "5_building_code_rules/drafted/general.yaml", NY),
         (MAINE / "5_building_code_rules/drafted/general.yaml", MAINE)]


@pytest.fixture(scope="module")
def books():
    out = []
    for path, place in BOOKS:
        allowed = Context.for_jurisdiction(place).allowed()
        rules = [r for r in load(path)["rules"] if parts.is_part_rule(r)]
        out.append((rules, allowed))
    return out


def _settings(rule, kinds):
    """A spread of values for the measures the rule reads: none, zero, small and large numbers (int and float, -0.0),
    yes and no, every allowed text (a few), and a value of the wrong kind."""
    try:
        names = sorted(parts.formula_names(rule))
    except Exception:                      # noqa: BLE001  (a rule that can't be read: _stop says so, below)
        names = []
    choices = {}
    for n in names:
        kind = kinds.get(n)
        if kind == "number":
            choices[n] = [None, 0, 0.0, -0.0, 1, 2.5, 30, 1e6, float("nan"), True]
        elif kind == "boolean":
            choices[n] = [None, True, False, 1]
        elif isinstance(kind, frozenset):
            choices[n] = [None, *sorted(kind)[:3], "not one of them"]
        else:
            choices[n] = [None, 1, True, "x"]
    combos = []
    for i, n in enumerate(names):                # each measure through its choices, the others at a few fixed points
        for base in (None, 0, 1):
            for v in choices[n]:
                combos.append({**{m: (base if kinds.get(m) == "number" else None) for m in names}, n: v})
    combos += [dict(zip(names, vs)) for vs in itertools.islice(itertools.product(*choices.values()), 64)]
    return combos


def test_the_kept_answer_is_stops_on_every_part_rule(books):
    parts._STOPS.clear()
    tried = 0
    for rules, allowed in books:
        for rule in rules:
            kinds = _kinds(allowed, parts.measure_kinds(rule.get("for_each")))
            for values in _settings(rule, kinds):
                values = {**values, "unread_fact": 7}
                want = parts._stop(rule, values, kinds)
                assert parts._stop_kept(rule, values, kinds) == want, (rule["id"], values)
                assert parts._stop_kept(rule, dict(values), kinds) == want, (rule["id"], values)   # kept, the same
                tried += 1
    assert tried > 1000
    assert parts._STOPS                                # answers were kept (the key could be made)


def _rule(check="x >= 3", **more):
    return {"id": "t", "kind": "rule", "for_each": "story", "check": check, **more}


KINDS = {"x": "number", "y": "number", "b": "boolean"}


def test_the_key_tells_apart_what_evaluate_does_and_only_that():
    key = parts._stop_key
    r = _rule("x >= 3 and b")
    assert key(r, {"x": 1, "b": True}, KINDS) != key(r, {"x": 1.0, "b": True}, KINDS)     # int and float
    assert key(r, {"x": 1, "b": True}, KINDS) != key(r, {"x": True, "b": True}, KINDS)    # 1 and True
    assert key(r, {"x": 0.0, "b": True}, KINDS) != key(r, {"x": -0.0, "b": True}, KINDS)  # every bit of a float
    assert key(r, {"x": 1, "b": True}, KINDS) != key(r, {"x": 1, "b": True}, {**KINDS, "x": "boolean"})   # its kind
    assert key(r, {"x": 1}, KINDS) == key(r, {"x": 1, "b": None}, KINDS)     # absent and None: evaluate reads both so
    assert key(r, {"x": 1, "y": 5}, KINDS) == key(r, {"x": 1, "y": 6}, KINDS)   # a measure the rule never names
    assert key(r, {"x": 1}, KINDS) != key(_rule("x >= 4 and b"), {"x": 1}, KINDS)          # another formula
    assert key(r, {"x": 1}, KINDS) != key({**r, "kind": "flag"}, {"x": 1}, KINDS)          # a flag
    assert key(r, {"x": 1}, KINDS) != key({**r, "applies_when": "y > 1"}, {"x": 1}, KINDS)
    assert key(r, {"x": 1}, KINDS) != key({**r, "review_when": [{"when": "y > 1"}]}, {"x": 1}, KINDS)


def test_a_measure_named_like_a_function_is_in_the_key():
    """Review round 1: formula.names leaves out a name that is also called (`min(x, 1)`), but evaluate reads a bare
    `min` as a measure: keyed by formula.names, min = 1 was answered from min = 5's pass."""
    r = _rule("min >= 3 and min(x, 1) >= 0")
    kinds = {**KINDS, "min": "number"}
    assert parts._stop_key(r, {"x": 1, "min": 5}, kinds) != parts._stop_key(r, {"x": 1, "min": 1}, kinds)
    parts._STOPS.clear()
    assert parts._stop_kept(r, {"x": 1, "min": 5}, kinds) == (None, "pass")
    assert parts._stop_kept(r, {"x": 1, "min": 1}, kinds) == (None, "fail")


def test_what_cant_be_a_key_is_worked_afresh():
    assert parts._stop_key(_rule("x >= ("), {"x": 1}, KINDS) is None                 # a formula that can't be read
    assert parts._stop_key(_rule("x in y"), {"x": 1, "y": [1, 2]}, KINDS) is None    # a list: no key
    assert parts._stop_key({**_rule(), "check": 3}, {"x": 1}, KINDS) is None         # not text
    assert parts._stop_kept(_rule("x >= ("), {"x": 1}, KINDS) == parts._stop(_rule("x >= ("), {"x": 1}, KINDS)


def test_waits_asks_each_distinct_question_once(monkeypatch):
    """The speed-up itself: _waits worked twice on the same row, with readings the rule doesn't read, asks _stop once
    per distinct key, never once per combination and call (reverting _stop_kept fails this)."""
    parts._STOPS.clear()
    calls = []
    real = parts._stop
    monkeypatch.setattr(parts, "_stop", lambda *a: calls.append(1) or real(*a))
    rule = _rule("x >= 3 and b")
    combos = [({"q": n}, {"unread": n}) for n in range(4)]      # four readings of a measure the rule doesn't name
    allowed = {"x": "number", "b": "boolean"}
    first = parts._waits(rule, {}, allowed, combos)
    asked = len(calls)
    # x unknown; x tried at 0, 3 and 4 (_samples); at 3 and 4, b unknown, tried both ways: 8 questions, not 8 x 4
    assert asked == 8
    assert first[0] == ["x", "b"]
    assert parts._waits(rule, {}, allowed, combos) == first
    assert len(calls) == asked
