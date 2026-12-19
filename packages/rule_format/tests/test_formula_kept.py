"""evaluate()'s work from a formula's text alone kept once per text (formula._fixed), and its type check once per text
and the kinds of the measures it names (formula._typed): the same answer as working both out on every call, which is
how evaluate did it before (docs/decisions/2026-12-06_check_speed.md, speed-up 8). The old way is copied here and set
against the new on every formula of every rulebook in the repo, each with values and kinds of every sort."""

import ast
import random
from pathlib import Path

import pytest
import yaml

from rule_format import formula
from rule_format.formula import EvaluationError, MissingMeasure, _eval, _plain, _type, _Undescribed, _Unknown, _Mismatch
from rule_format.rulebook import REPO

FIELDS = ("check", "applies_when", "when", "met_when")


def _old_evaluate(text, values, kinds):
    """evaluate() as it was: the type check and the walk for floats done afresh on every call."""
    body = formula.parse(text).body
    try:
        _type(body, kinds)
    except _Undescribed as e:
        raise MissingMeasure(e.name) from None
    except _Mismatch as e:
        raise EvaluationError(str(e)) from None
    result = _eval(body, values, kinds)
    if isinstance(result, _Unknown):
        raise MissingMeasure(result.name)
    floats = any(isinstance(n, ast.Constant) and type(n.value) is float
                 or isinstance(n, ast.BinOp) and isinstance(n.op, ast.Div)
                 or isinstance(n, ast.Name) and type(values.get(n.id)) is float for n in ast.walk(body))
    return _plain(result, floats)


def _texts():
    """Every formula text in the repo's rule files (each field a formula is written in), in a stable order."""
    found = set()

    def walk(x):
        if isinstance(x, dict):
            for k, v in x.items():
                if k in FIELDS and isinstance(v, str) and v.strip():
                    found.add(v)
                else:
                    walk(v)
        elif isinstance(x, list):
            for v in x:
                walk(v)
    for path in sorted((REPO / "regulations/jurisdictions").rglob("*.yaml")):
        if "_rules" not in path.as_posix():
            continue
        walk(yaml.safe_load(path.read_text(encoding="utf-8")))
    return sorted(t for t in found if _parses(t))


def _parses(text):
    try:
        formula.parse(text)
        return True
    except formula.FormulaError:
        return False


def _outcome(fn, text, values, kinds):
    try:
        got = fn(text, values, kinds)
        return ("value", type(got).__name__, got)
    except (MissingMeasure, EvaluationError, ArithmeticError) as e:
        return ("raised", type(e).__name__, str(e))


def _settings(text, rng, n):
    """n (values, kinds) for the formula's names: each name a number, a yes/no or a set of texts, or undescribed;
    its value fitting, missing, None, the wrong sort, a float or an int, negative, not a number."""
    named = sorted(formula.names(text))
    words = sorted(formula.strings(text)) or ["a"]
    for _ in range(n):
        kinds, values = {}, {}
        for name in named:
            kind = rng.choice(["number", "number", "boolean", "text", None])
            if kind == "text":
                kinds[name] = frozenset(rng.sample(words, rng.randint(1, len(words))) + ["other"])
            elif kind is not None:
                kinds[name] = kind
            values[name] = rng.choice([0, 1, 2.5, 3, 10, 35.0, 100, -1, float("nan"), None, True, False,
                                       rng.choice(words), "other", rng.uniform(0, 200), rng.randint(0, 200)])
            if rng.random() < 0.15:
                del values[name]
        yield values, kinds


TEXTS = _texts()


def test_there_are_formulas_to_walk():
    assert len(TEXTS) > 300


@pytest.mark.parametrize("part", range(4))
def test_every_formula_evaluates_as_it_did_with_its_work_done_afresh(part):
    """Each formula, with 8 settings of values and kinds, one after another (so a type check kept for one kind of a
    name is never handed to another), evaluates to exactly what the old way gives: the same value of the same type,
    or the same error with the same words."""
    rng = random.Random(1218 + part)
    for text in TEXTS[part::4]:
        for values, kinds in _settings(text, rng, 8):
            new, old = _outcome(formula.evaluate, text, values, kinds), _outcome(_old_evaluate, text, values, kinds)
            assert new == old or (new[2] != new[2] and old[2] != old[2]), (text, values, kinds, new, old)


def test_a_type_check_is_kept_by_the_kinds_of_the_names_not_the_text_alone():
    """The same text, its measure a number then a text: kept by the text alone, the second would pass the first's
    check and be worked out as a number."""
    text = "x >= 3"
    assert formula.evaluate(text, {"x": 4}, {"x": "number"}) is True
    with pytest.raises(EvaluationError):
        formula.evaluate(text, {"x": "a"}, {"x": frozenset({"a"})})
    with pytest.raises(MissingMeasure):
        formula.evaluate(text, {"x": 4}, {})                       # undescribed: missing, as before
    assert formula.evaluate(text, {"x": 4}, {"x": "number"}) is True


def test_a_float_value_still_makes_a_float_whatever_was_kept_for_the_text():
    """Whether the answer is a float reads the values each call (only what is written in the text is kept)."""
    text = "max(a, b)"
    kinds = {"a": "number", "b": "number"}
    assert type(formula.evaluate(text, {"a": 1, "b": 2}, kinds)) is int
    assert type(formula.evaluate(text, {"a": 1.0, "b": 2}, kinds)) is float
    assert type(formula.evaluate(text, {"a": 1, "b": 2}, kinds)) is int
    assert type(formula.evaluate("a / 1", {"a": 2}, kinds)) is float          # a division, written in the text
