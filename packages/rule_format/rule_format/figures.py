"""How a measured figure is written beside its limit, the one way for every wording that shows them together (the
checker's reasons, the pane's figures and the Excel export read from them, the permit sheets' plain numbers): to 2
decimals as people write them (6,674; 22.5), and more decimals wherever 2 would make a figure and its limit read
alike when they aren't: "riser height 7.004 in, needs ≤ 7 in", never "7 in, needs ≤ 7 in", which reads as meeting
the limit (2026-12-02, the coordinator: "bad in a demo and bad for trust").

A fail (failing) rounds its figure toward the fail side (a yard down, a height up), so the shortfall reads at least
as large as it is ("19.98 ft, needs ≥ 20 ft (0.02 ft short)"); a limit the law writes (15, 7.75, 0.375) is printed as
itself (a fraction in the rule's formula as the law writes it: "needs ≥ 1/3", law_written), a worked-out one
rounded toward strict. A pass (meeting, meeting_decimals) rounds the cautious way too, with
the precision that reads it as met. A figure that only equals its limit reads equal ("25 ft, needs < 25 ft": the sign
says why it fails). A gap (how far over or short) is never written as 0 when it isn't.
Plain code, words only: nothing here decides a result.
"""

import math

PLACES = 2          # decimals as people write them
MOST = 9            # enough for any figure the checker tells apart from its limit (it treats 1e-6 apart as equal)


def number(x, places: int = PLACES, grouping: bool = True) -> str:
    """A number as people write it, to `places` decimals with no trailing zeros (6,674; 22.5; 0.33); an integer
    whole; anything else as it is. `grouping`: thousands separators (a sheet that never had them keeps none)."""
    sep = "," if grouping else ""
    if type(x) is bool:
        return str(x)
    if isinstance(x, float) and math.isfinite(x):
        text = f"{x:{sep}.{places}f}"
        if places > 0:                           # never a whole number's own zeros (10 is never "1")
            text = text.rstrip("0").rstrip(".")
        return "0" if text in ("-0", "") else text
    if isinstance(x, int):
        return f"{x:{sep}}"
    return str(x)


def exact(x, grouping: bool = True) -> str:
    """A figure or limit written alone, where what it is set against is written apart (a table's Required and
    Proposed columns): to 2 decimals, or as many more as it takes to say it to within what the checker counts as
    equal (15.0045, never 15; 75.00004, never 75), so two figures written this way never read alike when the
    checker tells them apart."""
    text = number(x, grouping=grouping)
    if not _numeric(x) or isinstance(x, int):
        return text
    for places in range(PLACES + 1, MOST + 1):
        # within half the checker's equality: two figures written this way that read alike are equal to the checker
        # (skeptic round 2: each rounded within the whole of it, two could read alike and still be told apart)
        if _equal(float(text.replace(",", "")), x, half=True):
            break
        text = number(float(x), places, grouping)
    return text


def failing(value, limit, sign: str, written: str | None = None) -> tuple[str, str]:
    """(value, limit) for a comparison the checker says FAILS (sign "≤", "≥", "<" or ">"): never on the passing side,
    whatever the float gap between a limit and the exact one the checker compared against (skeptic round 3: 0.3333323
    against 1/3, a fail at "≥", read "0.33, needs ≥ 0.33"). A value on the failing side reads apart from it, the right
    way round; one on the passing side or equal (a strict limit failed by equality) reads as the limit itself.
    `written`: the limit as the law writes it where no decimal says it (a fraction in the rule's formula, "1/3":
    law_written), printed so in place of any decimal; only the figure moves."""
    v, l = number(value), number(limit)
    if not _numeric(value) or not _numeric(limit):
        return v, l
    passing_side = value > limit if sign in ("≥", ">") else value < limit if sign in ("≤", "<") else None
    if passing_side is None:
        return apart(value, limit)
    if passing_side or value == limit or (sign in ("<", ">") and _equal(value, limit)):
        # a strict limit failed by equality (a hair past it counts too): both as the limit, to within the checker's
        # equality, as the workbook writes it (round 4: "70.000000001, needs < 70"; "34.66, needs > 34.66" for 34.6645).
        # An at-least or at-most fail is never equal to the checker, so it never reads equal here
        said = written or exact(float(limit))
        return said, said
    # the figure rounded toward the fail side (a yard down, a height up: the coordinator, 2026-12-02), so the shortfall
    # reads at least as large as it is ("19.98 ft, needs ≥ 20 ft (0.02 ft short)" for 19.9851, never "19.99"), to 2
    # decimals or as many more as the shortfall needs to show (a step no larger than it). The limit: a number the law
    # writes (15, 7.75, 0.375, 0.3125: at most LAW_PLACES decimals) printed as itself, never moved ("14.999998 ft, needs ≥ 15
    # ft", never "≥ 15.000001"); one worked out (2/3 of 52) rounded toward strict at the same decimals (34.67)
    gap = abs(float(value) - float(limit))
    said = exact(float(limit))
    # the law's own number: written exactly in at most LAW_PLACES decimals (never a worked-out limit its text only
    # comes within the checker's equality of: 1e7/3 is never "3,333,333.333")
    law = float(said.replace(",", "")) == float(limit) and (len(said.split(".")[1]) <= LAW_PLACES if "." in said else True)
    for places in range(PLACES, MOST + 1):
        step = 10 ** -places
        if step > gap and places < MOST:
            continue
        v = number(rounded(_snapped(float(value), step), step, TOWARD_FAILING[sign]), places)
        l = written or (said if law else number(rounded(_snapped(float(limit), step), step, TOWARD_STRICT[sign]), places))
        if v != l:
            return v, l
    return l, l                                  # past MOST decimals, still alike: said as the limit, never kinder


