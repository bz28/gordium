"""Step 04, Map fire protection (2025 BCNYS 508.4, 420, 509, 707, 708, 711 and Table 716.1(2)): every wall and floor
between two rooms the code treats differently, the protection it needs, and whether the rating typed on its type in
Revit meets it. Three reasons a boundary needs a rating, all looked for on every boundary, the highest winning:

  between occupancy groups   Table 508.4's hours under the separated approach of step 03; none under the accessory and
                             nonseparated ones (508.2.4, 508.3.3), except Groups H-2 to H-5, separated all the same
  around homes               a dwelling or sleeping unit's walls are fire partitions and its floors horizontal
                             assemblies (420.2, 420.3; 708.3, 711.2.4.3), under every approach
  rooms with added hazards   the rooms of Table 509.1, as the architect marks them (509.4)

A door in a rated wall is held to Table 716.1(2). Nothing is guessed: a rating not typed or not read, a wall not found,
an answer not given or a rule that isn't clear is "needs input", never a pass. What the architect answers here is kept
in `Gordium: Fire protection` on Project Information. Plain code on the code's tables; no AI."""
import math
import re
from dataclasses import dataclass, field
from functools import cache

from . import mixed_use, tables
from .finding import FAIL, NEEDS, PASS

BARRIER, PARTITION, HORIZONTAL = "fire barrier", "fire partition", "horizontal assembly"
WALL, FLOOR = "wall", "floor"
MARK, PROJECT = "fire_protection", "project"
YES, NO = "Yes", "No"
NONE_NEEDED = "none"                # a boundary's status beside pass, needs_input and fail: the code asks for nothing here
WHOLE_UNITS = ("dwelling_unit", "guest_room", "lodging_room")      # uses that are a whole unit in one room
UNIT_TABLES = ("dwelling", "live_work", "hotel", "lodging", "congregate", "custodial_care")     # uses that are part of a unit
ENCLOSURES = ("stair", "elevator", "shaft")     # 713, 1023: their walls aren't this step's
HAZARD = ("H-1", *mixed_use.H_APART)
VERDICTS = {PASS: "Passes", NONE_NEEDED: "No rating needed", NEEDS: "Needs input", FAIL: "Fails"}


@cache
def _t() -> dict:
    return tables._read("separations")


def quote(key: str) -> str:
    return _t()["quotes"][key]


def _cite(key: str) -> dict:
    """A quote under its section: "708.3 exception 2" is section 708.3's; "Table 508.4 S" is Table 508.4's."""
    words = key.split()
    return {"section": " ".join(words[:2]) if words[0] == "Table" else words[0], "quote": quote(key)}


# ---- a rating as typed ------------------------------------------------------------------------------------------------

_FRACTIONS = {"½": " 1/2", "¼": " 1/4", "¾": " 3/4", "⅓": " 1/3", "⅔": " 2/3"}
_DASHES = ("‐", "‑", "‒", "–", "—", "−")
_UNITS = {"min": 1, "mins": 1, "minute": 1, "minutes": 1, "hr": 60, "hrs": 60, "h": 60, "hour": 60, "hours": 60}
_TAILS = ("", "rated", "fire rated", "fire-rated", "rating", "fire rating", "s")
_NUMBER = re.compile(r"^(?:(?P<whole>\d+)(?:(?:\s+|\s*-\s*)(?P<frac>\d+/\d+))?|(?P<decimal>\d+\.\d+)|(?P<alone>\d+/\d+))"
                     r"\s*-?\s*(?P<unit>[a-z]+)\.?\s*(?P<tail>.*)$")


def rating_minutes(text) -> int | None:
    """A type's Fire Rating as typed, in whole minutes, read exactly as Gordium's own check reads it
    (model_measurement/fire_rating.py; a test holds the two together): "1 HR", "1-hour", "60 min", "1-1/2 hr" and
    "3/4 hr" are read; a number with no unit, a label letter, words and two durations are not. Not read is None: asked,
    never taken for a rating and never for none."""
    if not isinstance(text, str):
        return None
    t = text.strip().lower()
    for k, v in _FRACTIONS.items():
        t = t.replace(k, v)
    for d in _DASHES:
        t = t.replace(d, "-")
    t = re.sub(r"\s+", " ", t).strip()
    m = _NUMBER.match(t)
    if not m or m.group("unit") not in _UNITS or m.group("tail").strip() not in _TAILS:
        return None
    if m.group("alone"):
        value = _fraction(m.group("alone"))
    elif m.group("decimal"):
        value = float(m.group("decimal"))
    else:
        frac = _fraction(m.group("frac")) if m.group("frac") else 0.0
        value = None if frac is None else float(m.group("whole")) + frac
    if value is None:
        return None
    got = value * _UNITS[m.group("unit")]
    whole = round(got)
    return None if abs(got - whole) > 1e-6 or whole < 0 else whole


def _fraction(text: str) -> float | None:
    top, bottom = (int(x) for x in text.split("/"))
    return None if bottom == 0 or top >= bottom else top / bottom


def span(minutes) -> str:
    """Minutes as the pane says them: "1 hr", "1½ hr", "¾ hr", "20 min"."""
    if minutes == math.inf:
        return "not known"
    m = int(minutes)
    if m == 0:
        return "no rating"
    whole, rest = divmod(m, 60)
    part = {0: "", 30: "½", 45: "¾", 15: "¼"}.get(rest)
    if part is None or (whole == 0 and rest not in (30, 45)):
        return f"{m} min"
    return f"{whole if whole else ''}{part} hr"


def _typed(e: dict) -> str | None:
    text = e.get("rating")
    return text.strip() if isinstance(text, str) and text.strip() else None


def _says(e: dict) -> str:
    """A type's rating in a few words: as read, or as typed where it isn't read."""
    typed = _typed(e)
    if typed is None:
        return "no rating typed"
    m = rating_minutes(typed)
    return span(m) if m is not None else f"“{typed}”"


# ---- the tables -------------------------------------------------------------------------------------------------------

_FIXED = re.compile(r"^(\d) hours?(?: (or|and) provide automatic sprinkler system)?$")
_EITHER = re.compile(r"^(\d) hours; or (\d) hour and provide automatic sprinkler system$")
_BY_GROUP = re.compile(r"^(\d) hour in Group ([A-Z, and]+) occupancies; (\d) hours in Group ([A-Z, and]+) occupancies\.$")


def _protection(text: str) -> tuple:
    """A row of Table 509.1 read from its own words: ("fixed", minutes, None | "or" | "and") of sprinklers;
    ("either", minutes without sprinklers, minutes with); ("by_group", {group letter: minutes}); ("elsewhere",) for the
    row the table sends to NFPA 70. Words that fit none of these are an error, never a guess."""
    if m := _FIXED.match(text):
        return "fixed", int(m[1]) * 60, m[2]
    if m := _EITHER.match(text):
        return "either", int(m[1]) * 60, int(m[2]) * 60
    if m := _BY_GROUP.match(text):
        return "by_group", {**{g: int(m[1]) * 60 for g in re.findall(r"\b[A-Z]\b", m[2])}, **{g: int(m[3]) * 60 for g in re.findall(r"\b[A-Z]\b", m[4])}}
    if text.startswith("See Sections") and "NFPA 70" in text:
        return ("elsewhere",)
    raise ValueError(f"separations.yaml: Table 509.1's \"{text}\" isn't read")


@cache
def rows() -> dict[str, dict]:
    """Table 509.1's rows by id, each with its protection as read."""
    out = {}
    for row in _t()["incidental_509_1"]:
        if row["id"] in out:
            raise ValueError(f"separations.yaml: {row['id']} is given twice")
        out[row["id"]] = {**row, "reads": _protection(row["protection"])}
    return out


