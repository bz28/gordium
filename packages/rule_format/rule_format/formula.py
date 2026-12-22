"""The small, fixed formula language rules are written in.

Formulas use everyday math notation and are parsed with Python's own parser,
then checked against a strict whitelist. Anything not listed here is rejected.

    rear_yard >= max(min(0.25 * lot_depth, 50), 20)
    use in ["one_family_detached", "church"]
    parking_spaces >= (1 if sleeping_rooms <= 3 else 2)

Allowed: numbers, quoted text, measure names, + - * / (numbers only), comparisons
(< <= > >= between numbers; == != between two numbers or two texts), `in` / `not in` a [list]
of numbers or texts, and / or / not (true/false tests combine only with these), `a if condition else b`
(two numbers or two texts), min() and max() of two or more numbers. The kinds each operator takes are one
table, result_type, used both to check rule files (type_of) and when a formula is worked out.
A yes/no measure is used on its own: `adu_separate_entrance`, `not accessory_in_front_yard`.

Numbers are worked out exactly, as the decimals they are written as (0.2 * 132 is 26.4, not the binary
26.400000000000002), and a comparison treats two numbers within AT_LIMIT of each other as equal: a design
exactly at a limit complies with "at least" / "at most" (and not with "more than" / "less than"), even when
its measurement carries float noise from the geometry. AT_LIMIT is a millionth of a foot (or a billionth of
the number, if larger): far below anything measurable, so a real violation always fails.
"""

import ast
import math
from fractions import Fraction
from functools import lru_cache

MAX_LENGTH = 2000          # Table 506.2's area per story (A_t + NS × I_f by type, and 506.1.3's one-story band for a basement: BCNYS 506.2.1); before it, B-4's 28 uses (chart p.4)
NAMES_KEPT = 4096          # formula texts whose measure names are kept (a city has a few hundred)
FUNCTIONS = {"min": min, "max": max}
AT_LIMIT_ABSOLUTE = Fraction(1, 10 ** 6)       # two numbers this close count as equal (ft, sq ft, counts)
AT_LIMIT_RELATIVE = Fraction(1, 10 ** 9)       # ... or this close relative to the larger, for big numbers

_ARITHMETIC = {ast.Add: lambda a, b: a + b, ast.Sub: lambda a, b: a - b,
               ast.Mult: lambda a, b: a * b, ast.Div: lambda a, b: a / b}


def _at_limit(a, b) -> Fraction:
    return max(AT_LIMIT_ABSOLUTE, AT_LIMIT_RELATIVE * max(abs(a), abs(b)))


_ORDERING = {ast.Lt: lambda a, b: b - a > _at_limit(a, b), ast.LtE: lambda a, b: a - b <= _at_limit(a, b),
             ast.Gt: lambda a, b: a - b > _at_limit(a, b), ast.GtE: lambda a, b: b - a <= _at_limit(a, b)}
_EQUALITY = {ast.Eq: lambda a, b: a == b, ast.NotEq: lambda a, b: a != b}
_MEMBERSHIP = {ast.In: lambda a, b: a in b, ast.NotIn: lambda a, b: a not in b}
_ALLOWED = (ast.Expression, ast.Constant, ast.Name, ast.Load, ast.List, ast.Tuple,
            ast.BinOp, ast.UnaryOp, ast.USub, ast.Not, ast.BoolOp, ast.And, ast.Or,
            ast.Compare, ast.IfExp, ast.Call,
            *_ARITHMETIC, *_ORDERING, *_EQUALITY, *_MEMBERSHIP)
_CONDITIONS = (ast.Compare, ast.BoolOp)  # plus `not ...`: formulas that can only be true/false


class FormulaError(ValueError):
    """The formula is not valid in the formula language."""


class EvaluationError(ValueError):
    """The formula is valid but these values can't be evaluated (wrong type, divide by zero...)."""


class MissingMeasure(LookupError):
    """A needed measurement is absent or unusable (None, NaN, infinite). Checkers report 'needs review'."""

    def __init__(self, name):
        super().__init__(name)
        self.name = name


