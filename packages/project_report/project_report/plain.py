"""The report in an architect's words: measure names as titles, lengths in feet and inches, areas in whole square
feet, no file names. Display only: every value and verdict is worked out before this, from the checker's numbers.

Rounding is never in the design's favour: a proposed value is rounded toward failing its limit (down against
"at least", up against "at most"), and a limit toward being stricter."""

import math
import re

from rule_format import figures
from rule_format.rulebook import MEASURES_FILE, load

MEASURES = load(MEASURES_FILE)
TITLES = {k: k.replace("_", " ").capitalize() for k in MEASURES}
# measures whose limits are maxima: a value is rounded up for them where no limit says which way
MAXIMA = {"building_height", "building_area", "stories", "lot_coverage"}
_NAME = re.compile(r"\b(" + "|".join(sorted(map(re.escape, MEASURES), key=len, reverse=True)) + r")\b")
_NUMBER = r"-?\d[\d,]*(?:\.\d+)?"


def feet_inches(x: float, toward: str | None = None, parts: int = 8) -> str:
    """A length in feet as an architect writes it, to the nearest 1/8 inch (or 1/`parts`), rounded `toward` "down" or
    "up" (or to the nearest): 75.835 -> 75'-10", 22.5 -> 22'-6", 0.14 -> 0'-1 5/8"."""
    eighths = x * 12 * parts
    n = math.floor(eighths + 1e-9) if toward == "down" else math.ceil(eighths - 1e-9) if toward == "up" \
        else round(eighths)
    sign, n = ("-" if n < 0 else ""), abs(n)
    feet, rest = divmod(n, 12 * parts)
    inches, frac = divmod(rest, parts)
    if frac:
        g = math.gcd(frac, parts)
        return f"{sign}{feet}'-{inches} {frac // g}/{parts // g}\""
    return f"{sign}{feet}'-{inches}\""


def number(x: float, unit: str, toward: str | None = None, grid: int = 0) -> str:
    """A value with its unit, as the report shows it: ft in feet and inches, sf in whole square feet (with a
    comma), other numbers as written. `grid`: how many times finer than 1/8 in (halves) or 1 sq ft (tenths) a pass
    needs to read as met (_plan); -1: the exact decimals."""
    if grid < 0:
        return figures.number(float(x), figures.MOST) + (" ft" if unit == "ft" else " sf" if unit == "sf" else "")
    if unit == "ft":
        if grid == 0:
            return feet_inches(x, toward)
        parts = 8 * 2 ** grid                        # on the grid _plan chose, rounded as it rounded (_rounded)
        return feet_inches(_rounded(x, 1 / 12 / parts, toward), None, parts)
    if unit == "sf":
        k = 10 ** grid
        if grid == 0:
            n = math.floor(x + 1e-9) if toward == "down" else math.ceil(x - 1e-9) if toward == "up" else round(x)
            return f"{n:,} sf"
        return f"{round(_rounded(x, 1 / k, toward) * k) / k:,.{grid}f} sf"
    if float(x).is_integer():
        return f"{int(x):,}"
    return f"{x:,.2f}".rstrip("0").rstrip(".")


def _value(text: str) -> float:
    return float(text.replace(",", ""))


def _limit_value(text: str, unit: str) -> float:
    """A limit's number, a length on an eighth of an inch when it is within 0.45 millionths of a foot of one: a limit
    from a fraction (2/3 of 52 ft) is written to within half the checker's equality (34.666667: figures.exact), and
    the eighth within 0.45e-6 of that is the law's limit to within the checker's equality still, so it reads 34'-8",
    never 34'-8 1/8" (the coordinator, 2026-12-02: exactly, in the architect's units). Never kinder: equal to the
    checker."""
    v = _value(text)
    if unit == "ft":
        n = round(v * 96)
        if abs(n / 96 - v) <= 0.45e-6:
            return n / 96
    return v


def _unit(name: str) -> str:
    return MEASURES.get(name, {}).get("unit", "")


def _direction(op: str, proposed: bool) -> str | None:
    """Which way to round: a proposed value toward failing, a limit toward strict."""
    at_least = op in ("≥", ">")
    at_most = op in ("≤", "<")
    if not (at_least or at_most):
        return None
    return ("down" if at_least else "up") if proposed else ("up" if at_least else "down")