def floor_601(ctype: str):
    """Table 601's floor construction for a type of construction, in minutes; "HT" for heavy timber."""
    cell = _t()["floor_601"].split()[mixed_use._t()["types"].index(ctype)]
    return cell if cell == "HT" else int(cell) * 60


def door_minutes(kind: str, wall_minutes, corridor: bool) -> int | None:
    """Table 716.1(2): the least rating of a door in a wall of this kind and rating; None where the table has no row."""
    t = _t()["doors_716_1_2"]
    table = t["fire_barrier"] if kind == BARRIER else t["corridor_partition"] if corridor else t["other_partition"]
    return next((row["door"] for row in table if row["wall"] * 60 == wall_minutes), None)


# ---- what the architect answered here -----------------------------------------------------------------------------------

KINDS = ("incidental", "sprinklers", "garage", "unit", "beside")
PAIRS = ("unit",)          # answers about the wall or floor between two rooms


def pair_key(a: str, b: str) -> str:
    return "+".join(sorted((a, b)))


def marks(text: str | None) -> dict[str, dict]:
    """`Gordium: Fire protection`: "incidental:<room>=<Table 509.1 row>; sprinklers:<room>=Yes; mechanical:<Group S-2 room>=No; unit:<room>+<room>=No;
    garage:<room>+<room>=No".
    Read strictly: a part that isn't one of these, or a key given two answers, is left out (so it is asked again)."""
    out = {k: {} for k in KINDS}
    twice = set()
    for part in (text if isinstance(text, str) else "").split(";"):
        kind, colon, rest = part.strip().partition(":")
        key, eq, value = rest.rpartition("=")
        kind, key, value = kind.strip(), key.strip(), value.strip()
        if not colon or not eq or not key or kind not in out:
            continue
        named = kind == "beside" and value not in (YES, NO) and bool(value) and not any(c in value for c in ";:=+") and value != key
        if not named and value not in (rows() if kind == "incidental" else GARAGE_ANSWERS if kind == "garage" else (YES, NO)):
            continue
        if kind not in PAIRS and "+" in key:    # an answer of the older kind, about two rooms: not read, so it is asked again
            continue
        if kind in PAIRS:
            ids = key.split("+")
            if len(ids) != 2 or not all(ids) or ids[0] == ids[1]:
                continue
            key = pair_key(*ids)
        if out[kind].setdefault(key, value) != value:
            twice.add((kind, key))
    for kind, key in twice:
        del out[kind][key]
    return out


def write_marks(all_: dict[str, dict]) -> str:
    return "; ".join(f"{kind}:{key}={value}" for kind in KINDS for key, value in sorted(all_[kind].items()))


def writes(read: dict, action: dict):
    """What a click of step 04 writes: a room's row of Table 509.1, whether it has sprinklers, or whether a wall or floor
    is a unit's edge or a garage's (Table 508.4 note c), or whether a room none was found beside shares a wall with one; null takes the answer back. Only rooms in the model as read are named."""
    key, value = action.get("key"), action.get("value")
    have = {r["id"] for r in read.get("rooms") or []}
    ids = [action.get("room")] if key not in PAIRS and action.get("room") is not None else list(action.get("rooms") or [])
    if key not in KINDS or len(ids) != (2 if key in PAIRS else 1) or len(set(ids)) != len(ids):
        raise ValueError(f"{key}: {value} isn't an answer")
    if any(not isinstance(i, str) or i not in have or any(c in i for c in ";:=+") for i in ids):
        raise ValueError("that room isn't in the model any more: check again")
    named = key == "beside" and isinstance(value, str) and value in have and value != ids[0] and not any(c in value for c in ";:=+")
    if value is not None and not named and value not in (rows() if key == "incidental" else GARAGE_ANSWERS if key == "garage" else (YES, NO)):
        raise ValueError(f"{key}: {value} isn't an answer")
    all_ = marks((read.get("building") or {}).get(MARK))
    at = pair_key(*ids) if key in PAIRS else ids[0]
    if value is None:
        all_[key].pop(at, None)
        if key == "incidental":
            all_["sprinklers"].pop(at, None)             # the answer was for that row
    else:
        all_[key][at] = value
    undo = {"incidental": "Mark incidental use" if value else "Take back incidental use", "sprinklers": "Sprinklers in the room",
            "unit": "Edge of a dwelling or sleeping unit", "garage": "Garage or not", "beside": "Rooms beside this one"}[key]
    return undo, [(PROJECT, MARK, write_marks(all_))]


# ---- what a boundary needs ----------------------------------------------------------------------------------------------

@dataclass
class Part:
    """One reason a boundary may need protection. `lo`: the minutes it asks for certain; `hi`: the most it may ask once
    what is open is settled (the same when nothing is). `block`: a person's answer or check without which nothing
    passes; `soft`: what would settle lo and hi; `fails`: it fails whatever the wall is."""
    why: str
    cites: list = field(default_factory=list)
    lo: float = 0
    hi: float = 0
    kind: str | None = None
    block: str | None = None
    soft: str | None = None
    fails: str | None = None
    notes: list = field(default_factory=list)
    ask: dict | None = None
    also: dict | None = None        # a second question the same part turns on
    quiet: bool = False             # worked out without a word from the architect, and asks nothing: not a boundary on its own


@dataclass
class Ctx:
    b: dict                         # the building's facts (mixed_use.building)
    stories: dict                   # level id -> step 03's card: its name, approach chosen and main group
    said: dict                      # marks()
    one_unit: bool                  # the building has one dwelling unit


def _in_groups(g: str, names) -> bool:
    """Whether a group is one of these: "H" stands for every Group H, "I-2" for itself."""
    return any(g == n or len(n) == 1 and g[0] == n for n in names)


def _chosen(a, b, ctx: Ctx) -> dict:
    """Step 03's approach on the level of each of two rooms (None where none is picked yet)."""
    return {lv: (ctx.stories.get(lv) or {}).get("chosen") for lv in dict.fromkeys(r.raw.get("level") for r in (a, b))}


FIRE_AREAS = "Not checked here: whether this also bounds a fire area, which can ask for more (Table 508.4 note f)"


GARAGE, MECHANICAL = "Garage", "Mechanical"
GARAGE_ANSWERS = (NO, GARAGE, MECHANICAL)


def _garage(a, b, ctx: Ctx):
    """The room of two that may be a garage, what the architect says of it, the question, and whether a home is on the
    other side. Asked once of a room, with three answers: every Group S-2 room beside another group (406.6.4.1), and a
    Group S-2 or U room beside a home (Table 508.4 note c, 406.3.2)."""
    listed, units = _t()["note_c_508_4"], _t()["unit_groups"]
    for r, other in ((a, b), (b, a)):
        home = other.approved.startswith("R-") or other.approved in units
        if r.approved in listed and r.approved != other.approved and (r.approved == _t()["mechanical_garage_group"] or home):
            said = ctx.said["garage"].get(r.id)
            return r, said, {"key": "garage", "ask": f"Is {r.name} a garage?", "rooms": [r.id], "value": said,
                             "options": [{"value": NO, "label": "Not a garage"}, {"value": GARAGE, "label": "A private garage, or an ordinary parking garage"},
                                         {"value": MECHANICAL, "label": "A mechanical-access enclosed parking garage"}],
                             "tip": "A private garage beside a home follows 406.3.2 (Table 508.4 note c), which this step doesn't check. "
                                    "A mechanical-access enclosed parking garage is 2 hours from every other occupancy (406.6.4.1)"}, home
    return None, None, None, False


