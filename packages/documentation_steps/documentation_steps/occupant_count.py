"""Step 05, Count occupants (2025 BCNYS Section 1004): each room's occupant load, and each floor's.

A room's load is its area divided by the factor Table 1004.5 gives its function, rounded up for the room, and the rooms
of a floor are then added (1004.5; rounding up is Gordium's reading of "not less than", rules/occupants.yaml). Fixed
seats are counted instead of the area (1004.6). Floors are never added together (1004.2.3). The factors are the
Building Code rulebook's own record (tables.load_factors()), never typed here.

A factor of the GROSS floor area counts the corridors, walls and closets too (202), and a room's own area doesn't hold
them. So a gross room is read twice, as the egress checker reads it (design_checker/occupant_load.py): alone, and with
its share of the floor's area that holds no occupants of its own. The count is the higher, and there is a count only
where both are known: without the floor's area (step 03) a gross room needs input.

Never a false pass: a room with no area, no confirmed use, no function, or a question unanswered has no count. An
outdoor area's load (1004.7), the building official's approved number (1004.5, exception) and any load the architect
states are used as stated and shown as a person's check, never as a pass.

What step 06 reads (`check(...)["rooms"]`, one entry for every room on the floors ticked):

    {"room": id, "level": level id, "name": "Dining (101)",
     "group": the occupancy group approved in step 02 ("A-2", "none") or None,
     "people": 36,            # the count: the higher reading; None while the room has no count
     "people_low": 36, "people_high": 36,      # the two readings (the same but for a gross factor); None with no count
     "basis": "table" | "seats" | "stated" | "official" | "outdoor" | "none",    # none: no occupants of its own (0)
     "review": False,         # True: the count stands on a person's check (stated, official, outdoor)
     "scheduled": None,       # a higher count the architect's own schedule shows for the room, else None
     "scheduled_over": False} # True: that higher count is past one for each 7 sf (1004.5.1), a person's check

A check against a most-people limit takes `people` (and the larger of it and `scheduled`, the architect's own increased
load, 1004.5.1; never a pass on one that is `scheduled_over`); with `people` None there is nothing to pass on.

A floor's entry (`check(...)["floors"]`) is `complete` only where every room has a count and no enclosed space on the
floor is without a room (step 01): its `gap` says so otherwise, and its people are "so far".

How the corridors and walls of a floor fall to its gross rooms is Gordium's reading (rules/occupants.yaml, `share`): in
proportion to their areas. Where the gross rooms' factors differ the count is a person's check, never a pass.
"""
import math
import re
from collections import defaultdict
from functools import cache

import yaml

from . import stated, tables
from .finding import ARCHITECT, CONFIRM, FAIL, FAILS, FIX, MARK, NEEDS, PASS, PASSES, REVIEW, ask, item

STEP = 5
TABLE, SEATS, STATED, OFFICIAL, OUTDOOR, NONE = "table", "seats", "stated", "official", "outdoor", "none"
SLACK = 0.5                    # sq ft: a floor area this much under its rooms' is still the floor's (as step 03 takes it)
# what a click writes (actions.py, DocJob.cs): Gordium's own room fields, the architect's own count, the schedule itself
FUNCTION_MARK, FACTOR_MARK, LOAD_MARK, SCHEDULE_COUNT, SCHEDULE = "occupant_function", "occupant_factor", "occupant_load", "schedule_count", "occupant_schedule"
SCHEDULE_NAME = "Occupant Load"


@cache
def _t() -> dict:
    """rules/occupants.yaml, checked as it is read: every row of the rulebook's table has its words here, every use
    with no row of its own is one this step knows what to do with, and the function asked for offers exactly the rows."""
    t = tables._read("occupants")
    rows = tables.load_factors()
    if set(t["functions"]) != set(rows) or len(set(t["functions"].values())) != len(rows):
        raise ValueError("occupants.yaml: its functions aren't the rulebook's rows of Table 1004.5")
    special = set(t["no_occupants"]) | set(t["ask_function"]) | set(t["outdoor"])
    bare = {u.id for u in tables.uses().values() if u.load is None}
    if bare != special or not special <= set(tables.uses()) or not set(t["two_functions"]) <= set(t["ask_function"]):
        raise ValueError(f"occupants.yaml: uses with no row of Table 1004.5 and the uses it lists differ: {sorted(bare ^ special)}")
    if tables.facts()["load_function"]["answers"] != [*t["functions"].values(), t["none"]]:
        raise ValueError("facts.yaml: load_function's answers aren't occupants.yaml's rows")
    return t


def cite(key: str) -> tuple:
    """(section, the code's words) for a key of occupants.yaml's quotes: "1004.6 booths" is in 1004.6."""
    return ("1004.5" if key.startswith("Table") else key.split()[0]), _t()["quotes"][key]


def up(x: float) -> int:
    """A part of a person is a person (the rounding reading); 36.0000001 from floating point is 36. Any floor at all
    holds one person: never 0 for an area, however small."""
    return max(1, math.ceil(round(x, 6))) if x > 0 else 0


