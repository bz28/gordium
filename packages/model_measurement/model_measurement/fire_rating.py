"""A fire rating as an architect types it into Revit's Fire Rating parameter (a wall, door or floor type's Identity
Data), read as a duration in minutes, or not read at all (docs/decisions/2026-11-28_revit_marks_building_facts.md,
PR D: a value the architect typed into a Revit parameter counts as stated).

    minutes(text) -> int | None

Read only where the text says a duration plainly: a number (a whole number, a decimal, or a whole number and a
fraction, "1-1/2", "1 1/2", or a fraction alone, "3/4") and its unit (minutes: "min", "mins", "minute", "minutes";
hours: "hr", "hrs", "h", "hour", "hours"), a full stop after the unit allowed, and nothing after it but "rated", "fire
rated", "rating" or a smoke-and-draft "S" (BCNYS 716.2.2.1's label, which says nothing of the duration). "60 min",
"1 HR", "1-1/2 hr", "1.5 hours", "3/4 hr" and "20 MIN S" are read (60, 60, 90, 90, 45, 20). Anything else is not:
a number with no unit ("60": minutes or hours?), a label letter ("B", "B-label": an old door label class, not a
duration), two durations, words ("None", "Non-rated", "NR": blank is the usual way to say unrated, and "none" is
never guessed to be 0), a figure that isn't a whole number of minutes. Not read is not stated: the rules reading it
need review, never a pass and never a fail. Plain code, no AI.
"""

import re

FRACTIONS = {"½": " 1/2", "¼": " 1/4", "¾": " 3/4", "⅓": " 1/3", "⅔": " 2/3"}
DASHES = ("‐", "‑", "‒", "–", "—", "−")
UNITS = {"min": 1, "mins": 1, "minute": 1, "minutes": 1, "hr": 60, "hrs": 60, "h": 60, "hour": 60, "hours": 60}
TAILS = ("", "rated", "fire rated", "fire-rated", "rating", "fire rating", "s")
NUMBER = re.compile(r"^(?:(?P<whole>\d+)(?:(?:\s+|\s*-\s*)(?P<frac>\d+/\d+))?|(?P<decimal>\d+\.\d+)|(?P<alone>\d+/\d+))"
                    r"\s*-?\s*(?P<unit>[a-z]+)\.?\s*(?P<tail>.*)$")


def minutes(text) -> int | None:
    """The duration `text` says, in whole minutes; None where it isn't a plain duration (module doc)."""
    if not isinstance(text, str):
        return None
    t = text.strip().lower()
    for k, v in FRACTIONS.items():
        t = t.replace(k, v)
    for d in DASHES:
        t = t.replace(d, "-")
    t = re.sub(r"\s+", " ", t).strip()
    m = NUMBER.match(t)
    if not m or m.group("unit") not in UNITS or m.group("tail").strip() not in TAILS:
        return None
    if m.group("alone"):
        value = _fraction(m.group("alone"))
    elif m.group("decimal"):                          # a decimal never takes a fraction after it ("1.5 1/2")
        value = float(m.group("decimal"))
    else:
        frac = _fraction(m.group("frac")) if m.group("frac") else 0.0
        value = None if frac is None else float(m.group("whole")) + frac
    if value is None:
        return None
    got = value * UNITS[m.group("unit")]
    whole = round(got)
    if abs(got - whole) > 1e-6 or whole < 0:
        return None
    return whole


def _fraction(text: str) -> float | None:
    top, bottom = (int(x) for x in text.split("/"))
    if bottom == 0 or top >= bottom:
        return None                                   # "1 3/2": not a plain fraction of an hour
    return top / bottom