def names(text: str, use_names: dict | None = None) -> str:
    """Every measure name as its title, every use id as its name, and × for *: the words, not the code."""
    text = re.sub(r"\buse (not in|in) \[([^\]]*)\]",
                  lambda m: ("Use: one of " if m.group(1) == "in" else "Use: none of ") +
                  "; ".join((use_names or {}).get(u.strip(" '\""), u.strip(" '\"")) for u in m.group(2).split(",")),
                  str(text))
    out = _NAME.sub(lambda m: TITLES[m.group(1)], text)
    for k, v in sorted((use_names or {}).items(), key=lambda kv: -len(kv[0])):
        out = re.sub(r"(?<![\w\"'])" + re.escape(k) + r"(?![\w\"'])", v, out)
        out = out.replace(f"'{k}'", v).replace(f'"{k}"', v)
    return out.replace(" * ", " × ")


_SINGLE = r"([≥≤<>=≠]) (" + _NUMBER + r")"
_COMPARE = r"\b([a-z_]+) ([≥≤<>=≠]) (" + _NUMBER + r")(?![\w.])"
_GIVEN = r"\b([a-z_]+) = (" + _NUMBER + r")(?![\w.])"
GRIDS = 4                           # 1/8 in to 1/64 in; whole sq ft to a thousandth


def _rounded(x: float, step: float, toward: str) -> float:
    """x on a grid of `step`, rounded as number() rounds it (x times the grid's count per unit, a billionth either
    way: skeptic round 2, dividing by the step parted the two by a float's last digit)."""
    k = round(1 / step)
    n = math.floor(x * k + 1e-9) if toward == "down" else math.ceil(x * k - 1e-9) if toward == "up" else round(x * k)
    return n / k


def _plan(limit_text, value, unit: str) -> dict:
    """{measure ("" for a single limit): (grid, as_limit)} for the lengths and areas a row writes: the grid each needs
    so every comparison it meets reads as met, rounded the cautious way still (2026-12-02, the coordinator: no pass
    may read as a fail, and never rounded kinder; figures.meeting), and, for a value equal to a limit it meets, the
    limit's own rounding for it (15'-0 1/4" beside ≥ 15'-0 1/4"). The texts beside each other here already read the
    right way round (report.limit_and_proposed), so a comparison read from them is the checker's verdict."""
    lim = limit_text if isinstance(limit_text, str) else ""
    single = re.fullmatch(_SINGLE, lim)
    if single and type(value) in (int, float) and type(value) is not bool and unit in ("ft", "sf"):
        compares = {"": [(single.group(1), _value(single.group(2)), _limit_value(single.group(2), unit))]}
        given = {"": (float(value), unit)}
    elif isinstance(value, str):
        compares = {}
        for name, op, raw in re.findall(_COMPARE, lim):
            compares.setdefault(name, []).append((op, _value(raw), _limit_value(raw, _unit(name))))
        given = {n: (_value(raw), _unit(n)) for n, raw in re.findall(_GIVEN, value) if _unit(n) in ("ft", "sf")}
    else:
        return {}
    plan = {}
    for name, (v, u) in given.items():
        steps = [(1 / 96 if u == "ft" else 1.0) / (2 ** k if u == "ft" else 10 ** k) for k in range(GRIDS)]
        grid, as_limit = 0, None
        mine = compares.get(name, [])
        def met(op, raw):
            # as the texts read, and the report wrote them to read as the checker does: equal to the checker, written
            # as one number (report.limit_and_proposed), meets an at-least or at-most and fails a strict limit; never
            # "equal" from a tolerance on the texts (skeptic round 5: 9.9999988 written "9.999999" beside ≥ 10, a fail,
            # read as equal and written as the limit), nor from the limit snapped onto an eighth (_limit_value)
            return figures.meets(v, raw, op) if v != raw else op in ("≥", "≤")
        misses = any(op in figures.TOWARD_FAILING and not met(op, raw) for op, raw, _ in mine)
        for op, raw, limit_number in mine:
            if op not in figures.TOWARD_FAILING or not met(op, raw):
                continue                             # a fail: rounded the cautious way, as ever
            if v == raw:
                if misses:                           # equal to this limit, missing another: the exact decimals, where
                    grid = -1                        # both read true (never the limit's rounding: skeptic round 2)
                else:
                    as_limit = (limit_number, _direction(op, False), raw)   # equal: written as the limit is
                continue
            # the coarsest grid where, each rounded the cautious way, they read as met (never figures.meeting's
            # tolerance shortcut: two texts the report wrote apart are apart, skeptic round 5)
            found = next((k for k, step in enumerate(steps) if figures.meets(
                _rounded(v, step, figures.TOWARD_FAILING[op]), _rounded(limit_number, step, figures.TOWARD_STRICT[op]),
                op)), None)
            if found is None:
                grid = -1                            # no grid reads it as met: the exact decimals
            elif grid >= 0:
                grid = max(grid, found)
        plan[name] = (grid, as_limit)
    return plan