def _num(x) -> float | None:
    return float(x) if isinstance(x, (int, float)) and not isinstance(x, bool) and math.isfinite(x) and x > 0 else None


def _words(x: float, agrees) -> str:
    """A figure in the fewest decimals that still agree with the count it leads to: never "540 sf ÷ 15 = 36 → 37"."""
    for places in (0, 1, 2, 3, 4, 6):
        s = f"{x:,.{places}f}"
        if agrees(float(s.replace(",", ""))):
            return s
    return repr(x)


def _division(area: float, factor: float, n: int) -> str:
    """"530 sf ÷ 15 = 35.33 → 36", or "1,200 sf ÷ 15 = 80": what is shown works out to the count shown."""
    a = _words(area, lambda v: up(v / factor) == n)
    q = float(a.replace(",", "")) / factor          # of the area as it is shown: "540 sf ÷ 15 = 36", never "= 35.97"
    if abs(q - round(q)) < 1e-6 and round(q) == n:
        return f"{a} sf ÷ {factor:g} = {n:,}"
    qs = next((s for s in (f"{q:,.{p}f}" for p in (2, 3, 4, 6)) if math.ceil(float(s.replace(",", ""))) == n and float(s.replace(",", "")) != n), repr(q))
    return f"{a} sf ÷ {factor:g} = {qs} → {n:,}"


def _fact(key: str, value, note=None) -> dict:
    """A fact as the pane asks it (the shape stage1._fact gives)."""
    f = tables.facts()[key]
    control = "number" if "number" in f else "toggle" if len(f["answers"]) == 2 else "list"
    return {"key": key, "ask": f["ask"], "label": f["short"], "scope": f["scope"], "control": control, "answers": f.get("answers"),
            "value": None if value is None else str(value), "note": note, "section": f["section"]}


class _Count:
    """One room's count as it is worked out: who it is, what it waits on, and the words shown."""

    def __init__(self, r):
        self.r = r
        self.fid = None                 # the row of Table 1004.5
        self.basis = None
        self.area_kind = None           # "gross" | "net" | None: how its area is counted for the floor's share
        self.low = self.high = None
        self.filter = NEEDS
        self.ask = None
        self.reason = None
        self.cite = cite("1004.5")
        self.values, self.facts, self.notes = [], [], []
        self.factor = self.wet = self.row_quote = None
        self.pending = False            # counted by its area: its readings wait on the floor's share
        self.decked = False             # a pool or a rink: its water (or ice) and its deck, two factors
        self.asked_none = False         # the architect's answer that it holds no occupants of its own
        self.stated_floor = False       # its floor's area is only stated: no wall outline confirms it
        self.split = False              # its share is split with rooms of another gross factor

    @property
    def people(self):
        return self.high

    def needs(self, a: dict, reason=None, at=None):
        self.filter, self.ask, self.reason, self.low, self.high = NEEDS, a, reason or a["headline"], None, None
        if at:
            self.cite = cite(at)
        return self

    def fact(self, key: str, headline=None, at=None):
        f = tables.facts()[key]
        if key not in [x["key"] for x in self.facts]:
            self.facts.append(_fact(key, None))
        return self.needs(ask(MARK, f"fact:{key}:{self.r.id}", headline or f["ask"], [self.r.id], field=key), at=at)

    def person(self, n: int, basis: str, reason: str, at: str, low: int | None = None):
        """A count that stands on what was stated: used, and a person's check."""
        self.low, self.high = (n if low is None else low), n
        self.basis, self.filter, self.reason, self.cite = basis, ARCHITECT, reason, cite(at)
        self.ask = ask(CONFIRM, f"occupants:{self.r.id}", reason, [self.r.id])
        return self

    def passes(self, low: int, high: int, basis: str, reason=None):
        if self.r.use.id in _t()["two_functions"]:      # whichever way it is counted: one row for two functions
            return self.person(high, basis, "A live/work unit holds two functions, each counted by its own floor area (1004.3): a person checks the one row covers both", "1004.3", low)
        self.low, self.high, self.basis, self.filter, self.ask, self.reason = low, high, basis, PASS, None, reason
        return self


def _function(r) -> tuple:
    """(what the room is for the count, the row of Table 1004.5): "none", "outdoor", "ask", or "row" with its id."""
    t = _t()
    if r.use.id in t["outdoor"]:
        return OUTDOOR, None
    if r.use.id in t["no_occupants"]:
        return NONE, None
    if r.use.id in t["ask_function"]:
        said = r.facts.get("load_function")
        if said is None or said == t["none"] and r.use.id in t["two_functions"]:        # a live/work unit always has occupants
            return "ask", None
        if said == t["none"]:
            return NONE, None
        return "row", next(k for k, label in t["functions"].items() if label == said)
    return "row", {"seats": "assembly_fixed_seats", "pool": "rink_pool"}.get(r.use.load, r.use.load)