def _garages(a, b, kind: str, ctx: Ctx) -> Part | None:
    """406.6.4.1: a mechanical-access enclosed parking garage is 2 hours from every other occupancy, whatever the approach
    and whatever Table 508.4 says; a private garage beside a home follows 406.3.2, a person's check. Until the room's
    one question is answered, nothing beside it passes."""
    r, said, ask, home = _garage(a, b, ctx)
    if r is None:
        return None
    minutes = round(_t()["mechanical_garage_hours"] * 60)
    apart = BARRIER if kind == WALL else HORIZONTAL
    cites = ["406.6.4.1"] + (["Table 508.4 c"] if home else [])
    if said is None:
        return Part(f"Group {r.approved} room, 406", cites, lo=0, hi=math.inf if home else minutes, kind=apart, ask=ask,
                    block=f"Say whether {r.name} is a garage: a private garage beside a home follows 406.3.2, "
                          "and a mechanical-access parking garage is 2 hours from every other occupancy (406.6.4.1)")
    if said == MECHANICAL:
        return Part("Mechanical-access parking garage, 406.6.4.1", ["406.6.4.1", "707.3.9" if kind == WALL else "711.2.4.1"], lo=minutes, hi=minutes, kind=apart, ask=ask)
    if said == GARAGE and home:
        return Part("Garage beside a home, 406.3.2", cites, lo=0, hi=math.inf, kind=apart, ask=ask,
                    block="A private garage beside a home follows 406.3.2, which this step doesn't check: a person's check")
    return Part("Not a garage, 406.6.4.1" if said == NO else "A garage, not mechanical-access, 406.6.4.1", ["406.6.4.1"], ask=ask)


def _between_groups(a, b, kind: str, ctx: Ctx) -> Part | None:
    """508: nothing between rooms of one group; Table 508.4 as separated, and for Groups H-2 to H-5 whatever the
    approach; nothing as nonseparated, or between an accessory occupancy and the main one."""
    ga, gb = a.approved, b.approved
    if ga == gb:
        return None
    wall = kind == WALL
    apart = BARRIER if wall else HORIZONTAL
    hazard = [g for g in (ga, gb) if g in mixed_use.H_APART]
    why = f"{ga} beside {gb}" if wall else f"{ga} and {gb}, one above the other"
    chosen = _chosen(a, b, ctx)
    exceptions = []
    if hazard:
        exceptions = (["508.2.4 hazard"] if mixed_use.ACCESSORY in chosen.values() else []) + (["508.3.3 hazard"] if mixed_use.NONSEPARATED in chosen.values() else [])
    elif mixed_use.SEPARATED not in chosen.values():
        open_ = [(ctx.stories.get(lv) or {}).get("name") or "its level" for lv, c in chosen.items() if c is None]
        if open_:
            return Part(why, ["508.4.4"], hi=math.inf, block=f"Pick the mixed-use approach for {' and '.join(open_)} in step 03: what {ga} beside {gb} needs turns on it (508.1)")
        unsettled = [(ctx.stories.get(lv) or {}).get("name") or "its level" for lv in chosen if (ctx.stories.get(lv) or {}).get("filter") != PASS]
        if unsettled:               # the approach saved fails there, can't be worked out yet, or waits on a person's check: nothing is taken from it
            return Part(why, ["508.4.4"], hi=math.inf, block=f"Settle step 03 for {' and '.join(unsettled)} first: its mixed-use approach doesn't stand yet, and what {ga} beside {gb} needs turns on it (508.1)")
        if "H-1" in (ga, gb):
            return Part(why, ["508.2.4", "508.3.3", "Table 508.4 NP"], hi=math.inf,
                        block="Table 508.4 doesn't permit Group H-1 beside any other group, and 508.2.4 and 508.3.3 don't speak of it: a person's check")
        if all(c == mixed_use.NONSEPARATED for c in chosen.values()):
            return Part("Nonseparated, 508.3.3", ["508.3.3"], notes=[FIRE_AREAS])
        mains = {(ctx.stories.get(lv) or {}).get("main") for lv, c in chosen.items() if c == mixed_use.ACCESSORY}
        if {ga, gb} & mains:
            return Part("Accessory, 508.2.4", ["508.2.4"], notes=[FIRE_AREAS])
        return Part(why, ["508.2.4"], hi=math.inf,
                    block=f"Neither {ga} nor {gb} is the main group here: 508.2.4 speaks only of an accessory occupancy and the main one, a person's check")
    system = ctx.b.get("sprinkler_system")
    if system is None:
        return Part(why, ["508.4.4", "Table 508.4 S"], hi=math.inf, block="Needs the sprinkler system (Gordium Setup): Table 508.4's hours turn on it")
    sprinklered = system == "NFPA 13"
    column = "S" if sprinklered else "NS"
    hours = mixed_use.separation(ga, gb, sprinklered)
    how = (f"Group {' and '.join(hazard)}, separated whatever the approach" if exceptions else "Separated") + f", Table 508.4 ({column})"
    cites = exceptions + ["508.4.4", "508.4.4.1", f"Table 508.4 {column}", "707.3.9" if wall else "711.2.4.1"]
    if hours is None:
        return Part(how, cites + ["Table 508.4 NP"], lo=math.inf, hi=math.inf, kind=apart,
                    fails=f"Table 508.4 doesn't permit {ga} beside {gb}" + ("" if sprinklered else " without NFPA 13 sprinklers throughout"))
    if hours == 0:
        return Part(how + ": no separation", cites + ["Table 508.4 N"], notes=[FIRE_AREAS])
    notes = [FIRE_AREAS]
    # Table 508.4 note c, on the cells of Group R against F-2, S-2 and U: garages follow 406.3.2 and 406.6.4 instead
    other = gb if ga.startswith("R-") else ga if gb.startswith("R-") else None
    if other in _t()["note_c_508_4"]:
        said = _garage(a, b, ctx)[1]            # the question and what blocks are _garages'; here only what the table still asks
        if said == NO:
            return Part(how, cites + ["Table 508.4 c"], lo=hours * 60, hi=hours * 60, kind=apart, notes=notes)
        if said == MECHANICAL:                  # note c sends it to 406.6.4: its 2 hours, not the cell's
            return Part(how + ": Table 508.4 note c", cites + ["Table 508.4 c"], notes=notes)
        return Part(how, cites + ["Table 508.4 c"], lo=0, hi=hours * 60, kind=apart, notes=notes)     # lo 0: 406.3.2 may ask for less
    if "S-2" in (ga, gb) and hours > 1:
        notes.append("Beside parking for private vehicles only, Table 508.4 note b takes 1 hour off: not taken here")
    return Part(how, cites, lo=hours * 60, hi=hours * 60, kind=apart, notes=notes)


def _unit_use(r) -> bool:
    return r.use is not None and r.use.table in UNIT_TABLES


def _edge(a, b, ctx: Ctx) -> tuple[str | None, bool]:
    """Whether the wall or floor between two rooms is the edge of a dwelling or sleeping unit (420.2, 420.3): Yes, No or
    not known, and whether that was worked out (True) or is the architect's answer. Worked out only where it can't be
    otherwise: a room that is a whole unit; a unit's room beside another occupancy; two rooms of the building's one
    dwelling unit."""
    units = _t()["unit_groups"]
    ua, ub = a.approved in units, b.approved in units
    if ua and ub and ctx.one_unit and all(r.use is not None and r.use.table == "dwelling" for r in (a, b)):
        return NO, True
    if any(r.use is not None and r.use.id in WHOLE_UNITS and r.approved in units for r in (a, b)):
        return YES, True
    if ua != ub and _unit_use(a if ua else b):
        return YES, True
    return ctx.said["unit"].get(pair_key(a.id, b.id)), False