def limit(text, unit: str, use_names=None, value=None) -> str:
    """A Table limit in words: "≥ 22.5" (ft) -> "≥ 22'-6""; "Building height ≤ 35 or …" with each number in its
    measure's unit. `value`: the Proposed beside it, so a pass reads as met (_plan)."""
    if not isinstance(text, str):
        return text
    plan = _plan(text, value, unit)
    single = re.fullmatch(_SINGLE, text)
    if single and unit in ("ft", "sf"):
        grid = plan.get("", (0, None))[0]
        return f"{single.group(1)} {number(_value(single.group(2)) if grid < 0 else _limit_value(single.group(2), unit), unit, _direction(single.group(1), False), grid)}"

    def each(m):
        name, op, value = m.group(1), m.group(2), m.group(3)
        grid = plan.get(name, (0, None))[0]
        return f"{name} {op} {number(_value(value) if grid < 0 else _limit_value(value, _unit(name)), _unit(name), _direction(op, False), grid)}" \
            if _unit(name) in ("ft", "sf") else m.group(0)
    text = re.sub(_COMPARE, each, text)
    return names(text, use_names)


def proposed(value, unit: str, limit_text, use_names=None):
    """A Proposed value in words, rounded toward failing the limit beside it (a pass with the precision that reads
    it as met: _plan)."""
    lim = limit_text if isinstance(limit_text, str) else ""
    plan = _plan(lim, value, unit)
    if type(value) in (int, float) and unit in ("ft", "sf"):
        op = lim[:1]
        grid, as_limit = plan.get("", (0, None))
        return number(as_limit[2] if grid < 0 else as_limit[0], unit, as_limit[1], grid) if as_limit             else number(value, unit, _direction(op, True), grid)
    if not isinstance(value, str):
        return value

    def each(m):
        name, raw = m.group(1), m.group(2)
        found = re.search(re.escape(name) + r" ([≥≤<>])", lim)
        toward = _direction(found.group(1), True) if found else ("up" if name in MAXIMA else "down")
        grid, as_limit = plan.get(name, (0, None))
        # in exact decimals, the limit's own text as limit() writes it, never the eighth it is snapped onto (round 6)
        shown = number(as_limit[2] if grid < 0 else as_limit[0], _unit(name), as_limit[1], grid) if as_limit             else number(_value(raw), _unit(name), toward, grid)
        return f"{name} = {shown}" if _unit(name) in ("ft", "sf") else m.group(0)
    return names(re.sub(_GIVEN, each, value), use_names)


def input_value(name: str, value):
    """An input's value in words, rounded the cautious way for its kind (a maximum up, anything else down)."""
    if type(value) in (int, float) and _unit(name) in ("ft", "sf"):
        return number(value, _unit(name), "up" if name in MAXIMA else "down")
    return value


def source(text) -> str:
    """Where a value came from, without file names: "measured from x.3dm: …" -> "measured from the model: …"."""
    text = re.sub(r"measured from [^\s:]+\.3dm", "measured from the model", str(text))
    return names(text)


def meaning(text: str) -> str:
    """A measure's meaning without the repository's file names."""
    return re.sub(r"\s*\([^)]*\.(?:yaml|py|jsonl)\)", "", str(text))