def _first(r) -> _Count:
    """The room's count but for its floor's share: a gross room's second reading waits on every room of its floor."""
    c = _Count(r)
    t = _t()
    area = r.area
    c.values.append({"label": "Area", "value": "Not measured" if area is None else f"{_words(area, lambda v: True)} sf"})
    if r.use is None:
        return c.needs(ask(MARK, f"use:{r.id}", "Confirm its use" if r.proposal.use else "Choose its use", [r.id], goto=1), "Its use isn't confirmed: see step 01")
    kind, fid = _function(r)
    asked = r.use.id in t["ask_function"]
    if asked:
        c.facts.append(_fact("load_function", r.facts.get("load_function")))
    if kind == "ask":
        return c.fact("load_function", "Choose its function: its use doesn't settle the row of Table 1004.5")
    if kind == NONE:
        c.values.append({"label": "Function", "value": t["none"]})
        c.cite = cite("202 net")
        c.asked_none = asked
        return c.passes(0, 0, NONE, "No occupants of its own: its floor counts with the rooms it serves (202)")
    said = r.facts.get("stated_load")
    if kind == OUTDOOR:
        c.values.append({"label": "Function", "value": "Outdoor area"})
        c.facts.append(_fact("stated_load", said))
        if said is None:
            return c.fact("stated_load", "State the occupant load the building official assigns it", at="1004.7")
        return c.person(said, OUTDOOR, f"{said:,} as stated: an outdoor area's load is the building official's to assign, a person's check", "1004.7")
    c.fid = fid
    row = tables.load_factors()[fid]
    factor = row["factor"]
    c.values.append({"label": "Function", "value": t["functions"][fid]})
    c.row_quote = row["source"]["quote"]
    if fid == "assembly_fixed_seats":
        return _seats(c, said)
    if fid == "concentrated_business":
        factor = t["concentrated_business"]["sq_ft_per_occupant"]
    elif factor is None:                # the table sends it elsewhere (a bowling center's lanes, a mall): the architect's own figure
        c.facts.append(_fact("stated_load", said))
        at = "Table 1004.5 bowling" if fid == "bowling_center" else "Table 1004.5 mall"
        if said is None:
            return c.fact("stated_load", "State its occupant load: Table 1004.5 gives this function no factor", at=at)
        return c.person(said, STATED, f"{said:,} as stated: Table 1004.5 gives this function no factor, a person's check", at)
    if area is None:
        return c.needs(ask(FIX, f"state:{r.id}", "Close the walls around it", [r.id]), "No area: close the walls around it (step 01)")
    gross = fid == "concentrated_business" or row["area"] == "gross"
    c.area_kind = "gross" if gross else "net"
    c.factor = factor
    c.values.append({"label": "Factor", "value": f"{factor:g} sf {'gross' if gross else 'net'} per person"})
    c.wet = None
    c.decked = r.use.load == "pool" or r.use.id == "rink"
    if c.decked:                        # 1004.3: the water (or the ice) and the deck are two functions, each by its own floor area
        ice = r.use.id == "rink"
        wet = r.facts.get("water_sf")
        c.facts.append(_fact("water_sf", wet, "the ice, for a rink" if ice else None))
        if wet is None:
            return c.fact("water_sf", "How large is the ice (sq ft)? The floor around it is counted as deck" if ice else None, at="1004.3")
        if wet > area:
            return c.fact("water_sf", f"The {'ice' if ice else 'water surface'} stated, {wet:,} sf, is larger than the room", at="1004.3")
        c.wet = float(wet)
        c.values[-1] = {"label": "Factor", "value": f"{factor:g} sf gross per person on the {'ice' if ice else 'water'}, {tables.load_factors()['pool_deck']['factor']:g} on the deck"}
    c.pending = True                    # the readings, once the floor's share is known
    return c


def _seats(c: _Count, said) -> _Count:
    """1004.6: the seats are counted; floor without fixed seats is counted by Table 1004.5 and added to them."""
    r = c.r
    seats, more = r.facts.get("seats"), r.facts.get("no_seat_floor")
    c.facts += [_fact("seats", seats), _fact("no_seat_floor", more)]
    c.cite = cite("1004.6")
    c.notes += ["A wheelchair space and its companion seat count one each; a bench without arms, one for each 18 inches; a booth, one for each 24 inches (1004.6)"]
    if seats is None:
        return c.fact("seats", at="1004.6")
    c.values.append({"label": "Fixed seats", "value": f"{seats:,}"})
    if more == "No":
        return c.passes(seats, seats, SEATS)
    if more is None:
        return c.fact("no_seat_floor", at="1004.6")
    c.facts.append(_fact("stated_load", said))
    if said is None or said < seats:
        why = "State its occupant load: the seats, and the floor without seats by Table 1004.5" if said is None else f"The {said:,} stated is fewer than its {seats:,} seats"
        return c.fact("stated_load", why, at="1004.6")
    return c.person(said, STATED, f"{said:,} as stated, {seats:,} of them seats: a person checks the floor without seats is counted by Table 1004.5", "1004.6")


