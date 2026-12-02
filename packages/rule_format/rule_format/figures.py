"""How a measured figure is written beside its limit, the one way for every wording that shows them together (the
checker's reasons, the pane's figures and the Excel export read from them, the permit sheets' plain numbers): to 2
decimals as people write them (6,674; 22.5), and more decimals wherever 2 would make a figure and its limit read
alike when they aren't: "riser height 7.004 in, needs ≤ 7 in", never "7 in, needs ≤ 7 in", which reads as meeting
the limit (2026-12-02, the coordinator: "bad in a demo and bad for trust").

Rounding both to the same decimals keeps their order (it never puts the figure on the other side of the limit), so
once the two read apart they read the right way round. A figure that only equals its limit reads equal ("25 ft,
needs < 25 ft": the sign says why it fails). A gap (how far over or short) is never written as 0 when it isn't.
Plain code, words only: nothing here decides a result.
"""

import math

PLACES = 2          # decimals as people write them
MOST = 9            # enough for any figure the checker tells apart from its limit (it treats 1e-6 apart as equal)


def number(x, places: int = PLACES) -> str:
    """A number as people write it, to `places` decimals with no trailing zeros (6,674; 22.5; 0.33); an integer
    whole; anything else as it is."""
    if type(x) is bool:
        return str(x)
    if isinstance(x, float) and math.isfinite(x):
        text = f"{x:,.{places}f}".rstrip("0").rstrip(".")
        return "0" if text in ("-0", "") else text
    if isinstance(x, int):
        return f"{x:,}"
    return str(x)


def apart(value, limit) -> tuple[str, str]:
    """(value, limit) as written beside each other: to 2 decimals, or to as many more as it takes for them to read
    apart whenever they differ (0.332 against 1/3: "0.332" and "0.333"); equal numbers read equal."""
    v, l = number(value), number(limit)
    if not _numeric(value) or not _numeric(limit) or value == limit:
        return v, l
    for places in range(PLACES + 1, MOST + 1):
        if v != l:
            break
        v, l = number(float(value), places), number(float(limit), places)
    return v, l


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


def _numeric(x) -> bool:
    return type(x) in (int, float) and math.isfinite(x)