@lru_cache(maxsize=None)
def parse(text: str) -> ast.Expression:
    if not isinstance(text, str) or not text.strip():
        raise FormulaError(f"formula must be non-empty text: {text!r}")
    if len(text) > MAX_LENGTH:
        raise FormulaError(f"formula longer than {MAX_LENGTH} characters")
    try:
        tree = ast.parse(text, mode="eval")
        nodes = list(ast.walk(tree))
    except SyntaxError as e:
        raise FormulaError(f"cannot read formula {text!r}: {e.msg}") from None
    except (RecursionError, MemoryError):
        raise FormulaError(f"formula nested too deeply: {text[:40]!r}…") from None
    for node in nodes:
        if not isinstance(node, _ALLOWED):
            raise FormulaError(f"{type(node).__name__} is not allowed in formulas: {text!r}")
        if isinstance(node, ast.Constant) and (type(node.value) not in (int, float, str)
                                               or type(node.value) is not str and not _finite(node.value)):
            raise FormulaError(f"only finite numbers and quoted text are allowed: {text!r}")
        if isinstance(node, ast.Call) and not (
                isinstance(node.func, ast.Name) and node.func.id in FUNCTIONS
                and len(node.args) >= 2 and not node.keywords):
            raise FormulaError(f"only min() / max() of two or more values can be called: {text!r}")
        if isinstance(node, ast.Compare):
            for op, right in zip(node.ops, node.comparators):
                if type(op) in _MEMBERSHIP and not isinstance(right, (ast.List, ast.Tuple)):
                    raise FormulaError(f"'in' needs a [list] on its right: {text!r}")
    return tree


NUMBER, TEXT, BOOL = "number", "text", "bool"       # the three kinds of value a formula works with
ANY_LIST = "list"                                     # an empty [list]: of no kind yet


class _Mismatch(Exception):
    """An operator given operands of kinds it doesn't take (wrong for every value)."""


class _Undescribed(Exception):
    """A measure with no description: nothing about it can be told."""

    def __init__(self, name):
        super().__init__(name)
        self.name = name


def _kind_type(kind) -> str | None:
    """A measure's description as a formula type: number, text or bool (None: no description)."""
    if kind == "number":
        return NUMBER
    if kind == "boolean":
        return BOOL
    if kind == "text" or isinstance(kind, (set, frozenset)):
        return TEXT
    return None


def result_type(rule: str, operands: list[str]) -> str:
    """THE type rules of the language, one place, used by both the rule-file check (type_of) and the evaluation:
    given an operator and its operands' kinds, the kind of its result, or _Mismatch. The language is kept small:
    true/false tests combine only with and / or / not (never ==, !=, in, arithmetic or an if's branches).

        arithmetic (+ - * /), minus, min(), max()    numbers            -> number
        <  <=  >  >=                                  two numbers        -> true/false
        ==  !=                                        two numbers, or two texts -> true/false
        in / not in [list]                            a number or text, and a list of that kind -> true/false
        not, and, or                                  true/false tests   -> true/false
        a if test else b                              a true/false test, and two numbers or two texts -> that kind
        [a, b, ...]                                   numbers, or texts  -> a list of that kind
    """
    def need(ok, why):
        if not ok:
            raise _Mismatch(why)

    if rule in ("arithmetic", "minus", "min/max"):
        need(all(t == NUMBER for t in operands),
             {"arithmetic": "arithmetic needs numbers", "minus": "a minus sign needs a number",
              "min/max": "min() and max() take numbers"}[rule])
        return NUMBER
    if rule == "ordering":
        need(operands == [NUMBER, NUMBER], "<, <=, >, >= compare numbers")
        return BOOL
    if rule == "equality":
        need(operands[0] in (NUMBER, TEXT) and operands[0] == operands[1],
             "== and != compare two numbers or two texts (true/false tests combine with and/or/not)")
        return BOOL
    if rule == "membership":
        need(operands[0] in (NUMBER, TEXT) and operands[1] in ("list of " + operands[0], ANY_LIST),
             "'in' needs a number or text and a list of the same kind")
        return BOOL
    if rule in ("not", "and/or"):
        need(all(t == BOOL for t in operands),
             "'not' needs a true/false test" if rule == "not" else "and/or need true/false tests")
        return BOOL
    if rule == "if":
        need(operands[0] == BOOL, "an if needs a true/false test")
        need(operands[1] in (NUMBER, TEXT) and operands[1] == operands[2],
             "both branches of an if must give two numbers or two texts")
        return operands[1]
    if rule == "list":
        need(all(t in (NUMBER, TEXT) for t in operands) and len(set(operands)) <= 1,
             "a list holds numbers, or texts, not a mix")
        return "list of " + operands[0] if operands else ANY_LIST
    raise _Mismatch(f"unsupported expression {rule}")