LAW_PLACES = 4      # a limit written to at most this many decimals is a number the law writes (5/16 in: 0.3125)


def law_written(node, choose=None) -> str | None:
    """A limit the law writes as a fraction, as it writes it ("1/3"): a rule formula's limit that is a plain fraction, a
    whole number over a whole number (with a minus sign at most), whose number no short decimal says (the coordinator,
    2026-12-02: the law's own number is printed as the law writes it, never "0.34"); None for anything else (a measure
    in it: worked out, rounded toward strict; a short decimal such as 3/8 = 0.375: the law's number, printed as itself).
    Read from the formula's tree alone: nothing is evaluated. `choose(test)`: the checker's own verdict on an
    `a if test else b` limit's test (True, False or None), so the branch it takes is read (Maine's 1007.1.1: "1/3 if
    sprinklered else 1/2")."""
    import ast
    if isinstance(node, ast.IfExp):
        took = None
        if choose is not None:
            try:
                took = choose(node.test)
            except Exception:
                took = None
        return law_written(node.body if took is True else node.orelse, choose) if took in (True, False) else None
    sign = ""
    if isinstance(node, ast.UnaryOp) and isinstance(node.op, ast.USub):
        sign, node = "-", node.operand
    whole = lambda n: isinstance(n, ast.Constant) and type(n.value) is int
    if not (isinstance(node, ast.BinOp) and isinstance(node.op, ast.Div) and whole(node.left) and whole(node.right)
            and node.right.value != 0):
        return None
    value = node.left.value / node.right.value
    said = exact(value)
    if float(said.replace(",", "")) == value and (len(said.split(".")[1]) <= LAW_PLACES if "." in said else True):
        return None
    return f"{sign}{node.left.value}/{node.right.value}"


TOWARD_FAILING = {"≥": "down", ">": "down", "≤": "up", "<": "up"}     # a figure against its limit: never kinder
TOWARD_STRICT = {"≥": "up", ">": "up", "≤": "down", "<": "down"}       # the limit itself: stricter


def _snapped(x: float, step: float) -> float:
    """x on its grid line where it is within a millionth (the checker's own equality, rule_format.formula's AT_LIMIT)
    of one (half a millionth: half the checker's equality, so a figure and a limit snapped toward each other stay
    within it), on a grid of a ten-thousandth or coarser: a yard drawn at exactly 24.75 ft and stored as 24.749999688 is
    24.75, never "24.74" (cold review round 2); else x as it is."""
    if step < 1e-4:                              # a finer grid is the precision the shortfall itself needs
        return x
    q = round(x / step) * step
    return q if abs(x - q) <= 5e-7 else x       # half the equality: figure and limit together stay within it


def rounded(x: float, step: float, direction: str) -> float:
    """x on a grid of `step` (1/8 in, 1 sq ft...), down, up or to the nearest; within a millionth of a step of a
    grid line, that line (float noise is never a step)."""
    q = x / step
    if abs(q - round(q)) < 1e-6:
        return round(q) * step
    return (math.floor(q) if direction == "down" else math.ceil(q) if direction == "up" else round(q)) * step


def meets(value, limit, sign: str) -> bool:
    """Whether `value sign limit` reads as met, the numbers as written."""
    return {"≥": value >= limit, ">": value > limit, "≤": value <= limit, "<": value < limit}.get(sign, False)