def _unit_minutes(ctx: Ctx) -> tuple[int, int, str | None, bool]:
    """708.3 and 711.2.4.3: 1 hour; 1/2 hour in Types IIB, IIIB and VB with NFPA 13 sprinklers throughout. The least and
    the most while the sprinklers or the type aren't known, what is missing, and whether the half hour was taken."""
    t = _t()
    full, half = round(t["unit_hours"] * 60), round(t["unit_hours_sprinklered"] * 60)
    system, ctype = ctx.b.get("sprinkler_system"), ctx.b.get("construction_type")
    if system is None:
        return half, full, "Needs the sprinkler system (Gordium Setup): a unit's separation is 1/2 hour only with NFPA 13 sprinklers in Types IIB, IIIB and VB", False
    if system != "NFPA 13":
        return full, full, None, False
    if ctype is None:
        return half, full, "Needs the type of construction (Gordium Setup): a unit's separation is 1/2 hour only in Types IIB, IIIB and VB", False
    return (half, half, None, True) if ctype in t["unit_half_hour_types"] else (full, full, None, False)


def _unit(a, b, kind: str, ctx: Ctx) -> Part | None:
    """420.2 and 420.3: a dwelling or sleeping unit's walls and floors, against other units and anything else."""
    units = _t()["unit_groups"]
    if a.approved not in units and b.approved not in units:
        return None
    wall = kind == WALL
    edge, worked_out = _edge(a, b, ctx)
    ask = None if worked_out else {"key": "unit", "ask": "Is this the edge of a dwelling or sleeping unit?", "rooms": [a.id, b.id], "value": edge,
                                   "tip": "Yes: a unit on one side and another unit, or anything else, on the other (420.2, 420.3). "
                                          "No: both rooms are in one unit, or neither is in a unit"}
    cites = ["420.1", "420.2" if wall else "420.3", "708.3" if wall else "711.2.4.3"]
    if edge == NO:
        return Part("Not a unit's edge, 420.2" if wall else "Not a unit's edge, 420.3", cites[:2], ask=ask, quiet=worked_out)
    if {a.approved, b.approved} & set(_t()["note_c_508_4"]):
        # a home beside a garage: 406.3.2 speaks of private garages and dwelling units itself, and whether 420.2's hour
        # still holds there isn't settled by the words. Never a pass and never a fail from here; "No" keeps 420
        room, garage = _garage(a, b, ctx)[:2]
        if room is not None and garage in (None, GARAGE):     # _garages asks and blocks; no rating passes or fails on 420 meanwhile
            beside = "a garage" if garage else "a Group S-2 or U room"
            return Part(f"Dwelling or sleeping unit beside {beside}, 420.2" if wall else f"Dwelling or sleeping unit over or under {beside}, 420.3", cites, lo=0, hi=math.inf,
                        kind=PARTITION if wall else HORIZONTAL, ask=ask)
    garage_ask = None
    lo, hi, missing, half = _unit_minutes(ctx)
    notes = []
    if garage_ask:                              # the "No" this rests on stays on the card, to be seen and taken back
        cites = cites + ["Table 508.4 c"]
    if not (a.approved in units and b.approved in units):
        # 711.2.4.3's exception is for floors "separating dwelling units and sleeping units", and whether 708.3's
        # exception 2 reaches a unit's wall to another occupancy isn't settled by its words: the full hour is kept
        if half and wall:
            notes.append("Gordium's reading, to confirm: a unit's wall to another occupancy keeps the full hour. "
                         "The half hour of 708.3's exception 2 is taken only between rooms of the residential groups")
        full = round(_t()["unit_hours"] * 60)
        lo, hi, missing, half = full, full, None, False
    if a.approved != b.approved:
        chosen = _chosen(a, b, ctx).values()
        cites = (["508.2.4 units"] if mixed_use.ACCESSORY in chosen else []) + (["508.3.3 units"] if mixed_use.NONSEPARATED in chosen else []) + cites
    if half:
        cites.append("708.3 exception 2" if wall else "711.2.4.3 exception")
    if wall and any(r.use is not None and r.use.id == "corridor" for r in (a, b)):
        notes.append("Gordium's reading, to confirm: a unit's wall to a corridor is held to 420.2, and its doors to Table 716.1(2)'s row "
                     "for other fire partitions, not the lower one for corridor walls. The corridor's own wall (1020.2) is for the egress steps")
    why = "Dwelling or sleeping unit, 420.2" if wall else "Dwelling or sleeping unit, 420.3"
    if edge is None:
        return Part(why, cites, lo=0, hi=hi, kind=PARTITION if wall else HORIZONTAL, ask=ask, also=garage_ask, notes=notes,
                    soft="Say whether this is the edge of a dwelling or sleeping unit (420.2)" if wall else "Say whether this floor is the edge of a dwelling or sleeping unit (420.3)")
    return Part(why, cites, lo=lo, hi=hi, kind=PARTITION if wall else HORIZONTAL, soft=missing, ask=ask or garage_ask, also=garage_ask if ask else None, notes=notes)


def sprinklered(room, ctx: Ctx) -> tuple[bool | None, str | None]:
    """Whether a Table 509.1 room has sprinklers: NFPA 13 throughout reaches it; else as the architect says of the room
    (509.4.2.1: the room alone may have them); a building with none has none; else not known, and why."""
    system = ctx.b.get("sprinkler_system")
    if system == "NFPA 13":
        return True, None
    if (said := ctx.said["sprinklers"].get(room.id)) is not None:
        return said == YES, None
    if system is None:
        return None, f"Needs the sprinkler system (Gordium Setup), or say whether {room.name} has sprinklers (Table 509.1)"
    if system == "None":
        return False, None
    return None, f"Say whether {room.name} has sprinklers: an {system} system may not reach it (Table 509.1)"


def _incidental(room, kind: str, ctx: Ctx) -> Part | None:
    """509.4: a room of Table 509.1, as marked, against the rest of the building."""
    row = rows().get(ctx.said["incidental"].get(room.id))
    if row is None:
        return None
    wall = kind == WALL
    apart = BARRIER if wall else HORIZONTAL
    why = "Incidental use, Table 509.1"
    cites = ["509.4", "509.4.1", "707.3.7" if wall else "711.2.4.5"]
    note = f"{room.name}: {row['short']}"
    g = room.approved
    if row.get("only") and not _in_groups(g, row["only"]) or _in_groups(g, row.get("never") or []):
        return Part(why, cites, hi=math.inf, notes=[note],
                    block=f"Table 509.1's row \"{row['room']}\" isn't for a Group {g} room: pick {room.name}'s row again")
    reads = row["reads"]
    if reads[0] == "elsewhere":
        return Part(why, cites, hi=math.inf, notes=[note],
                    block="Table 509.1 sends electrical installations and transformers to NFPA 70, which Gordium doesn't read: a person's check")
    if reads[0] == "by_group":
        minutes = reads[1].get(g[0])
        if minutes is None:
            return Part(why, cites, hi=math.inf, notes=[note], block=f"Table 509.1's hydrogen row gives no rating for Group {g}: a person's check")
        return Part(why, cites, lo=minutes, hi=minutes, kind=apart, notes=[note])
    if reads[0] == "fixed" and reads[2] is None:
        return Part(why, cites, lo=reads[1], hi=reads[1], kind=apart, notes=[note])
    has, missing = sprinklered(room, ctx)
    told = ctx.said["sprinklers"].get(room.id) is not None
    if reads[0] == "either":
        without, with_ = reads[1], reads[2]
        if has is None:
            return Part(why, cites, lo=min(without, with_), hi=max(without, with_), kind=apart, soft=missing, notes=[note])
        minutes = with_ if has else without
        return Part(why, cites, lo=minutes, hi=minutes, kind=apart, notes=[note])
    minutes, mode = reads[1], reads[2]
    if mode == "or":
        if has is None:
            return Part(why, cites, lo=0, hi=minutes, kind=apart, soft=missing, notes=[note])
        if has:
            return Part(why + ": sprinklers in place of a rating", ["509.4", "509.4.2", "509.4.2.1"],
                        notes=[note, "Its walls still resist the passage of smoke and its doors close themselves (509.4.2): the architect's to know"])
        return Part(why, cites, lo=minutes, hi=minutes, kind=apart, notes=[note])
    # "and": the rating, and sprinklers in the room as well
    if has is None:
        return Part(why, cites, lo=minutes, hi=minutes, kind=apart, block=missing, notes=[note])
    if not has:
        return Part(why, cites, lo=minutes, hi=minutes, kind=apart, notes=[note],
                    fails=f"Table 509.1 asks for sprinklers in {room.name} as well as the rating, and it has none"
                          + ("" if told else ": if the room has its own (509.4.2.1), say so under Rooms with added hazards"))
    return Part(why, cites, lo=minutes, hi=minutes, kind=apart, notes=[note])