def _rule_of(node, op=None) -> str:
    """Which of the type rules an expression (or one comparison of a chain, `op`) follows."""
    op = op if op is not None else getattr(node, "op", None)
    if isinstance(node, ast.BinOp):
        return "arithmetic"
    if isinstance(node, ast.UnaryOp):
        return "minus" if isinstance(op, ast.USub) else "not"
    if isinstance(node, ast.BoolOp):
        return "and/or"
    if isinstance(node, ast.Call):
        return "min/max"
    if isinstance(node, ast.IfExp):
        return "if"
    if isinstance(node, (ast.List, ast.Tuple)):
        return "list"
    return ("ordering" if type(op) in _ORDERING else "equality" if type(op) in _EQUALITY else "membership")


def type_of(text: str, kinds: dict) -> str:
    """The formula's kind (number, text, bool), worked out from the measures' descriptions without any values,
    by the language's type rules (result_type). Raises FormulaError where it is wrong for every value (a number
    compared with text, a number used as true/false, true/false compared or in arithmetic) or names a measure with
    no description. Rule files are checked with it, so no frozen rule can be ill-typed; evaluate() checks it too,
    before any value is looked at, so no error every value would give can hide behind a missing measure."""
    try:
        return _type(parse(text).body, kinds)
    except _Undescribed as e:
        raise FormulaError(f"unknown measure '{e.name}' in {text!r}") from None
    except _Mismatch as e:
        raise FormulaError(f"{e}: {text!r}") from None


def _type(node, kinds) -> str:
    match node:
        case ast.Constant(value=v):
            return TEXT if type(v) is str else NUMBER
        case ast.Name(id=name):
            t = _kind_type(kinds.get(name))
            if t is None:
                raise _Undescribed(name)
            return t
        case ast.Compare(left=l, ops=ops, comparators=rights):
            types = [_type(x, kinds) for x in (l, *rights)]
            for op, a, b in zip(ops, types, types[1:]):
                result_type(_rule_of(node, op), [a, b])
            return BOOL
        case ast.List(elts=parts) | ast.Tuple(elts=parts) | ast.Call(args=parts) | ast.BoolOp(values=parts):
            return result_type(_rule_of(node), [_type(x, kinds) for x in parts])
        case ast.BinOp(left=l, right=r):
            return result_type("arithmetic", [_type(l, kinds), _type(r, kinds)])
        case ast.UnaryOp(operand=x):
            return result_type(_rule_of(node), [_type(x, kinds)])
        case ast.IfExp(test=t, body=a, orelse=b):
            return result_type("if", [_type(t, kinds), _type(a, kinds), _type(b, kinds)])
    raise _Mismatch(f"unsupported expression {type(node).__name__}")


def is_condition(text: str) -> bool:
    """True if the formula can only produce true/false (a comparison, and/or, or not), or is a
    single measure name (true/false only if that measure is a yes/no one: see bare_name)."""
    body = parse(text).body
    return (isinstance(body, _CONDITIONS) or isinstance(body, ast.UnaryOp) and isinstance(body.op, ast.Not)
            or isinstance(body, ast.Name))


def bare_name(text: str) -> str | None:
    """The measure name if the whole formula is one measure (a yes/no test on its own), else None."""
    body = parse(text).body
    return body.id if isinstance(body, ast.Name) else None


def names(text: str) -> set[str]:
    """Measure names used in a formula (function names excluded). A new set every call, so a caller may change
    what it got; the walk over the formula is done once per formula text (_names)."""
    return set(_names(text))


@lru_cache(maxsize=NAMES_KEPT)
def _names(text: str) -> frozenset[str]:
    """names, worked out once per formula text. Safe to keep: the answer depends on the text alone (parse is the
    same for the same text), and a frozenset can't be changed by anyone. A formula that doesn't parse raises every
    time (lru_cache never keeps an error). A check, and the start dialog's questions for every district and use, ask
    it tens of thousands of times for a few hundred formulas: each was a full walk of the formula's tree."""
    tree = parse(text)
    called = {n.func.id for n in ast.walk(tree) if isinstance(n, ast.Call)}
    return frozenset(n.id for n in ast.walk(tree) if isinstance(n, ast.Name)) - called