def _second(c: _Count, share: float | None, floor_words: str | None, mixed: bool = False) -> _Count:
    """The readings of a room counted by its area: alone, and (a gross factor) with its share of the floor."""
    r, t, area, factor = c.r, _t(), c.r.area, c.factor
    gross = c.area_kind == "gross"
    deck = tables.load_factors()["pool_deck"]["factor"]

    def count(a: float) -> int:
        return up(c.wet / factor + (a - c.wet) / deck) if c.wet is not None else up(a / factor)

    low = count(area)
    c.cite = (cite("1004.5")[0], c.row_quote)
    if c.wet is not None:
        c.values.append({"label": "Calculation", "value": f"{c.wet:,.0f} sf ÷ {factor:g} + {_words(area - c.wet, lambda v: count(v + c.wet) == low)} sf ÷ {deck:g} → {low:,}"})
    else:
        c.values.append({"label": "Calculation", "value": _division(area, factor, low)})
    official = r.facts.get("official_load")
    sport = r.use.table == "sport"
    high = None
    if gross and share is not None:
        high = count(area * share)
        if high > low or share > 1 + 1e-9:
            whole = area * share
            words = (f"{_words(whole, lambda v: count(v) == high)} sf with its share → {high:,}" if c.wet is not None else _division(whole, factor, high))
            c.values.append({"label": "With its share of the floor", "value": words})
            c.notes.append(f"A gross factor counts the corridors, walls and closets too (202): the room takes its share of {floor_words}. The count is the higher of the two")
            c.notes.append(t["readings"]["share"])
            c.split = mixed
    if any("→" in v["value"] for v in c.values):          # said where a part of a person was counted as one
        c.notes.append(t["readings"]["rounding"])
    if (r.approved or "").startswith("A"):
        c.notes.append("An assembly room: post its occupant load near the main exit (1004.9)")
    if c.fid == "concentrated_business":
        said = r.facts.get("stated_load")
        c.facts.append(_fact("stated_load", said))
        if said is None:
            return c.fact("stated_load", "State the occupant load as approved: never less than one for each 50 sf", at="1004.8")
        if gross and high is None:
            return _floor(c)
        return c.person(max(said, high), STATED, f"{max(said, high):,}: the larger of the {said:,} stated and one for each 50 sf gross; the approval is a person's check", "1004.8")
    if sport:                           # spectators' seats are added to the floor's own count
        watching = r.facts.get("spectators")
        c.facts.append(_fact("spectators", watching))
        if watching is None:
            return c.fact("spectators", at="1004.6")
    if official is not None or not sport or r.facts.get("spectators") == "No":
        c.facts.append(_fact("official_load", official))
    if official is not None:
        most = high if high is not None else low
        cap = _cap()
        if official > most and gross and high is None:      # more than the table's, or not: its share of the floor says
            return _floor(c)
        if official > most and official * cap > area:
            c.low = c.high = None
            c.filter, c.ask = FAIL, None
            c.reason = f"The {official:,} stated is more than Table 1004.5's {most:,} and more than one for each {cap:g} sf: not allowed (1004.5.1)"
            c.cite = cite("1004.5.1")
            return c
        return c.person(official, OFFICIAL, f"{official:,} approved by the building official, as stated, in place of Table 1004.5's {most:,}{' or more' if gross and high is None else ''}: a person checks the approval",
                        "1004.5 exception")
    if gross and high is None:
        return _floor(c)
    high = low if high is None else max(high, low)
    if sport and r.facts.get("spectators") == "Yes":
        said = r.facts.get("stated_load")
        c.facts.append(_fact("stated_load", said))
        if said is None or said < high:
            why = "State its occupant load with the spectators' seats" if said is None else f"The {said:,} stated is fewer than its floor alone holds, {high:,}"
            return c.fact("stated_load", why, at="1004.6")
        return c.person(said, STATED, f"{said:,} as stated, with the spectators' seats: a person's check", "1004.6")
    if gross and share is not None and c.stated_floor:       # the share is of an area someone stated, as step 03 holds it too
        return c.person(high, TABLE, f"{high:,} with its share of the story's floor area as stated, which the walls don't confirm: a person checks the area", "202 gross", low)
    if c.split:                         # how the corridors and walls fall to rooms of different factors is a reading
        return c.person(high, TABLE, f"{high:,} by Gordium's reading of the floor's share, between rooms with different gross factors: a person checks which rooms the corridors and walls serve", "202 gross", low)
    return c.passes(low, high, TABLE)


@cache
def _cap() -> float:
    """1004.5.1: an increased load is never more than one occupant for each 7 sq ft (the rulebook's record)."""
    return yaml.safe_load(tables.LOAD_FACTORS.read_text(encoding="utf-8"))["increase_cap"]["sq_ft_per_occupant"]


def _floor(c: _Count) -> _Count:
    level = c.r.raw.get("level")
    return c.needs(ask(MARK, f"floor_area:{level}", "Needs the floor's area: see step 03", [c.r.id], goto=3),
                   "A gross factor counts its share of the floor's corridors and walls (202): the floor's area isn't known, see step 03", at="202 gross")