# ---- a boundary ---------------------------------------------------------------------------------------------------------

def _compare(minutes, lo, hi) -> str:
    """A rating read against what is asked for certain and at the most: lower than the first fails; the last met passes."""
    if minutes is None:
        return NEEDS
    if minutes < lo:
        return FAIL
    return PASS if minutes >= hi else NEEDS


def _kind(parts: list[Part], floor: bool, at: str) -> str | None:
    mine = [p.kind for p in parts if getattr(p, at) > 0]
    if not mine:
        return None
    return HORIZONTAL if floor else BARRIER if BARRIER in mine else PARTITION


def _needed(lo, hi, kind, unit="") -> str:
    """What is required, in a few words."""
    k = f" {kind}" if kind else ""
    if hi == math.inf:
        return "Not permitted" if lo == math.inf else "Not known yet"
    if hi == 0:
        return "None"
    if lo == hi:
        return f"{span(hi)}{k}"
    return f"{span(hi)}{k}, or {'none' if lo == 0 else span(lo)}"


def _element(e: dict, lo, hi, what: str) -> dict:
    """A wall, floor or door between two rooms: its type, its rating as typed, and how that stands against lo and hi."""
    out = {"id": e.get("id"), "kind": e.get("kind") or what, "type": e.get("type"), "type_id": e.get("type_id"), "rating": _typed(e),
           "minutes": None, "says": None, "status": None, "reason": None}
    name = e.get("type") or f"this {what}"
    if out["kind"] == "line":
        out.update(says="No wall", status=NEEDS if hi > 0 else None, reason="No wall here, only a room separation line: pick a wall type to place one")
        return out
    if out["kind"] == "other":
        out.update(says="Not read", status=NEEDS if hi > 0 else None, reason=f"Something that isn't a Revit {what} stands here: Gordium doesn't read its rating")
        return out
    typed = _typed(e)
    minutes = rating_minutes(typed) if typed is not None else None
    out.update(minutes=minutes, says=_says(e))
    if hi <= 0:
        return out
    if typed is None:
        out.update(status=NEEDS, reason=f"No Fire Rating is typed on {name}")
    elif minutes is None:
        out.update(status=NEEDS, reason=f"{name}'s Fire Rating reads “{typed}”, which Gordium can't read as hours or minutes")
    else:
        status = _compare(minutes, lo, hi)
        out["status"] = status
        if lo == math.inf:                      # nothing is permitted here: the card says why
            out["reason"] = f"{name} is rated {span(minutes)}: no rating is enough here"
        elif hi == math.inf and status == NEEDS:
            out["reason"] = f"{name} is rated {span(minutes)}: what is needed here isn't settled yet"
        elif status == FAIL:
            out["reason"] = f"{name} is rated {span(minutes)}, less than the {span(lo)} required"
        elif status == NEEDS:
            out["reason"] = f"{name} is rated {span(minutes)}: enough only if {span(hi)} isn't needed"
    listed = e.get("openings")
    if listed is not None and not (isinstance(listed, list) and all(isinstance(o, str) for o in listed)):
        listed = ["something that couldn't be read"]
    if what == "wall" and listed and out["status"] == PASS:
        # 707.6, 708.6: an opening in a rated wall is protected as 716 says, which only a door's rating is read for
        out.update(status=NEEDS, reason=f"{name} has an opening that isn't a door ({', '.join(listed[:3])}{'…' if len(listed) > 3 else ''}): "
                                        "whether it is protected as the code asks (716) is a person's check")
    out["openings"] = listed or []
    return out


def _doors_of(pair: tuple, between: list, doors: list, pairs_of_wall: dict) -> list[dict]:
    """The doors in the walls between two rooms that open from one to the other. A door whose two rooms aren't a pair of
    its wall's (Revit gives none, or another) is held to every boundary of that wall: never left out."""
    mine = []
    for d in doors:
        if d.get("wall") not in between:
            continue
        ends = frozenset(r for r in (d.get("rooms") if isinstance(d.get("rooms"), list) else []) if isinstance(r, str))
        if ends == frozenset(pair) or ends not in pairs_of_wall.get(d.get("wall"), ()):
            mine.append(d)
    return mine