def strings(text: str) -> set[str]:
    """Quoted text values used in a formula (e.g. use names)."""
    return {n.value for n in ast.walk(parse(text)) if isinstance(n, ast.Constant) and isinstance(n.value, str)}


def compared_strings(text: str) -> list[tuple[str | None, str]]:
    """(the measure it is compared with, or None; the quoted value) for each quoted text value in a formula:
    'use in ["a", "b"] and district == "R-1b"' -> [("use", "a"), ("use", "b"), ("district", "R-1b")]."""
    tree, out, seen = parse(text), [], set()
    for node in ast.walk(tree):
        if not isinstance(node, ast.Compare):
            continue
        operands = [node.left, *node.comparators]
        names = [o.id for o in operands if isinstance(o, ast.Name)]
        for o in operands:
            values = o.elts if isinstance(o, (ast.List, ast.Tuple, ast.Set)) else [o]
            for v in values:
                if isinstance(v, ast.Constant) and isinstance(v.value, str):
                    seen.add(id(v))
                    out.append((names[0] if len(names) == 1 else None, v.value))
    out += [(None, n.value) for n in ast.walk(tree)
            if isinstance(n, ast.Constant) and isinstance(n.value, str) and id(n) not in seen]
    return out


def numbers(text: str) -> list[float]:
    """Number constants written in a formula (each must come from the rule's sources)."""
    return [n.value for n in ast.walk(parse(text)) if isinstance(n, ast.Constant) and type(n.value) in (int, float)]


def evaluate(text: str, values: dict, kinds: dict):
    """Evaluate a formula. Raises MissingMeasure or EvaluationError when it can't.

    kinds describes every measure the formula may use: "number" (a non-negative number:
    lengths, areas, counts), "boolean" (a yes/no fact: True or False), or the set of text values
    allowed (e.g. the city's use names).
    Fails closed: a measure with no description, or a value that doesn't fit, is unusable.
    Worked out exactly (see the module docstring); a number comes back as a float (an int where plain Python
    arithmetic would have given one).

    First the formula's types are checked against the measures' descriptions (result_type, the same rules the
    rule files are checked by): one that is wrong for every value is an EvaluationError before any value is looked
    at, and a measure with no description is missing. Then a missing or unusable measure is unknown, and unknowns
    follow three-valued (Kleene) logic: True or unknown is True, False and unknown is False (the result is the same
    whatever the measure turns out to be), and anything else that depends on an unknown is unknown, raised as
    MissingMeasure. Every part is worked out, so an error a value gives (division by zero) is never hidden. A
    division by an unknown is MissingMeasure: it could be by zero.
    """
    body, float_written, named = _fixed(text)
    got = _typed(text, tuple(_kind_type(kinds.get(n)) for n in named))
    if got[0] is _Undescribed:
        raise MissingMeasure(got[1]) from None
    if got[0] is _Mismatch:
        raise EvaluationError(got[1]) from None
    result = _compiled(text)(values, kinds)
    if isinstance(result, _Unknown):
        raise MissingMeasure(result.name)
    return _plain(result, float_written or any(type(values.get(n)) is float for n in named))


# What evaluate() works out from a formula's text alone, once per text, and its type check once per text and kinds of
# the measures it names (docs/decisions/2026-12-06_check_speed.md, speed-up 8): the same answer by construction, as
# the walk for floats and _type read nothing else. Kept like parse (the text and the kinds are the whole key), bounded.
TYPES_KEPT = 16384         # (formula text, its measures' kinds) type checks kept: a few hundred formulas, a few kinds each


@lru_cache(maxsize=NAMES_KEPT)
def _fixed(text: str) -> tuple:
    """(the formula's tree, whether a float number or a division is written in it, the measure names it reads in
    ast.walk's order, each once): plain Python gives a float where one is written, or any of those names' value is
    a float (the answer's type: _plain)."""
    body = parse(text).body
    nodes = list(ast.walk(body))
    written = any(isinstance(n, ast.Constant) and type(n.value) is float
                  or isinstance(n, ast.BinOp) and isinstance(n.op, ast.Div) for n in nodes)
    return body, written, tuple(dict.fromkeys(n.id for n in nodes if isinstance(n, ast.Name)))