def _share(counts: list, floor_sf) -> tuple:
    """A floor's share for its gross rooms: the floor's area, less the rooms counted on their own (net factors, seats,
    stated loads), over the gross rooms' own areas. Rooms with no count yet, outdoor areas and rooms with no occupants
    of their own are not taken out, so the share is never too small. None where the floor's area isn't known or is
    less than its rooms'."""
    floor = _num(floor_sf)
    gross = sum(c.r.area for c in counts if c.area_kind == "gross" and c.r.area)
    if floor is None or gross <= 0:
        return None, None
    indoors = sum(c.r.area or 0.0 for c in counts if not (c.r.use and c.r.use.id in _t()["outdoor"]))
    if floor + SLACK < indoors:
        return None, None
    own = sum(c.r.area or 0.0 for c in counts if c.r.area and (c.area_kind == "net" or c.basis in (SEATS, STATED) and c.high is not None and c.area_kind is None))
    share = max(1.0, (floor - own) / gross)
    waiting = sum(c.r.area or 0.0 for c in counts if c.area_kind is None and c.high is None)
    words = (f"the floor's {floor:,.0f} sf" + (f" less the {own:,.0f} sf of rooms counted on their own" if own else "") + f", over the {gross:,.0f} sf of rooms with a gross factor"
             + (f" (the {waiting:,.0f} sf of rooms with no count yet stay in the share until they have one)" if waiting else ""))
    return share, words


def check(read: dict, levels: list[dict], rooms: list, mixed: dict) -> dict:
    """Step 05's answer over the rooms of the floors ticked (stage1's rooms, their uses and facts read)."""
    t = _t()
    building = stated.read((read.get("building") or {}).get("facts"), "building")
    floors_sf = {c["id"]: (c.get("area") or {}).get("sf") for c in mixed.get("levels") or []}
    story = {c["id"]: (c.get("story") or {}).get("number") for c in mixed.get("levels") or []}
    unconfirmed = {c["id"] for c in mixed.get("levels") or [] if (c.get("area") or {}).get("source") == "stated"}
    names = {l["id"]: l["name"] for l in levels}
    by_level = defaultdict(list)
    counts = []
    for r in rooms:
        c = _first(r)
        counts.append(c)
        by_level[r.raw.get("level")].append(c)
    for level, mine in by_level.items():
        share, words = _share(mine, floors_sf.get(level)) if level in names else (None, None)
        factors = {(c.factor, c.decked) for c in mine if c.area_kind == "gross" and c.factor}
        for c in mine:
            if level not in names:      # on no floor that was read: in no floor's total, so no count
                c.pending = False
                c.needs(ask(FIX, f"state:{c.r.id}", "Its level isn't one of the floors read: check again", [c.r.id]))
            if c.pending:
                c.stated_floor = level in unconfirmed
                _second(c, share, words, len(factors) > 1)
    for mine in by_level.values():      # a room with no occupants of its own: its floor is counted with a gross room's, or with none
        taken = any(c.area_kind == "gross" and c.people is not None for c in mine)
        for c in mine:
            if c.basis == NONE and not taken and c.asked_none:
                c.fact("load_function", "No room on its floor is counted by a gross floor area that would take its floor in: choose its function", at="202 net")
            elif c.basis == NONE and not taken:
                c.reason = "No occupants of its own: left out of the net floor area (202)"
    schedule, compare = _schedule(read, counts)
    items, export = [_outdoor(building)], []
    for c in counts:
        r = c.r
        level = r.raw.get("level")
        note = compare.get(r.id, {})
        notes = c.notes + ([note["says"]] if note.get("says") else [])
        status = PASSES if c.filter == PASS else FAILS if c.filter == FAIL else REVIEW
        items.append(item(f"occ:{r.id}", STEP, c.cite[0], r.name, status, *c.cite, asks=[c.ask] if c.ask and status == REVIEW else [],
                          level=[level] if level else [], elements=[r.id], reason=c.reason, room=r.id, people=c.people,
                          says=None if c.people is None else f"{c.people:,}", use_label=r.use.label if r.use else None,
                          values=c.values, facts=_ordered(c.facts), notes=notes, settled=c.filter == ARCHITECT or None))
        export.append({"room": r.id, "level": level, "name": r.name, "group": r.approved, "people": c.people, "people_low": c.low,
                       "people_high": c.high, "basis": c.basis if c.people is not None else None, "review": c.filter == ARCHITECT and c.people is not None,
                       "scheduled": note.get("higher"), "scheduled_over": bool(note.get("over")),
                       "function": None if c.people is None else next((v["value"] for v in c.values if v["label"] == "Function"), None),
                       "factor": None if c.people is None else next((v["value"] for v in c.values if v["label"] == "Factor"), None)})
    floors = []
    from .stage1 import spaces_left     # step 01's own list (stage1 imports this module)
    bare = None if read.get("empty_areas") is None else {s.get("level") for s in spaces_left(read)}
    shared = defaultdict(list)
    for level, n in story.items():
        if n:
            shared[n].append(level)
    for l in levels:
        mine = by_level.get(l["id"]) or []
        if not mine and bare is not None and l["id"] not in bare:
            continue
        counted = [c for c in mine if c.people is not None]
        others = [names[o] for o in shared.get(story.get(l["id"]), []) if o != l["id"] and o in names]
        gap = ("Gordium couldn't read whether a space on this floor has no room: see step 01" if bare is None
               else "A space on this floor has no room: its people are in no count, see step 01" if l["id"] in bare else None)
        floors.append({"level": l["id"], "name": l["name"], "people": sum(c.people for c in counted), "people_low": sum(c.low for c in counted),
                       "complete": len(counted) == len(mine) and gap is None, "missing": len(mine) - len(counted), "gap": gap, "rooms": len(mine),
                       "note": (f"One story with {', '.join(others)}: floors are not added together (1004.2.3), but a mezzanine's people who leave through "
                                "the floor below are added there (1004.2.2), a person's check") if others else None})
    done = (bool(counts) and all(i["filter"] == PASS for i in items) and all(f["complete"] and not f["note"] and not f["gap"] for f in floors)
            and schedule.get("filter") in (None, PASS) and schedule.get("state") != "unread")      # a schedule not read is not one checked
    return {"items": items, "floors": floors, "schedule": schedule, "rooms": export, "reading": t["readings"]["rounding"], "done": done,
            "not_counted": _not_counted(read)}