def _boundary(kind: str, a, b, between: list[str], level_ids: list, ctx: Ctx, elements: dict, doors: list, pairs_of_wall: dict,
              marked_only: bool = False) -> dict | None:
    """The card of one boundary, or None where the code treats the two rooms alike and nothing was asked. `marked_only`:
    one of the two is a stair, a shaft or the like, whose own walls aren't checked here: only what Table 509.1 asks
    around a room marked as its own is held."""
    floor = kind == FLOOR
    between_rooms = () if marked_only else (_between_groups(a, b, kind, ctx), _unit(a, b, kind, ctx), _garages(a, b, kind, ctx))
    parts = [p for p in (*between_rooms, _incidental(a, kind, ctx), _incidental(b, kind, ctx)) if p]
    if not parts or all(p.quiet for p in parts):
        return None
    lo, hi = max(p.lo for p in parts), max(p.hi for p in parts)
    notes = [n for p in parts for n in p.notes]
    cites = [c for p in parts if not p.quiet for c in p.cites]
    fails = [p.fails for p in parts if p.fails]
    blocks = [p.block for p in parts if p.block]
    softs = [p.soft for p in parts if p.soft and p.lo < p.hi]
    if not marked_only and a.approved != b.approved:
        # two groups side by side stand on step 03: where its approach fails or waits (Separated too), nothing here passes
        waits = [(ctx.stories.get(lv) or {}).get("name") or "its level" for lv in dict.fromkeys(r.raw.get("level") for r in (a, b))
                 if (ctx.stories.get(lv) or {}).get("filter") != PASS]
        if waits and not any("step 03" in x for x in blocks):
            blocks.append(f"See step 03: the mixed-use approach for {' and '.join(waits)} doesn't stand yet")
    if floor and 0 < hi < math.inf:              # 711.2.4: never less than the type of construction asks of a floor
        cites.append("711.2.4")
        ctype = ctx.b.get("construction_type")
        least = floor_601(ctype) if ctype else None
        if ctype is None:
            blocks.append("Needs the type of construction (Gordium Setup): a rated floor is never rated less than its type asks (711.2.4, Table 601)")
        elif least == "HT":
            notes.append("Type IV-HT floors are heavy timber (Table 601), which isn't checked here")
        elif least > (lo if lo > 0 else hi):
            notes.append(f"Type {ctype} floors are {span(least)} at the least (Table 601, 711.2.4)")
        if isinstance(least, int):
            lo, hi = (max(lo, least) if lo > 0 else lo), max(hi, least)
    kind_lo, kind_hi = _kind(parts, floor, "lo"), _kind(parts, floor, "hi")
    what = "floor" if floor else "wall"
    shown = [_element(elements.get(i) or {"id": i, "kind": "other"}, lo, hi, what) for i in dict.fromkeys(between)]
    corridor = False        # the corridor-wall row of Table 716.1(2) is never taken here: corridor walls (1020.2) aren't this step's
    door_lo = door_hi = 0
    door_gap = None
    if not floor and hi > 0:
        if hi == math.inf:
            door_hi = math.inf
        else:
            got = door_minutes(kind_hi, hi, corridor and kind_hi == PARTITION)
            door_hi, door_gap = (math.inf, f"Table 716.1(2) has no row for a door in a {span(hi)} {kind_hi}: a person's check") if got is None else (got, None)
        if 0 < lo < math.inf:
            door_lo = door_minutes(kind_lo, lo, corridor and kind_lo == PARTITION) or 0
        elif lo == math.inf:
            door_lo = math.inf
    opening = [] if floor or hi <= 0 else [_element({**d, "kind": "door"}, door_lo, door_hi, "door") for d in _doors_of((a.id, b.id), between, doors, pairs_of_wall)]
    if opening:
        cites += ["707.6" if kind_hi == BARRIER else "708.6", "716.2.2"]
    elif any(e.get("openings") for e in shown):
        cites += ["707.6" if kind_hi == BARRIER else "708.6"]
    for d in opening:
        if d["status"] == NEEDS and d["minutes"] is not None and door_gap:
            d["reason"] = door_gap

    status, reason = PASS, None
    every = shown + opening
    if fails:
        status, reason = FAIL, fails[0]
    elif failed := [e for e in every if e["status"] == FAIL]:
        status, reason = FAIL, failed[0]["reason"]
    elif blocks:
        status, reason = NEEDS, blocks[0]
    elif hi == 0:
        status = NONE_NEEDED
        if FIRE_AREAS in notes:                 # said on the card itself, not only under it
            reason = "No rating needed between these groups. Fire areas aren't checked here: a wall or floor that bounds one can need a rating (Table 508.4 note f, 707.3.10)"
    elif not shown:
        status, reason = NEEDS, f"No {what} found between them"
    elif waiting := [e for e in every if e["status"] != PASS]:
        status, reason = NEEDS, softs[0] if softs else waiting[0]["reason"]         # the answer first: it may ask for no rating at all
    name = f"{a.name} / {b.name}" if not floor else f"{b.name} / {a.name} below"
    return {
        "id": f"{kind}:{pair_key(a.id, b.id)}" if not floor else f"floor:{a.id}|{b.id}", "kind": kind, "name": name, "rooms": [a.id, b.id],
        "levels": level_ids, "status": status, "filter": PASS if status == NONE_NEEDED else status, "verdict": VERDICTS[status], "reason": reason,
        "why": list(dict.fromkeys(p.why for p in parts if not p.quiet)),
        "required": {"lo": None if lo == math.inf else lo, "hi": None if hi == math.inf else hi, "kind": kind_hi, "text": _needed(lo, hi, kind_hi)},
        "walls": [] if floor else shown, "floors": shown if floor else [],
        "doors": opening, "door_required": None if floor or hi <= 0 or not opening else
        {"lo": None if door_lo == math.inf else door_lo, "hi": None if door_hi == math.inf else door_hi, "text": _needed(door_lo, door_hi, None)},
        "asks": list({q["key"]: q for p in parts for q in (p.ask, p.also) if q}.values()), "notes": list(dict.fromkeys(notes)),
        "code": [_cite(c) for c in dict.fromkeys(cites)],
        "elements": [a.id, b.id, *[e["id"] for e in every if e["id"]]],
    }


RANK = {FAIL: 0, NEEDS: 1, PASS: 2, NONE_NEEDED: 3}
UNREAD = "The model's walls, floors and doors weren't read: check again"


def _unread(id_: str, kind: str, known, name: str, reason: str) -> dict:
    """A boundary whose other room wasn't read: needs input, whatever stands between them."""
    return {"id": id_, "kind": kind, "name": name, "rooms": [known.id], "levels": [known.raw.get("level")], "status": NEEDS, "filter": NEEDS,
            "verdict": VERDICTS[NEEDS], "reason": reason, "why": [], "required": {"lo": None, "hi": None, "kind": None, "text": "Not known yet"},
            "walls": [], "floors": [], "doors": [], "door_required": None, "asks": [], "notes": [], "code": [], "elements": [known.id]}


def _beside_ask(r, others: bool, answer: str | None, same_floor: list) -> dict:
    """The question about a room no room was found beside: No, the room that is there (so its wall gets a card of its
    own), or a room that isn't in the list."""
    where = "on its floor" if others else "in the building"
    return {"key": "beside", "ask": f"Does another room {where} share a wall with {r.name}?", "rooms": [r.id], "value": answer,
            "options": [{"value": NO, "label": "No: only the outside, or a space that isn't a room"},
                        *[{"value": o.id, "label": f"Yes: {o.name}"} for o in same_floor],
                        {"value": YES, "label": "Yes: a room that isn't in this list"}],
            "tip": "No: only the outside, or a space that isn't a room, is past its walls. A room named here gets a card for the wall between them"}


def _no_neighbour(r, others: bool, answer: str | None, same_floor: list = (), named=None) -> dict:
    """A room no room was found beside. The walls are read from the model, and a neighbour the read missed would never be
    a card: so it is asked. Only a person's "No" settles it, or naming the room (`named`), where the code asks nothing
    between the two; a named room the code does ask something of gets its own card, never this one."""
    where = "on its floor" if others else "in the building"
    card = _unread(f"beside:{r.id}", WALL, r, f"{r.name} / the rooms beside it",
                   f"{r.name} shares a wall with a room that isn't listed: check that room is placed and enclosed on this floor, then check again; "
                   "until then a person checks what that wall needs" if answer == YES else
                   f"No room was found beside {r.name} {where}: say whether one shares a wall with it")
    if answer == NO:
        card.update(status=NONE_NEEDED, filter=PASS, verdict=VERDICTS[NONE_NEEDED], reason=f"You said no other room {where} shares a wall with {r.name}",
                    required={"lo": 0, "hi": 0, "kind": None, "text": _needed(0, 0, None)})
    elif named is not None:
        card.update(status=NONE_NEEDED, filter=PASS, verdict=VERDICTS[NONE_NEEDED], rooms=[r.id, named.id], elements=[r.id, named.id],
                    reason=f"You said {named.name} shares a wall with {r.name}: the code asks nothing of the wall between them",
                    required={"lo": 0, "hi": 0, "kind": None, "text": _needed(0, 0, None)})
    card["asks"] = [_beside_ask(r, others, answer, list(same_floor))]
    return card


def _types(listed) -> list[dict]:
    """The wall or door types in the model, those used in the project first, each with its rating as read."""
    out = []
    for t in listed or []:
        if not isinstance(t, dict) or not t.get("id"):
            continue
        typed = _typed(t)
        out.append({"id": t["id"], "name": t.get("name") or "", "rating": typed, "minutes": rating_minutes(typed) if typed else None, "says": _says(t),
                    "used": t.get("used") if isinstance(t.get("used"), int) else 0})
    return sorted(out, key=lambda t: (t["used"] == 0, t["name"].casefold()))