@lru_cache(maxsize=TYPES_KEPT)
def _typed(text: str, name_kinds: tuple) -> tuple:
    """_type's outcome for the formula, given the formula type (_kind_type) of each name _fixed lists, in that order:
    (the result type, None), (_Undescribed, the name) or (_Mismatch, the message). _type reads the kinds only through
    _kind_type of a name in the tree, so these are all it depends on."""
    body, _, named = _fixed(text)
    kinds = {n: _KIND_OF[t] for n, t in zip(named, name_kinds) if t is not None}
    try:
        return _type(body, kinds), None
    except _Undescribed as e:
        return _Undescribed, e.name
    except _Mismatch as e:
        return _Mismatch, str(e)


_KIND_OF = {"number": "number", "bool": "boolean", "text": "text"}    # a formula type back to a kind _kind_type reads



def chooser(values: dict, kinds: dict):
    """The checker's own verdict on an if/else's test, as a function of the test's tree (`a if test else b`): True or
    False as evaluate works it out with these values, None where it can't (a missing measure, a value that doesn't
    fit, a division by zero) or the test isn't true/false. Display only (rule_format.figures.law_written reads the
    branch the checker takes from it); the one way every wording asks it."""
    def choose(test):
        try:
            got = evaluate(ast.unparse(test), values, kinds)
        except (EvaluationError, MissingMeasure, ArithmeticError):
            return None
        return got if type(got) is bool else None
    return choose

class _Unknown:
    """A value that depends on a missing or unusable measure (the first one named), and its kind (by the type
    rules, as every value's)."""

    def __init__(self, name, kind):
        self.name, self.kind = name, kind


def _value_type(x) -> str:
    """A value's kind, for the type rules: the same kinds type_of works with."""
    if isinstance(x, _Unknown):
        if x.kind is None:
            raise MissingMeasure(x.name)
        return x.kind
    if type(x) is bool:
        return BOOL
    if type(x) in (int, float, Fraction):
        return NUMBER
    if type(x) is str:
        return TEXT
    if isinstance(x, list):
        return result_type("list", [_value_type(i) for i in x])
    raise EvaluationError(f"not a value: {_shown(x)!r}")


def _checked(rule: str, operands: list):
    """The result kind of `rule` on these operand values, by the type rules (a defence: type_of has checked
    them); EvaluationError if they don't fit."""
    kind, why = _result_kept(rule, tuple(_value_type(x) for x in operands))
    if why is not None:
        raise EvaluationError(why) from None
    return kind


@lru_cache(maxsize=None)
def _result_kept(rule: str, kinds: tuple) -> tuple:
    """(result_type(rule, kinds), None), or (None, its mismatch's words): kept by the rule and the operands' kinds,
    a few hundred at most (eleven rules, seven kinds, two or three operands), so each is worked out once."""
    try:
        return result_type(rule, list(kinds)), None
    except _Mismatch as e:
        return None, str(e)


def _shown(x):
    """A value as written in a message: an exact number as a plain one (50, 0.25), anything else as it is."""
    if isinstance(x, Fraction):
        return _plain(x, x.denominator != 1)
    if isinstance(x, list):
        return [_shown(i) for i in x]
    return x


def _unknown(*xs):
    return next((x for x in xs if isinstance(x, _Unknown)), None)


def _exact(x):
    """A number as the decimal it is written as (a float by its shortest repr: 0.2 -> 1/5), else as it is."""
    if type(x) is float or type(x) is int:
        return _exact_number(type(x), x)
    return x


EXACT_KEPT = 65536         # numbers made exact kept (a check's constants and measurements; each a few hundred bytes)


@lru_cache(maxsize=EXACT_KEPT)
def _exact_number(kind: type, x):
    """_exact of a float or an int, kept by its type and value: a Fraction can't be changed, and two floats equal as
    keys (0.0 and -0.0) give equal Fractions. Fraction(repr(x)) read the float's text again on every evaluation."""
    return Fraction(repr(x)) if kind is float else Fraction(x)


def _plain(x, floats: bool):
    """A result as callers use it: an exact number back to a float, or to an int where plain Python gave one."""
    if isinstance(x, Fraction):
        return int(x) if not floats and x.denominator == 1 else float(x)
    if isinstance(x, list):
        return [_plain(i, floats) for i in x]
    return x


def _finite(x) -> bool:
    try:
        return math.isfinite(x)
    except OverflowError:  # an integer too large to be a real measurement
        return False