def _not_counted(read: dict) -> str | None:
    """The rooms in no count: on levels whose plans weren't ticked (only the floors ticked are counted, Luke, 2026-12-21),
    and of another phase than the one read. The page says which."""
    return ". ".join(filter(None, [_not_ticked(read), _other_phases(read)])) or None


def _other_phases(read: dict) -> str | None:
    """The rooms of other phases, with their levels where the read names them."""
    held = []
    for e in read.get("elsewhere") or []:
        levels = [(str(l["level"]), l["rooms"]) for l in e.get("levels") or [] if l.get("rooms")]
        n = max(e.get("rooms") or 0, sum(k for _, k in levels))
        if n:
            where = f" ({', '.join(f'{name}: {k}' for name, k in levels)})" if levels else ""
            held.append(f"{n} room{'s' if n != 1 else ''} in {'phase ' + e['phase'] if e.get('phase') else 'another phase'}{where}")
    return f"Not counted, only rooms in phase {read.get('phase')} are: {'; '.join(held)}" if held else None


def _not_ticked(read: dict) -> str | None:
    if "unread_levels" not in read and "groups_elsewhere" not in read:
        return "Only the floors ticked are counted. Gordium couldn't tell whether other levels have rooms: update the add-in"
    names = [str(n) for n in read.get("unread_levels") or []]
    names += [str(g["level"]) for g in read.get("groups_elsewhere") or [] if isinstance(g, dict) and g.get("level") is not None and str(g["level"]) not in names]
    names = list(dict.fromkeys(names))
    return f"Not counted, their plans aren't ticked: {', '.join(names)}. Tick a floor to count its rooms" if names else None


def _ordered(facts: list[dict]) -> list[dict]:
    """Each fact once, the last said of it (its value, once read)."""
    out = {}
    for f in facts:
        out[f["key"]] = f if f["value"] is not None or f["key"] not in out else out[f["key"]]
    return list(out.values())


def _outdoor(building: dict) -> dict:
    """1004.7: outdoor areas the occupants use. One drawn as a room is counted on its own row; of those not drawn the
    architect says whether there are any, and a person adds their load."""
    said = building.get("outdoor_areas")
    here = ("occ:outdoor", STEP, "1004.7", "Outdoor areas")
    more = {"facts": [_fact("outdoor_areas", said)], "values": [], "notes": ["An occupied roof or terrace drawn as a room is counted on its own row"]}
    if said is None:
        return item(*here, REVIEW, *cite("1004.7"), asks=[ask(MARK, "fact:outdoor_areas", tables.facts()["outdoor_areas"]["ask"], field="outdoor_areas")], **more)
    if said == "Yes":
        why = "Outdoor areas not drawn as rooms: a person adds the occupant load the building official assigns them"
        return item(*here, REVIEW, *cite("1004.7"), reason=why, asks=[ask(CONFIRM, "occupants:outdoor", why)], settled=True, **more)
    return item(*here, PASSES, *cite("1004.7"), reason="None but those drawn as rooms, as stated", **more)


# ---- the schedule ----------------------------------------------------------------------------------------------------

def _whole(text) -> int | None:
    """A whole number as a schedule shows it: 36, 1,200 or 36.0. Anything else (35,33 or 3.5.0) isn't read as one."""
    text = str(text).strip()
    m = re.fullmatch(r"(\d{1,3}(?:,\d{3})+|\d{1,9})(?:\.0+)?", text, re.ASCII)
    if re.fullmatch(r"\d{1,3}\.000", text):         # 1.000 may be a thousand, written with a dot
        m = None
    digits = m.group(1).replace(",", "") if m else ""
    return int(digits) if 0 < len(digits) <= 9 else None


def _mine(r: dict) -> dict:
    o = r.get("occupants")
    return o if isinstance(o, dict) else {}


