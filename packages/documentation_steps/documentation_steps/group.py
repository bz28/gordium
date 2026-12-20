"""Step 02: a room's occupancy group, from decisions.yaml's rows. The only place a group is decided. What isn't known is
asked for, unless every answer gives the same group."""
import math
import re
from dataclasses import dataclass, field

from . import tables

HOLDS, FAILS = True, False         # a condition that can't be told yet is None


@dataclass(frozen=True)
class Outcome:
    """`groups`: what the code gives (one, or several it allows); `settled`: the code decides, or allows any of them;
    False leaves it to a person. `row`: the row of decisions.yaml it came from."""
    groups: tuple
    section: str
    quote: str
    settled: bool = True


@dataclass
class Decision:
    outcome: Outcome | None = None
    ask: list = field(default_factory=list)      # the facts to ask for, the first the one to ask now
    missing: list = field(default_factory=list)  # values the model doesn't give (area_sf), or not yet (kitchen_area)


@dataclass
class Known:
    """What is known of a room: the architect's facts, and the values worked out from the model (a pair: the least it
    can be, and the most, None when there is no telling)."""
    facts: dict
    values: dict                                  # name -> (low, high or None) | True | False | None
    serves: str | None = None
    dining: str | None = None
    by_fact: dict = field(default_factory=dict)   # a value not known -> the fact that would tell it


def compare(limit: str, low, high) -> bool | None:
    op, n = re.fullmatch(r"(<=|>=|<|>)(\d+)", limit).groups()
    n = int(n)
    test = {"<": lambda v: v < n, "<=": lambda v: v <= n, ">": lambda v: v > n, ">=": lambda v: v >= n}[op]
    a, b = test(low), (test(high) if high is not None else op in (">", ">="))
    return a if a == b else None


def _holds(key: str, want, known: Known) -> bool | None:
    if key in known.values:
        have = known.values[key]
        if have is None:
            return None
        if isinstance(have, bool):
            return have == want
        return compare(want, *have)
    have = known.facts.get(key)
    if have is None:
        return None
    return compare(want, have, have) if isinstance(have, (int, float)) else have in want if isinstance(want, list) else have == want


def _outcome(row: dict, known: Known) -> Outcome | str:
    """The row's groups, or the fact still needed to say them ("serves")."""
    out = []
    for g in row.get("groups") or [row["group"]]:
        if g == "served":
            g = known.serves
        elif g == "dining":
            g = known.dining or known.facts.get("serves")
        if g is None:
            return "serves"
        if g not in out:
            out.append(g)
    cite = row.get("instead")
    if not cite or not all(_holds(k, want, known) for k, want in cite["when"].items()):
        cite = row
    return Outcome(tuple(out), cite["section"], cite["quote"], not row.get("review", False))


def decide(use: tables.Use, known: Known) -> Decision:
    """The first row that holds. A row not yet known to hold or fail is followed both ways: when every way ends in the
    same groups nothing is asked; else its first fact not known is."""
    ask, missing, ends = [], [], []
    for row in tables.rows(use):
        state, gaps = HOLDS, []
        for key, want in (row.get("when") or {}).items():
            got = _holds(key, want, known)
            if got is False:
                state = FAILS
                break
            if got is None:
                state = None
                gaps.append(key)
        if state is FAILS:
            continue
        for key in gaps:
            # a value the model can't give alone is asked by the fact it waits on: the seats, the water, the load itself
            fact = known.by_fact.get(key)
            into, key = (ask, fact) if fact else (missing if key in known.values else ask, key)
            if key not in into:
                into.append(key)
        end = _outcome(row, known)
        if isinstance(end, str):
            if end not in ask:
                ask.append(end)
            ends.append(None)
        else:
            ends.append(end)
        if state is HOLDS:
            break
    if ends and all(e is not None for e in ends) and len({(e.groups, e.settled) for e in ends}) == 1:
        return Decision(ends[-1])
    if missing and not ask:
        return Decision(None, [], missing)
    return Decision(None, ask, missing)


def occupant_load(use: tables.Use, area: float | None, facts: dict) -> tuple | None:
    """(least, most) occupants by Table 1004.5 (1004.6 for fixed seats), or None when it can't be told. Rounded up: a
    part of a person is a person."""
    said = facts.get("stated_load")
    if use.load == "seats":          # 1004.6: the floor with no fixed seats is added: the seats are the least it can be
        seats = facts.get("seats")
        return None if seats is None else (said, said) if said and said >= seats else (seats, None)
    if use.load is None or area is None:
        return None
    up = lambda a, f: math.ceil(round(a / f, 6))
    f = tables.load_factors()
    if use.load == "pool":          # 1004.3: each function's own floor area; which is water isn't known until stated
        water, deck = f["rink_pool"]["factor"], f["pool_deck"]["factor"]
        wet = facts.get("water_sf")
        if wet is None:
            return up(area, water), up(area, deck) if facts.get("spectators") == "No" else None
        if wet > area:
            return None
        n = math.ceil(round(wet / water + (area - wet) / deck, 6))
        return (n, n) if facts.get("spectators") == "No" else (said, said) if said and said >= n else (n, None)
    factor = f[use.load]["factor"]
    if factor is None:              # the table sends it elsewhere (bowling lanes): the architect's own figure
        return None if said is None else (said, said)
    n = up(area, factor)
    if use.table == "sport" and facts.get("spectators") != "No":      # the spectators' own seats are added to the floor's
        return (said, said) if said and said >= n else (n, None)
    return n, n