def _number(x):
    if type(x) not in (int, float, Fraction):
        raise EvaluationError(f"expected a number, got {_shown(x)!r}")
    if not _finite(x):
        raise EvaluationError(f"not a finite number: {_shown(x)!r}")
    return x


def _measure(name, values, kinds):
    """Usable only if present and fitting its description: a finite, non-negative number,
    or one of the allowed text values. Anything else is unknown, of the kind its description gives."""
    v, kind = values.get(name), kinds.get(name)
    if kind == "number" and type(v) in (int, float) and _finite(v) and v >= 0:
        return _exact(v)
    if kind == "boolean" and type(v) is bool:
        return v
    if isinstance(kind, (set, frozenset)) and type(v) is str and v in kind:
        return v
    return _Unknown(name, _kind_type(kind))


def _eval(node, values, kinds):
    match node:
        case ast.Constant(value=v):
            return _exact(v)
        case ast.Name(id=name):
            return _measure(name, values, kinds)
        case ast.List(elts=items) | ast.Tuple(elts=items):
            out = [_eval(i, values, kinds) for i in items]
            kind = _checked("list", out)
            return _Unknown(u.name, kind) if (u := _unknown(*out)) else out
        case ast.BinOp(left=l, op=op, right=r):
            a, b = _eval(l, values, kinds), _eval(r, values, kinds)
            _checked("arithmetic", [a, b])
            if isinstance(op, ast.Div) and not isinstance(b, _Unknown) and b == 0:
                raise EvaluationError("division by zero")         # whatever the numerator is
            if isinstance(op, ast.Div) and isinstance(b, _Unknown):
                raise MissingMeasure(b.name)    # it could be zero: no answer can be sure without it
            if u := _unknown(a, b):
                return _Unknown(u.name, NUMBER)
            return _number(_ARITHMETIC[type(op)](a, b))
        case ast.UnaryOp(op=op, operand=x):
            a = _eval(x, values, kinds)
            kind = _checked(_rule_of(node), [a])
            if isinstance(a, _Unknown):
                return _Unknown(a.name, kind)
            return -a if isinstance(op, ast.USub) else not a
        case ast.BoolOp(op=op, values=parts):
            # Every part is worked out (an error is never hidden); unknowns follow Kleene's logic.
            results = [_eval(p, values, kinds) for p in parts]
            _checked("and/or", results)
            known = [r for r in results if not isinstance(r, _Unknown)]
            decisive = isinstance(op, ast.Or)        # True decides an or, False an and
            if decisive in known:
                return decisive
            u = _unknown(*results)
            return _Unknown(u.name, BOOL) if u else (not decisive)
        case ast.Compare(left=l, ops=ops, comparators=rights):
            operands = [_eval(x, values, kinds) for x in (l, *rights)]
            # A chain is an and of its links: every link checked, so a bad value can't hide behind a false one.
            links = [_link(node, op, a, b) for op, a, b in zip(ops, operands, operands[1:])]
            if False in [x for x in links if not isinstance(x, _Unknown)]:
                return False
            u = _unknown(*links)
            return _Unknown(u.name, BOOL) if u else True
        case ast.IfExp(test=t, body=a, orelse=b):
            test = _eval(t, values, kinds)
            if not isinstance(test, _Unknown):         # only the branch taken is worked out, as plain logic does
                chosen = _eval(a if test is True else b, values, kinds)
                _checked("if", [test, chosen, chosen])
                return chosen
            yes, no = _eval(a, values, kinds), _eval(b, values, kinds)
            kind = _checked("if", [test, yes, no])
            if not _unknown(yes, no) and yes == no:   # the same either way: known
                return yes
            return _Unknown(test.name, kind)
        case ast.Call(func=ast.Name(id=f), args=args):
            out = [_eval(a, values, kinds) for a in args]
            _checked("min/max", out)
            if u := _unknown(*out):
                return _Unknown(u.name, NUMBER)
            return FUNCTIONS[f](*out)
    raise FormulaError(f"unsupported expression: {ast.dump(node)}")


# A formula's tree made once into nested Python functions, one per node, each doing exactly what _eval does at that
# node, in the same order (docs/decisions/2026-12-06_check_speed.md, kind 2: the same work by faster code): every part
# worked out, the same type checks on the same values, the same errors raised at the same points. What _eval worked
# out from the tree alone on every call (which case a node is, its operator's function and type rule, a constant made
# exact) is worked out here once (parse admits only the operators the tables hold). _eval stays the definition; test_formula_kept sets the two against each other.
COMPILED_KEPT = 4096       # formula texts compiled (a few hundred per place)