def _schedule(read: dict, counts: list) -> tuple:
    """The project's occupant load schedule against the counts: (the card the pane shows, what is said of each room).
    A lower or blank count in the architect's own parameter is one Gordium writes on a click; a higher one is left as
    it is; a formula is never changed, only compared."""
    compare = {}
    if "occupant_schedule" not in read:
        return {"state": "unread", "title": "Occupant load schedule", "says": "This add-in doesn't read the project's schedules: update it", "filter": None, "button": None}, compare
    s = read["occupant_schedule"]
    if not isinstance(s, dict):
        return {"state": "none", "title": "No room schedule of occupant loads found", "says": "One click makes a room schedule named "
                f"“{SCHEDULE_NAME}”: Room, SF, Function, Factor and Result, with a total for each floor. One Ctrl+Z takes it back.",
                "filter": None, "button": "Make the schedule"}, compare
    name, kind, ours = str(s.get("name") or "the schedule"), s.get("count"), s.get("ours") is True
    card = {"state": "found", "name": name, "title": f"Schedule “{name}”", "filter": PASS, "button": None, "says": None}
    if s.get("others"):
        card["also"] = f"Other occupant schedules aren't compared: {', '.join(str(o) for o in s['others'])}"
    if kind not in ("parameter", "formula"):
        return {**card, "filter": ARCHITECT, "says": "Gordium found no occupant load column in it that it can read: a person compares it with these counts"}, compare
    field = s.get("field")
    column = f"its column “{field}”" if isinstance(field, str) and field.strip() else "its count column"
    maybe = [str(f) for f in s.get("fields") or [] if f != field] if isinstance(s.get("fields"), list) else []
    if maybe and not ours:
        return {**card, "filter": ARCHITECT, "says": f"More than one column in it could be the occupant load ({', '.join([str(field), *maybe])}): Gordium doesn't pick one or write "
                "into either. A person compares it with these counts"}, compare
    lower, unread, stale, blank, over = [], [], [], [], []
    torn = _torn(counts)
    for c in counts:
        if c.r.id in torn:
            compare[c.r.id] = {"says": "In a copy of a group whose other copies have a different count: Revit may keep one value in every copy, so Gordium writes none here. A person fills it in"}
            continue
        have = _mine(c.r.raw)
        text = have.get("schedule")
        text = None if text is None or not str(text).strip() else str(text).strip()
        if ours:                        # Gordium's own fields say exactly what is counted, or nothing
            want = _fields(c)
            if any((have.get(k) or "") != v for k, v in want.items()):
                stale.append(c)
            continue
        if c.people is None:
            continue
        n = None if text is None else _whole(text)
        if text is None:
            (blank if kind == "parameter" else unread).append(c)
        elif n is None:
            unread.append(c)
            compare[c.r.id] = {"says": f"The schedule shows “{text}”, which doesn't read as a whole number"}
        elif n < c.people and not _plain(text):     # only a number as Gordium writes it is written over without asking
            unread.append(c)
            compare[c.r.id] = {"says": f"The schedule shows “{text}”: Gordium doesn't write over a number written that way. Check it against the {c.people:,} counted"}
        elif n < c.people:
            lower.append(c)
            compare[c.r.id] = {"says": f"The schedule shows {n:,}: lower than the {c.people:,} counted"}
        elif n > c.people:
            past = n * _cap() > (c.r.area or 0)       # 1004.5.1: never past one for each 7 sf of the room's own (occupiable) floor
            if past:
                over.append(c)
            compare[c.r.id] = {"higher": n, "over": past, "says": f"The schedule shows {n:,}: higher, left as it is" + (f"; over one for each {_cap():g} sf, a person's check (1004.5.1)" if past else "")}
    rooms = lambda n: f"{n} room{'s' if n != 1 else ''}"
    apart = (f". {rooms(len(torn))} in copies of a group have different counts: Revit may keep one value in every copy, so Gordium writes none of them. "
             "A person fills them in") if torn else ""
    if ours:
        n = len(stale) + len(_left_over(read, {c.r.id for c in counts}))
        bare = sum(1 for c in counts if c.people is None)
        some = f". {rooms(bare)} {'has' if bare == 1 else 'have'} no count yet: the schedule's floor totals are so far" if bare else ""
        if n:
            return {**card, "filter": NEEDS, "says": f"{rooms(n)} changed since it was filled in{some}{apart}", "button": "Update the schedule"}, compare
        if bare:                        # its floor totals are too low while a room on them has no count
            return {**card, "filter": NEEDS, "says": f"{rooms(bare)} {'has' if bare == 1 else 'have'} no count yet: the schedule's floor totals are so far{apart}"}, compare
        if torn:
            return {**card, "filter": ARCHITECT, "says": apart[2:]}, compare
        return {**card, "says": "Up to date with these counts, for the rooms of the floors ticked"}, compare
    if not any(c.people is not None for c in counts):
        return {**card, "filter": None, "says": "No room has a count to compare yet"}, compare
    if kind == "formula":
        if lower:
            return {**card, "filter": NEEDS, "says": f"It works {column} out with its own formula, and {rooms(len(lower))} come{'s' if len(lower) == 1 else ''} out lower "
                    "than counted here: see each room's row. Gordium doesn't change a formula"}, compare
        if unread:
            return {**card, "filter": ARCHITECT, "says": f"It works {column} out with its own formula. Gordium couldn't read its result for {rooms(len(unread))}: a person compares"}, compare
        if over:
            return {**card, "filter": ARCHITECT, "says": _over(over, column)}, compare
        if torn and len(torn) == sum(1 for c in counts if c.people is not None):
            return {**card, "filter": None, "says": "No room has a count to compare yet"}, compare
        return {**card, "says": f"Its own formula for {column} gives no room fewer people than counted here"}, compare
    if unread:
        return {**card, "filter": NEEDS, "says": f"{rooms(len(unread))} {'has a count' if len(unread) == 1 else 'have counts'} in {column} that {'doesn' if len(unread) == 1 else 'don'}'t read as a whole number: fix {'it' if len(unread) == 1 else 'them'} in Revit",
                "button": "Update the schedule" if lower or blank else None}, compare
    if lower or blank:
        n = len(lower) + len(blank)
        return {**card, "filter": NEEDS, "says": f"{rooms(n)} show{'s' if n == 1 else ''} fewer people in {column} than counted here, or none: one click writes the counts in. Higher counts are left as they are{apart}",
                "button": "Update the schedule"}, compare
    if over:
        return {**card, "filter": ARCHITECT, "says": _over(over, column) + apart}, compare
    if torn:
        return {**card, "filter": ARCHITECT, "says": apart[2:]}, compare
    return {**card, "says": f"No room shows fewer people in {column} than counted here"}, compare