def check(read: dict, levels: list[dict], rooms: list, mixed: dict, facts: dict) -> dict:
    """Step 04's answer: every boundary between rooms on the floors ticked, the rooms that can be marked as Table 509.1's,
    and what stands in the way of the whole page. `rooms` are the steps' own (stage1.R), `mixed` step 03's answer and
    `facts` the building's stated facts."""
    b, _ = mixed_use.building(read)
    said = marks((read.get("building") or {}).get(MARK))
    ctx = Ctx(b, {c["id"]: c for c in mixed.get("levels") or []}, said, facts.get("dwelling_units") == 1)
    fire = read.get("fire")
    placed = [r for r in rooms if r.raw["state"] == "placed"]
    by_id = {r.id: r for r in placed}
    order = {l["id"]: n for n, l in enumerate(levels)}
    blockers = []
    if not isinstance(fire, dict):
        blockers.append(UNREAD)
        fire = {}
    blockers += [str(p) for p in fire.get("problems") or []] if isinstance(fire.get("problems") or [], list) else []
    blockers += b.get("setup_problems") or []
    bare = [r for r in placed if not r.approved]
    if bare:
        blockers.append(f"{len(bare)} room{'s have' if len(bare) > 1 else ' has'} no occupancy group ({', '.join(r.name for r in bare[:3])}{'…' if len(bare) > 3 else ''}): see step 02")

    def out_of_scope(r) -> bool:
        return r.approved == "none" or r.use is not None and r.use.id in ENCLOSURES

    def groupless(x, y, kind, id_) -> dict | None:
        """A unit's wall or floor to a room marked "no group needed": 420.2 and 420.3 speak of "other occupancies", and
        whether such a space is one isn't settled by the words. A person's check, never silence."""
        for r, other in ((x, y), (y, x)):
            if r.approved == "none" and not (r.use is not None and r.use.id in ENCLOSURES) and other.approved in _t()["unit_groups"]:
                return _unread(id_, kind, other, f"{other.name} / {r.name}",
                               f"{r.name} has no occupancy group: whether a unit's {'wall' if kind == WALL else 'floor'} to it needs a rating "
                               f"is a person's check ({'420.2' if kind == WALL else '420.3'})")
        return None

    def is_marked(r) -> bool:
        return bool(r.approved) and said["incidental"].get(r.id) in rows()

    listed_ = lambda k: fire.get(k) if isinstance(fire.get(k), list) else []
    wall_ok = lambda w: isinstance(w, dict) and isinstance(w.get("id"), str) and (
        w.get("kind") in ("line", "other") or w.get("kind") == "wall" and isinstance(w.get("openings"), list))
    walls = {w["id"]: w for w in listed_("walls") if wall_ok(w)}
    floors = {f["id"]: f for f in listed_("floors") if isinstance(f, dict) and isinstance(f.get("id"), str)}
    door_ok = lambda d: isinstance(d, dict) and isinstance(d.get("wall"), str) and isinstance(d.get("rooms"), list)
    doors = [d for d in listed_("doors") if door_ok(d)]
    type_ok = lambda t: isinstance(t, dict) and isinstance(t.get("id"), str) and isinstance(t.get("name"), str)
    types_odd = any(not isinstance(fire.get(k, []), list) or not all(type_ok(t) for t in fire.get(k, [])) for k in ("wall_types", "door_types"))
    wall_types, door_types = ([] if types_odd else _types(fire.get(k)) for k in ("wall_types", "door_types"))
    mark = (read.get("building") or {}).get(MARK)
    side, stacked = {}, {}
    odd = len(listed_("doors")) - len(doors) + len(listed_("walls")) - len(walls) + types_odd + (mark is not None and not isinstance(mark, str))    # an entry that isn't as read_format.md says: never read as "nothing there"
    for p in listed_("pairs"):
        if not (isinstance(p, dict) and isinstance(p.get("a"), str) and isinstance(p.get("b"), str) and isinstance(p.get("between") or [], list)
                and all(isinstance(i, str) for i in p.get("between") or [])):
            odd += 1
        elif p["a"] != p["b"]:
            side.setdefault(frozenset((p["a"], p["b"])), []).extend(p.get("between") or [])
    for s in listed_("stacks"):
        if not (isinstance(s, dict) and isinstance(s.get("below"), str) and isinstance(s.get("above"), str) and isinstance(s.get("floors") or [], list)
                and all(isinstance(i, str) for i in s.get("floors") or [])):
            odd += 1
        elif s["below"] != s["above"]:
            stacked.setdefault((s["below"], s["above"]), []).extend(s.get("floors") or [])
    if blockers[:1] != [UNREAD] and (odd or any(not isinstance(fire.get(k), list) for k in ("pairs", "stacks", "walls", "floors", "doors"))
                                     or not isinstance(fire.get("problems", []), list)):
        blockers.append("The model's walls, floors and doors weren't read as they should be: check again")
    named = {}                                   # room -> the room the architect says shares a wall with it, where the read found none
    for rid, other in said["beside"].items():
        r, o = by_id.get(rid), by_id.get(other)
        if r is None or o is None or r not in placed or o not in placed or r.raw.get("level") != o.raw.get("level"):
            continue
        if frozenset((rid, other)) in side:
            continue                            # the read has found that very room beside it since: its own card speaks
        side.setdefault(frozenset((rid, other)), [])        # no wall read between them: never a pass by itself
        named[rid] = o
    pairs_of_wall = {}
    for pair, between in side.items():
        for w in between:
            pairs_of_wall.setdefault(w, set()).add(pair)

    fails, sprinkler_cites = [], []
    is_home = lambda g: isinstance(g, str) and (g.startswith("R-") or g == "I-1")
    elsewhere = read.get("groups_elsewhere") if isinstance(read.get("groups_elsewhere"), list) else []
    # homes anywhere in the building: a room read in any state, a floor not ticked, or dwelling units stated
    homes = sorted({r.approved for r in rooms if is_home(r.approved)} | {e["group"] for e in elsewhere if isinstance(e, dict) and is_home(e.get("group"))})
    stated_units = not homes and any(isinstance(facts.get(k), (int, float)) and facts.get(k) > 0 for k in ("dwelling_units", "sleeping_units"))
    unread = read.get("unread_levels") if "groups_elsewhere" not in read else []
    if not homes and not stated_units and unread and b.get("sprinkler_system") in (None, "None"):
        blockers.append("A floor not ticked may hold homes, and a building with homes has sprinklers throughout (420.4, 903.2.8): tick every floor plan, or say the sprinkler system")
    if stated_units:
        sprinkler_cites = ["420.4", "903.2.8"]
        if b.get("sprinkler_system") is None:
            blockers.append("Needs the sprinkler system (Gordium Setup): a building with dwelling units has sprinklers throughout (420.4, 903.2.8)")
        elif b["sprinkler_system"] == "None":
            fails.append("The building is stated to have dwelling units and no sprinkler system: 420.4 and 903.2.8 ask for one throughout")
    if homes:
        sprinkler_cites = ["420.4"] + (["903.2.8"] if any(g.startswith("R-") for g in homes) else []) + (["903.2.6"] if "I-1" in homes else [])
        if b.get("sprinkler_system") is None:
            blockers.append(f"Needs the sprinkler system (Gordium Setup): a building with Group {', '.join(homes)} has sprinklers throughout (420.4)")
        elif b["sprinkler_system"] == "None":
            fails.append(f"The building has Group {', '.join(homes)} and no sprinkler system: 420.4 asks for one throughout")

    cards, skipped, spoken = [], 0, set()
    for pair, between in side.items():
        a, b_ = (by_id.get(i) for i in sorted(pair, key=str))
        if a is None and b_ is None:
            continue
        if a is None or b_ is None:             # the room on the other side isn't among those read (another phase or option): never left out
            known = a or b_
            if known.approved and not out_of_scope(known):
                cards.append(_unread(f"wall:{pair_key(*sorted(map(str, pair)))}", WALL, known, f"{known.name} / a room not read",
                                     f"The room on the other side of a wall of {known.name} wasn't read: it may be on a floor that isn't ticked, or in another phase or design option. A person's check"))
            continue
        if not a.approved or not b_.approved:
            continue                            # a room with no group: said once, above
        if (lone := groupless(a, b_, WALL, f"wall:{pair_key(a.id, b_.id)}")) and not (is_marked(a) or is_marked(b_)):
            cards.append(lone)
            continue
        beside_enclosure = out_of_scope(a) or out_of_scope(b_)
        if beside_enclosure and not (is_marked(a) or is_marked(b_)):
            skipped += 1
            continue
        if order.get(a.raw.get("level"), 0) > order.get(b_.raw.get("level"), 0) or (a.raw.get("level") == b_.raw.get("level") and (a.name, a.id) > (b_.name, b_.id)):
            a, b_ = b_, a
        card = _boundary(WALL, a, b_, between, list(dict.fromkeys(r.raw.get("level") for r in (a, b_))), ctx, walls, doors, pairs_of_wall, beside_enclosure)
        spoken.update(r.id for r in (a, b_) if is_marked(r))
        if card and beside_enclosure and card["status"] == NONE_NEEDED:
            skipped += 1                        # beside a stair or shaft nothing is said to need no rating: its own walls aren't checked here
        elif card:
            cards.append(card)
    for (below, above), between in stacked.items():
        lower, upper = by_id.get(below), by_id.get(above)
        if lower is None and upper is None:
            continue
        if lower is None or upper is None:      # the room above or below is on a floor not ticked: its group isn't read
            known = lower or upper
            if not known.approved or out_of_scope(known):
                continue
            where = "above" if upper is None else "below"
            cards.append(_unread(f"floor:{below}|{above}", FLOOR, known, f"{known.name} / the room {where}",
                                 f"The room {where} {known.name} is on a floor that isn't ticked: tick its floor plan"))
            continue
        if not lower.approved or not upper.approved:
            continue
        if (lone := groupless(lower, upper, FLOOR, f"floor:{below}|{above}")) and not (is_marked(lower) or is_marked(upper)):
            cards.append(lone)
            continue
        beside_enclosure = out_of_scope(lower) or out_of_scope(upper)
        if beside_enclosure and not (is_marked(lower) or is_marked(upper)):
            skipped += 1
            continue
        card = _boundary(FLOOR, lower, upper, between, list(dict.fromkeys(r.raw.get("level") for r in (lower, upper))), ctx, floors, [], {}, beside_enclosure)
        spoken.update(r.id for r in (lower, upper) if is_marked(r))
        if card and beside_enclosure and card["status"] == NONE_NEEDED:
            skipped += 1
        elif card:
            cards.append(card)
    for c in cards:                             # which types would meet what each card asks: decided here, shown by the pane
        need, door_need = c["required"]["hi"], (c["door_required"] or {}).get("hi")
        c["wall_types_ok"] = [t["id"] for t in wall_types if need and t["minutes"] is not None and t["minutes"] >= need]
        c["door_types_ok"] = [t["id"] for t in door_types if door_need and t["minutes"] is not None and t["minutes"] >= door_need]
    for r in placed:                            # a room marked as Table 509.1's that no wall or floor above speaks for: never left out
        if not is_marked(r) or r.id in spoken:
            continue
        part = _incidental(r, WALL, ctx)
        lone = _unread(f"room:{r.id}", WALL, r, f"{r.name} / the rest of the building",
                       part.fails or part.block or f"No wall or floor between {r.name} and another room was found: a person checks what Table 509.1 asks around it")
        if part.fails:
            lone.update(status=FAIL, filter=FAIL, verdict=VERDICTS[FAIL])
        lone.update(why=[part.why], notes=list(part.notes), code=[_cite(c) for c in dict.fromkeys(part.cites)])
        cards.append(lone)
    same_floor = lambda r: sorted((o for o in placed if o is not r and o.raw.get("level") == r.raw.get("level")), key=lambda o: (o.name.casefold(), o.id))
    found = {}                                  # room -> the levels of the rooms found beside it
    for pair in side:
        for i in pair:
            found.setdefault(i, set()).update(by_id[o].raw.get("level") if o in by_id else None for o in pair - {i})
    for r in placed:                            # a room with no neighbour found on its own floor: said, or a wall the read missed ends as done
        if not r.approved or out_of_scope(r) and not is_marked(r) or is_marked(r) and r.id not in spoken:
            continue                            # said above, or its walls aren't checked here
        others = any(o is not r and o.raw.get("level") == r.raw.get("level") for o in placed)
        beside = found.get(r.id, set())
        if r.raw.get("level") in beside or beside and not others or len(placed) == 1 and not read.get("unread_levels"):
            continue
        card = _no_neighbour(r, others, said["beside"].get(r.id) if said["beside"].get(r.id) in (YES, NO) else None, same_floor(r))
        if said["beside"].get(r.id) not in (None, YES, NO) and r.id not in named:      # the room named is gone, or not on this floor now
            card["notes"] = [*card.get("notes", []), "The room you named as sharing a wall with it isn't placed on this floor any more: say again"]
        cards.append(card)
    for rid, o in named.items():                # the wall the architect named: its card carries the question, so it can be answered again
        r = by_id[rid]
        ask = _beside_ask(r, True, o.id, same_floor(r))
        mine = [c for c in cards if c["kind"] == WALL and set(c["rooms"]) == {rid, o.id} and not c["id"].startswith("beside:")]
        for c in mine:
            c["asks"] = [*c["asks"], ask]
            c["notes"] = [*c["notes"], f"You said {o.name} shares a wall with {r.name}: Gordium found no wall between them in the model"]
            if c["status"] == PASS:              # nothing was read between them: a rating can't have been met
                c.update(status=NEEDS, filter=NEEDS, verdict=VERDICTS[NEEDS], reason="No wall found between them")
        if not mine:
            cards.append(_no_neighbour(r, True, o.id, same_floor(r), o))
    cards.sort(key=lambda c: (min((order.get(lv, -1) for lv in c["levels"]), default=-1), RANK[c["status"]], c["name"].casefold(), c["id"]))

    hints = _t()["incidental_hints"]
    system = b.get("sprinkler_system")
    listed = []
    for r in placed:
        row = rows().get(said["incidental"].get(r.id))
        turns = row is not None and (row["reads"][0] == "either" or row["reads"][0] == "fixed" and row["reads"][2] is not None)
        name = (r.raw.get("name") or "").casefold()
        listed.append({"id": r.id, "name": r.name, "level": r.raw.get("level"), "row": row["id"] if row else None, "row_label": row["short"] if row else None,
                       "protection": row["protection"] if row else None, "hint": row is None and any(h in name for h in hints),
                       "sprinklers": {"ask": turns and system != "NFPA 13", "value": said["sprinklers"].get(r.id)}})
    column = None if system is None else ("Table 508.4 is read in its S column: NFPA 13 sprinklers throughout (903.3.1.1)" if system == "NFPA 13"
                                          else "Table 508.4 is read in its NS column: its S column is only for NFPA 13 sprinklers throughout (903.3.1.1)")
    not_checked = list(_t()["not_checked"])
    if skipped:
        not_checked.append(f"{skipped} wall{'s' if skipped > 1 else ''} or floor{'s' if skipped > 1 else ''} next to a stair, an elevator, a shaft or a room with no group needed")
    return {
        "done": bool(placed) and not blockers and not fails and all(c["filter"] == PASS for c in cards),
        "blockers": blockers, "fails": fails, "boundaries": cards, "rooms": listed, "column": column, "not_checked": not_checked,
        "rows": [{"id": r["id"], "label": r["short"], "room": r["room"], "protection": r["protection"]} for r in rows().values()],
        "wall_types": wall_types, "door_types": door_types,
        "code": {"incidental": [_cite("509.1"), _cite("509.4"), _cite("509.1 exception")], "sprinklers": [_cite(c) for c in sprinkler_cites]},
    }