@lru_cache(maxsize=COMPILED_KEPT)
def _compiled(text: str):
    """The function (values, kinds) -> _eval(the formula's tree, values, kinds), the same answer or error."""
    return _compile(_fixed(text)[0])


def _compile(node):
    match node:
        case ast.Constant(value=v):
            exact = _exact(v)      # a Fraction, a text or a bool, never changed, so one is shared (parse admits only
            #                        finite numbers, so this can't raise where _eval wouldn't)

            def constant(values, kinds):
                return exact
            return constant
        case ast.Name(id=name):
            def measure(values, kinds):
                return _measure(name, values, kinds)
            return measure
        case ast.List(elts=items) | ast.Tuple(elts=items):
            fns = [_compile(i) for i in items]

            def listed(values, kinds):
                out = [f(values, kinds) for f in fns]
                kind = _checked("list", out)
                return _Unknown(u.name, kind) if (u := _unknown(*out)) else out
            return listed
        case ast.BinOp(left=l, op=op, right=r):
            fl, fr, work, div = _compile(l), _compile(r), _ARITHMETIC[type(op)], isinstance(op, ast.Div)

            def arithmetic(values, kinds):
                a, b = fl(values, kinds), fr(values, kinds)
                _checked("arithmetic", [a, b])
                if div and not isinstance(b, _Unknown) and b == 0:
                    raise EvaluationError("division by zero")
                if div and isinstance(b, _Unknown):
                    raise MissingMeasure(b.name)
                if u := _unknown(a, b):
                    return _Unknown(u.name, NUMBER)
                return _number(work(a, b))
            return arithmetic
        case ast.UnaryOp(op=op, operand=x):
            fx, rule, minus = _compile(x), _rule_of(node), isinstance(op, ast.USub)

            def unary(values, kinds):
                a = fx(values, kinds)
                kind = _checked(rule, [a])
                if isinstance(a, _Unknown):
                    return _Unknown(a.name, kind)
                return -a if minus else not a
            return unary
        case ast.BoolOp(op=op, values=parts):
            fns, decisive = [_compile(p) for p in parts], isinstance(op, ast.Or)

            def boolean(values, kinds):
                results = [f(values, kinds) for f in fns]
                _checked("and/or", results)
                known = [r for r in results if not isinstance(r, _Unknown)]
                if decisive in known:
                    return decisive
                u = _unknown(*results)
                return _Unknown(u.name, BOOL) if u else (not decisive)
            return boolean
        case ast.Compare(left=l, ops=ops, comparators=rights):
            fns = [_compile(x) for x in (l, *rights)]
            links = [(_rule_of(node, op), _ORDERING.get(type(op)) or (_EQUALITY | _MEMBERSHIP).get(type(op)), op)
                     for op in ops]

            def compare(values, kinds):
                operands = [f(values, kinds) for f in fns]
                got = [_link_compiled(rule, work, op, a, b)
                       for (rule, work, op), a, b in zip(links, operands, operands[1:])]
                if False in [x for x in got if not isinstance(x, _Unknown)]:
                    return False
                u = _unknown(*got)
                return _Unknown(u.name, BOOL) if u else True
            return compare
        case ast.IfExp(test=t, body=a, orelse=b):
            ft, fa, fb = _compile(t), _compile(a), _compile(b)

            def choice(values, kinds):
                test = ft(values, kinds)
                if not isinstance(test, _Unknown):
                    chosen = (fa if test is True else fb)(values, kinds)
                    _checked("if", [test, chosen, chosen])
                    return chosen
                yes, no = fa(values, kinds), fb(values, kinds)
                kind = _checked("if", [test, yes, no])
                if not _unknown(yes, no) and yes == no:
                    return yes
                return _Unknown(test.name, kind)
            return choice
        case ast.Call(func=ast.Name(id=f), args=args):
            fns = [_compile(a) for a in args]

            def call(values, kinds):
                out = [g(values, kinds) for g in fns]
                _checked("min/max", out)
                if u := _unknown(*out):
                    return _Unknown(u.name, NUMBER)
                return FUNCTIONS[f](*out)
            return call

    def unsupported(values, kinds):
        raise FormulaError(f"unsupported expression: {ast.dump(node)}")
    return unsupported