def _plain(text) -> bool:
    """A whole number written as Gordium writes one: digits only."""
    return re.fullmatch(r"\d{1,9}", str(text).strip(), re.ASCII) is not None


def _torn(counts: list) -> set:
    """Rooms in the copies of a Revit group (the read's `copies` key: the group and the room's name) whose counts differ.
    Revit may keep one value in every copy, so none of them is written and a person fills them in."""
    by = defaultdict(list)
    for c in counts:
        key = _mine(c.r.raw).get("copies")
        if key:
            by[str(key)].append(c)
    return {c.r.id for mine in by.values() if len({c.people for c in mine}) > 1 for c in mine}


def _over(over: list, column: str) -> str:
    n = len(over)
    return (f"{n} room{'s' if n != 1 else ''} show{'s' if n == 1 else ''} more people in {column} than one for each {_cap():g} sf, the most an increased load may be (1004.5.1): "
            "a person's check. No room shows fewer than counted here")


def _left_over(read: dict, counted: set) -> list:
    """Rooms that are no longer counted (not placed, or another room's double) and still hold what Gordium wrote."""
    return [r["id"] for r in read.get("rooms") or [] if r.get("id") not in counted and any(_mine(r).get(k) for k in ("function", "factor", "load"))]


def _fields(c: _Count) -> dict:
    """Gordium's own three room fields for a room: blank while it has no count."""
    if c.people is None:
        return {"function": "", "factor": "", "load": ""}
    value = lambda label: next((v["value"] for v in c.values if v["label"] == label), "")
    return {"function": value("Function"), "factor": value("Factor"), "load": str(c.people)}


def writes(read: dict, answer: dict) -> tuple:
    """What "Make the schedule" or "Update the schedule" writes, from the answer to this same read: (undo name, writes).
    Nothing where the card offers no button."""
    occ = answer.get("occupants") or {}
    card = occ.get("schedule") or {}
    if not card.get("button"):
        raise ValueError("there is nothing to write to the schedule: check again")
    s = read.get("occupant_schedule")
    raw = {r["id"]: r for r in read["rooms"]}
    out = []
    if not isinstance(s, dict):
        out.append(("project", SCHEDULE, SCHEDULE_NAME))
    ours = not isinstance(s, dict) or s.get("ours") is True
    if ours:
        for rid in _left_over(read, {e["room"] for e in occ["rooms"]}):
            out += [(rid, mark, "") for key, mark in (("function", FUNCTION_MARK), ("factor", FACTOR_MARK), ("load", LOAD_MARK)) if _mine(raw[rid]).get(key)]
    by = defaultdict(set)
    for e in occ["rooms"]:
        if _mine(raw[e["room"]]).get("copies"):
            by[str(_mine(raw[e["room"]])["copies"])].add(e["people"])
    for e in occ["rooms"]:
        have = _mine(raw[e["room"]])
        if have.get("copies") and len(by[str(have["copies"])]) > 1:
            continue
        if ours:
            want = {"function": e["function"] or "", "factor": e["factor"] or "", "load": "" if e["people"] is None else str(e["people"])}
            for key, mark in (("function", FUNCTION_MARK), ("factor", FACTOR_MARK), ("load", LOAD_MARK)):
                if (have.get(key) or "") != want[key]:
                    out.append((e["room"], mark, want[key]))
        elif e["people"] is not None and s.get("count") == "parameter":
            text = have.get("schedule")
            n = None if text is None or not str(text).strip() else _whole(text)
            if text is None or not str(text).strip() or n is not None and n < e["people"] and _plain(text):        # never over a higher count, or text a person typed
                out.append((e["room"], SCHEDULE_COUNT, str(e["people"])))
    return ("Update occupant load schedule" if isinstance(s, dict) else "Make occupant load schedule"), out