def meeting(value, limit, sign: str, steps, rounder=None) -> tuple | None:
    """For a comparison the checker says HOLDS (a pass): (value, limit, step) on the coarsest grid of `steps` (each a
    half or a tenth of the one before: 1/8 in, 1/16 in...) where, each rounded the cautious way (the figure toward
    failing, the limit toward strict: never kinder), they still read as met (2026-12-02, the coordinator: a pass
    rounded to look like it misses its limit gets the precision to read as meeting it). A figure equal to its limit
    to the checker reads as the limit itself (15'-0 1/4" beside ≥ 15'-0 1/4"). None when no grid of `steps` reads it
    as met: the caller writes the exact decimals (apart). `rounder(x, step, direction)`: the caller's own rounding
    (default `rounded`), so what is decided here is what it writes."""
    rnd = rounder or rounded
    if sign not in TOWARD_FAILING or not _numeric(value) or not _numeric(limit):
        return None
    if sign in ("≥", "≤") and (value == limit or _equal(value, limit)):
        at = rnd(float(limit), steps[0], TOWARD_STRICT[sign])
        return at, at, steps[0]
    for step in steps:
        v, l = rnd(float(value), step, TOWARD_FAILING[sign]), rnd(float(limit), step, TOWARD_STRICT[sign])
        if meets(v, l, sign):
            return v, l, step
    return None


def meeting_decimals(value, limit, sign: str, equal: bool | None = None) -> tuple[str, str]:
    """For a comparison the checker says HOLDS that no grid of its unit reads as met: decimals, each rounded the
    cautious way still (never kinder: skeptics, the nearest rounding of `apart` could be), the fewest that read it as
    met; within a billionth (the checker's float limit and its exact one can part there), both as the limit."""
    for places in range(PLACES, MOST + 1):
        step = 10 ** -places
        v, l = rounded(float(value), step, TOWARD_FAILING[sign]), rounded(float(limit), step, TOWARD_STRICT[sign])
        # met, and apart unless the checker counts them equal: two texts alike read as equal, and the workbook writes
        # a value equal to its limit as the limit (skeptic round 3: 25.371302 against 25.37, both "25.37", then
        # written 25'-4 1/2" beside ≥ 25'-4 1/2", the value rounded kinder)
        # `equal`: the checker's own verdict where the caller has it (the float limit can be a hair off the exact
        # one: skeptic round 7, a pass 1.0000000025e-6 under 0.25 × 138.66666626666665 written as one number)
        if meets(v, l, sign) and (v != l or (_equal(float(value), float(limit)) if equal is None else equal)):
            return number(v, places), number(l, places)
    said = number(float(limit), MOST)
    return said, said


def apart(value, limit) -> tuple[str, str]:
    """(value, limit) as written beside each other: to 2 decimals, or to as many more as it takes for them to read
    apart whenever they differ (0.332 against 1/3: "0.332" and "0.333"). Numbers the checker counts as equal (within
    its AT_LIMIT, rule_format.formula) read equal, both as the limit: a strict limit failed by float noise reads "25
    ft, needs < 25 ft", never "24.9999995 ft, needs < 25 ft", which reads as meeting it (skeptic, 2026-12-02)."""
    v, l = number(value), number(limit)
    if not _numeric(value) or not _numeric(limit):
        return v, l
    if value == limit or _equal(value, limit):
        return l, l
    for places in range(PLACES + 1, MOST + 1):
        if v != l:
            break
        v, l = number(float(value), places), number(float(limit), places)
    return v, l


def places(value, limit) -> int:
    """The decimals `apart` writes a value in beside this limit (2 when they read apart at 2, or are equal to the
    checker): for a value set against several limits, written once with the most any of them needs."""
    if not _numeric(value) or not _numeric(limit) or value == limit or _equal(value, limit):
        return PLACES
    for p in range(PLACES, MOST + 1):
        if number(float(value), p) != number(float(limit), p):
            return p
    return MOST


def nonzero(x) -> str:
    """An amount (how far over or short) as written: to 2 decimals, or more until it doesn't read as 0 when it
    isn't (0.004 in over, never "0 in over")."""
    text = number(x)
    if not _numeric(x) or x == 0:
        return text
    for places in range(PLACES + 1, MOST + 1):
        if text != "0":
            break
        text = number(float(x), places)
    return text


def equal(a, b) -> bool:
    """Whether the checker counts two numbers as equal: within formula.AT_LIMIT of each other, each read as the decimal
    it is written as, exactly as the checker's comparisons read them."""
    return _numeric(a) and _numeric(b) and _equal(a, b)


def _equal(a, b, half: bool = False) -> bool:
    from rule_format.formula import _at_limit, _exact
    fa, fb = _exact(a), _exact(b)                      # the checker's own reading (0.2 is 1/5, never its binary)
    return abs(fa - fb) <= _at_limit(fa, fb) / (2 if half else 1)


def _numeric(x) -> bool:
    return type(x) in (int, float) and math.isfinite(x)