def _link_compiled(rule, work, op, a, b):
    """_link, its type rule and its operator's function worked out once (at compile)."""
    _checked(rule, [a, b])
    if _unknown(a, b):
        return _Unknown(_unknown(a, b).name, BOOL)
    if work is None:                             # an operator no table holds: the error _link raises
        return (_EQUALITY | _MEMBERSHIP)[type(op)](a, b)
    return work(a, b)


def _link(node, op, a, b):
    """One comparison of a chain: true, false, or the unknown it depends on, its kinds checked by the type
    rules first (whatever is unknown)."""
    _checked(_rule_of(node, op), [a, b])
    if _unknown(a, b):
        return _Unknown(_unknown(a, b).name, BOOL)
    if type(op) in _ORDERING:
        return _ORDERING[type(op)](a, b)
    return (_EQUALITY | _MEMBERSHIP)[type(op)](a, b)


def margin(proposed, required, at_least: bool) -> float:
    """How far a measured value is on the complying side of its limit: proposed − required for "at least"
    (>=, >), required − proposed for "at most" (<=, <); negative when it falls short. Worked out exactly, as
    comparisons are, and 0.0 when the two are equal within AT_LIMIT: so a margin shown as "at the limit" and a
    comparison that says it complies can never disagree."""
    a, b = _exact(_number(proposed)), _exact(_number(required))
    if abs(a - b) <= _at_limit(a, b):
        return 0.0
    return float(a - b if at_least else b - a)


def _together(signs):
    """Directions combined (a sum, a max/min, an and/or): None if any is unknown or two disagree."""
    if any(s is None for s in signs):
        return None
    moving = {s for s in signs if s}
    return None if len(moving) > 1 else (moving.pop() if moving else 0)


def _flip(s):
    return None if s is None else -s


def _slope(node, name: str):
    """How a number moves as `name` grows: +1 never down, -1 never up, 0 not at all, None not proven. Proven only
    from the formula's structure: + and - of such parts, max/min of them, a part times or divided by a positive
    number written in the formula, and a minus sign."""
    if name not in {n.id for n in ast.walk(node) if isinstance(n, ast.Name)}:
        return 0
    match node:
        case ast.Name(id=n):
            return 1 if n == name else 0
        case ast.UnaryOp(op=ast.USub(), operand=x):
            return _flip(_slope(x, name))
        case ast.BinOp(left=l, op=ast.Add(), right=r):
            return _together([_slope(l, name), _slope(r, name)])
        case ast.BinOp(left=l, op=ast.Sub(), right=r):
            return _together([_slope(l, name), _flip(_slope(r, name))])
        case ast.BinOp(left=l, op=ast.Mult() | ast.Div() as op, right=ast.Constant(value=c)) \
                if type(c) in (int, float) and c > 0:
            return _slope(l, name)
        case ast.BinOp(left=ast.Constant(value=c), op=ast.Mult(), right=r) if type(c) in (int, float) and c > 0:
            return _slope(r, name)
        case ast.Call(func=ast.Name(id="max" | "min"), args=args):
            return _together([_slope(a, name) for a in args])
    return None


def _truth(node, name: str):
    """How a condition's truth moves as `name` grows: +1 once true stays true, -1 once false stays false, 0 not
    at all, None not proven (an == or !=, an if-else, a yes/no measure, a chain of comparisons)."""
    if name not in {n.id for n in ast.walk(node) if isinstance(n, ast.Name)}:
        return 0
    match node:
        case ast.Compare(left=l, ops=[op], comparators=[r]) if isinstance(op, (ast.Lt, ast.LtE, ast.Gt, ast.GtE)):
            gap = _together([_slope(l, name), _flip(_slope(r, name))])      # left - right
            return gap if isinstance(op, (ast.Gt, ast.GtE)) else _flip(gap)
        case ast.BoolOp(values=parts):
            return _together([_truth(p, name) for p in parts])
        case ast.UnaryOp(op=ast.Not(), operand=x):
            return _flip(_truth(x, name))
    return None


def truth_direction(text: str, name: str):
    """How a condition's truth moves as the measure `name` grows from 0 (+1, -1, 0, or None when that can't be
    proven from the formula's structure). With -1 the condition is truest at `name` = 0: false there, it is false
    for every value `name` can take (measures are never negative)."""
    return _truth(parse(text).body, name)
