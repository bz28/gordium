"""Step 06, Set room exit limits (2025 BCNYS Section 202 "common path of egress travel", Section 1006.2.1 and Table
1006.2.1). For each room on the ticked floors: the path from the farthest point in the room, out its nearest door, to
the first place a person has two ways to go, in feet, against the table's limit for the room's group, people and
sprinkler system; and the room's people against the table's count.

The path is the shortest walk, measured by Gordium's own route code (model_measurement/routes, through its
decision_point.py): nothing is measured here. Anything missing is "needs input", never a pass. A room over a limit
"needs two ways out" (1006.2.1's own words): whether the table also caps the path of a room with two doors is an open
question in the Building Code rulebook (chapter_10.yaml), so the step never says "fails the limit".

What the architect sets is kept as text in `Gordium: Exit limits` on Project Information (`picks`): each room's point,
its "unoccupied" tick and its "each way leads to a different exit" tick, which holds only for the decision point it
was made at."""
import hashlib
import json
import math
import re
import time
from dataclasses import dataclass
from functools import cache

from . import exit_measure, mixed_use, tables
from .finding import FAIL, NEEDS, PASS

MARK = "exit_limits"
WAYS = "@ways"                    # the saved text's entry for the doors confirmed as ways out
NP = None                         # not permitted
QUIET = ("elevator", "shaft")     # rooms no way out runs through: a door into one leads nowhere on
CROSSED = ("corridor", "lobby")   # the rooms a way out runs through (but see _Floor.pockets: a lobby nothing runs through is a
                                  # room like any other). Each is given to the route code as a corridor, so its
                                  # dead-end rule holds in a lobby as well (two ways that run together down a narrow entry hall to
                                  # exits at its far end have not parted: rac_basic, Revit run part 4). It only ever lengthens a
                                  # common path, or stops the measuring where the hall's dead ends can't be worked out
BEYOND = ("stair",)               # a door from one of those into a stair is a way out
LEFT_OUT = ("corridor", "stair", "elevator", "shaft")     # the way out itself, and where nobody is: no card
HANDED = "handed"                 # a room another step checks: not a pass, and not what this step waits on
MECHANICAL = "mechanical"
BUDGET = 12.0                     # seconds of measuring in one check done here and now: the rest on the next check
WAIT = 5.0                        # seconds one check waits on the measuring process (the pane waits 30)
NEAR = 1.0                        # ft: a tick holds while the decision point is within this of where it was made
SNAP = 3.0                        # ft: a door is placed on the nearest edge of each room Revit says it joins, when within this
COURT_SAYS = ("opens into an enclosed space marked \"Not a room\" in Step 01: an exit only if that space is outdoors and leads away "
              "from the building")                # Step 07's words for the same door
OWN_SAYS = "opens straight to the outside, or into an exit stair"          # what a tick on a room's own door says
OWN_ASK = ("A room's own door is ticked only where it opens straight to the outside or into an exit stair: the path then ends at "
           "that door. A door into a corridor or space with no Room placed is not one: place a Room there, and the path is measured along it.")
WORDS = {"pass": "One way out works", "fail": "Needs two ways out", "exempt": "Not held to the path limit",
         "doors": "Handed on to Step 09", "confirm": "Confirm the choice", "input": "Needs input", "person": "A person's check"}


@cache
def _t() -> dict:
    return tables._read("exit_limits")


def quote(key: str) -> str:
    return _t()["quotes"][key]["text"]


def _cell(c: str):
    return NP if c == "NP" else int(c)


@cache
def rows() -> dict:
    """Group -> (the row's name, the most people, feet with no sprinklers up to 30 people, over 30, feet with)."""
    out = {}
    for name, row in _t()["table_1006_2_1"].items():
        most, a, b, s = (_cell(c) for c in row["cells"].split())
        for g in row["groups"]:
            out[g] = (name, most, a, b, s)
    return out


# ---- the one place Step 05 plugs in -----------------------------------------------------------------------------------

def people_and_group(o: dict | None) -> tuple:
    """A room's people and its occupancy group from Step 05's entry for it: (people or None, group or None, review).

    THE SEAM. `o` is one entry of stage1.check(read)["occupants"]["rooms"] (Step 05): people (None: no count),
    people_low, people_high, group, basis, review, scheduled, scheduled_over. A room with no entry has no count.
    The most-people limit is held against the larger of `people` and `scheduled`; `review` (the count stands on a
    person's check) or `scheduled_over` means this step's pass can't stand on the count alone.
    The people are the room's own: `check` adds those of rooms that leave through it (1004.2.1)."""
    if not isinstance(o, dict):
        return None, None, False
    whole = lambda v: v if isinstance(v, int) and not isinstance(v, bool) and v >= 0 else None
    people, scheduled = whole(o.get("people")), whole(o.get("scheduled"))
    if people is not None and scheduled is not None:
        people = max(people, scheduled)
    group = o.get("group") if o.get("group") in rows() else None
    return people, group, bool(o.get("review") or o.get("scheduled_over"))


# ---- the table ---------------------------------------------------------------------------------------------------------

@dataclass
class Limit:
    row: str
    most: int
    best: int | None          # the feet a person may find the room is held to, at most (None: not permitted)
    worst: int | None         # the feet it is held to at least: within this it is within whatever a person finds
    column: str               # the column's words
    check: str | None = None  # why a person checks which of the two it is


def limit(group: str, people: int, system: str) -> Limit:
    """The row and the column of Table 1006.2.1. The sprinkler column counts for a system throughout the building to
    903.3.1.1 (NFPA 13), or to 903.3.1.2 (NFPA 13R) where Section 903 allows that system (note a): whether it does
    isn't asked here, so with NFPA 13R the room is held to the sprinkler column at best and the other at worst, and a
    person checks anything between. Group H needs its own system (note b): only NFPA 13 counts. NFPA 13D never counts
    here (note g sends R-3 and R-4 elsewhere: `verdict` asks)."""
    name, most, a, b, s = rows()[group]
    bare = a if people <= 30 else b
    bare_words = "no sprinkler system, " + ("up to 30 people" if people <= 30 else "over 30 people")
    if system == "NFPA 13":
        return Limit(name, most, s, s, "with a sprinkler system")
    if system == "NFPA 13R" and group[0] != "H":
        return Limit(name, most, s, bare, "with a sprinkler system, if NFPA 13R counts here",
                     "An NFPA 13R system counts only where §903.3.1.2 allows it (Table 1006.2.1 note a), which isn't asked "
                     "here: a person's check")
    return Limit(name, most, bare, bare, bare_words)


def _n(people: int) -> str:
    return "1 person" if people == 1 else f"{people:,} people"


def _ft(x: float) -> int:
    return math.ceil(round(x, 6))


def verdict(*, group, people, system, used_ft=None, doors=0, unoccupied=False, confirmed=False, mixed=None, use=None, review=False,
            area=None, problem=None, setup_problem=None, unmeasured=None) -> dict:
    """The room's answer: `k` (pass, exempt, fail, doors, through, confirm, input, person), its words and why. `mixed`:
    whether the building holds more than one group (None: not known yet). `problem`: why no path was measured.
    `unmeasured`: why its path, which runs on through other rooms, wasn't measured (a person's check). Never a pass on
    a figure that isn't there."""
    def out(k, why, lim=None):
        return {"k": k, "title": WORDS[k], "why": why, "limit": lim,
                "filter": PASS if k in ("pass", "exempt") else FAIL if k == "fail" else HANDED if k == "doors" else NEEDS}
    def two(why, lim):
        """Over a limit: it needs two ways out; with two doors known to lead out already, Step 09 says whether they will do."""
        return out("doors", why + " The room has two or more doors out, so Step 09 checks they are far enough apart: not checked here.", lim) \
            if doors >= 2 else out("fail", why, lim)
    if group is None:
        return out("input", "No occupancy group yet: approve one in Step 02.")
    if group not in rows():
        return out("input", f"Group {group} has no row in Table 1006.2.1.")
    fixed_seats = use is not None and use.load == "seats"
    if fixed_seats:
        return out("input", "A room with fixed seats follows §1030.8 (Table 1006.2.1 note c), which this version doesn't measure.")
    if group == "I-2":
        return out("input", "Group I-2 follows §407.4 (Table 1006.2.1 note d; §1006.2.1 exception 2), which this version doesn't measure.")
    if people is None:
        return out("input", "No people count yet for this room (Step 05).")
    name, most = rows()[group][:2]
    if system == "NFPA 13D" and group in ("R-3", "R-4"):
        return out("input", f"Group {group} with an NFPA 13D system follows §1006.2.2.6 (Table 1006.2.1 note g), which this "
                            "version doesn't measure.")
    if people > most:
        return two(f"{_n(people)} is over the {most} a room with one way out may hold (Table 1006.2.1, {name}).", None)
    free = group == "R-3" and mixed is False             # note e: the path columns, NP with them, aren't this room's
    if system is None and not free:
        return out("input", setup_problem or "The sprinkler system isn't answered: say it at the top of this step.")
    lim = limit(group, people, system) if system is not None else None
    if lim is not None and lim.best is NP and not free:
        return two(f"Not permitted: Group {group} may have one way out only in a building with a sprinkler system "
                   f"throughout (Table 1006.2.1, {name}: NP).", lim)
    plant = use is not None and use.id == MECHANICAL
    cold = use is not None and use.id == "cold_storage"
    t = _t()
    def passed(k, why):
        """Within the table: still never a pass where §1006.2.2 (egress based on use) may ask for two."""
        if not free and lim.check and lim.worst is NP:
            return out("person", f"{lim.check}. Without it, one way out is not permitted for Group {group}.", lim)
        if review:
            return out("person", "Within the limits, but the room's people count stands on a person's check (Step 05): "
                                 "this can't pass until that count is settled.", lim)
        if plant and not unoccupied:
            return out("person", "A mechanical or electrical room: the table alone doesn't settle it. An electrical room's doorways "
                                 "follow NFPA 70 §110.26 or §110.33 (§1006.2.2.4)"
                                 + (f"; over {t['boiler_room_sf']} sq ft, a boiler, incinerator or furnace room with fuel-fired "
                                    f"equipment over {t['boiler_btu']:,} Btu needs two doorways (§1006.2.2.1)"
                                    if area is None or area > t["boiler_room_sf"] else "")
                                 + (f"; over {t['refrigeration_machinery_sf']:,} sq ft, a refrigeration machinery room needs two (§1006.2.2.2)"
                                    if area is None or area > t["refrigeration_machinery_sf"] else "")
                                 + ". Which this room is isn't in the model: a person's check.", lim)
        if plant and (area is None or area > t["boiler_room_sf"]):
            return out("person", f"Over {t['boiler_room_sf']} sq ft: a boiler, incinerator or furnace room this size with fuel-fired "
                                 f"equipment over {t['boiler_btu']:,} Btu needs two doorways whatever the table says (§1006.2.2.1), "
                                 f"and a refrigeration machinery room over {t['refrigeration_machinery_sf']:,} sq ft does "
                                 "(§1006.2.2.2): a person's check.", lim)
        if cold and (area is None or area > t["refrigerated_sf"]):
            return out("person", f"Over {t['refrigerated_sf']:,} sq ft: a refrigerated room or space this size, with a refrigerant "
                                 "evaporator and kept below 68°F, needs two ways out whatever the table says (§1006.2.2.3, with "
                                 "its exception for small amounts of refrigerant): a person's check.", lim)
        return out(k, why, lim)
    if unmeasured:              # no step measures it for it: said, and waited on
        return out("person", unmeasured, lim)
    if problem:                 # a room with no door found or no path measured is never passed, held to the path or not
        return out("input", problem, lim)
    if used_ft is None:
        return out("input", "No path is measured yet.", lim)
    feet = _ft(used_ft)
    if free:
        return passed("exempt", "The path limit applies to Group R-3 only in a mixed occupancy building (Table 1006.2.1 note e); "
                                f"its {_n(people)} {'is' if people == 1 else 'are'} within the {most}.")
    if unoccupied and plant:
        return passed("exempt", f"An unoccupied mechanical room (§1006.2.1, exception 3); its {_n(people)} {'is' if people == 1 else 'are'} within the {most}. "
                                f"Its {feet} ft path is shown, not checked.")
    if used_ft > lim.best + 1e-9:
        if use is not None and use.id == "parking" and used_ft <= t["open_garage_ft"] + 1e-9:
            return out("input", f"The {feet} ft path is over the {lim.best} ft of Group {group}, but an open parking garage is allowed "
                                f"{t['open_garage_ft']} ft (Table 1006.2.1 note f): whether this is one isn't asked in this version.", lim)
        if group in ("R-3", "R-4") and mixed is not True:
            return out("input", f"The {feet} ft path is over {lim.best} ft. " + (
                "Whether the building is mixed isn't known until every room has a group: the path limit applies to Group R-3 "
                "only in a mixed occupancy building (Table 1006.2.1 note e)." if group == "R-3" else
                "Table 1006.2.1 marks note e on Group R-4 too, but the note speaks only of R-3: whether the path limit "
                "applies here is a question for the code official."), lim)
        return two(f"The {feet} ft path is over the {lim.best} ft a room with one way out may have (Table 1006.2.1, {name}, {lim.column}).", lim)
    if lim.check and (lim.worst is NP or used_ft > lim.worst + 1e-9):
        other = "one way out is not permitted" if lim.worst is NP else f"the limit is {lim.worst} ft"
        return out("person", f"{lim.check}. Where it doesn't count, {other}.", lim)
    if not confirmed:
        return out("confirm", "The path is within the limits if both ways are real exits: tick that each way leads to a different exit.", lim)
    return passed("pass", f"{_n(people)} within {most}, and {feet} ft within {lim.best} ft (Table 1006.2.1, {name}, {lim.column}).")


# ---- what the architect set: text on Project Information ---------------------------------------------------------------

def picks(text: str | None) -> dict:
    """`Gordium: Exit limits`: "<room id>: at=12.5 8.25, shape=240/62, un=1, ok=40.0 12.0, to=1f3a9c02; ...". A part that doesn't
    read is left out (so it is asked again)."""
    out = {}
    for part in (text or "").split(";"):
        rid, colon, rest = part.partition(":")
        if not colon or not rid.strip():
            continue
        got = {}
        for kv in rest.split(","):
            k, _, v = kv.partition("=")
            k, v = k.strip(), v.strip()
            if k in ("at", "ok"):
                try:
                    x, y = (float(n) for n in v.split())
                except ValueError:
                    continue
                if math.isfinite(x) and math.isfinite(y):
                    got[k] = (x, y)
            elif k in ("shape", "to") and v:
                got[k] = v
            elif k == "un" and v == "1":
                got[k] = True
            elif k == "out" and v:
                got[k] = v.split()
        out[rid.strip()] = got
    return out


def _ways_said(tokens) -> dict:
    """The doors ticked as leading to an exit, each with where it stood when ticked: {door id: (x, y)}. One with no
    place isn't kept (it is asked again)."""
    out = {}
    for t in tokens or []:
        door, at, place = str(t).rpartition("@")
        try:
            x, y = (float(n) for n in place.split("/"))
        except ValueError:
            continue
        if at and door and math.isfinite(x) and math.isfinite(y):
            out[door] = (x, y)
    return out


def write_picks(all_: dict) -> str:
    parts = []
    for rid, v in all_.items():
        bits = []
        if v.get("at") and v.get("shape"):
            bits += [f"at={v['at'][0]:.2f} {v['at'][1]:.2f}", f"shape={v['shape']}"]
        if v.get("un"):
            bits.append("un=1")
        if v.get("ok") and v.get("to"):
            bits += [f"ok={v['ok'][0]:.2f} {v['ok'][1]:.2f}", f"to={v['to']}"]
        if v.get("out"):
            bits.append("out=" + " ".join(sorted(v["out"])))          # each "<door id>@<x>/<y>": the door and where it stood
        if bits:
            parts.append(f"{rid}: " + ", ".join(bits))
    return "; ".join(parts)


# ---- the plan the add-in read: rooms' outlines, doors, fixed things ----------------------------------------------------

def _ring(points) -> list | None:
    out = []
    for p in points or []:
        if not (isinstance(p, (list, tuple)) and len(p) == 2 and all(isinstance(v, (int, float)) and math.isfinite(v) for v in p)):
            return None
        q = (float(p[0]), float(p[1]))
        if not out or math.dist(out[-1], q) > 1e-4:
            out.append(q)
    if len(out) > 1 and math.dist(out[0], out[-1]) <= 1e-4:
        out.pop()
    return out if len(out) >= 3 else None


def _area(ring) -> float:
    return abs(sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(ring, ring[1:] + ring[:1]))) / 2


def _shape(g: dict):
    """A room's outline and the holes in its floor (columns, walls standing in it), or why it isn't read."""
    if g.get("curved"):
        return None, "It has curved walls, which this first version doesn't measure."
    rings = [_ring(loop) for loop in g.get("loops") or []]
    if not rings or any(r is None for r in rings):
        return None, "Its outline couldn't be read from the model."
    rings.sort(key=_area, reverse=True)
    return (rings[0], rings[1:]), None


def fingerprint(ring) -> str:
    """A room's shape in a few figures: its area and the length of its outline. A point is kept only while they hold."""
    around = sum(math.dist(a, b) for a, b in zip(ring, ring[1:] + ring[:1]))
    return f"{_area(ring):.0f}/{around:.0f}"


def _nearest_side(ring, at):
    """The point of the outline nearest `at`, and the direction of the side it is on."""
    best = None
    for a, b in zip(ring, ring[1:] + ring[:1]):
        dx, dy = b[0] - a[0], b[1] - a[1]
        size = dx * dx + dy * dy
        if size <= 0:
            continue
        t = max(0.0, min(1.0, ((at[0] - a[0]) * dx + (at[1] - a[1]) * dy) / size))
        q = (a[0] + t * dx, a[1] + t * dy)
        d = math.dist(q, at)
        if best is None or d < best[0]:
            best = (d, q, (dx / math.sqrt(size), dy / math.sqrt(size)))
    return best


def _inside(ring, p) -> bool:
    n, hit = len(ring), False
    for i in range(n):
        a, b = ring[i], ring[(i + 1) % n]
        if (a[1] > p[1]) != (b[1] > p[1]) and p[0] < (b[0] - a[0]) * (p[1] - a[1]) / (b[1] - a[1]) + a[0]:
            hit = not hit
    return hit


def _space_of(f, room: str, stop) -> str | None:
    """The space a decision point is in, for Step 07's tracing: the corridor (or lobby) it lies in, or the one corridor
    whose edge it is at (a point in a doorway is where the ways part beyond the door); else the room itself; else None."""
    if not stop:
        return None
    rings = {s: f.shapes[s][0] for s in sorted(f.crossed) if f.shapes.get(s)}
    within = [s for s, ring in rings.items() if _inside(ring, stop)]
    if len(within) == 1:
        return within[0]
    near = [s for s, ring in rings.items() if (side := _nearest_side(ring, stop)) and side[0] <= 1.5]
    if not within and len(near) == 1:
        return near[0]
    return room if not within and not near and f.shapes.get(room) and _inside(f.shapes[room][0], stop) else None


def _plan(door: dict, rings: list) -> dict:
    """Where a door's opening is, in the route code's terms: its centre in the middle of its wall, the wall's direction
    and thickness, from the faces of the rooms it joins (one room: the model's own wall thickness). ValueError when the
    door doesn't sit squarely in those walls."""
    at, width, wall = door.get("at"), door.get("width_ft"), door.get("wall_ft")
    if not (isinstance(at, (list, tuple)) and len(at) == 2 and all(isinstance(v, (int, float)) and math.isfinite(v) for v in at)):
        raise ValueError("where it stands isn't read")
    if not (isinstance(width, (int, float)) and math.isfinite(width) and width > 0):
        raise ValueError("its width isn't read")
    faces = []
    for ring in rings:
        got = _nearest_side(ring, at)
        # the rooms are Revit's own From and To rooms (as Step 07 takes them); the door's place is then the nearest edge of
        # each. A curtain-wall door stands in a panel 1 in thick, a foot or two off the outlines Revit draws for the rooms.
        if got is None or got[0] > SNAP:
            raise ValueError(f"it is more than {SNAP:g} ft from the outline of a room it is said to open from")
        if got[0] > (wall if isinstance(wall, (int, float)) and wall > 0 else 1.0) + 1.0:
            # placed from further off than its wall and a foot: its whole opening must lie along that edge, or the edge
            # found is only the nearest one, round a corner from the door (rac_advanced's stair doors, Revit run part 3)
            for end in (-width / 2, width / 2):
                jamb = (got[1][0] + got[2][0] * end, got[1][1] + got[2][1] * end)
                near = _nearest_side(ring, jamb)
                if near is None or near[0] > 0.01:
                    raise ValueError(f"it stands {got[0]:.1f} ft off the outline of a room it is said to open from, past the end of that "
                                     "wall: check the room's boundary reaches the door")
        faces.append(got)
    (_, q, along), ring = faces[0], rings[0]
    normal = (-along[1], along[0])
    if len(faces) == 2:
        _, q2, along2 = faces[1]
        across = (q2[0] - q[0], q2[1] - q[1])
        thickness = math.hypot(*across)
        if abs(along[0] * along2[1] - along[1] * along2[0]) > 1e-3 or thickness <= 1e-3 or \
                abs(across[0] * along[0] + across[1] * along[1]) > 0.02:
            raise ValueError("the two rooms' walls don't face each other squarely at it")
        centre = ((q[0] + q2[0]) / 2, (q[1] + q2[1]) / 2)
    else:
        if not (isinstance(wall, (int, float)) and math.isfinite(wall) and wall > 0):
            raise ValueError("its wall's thickness isn't read")
        inward = 1 if _inside(ring, (q[0] + normal[0] * 0.05, q[1] + normal[1] * 0.05)) else -1
        thickness = max(float(wall), 2 * faces[0][0])      # a door standing off the outline is walked to where it stands
        centre = (q[0] - normal[0] * inward * thickness / 2, q[1] - normal[1] * inward * thickness / 2)
    return {"centre": list(centre), "along": list(along), "clear_width": float(width), "wall_thickness": thickness}


def _stands_off(door: dict, plan: dict) -> float:
    """What is added to a path through a door between two rooms whose outlines stand further apart than its wall is
    thick by over a foot (a curtain-wall door): half the gap. The route code takes a door at the middle of the gap, and
    a path that stops at it would leave the far half unwalked; counted in full, the figure is never short."""
    wall = door.get("wall_ft")
    wall = wall if isinstance(wall, (int, float)) and math.isfinite(wall) and wall > 0 else 0.0
    return plan["wall_thickness"] / 2 if plan["wall_thickness"] > wall + 1.0 else 0.0


def _overlap(a, b):
    """The stretch two open sides (room separation lines) share, if they lie on one line."""
    (p, q), (r, s) = a, b
    dx, dy = q[0] - p[0], q[1] - p[1]
    size = math.hypot(dx, dy)
    if size <= 1e-6:
        return None
    ux, uy = dx / size, dy / size
    off = lambda t: abs((t[0] - p[0]) * uy - (t[1] - p[1]) * ux)
    if off(r) > 0.01 or off(s) > 0.01:
        return None
    along = lambda t: (t[0] - p[0]) * ux + (t[1] - p[1]) * uy
    lo, hi = max(0.0, min(along(r), along(s))), min(size, max(along(r), along(s)))
    if hi - lo < 1.0:
        return None
    return [[p[0] + ux * lo, p[1] + uy * lo], [p[0] + ux * hi, p[1] + uy * hi]]


def _engine_room(rid, name, shape, fixed, through: str | None) -> dict:
    """A room as the route code reads one. `through`: "corridor" or "lobby" for a room a way out runs through."""
    outer, holes = shape
    return {"id": rid, "name": name, "level": "L", "sleeping": False, "floor": [list(p) for p in outer],
            "holes": [[list(p) for p in h] for h in holes], "floor_unconfirmed": [],
            "obstructions": [{"outline": [list(p) for p in o], "kind": "casework", "fixed": True} for o in fixed],
            "use": through or "other", "lockable": False, "pass_through": bool(through)}


def _stepped_onto(things, doors, shape) -> dict:
    """The stairs and ramps (`walked` in the read) that one of these doors opens onto: the door stands in the thing's
    own box, as a door at the head of a stair does. {index of the thing: [those doors]}. Used only to say why a room
    whose path must end at such a door isn't measured: a stair or ramp is always a whole obstacle, and nothing of it
    is ever taken out (review rounds 6 and 7: every cut tried made some path shorter than the walk)."""
    from shapely.geometry import Point, Polygon
    out, room = {}, Polygon(shape[0], shape[1])
    for i, t in enumerate(things or []):
        if not (isinstance(t, dict) and t.get("walked") is True):
            continue
        ring = _ring(t.get("outline"))
        if ring is None:
            continue
        box = Polygon(ring)
        if not box.is_valid:
            box = box.buffer(0)
        if room.intersection(box).area <= 0.05:        # outside steps, or a stair in a space beyond the door: not in this room's floor
            continue
        for d, _ in doors or []:
            at, wall = d.get("at"), d.get("wall_ft")
            if isinstance(at, (list, tuple)) and len(at) == 2 and all(isinstance(v, (int, float)) and math.isfinite(v) for v in at) \
                    and box.distance(Point(at)) <= (wall / 2 if isinstance(wall, (int, float)) and 0 < wall <= 2 else 0) + 0.05:
                out.setdefault(i, []).append(d)
    return out


def _fixed_in(shape, things) -> list:
    """The parts of the fixed things (counters, casework, fixed equipment) that stand in this room, each as it is.
    (Joining those that touch into one outline was tried, review round 2: the route code's figure moved by 0.0004 ft
    on one of three rooms, so it isn't done: no length is traded for speed.)"""
    if not things:
        return []
    from shapely.geometry import Polygon
    room = Polygon(shape[0], shape[1])
    x0, y0, x1, y1 = room.bounds
    out = []
    for t in things:
        ring = _ring(t.get("outline"))
        xs, ys = [p[0] for p in ring], [p[1] for p in ring]
        if max(xs) < x0 or min(xs) > x1 or max(ys) < y0 or min(ys) > y1:
            continue                                   # its box is clear of the room's: nothing of it stands here
        piece = Polygon(ring)
        if not piece.is_valid:
            piece = piece.buffer(0)
        got = room.intersection(piece)
        for g in getattr(got, "geoms", [got]):
            if g.geom_type == "Polygon" and g.area > 0.05:
                out.append([tuple(c) for c in g.exterior.coords[:-1]])
    return out


VOID = "it opens into an enclosed space with no Room: place a Room there"
VOID_UNTOLD = ("it has no Room beyond, and this floor has an enclosed space with no Room that Gordium couldn't tell its doors for: "
               "place a Room in that space")


def held_doors(read: dict) -> tuple:
    """The doors that open into an enclosed area with no Room (the read's `empty_areas[].doors`), and the levels where
    that can't be told (an area listed without its doors); True in place of the levels when the areas weren't read at
    all. Such a door has no Room beyond and yet doesn't lead outside: it is never a way out, never the end of a
    measured path, and never asked as an exit, until a Room is placed there. A space the architect said in Step 01 is
    "Not a room" (a courtyard) isn't waiting for one: a door onto it is asked as any door with no Room beyond.
    (Step 07 holds the same doors by the same rule.)"""
    areas = read.get("empty_areas")
    if not isinstance(areas, list):
        return set(), True, set()
    try:
        from .stage1 import NOTHING, spaces_left
        left = [id(s) for s in spaces_left(read)]
        said = [id(a) for a in areas if id(a) not in left and (a["area_sf"] >= NOTHING or a.get("at"))]
    except Exception:
        said = []                       # can't tell which were said: every one still holds its doors
    into, untold, courts = set(), set(), set()
    for a in areas:
        doors = a.get("doors") if isinstance(a, dict) else None
        if isinstance(doors, list) and all(isinstance(d, str) for d in doors):
            (courts if id(a) in said else into).update(doors)
        elif id(a) in said:
            continue
        elif isinstance(a, dict) and isinstance(a.get("level"), str):
            untold.add(a["level"])
        else:
            return into, True, courts - into
    return into, untold, courts - into   # third: the doors onto a space said to be "Not a room" (a court): asked, in its own words


class _Floor:
    """One level as the add-in read it, made ready for the route code: the corridors and lobbies with the doors
    between them and out of them (the same for every room), and each room's own doors."""

    def __init__(self, floor: dict, uses: dict, names: dict, confirmed=(), held=None):
        if not all(isinstance(floor.get(k), list) for k in ("rooms", "doors", "fixed")):
            raise ValueError("its rooms, doors or fixed things are missing from the read")   # missing is never "none there"
        self.names = names
        self.confirmed = dict(confirmed or {})
        self.geo = {g["id"]: g for g in floor.get("rooms") or [] if isinstance(g, dict) and g.get("id")}
        self.shapes, self.why = {}, {}
        for rid, g in self.geo.items():
            self.shapes[rid], self.why[rid] = _shape(g)
        self.doors = [d for d in floor.get("doors") or [] if isinstance(d, dict) and d.get("id")]
        self.things = floor["fixed"]
        for t in self.things:                          # a thing that can't be placed is never "nothing in the way"
            if not isinstance(t, dict) or _ring(t.get("outline")) is None:
                raise ValueError("the outline of something fixed on this floor isn't read (" +
                                 (str(t.get("name") or t.get("id") or "no name") if isinstance(t, dict) else "not an object") + ")")
        self.uses = uses
        self.crossed = {rid for rid in self.geo if uses.get(rid) in CROSSED and self.shapes[rid]}
        self.of = {}                                   # room -> its doors, each with what is on the other side
        for d in self.doors:
            sides = list(d.get("rooms") or [None, None])[:2] + [None, None]
            a, b = sides[0], sides[1]
            if a == b:
                continue
            for mine, other in ((a, b), (b, a)):
                if mine:
                    self.of.setdefault(mine, []).append((d, other))
        # a lobby no way out can run through, told from the plan alone: its one door on is into a corridor or lobby, any
        # other is into an elevator or shaft, and no side of it is open. It is a room like any other on that corridor
        # (review r12: taken as part of the hall, a shallow one left the hall's dead ends unknown for every room on it).
        # A lobby with any other door (to outside, ticked or not, to a stair, to a room) stays part of the way out
        self.pockets = {rid for rid in self.crossed if uses.get(rid) != "corridor" and not self.geo[rid].get("open")
                        and sum(o in self.crossed for _, o in self.of.get(rid, [])) == 1
                        and all(o in self.crossed or (o is not None and uses.get(o) in QUIET) for _, o in self.of.get(rid, []))}
        for rid in sorted(self.pockets):               # two lobbies that open only into each other lead nowhere: left as they were
            if any(o in self.pockets for _, o in self.of.get(rid, [])):
                self.pockets = set()
                break
        self.crossed -= self.pockets
        self.void = {d["id"]: VOID if d["id"] in held[0] else VOID_UNTOLD for d in self.doors
                     if None in (d.get("rooms") or [None]) and (d["id"] in held[0] or held[1] is True or floor.get("level") in held[1])} \
            if held else {}                            # doors into a walled-in space with no Room: never a way out
        self.notes = []                                # doors of the corridors left out, and why
        self.rooms, self.net_doors, self.ways, self.asks = [], [], {}, []
        for rid in sorted(self.crossed):
            self.rooms.append(_engine_room(rid, names.get(rid, "Corridor"), self.shapes[rid], _fixed_in(self.shapes[rid], self.things),
                                           "corridor"))     # a lobby too: see CROSSED
        seen = set()
        for rid in sorted(self.crossed):
            for d, other in self.of.get(rid, []):
                if d["id"] in seen:
                    continue
                link = other in self.crossed
                stair = other is not None and uses.get(other) in BEYOND
                if other is None and d["id"] in self.void:
                    self.notes.append(f"{self._door(d)}: {self.void[d['id']]}")
                elif other is None:                    # nothing known beyond it: a way out only once the architect says so
                    self.asks.append(self._ask(d, rid, "a corridor"))
                away = stair or (other is None and self.sure(d))
                if not (link or away):
                    continue                           # a door into a room: no way out runs through it
                seen.add(d["id"])
                try:
                    plan = _plan(d, [self.shapes[rid][0]] + ([self.shapes[other][0]] if link else []))
                except ValueError as x:
                    self.notes.append(f"{self._door(d)}: {x}")
                    continue
                door = {"id": d["id"], "name": self._door(d), "level": "L", "plan": plan, "sides": [rid, other if link else "outside"]}
                if away:                               # two doors into one stair are one way out: the stair
                    way = f"stair:{other}" if other else d["id"]
                    door.update(exit_kind="exterior_at_discharge", exit_id=way)
                    self.ways[way] = names.get(other, "a stair") if other else f"{self._door(d)}, with no room beyond"
                self.net_doors.append(door)
        for rid in sorted(self.geo):                   # a room's own door with nothing known beyond it is asked the same way
            if rid not in self.crossed and uses.get(rid) not in LEFT_OUT:
                self.asks += [{**self._ask(d, rid, "a room"), "own": True} for d, other in self.of.get(rid, []) if other is None and d["id"] not in self.void]
        self.passages = []
        open_ = {rid: [s for s in self.geo[rid].get("open") or [] if isinstance(s, list) and len(s) == 2] for rid in self.crossed}
        ids = sorted(self.crossed)
        for i, a in enumerate(ids):
            for b in ids[i + 1:]:
                for s in open_[a]:
                    for t in open_[b]:
                        try:
                            line = _overlap([tuple(map(float, p)) for p in s], [tuple(map(float, p)) for p in t])
                        except (TypeError, ValueError):
                            line = None
                        if line:
                            self.passages.append({"rooms": [a, b], "line": line})
        self.key = _hash([self.rooms, self.net_doors, self.passages])

    def sure(self, d) -> bool:
        """The architect ticked this very door as leading to an exit, and it still stands where it stood then."""
        if d.get("id") in self.void:
            return False                               # whatever was ticked on it: nothing beyond it is known to lead out
        at, said = d.get("at"), self.confirmed.get(d.get("id"))
        return bool(said and isinstance(at, (list, tuple)) and len(at) == 2 and all(isinstance(v, (int, float)) and math.isfinite(v) for v in at)
                    and math.dist(said, at) <= NEAR)

    def _ask(self, d, rid, what) -> dict:
        return {"id": d["id"], "name": self._door(d), "from": self.names.get(rid, what), "at": d.get("at"), "confirmed": self.sure(d), "own": False}

    def leaves_by(self, rid) -> str | None:
        """The one room this room leaves through: every door it has leads there, or into a room that itself opens only
        into this one (its closet), or has no room beyond (a closet with no Room placed: never a way out unless ticked,
        and a ticked one is measured to instead), and none to a corridor or a stair."""
        others = {o for _, o in self.of.get(rid, []) if o is not None}
        if rid in self.crossed:
            return None
        others = {o for o in others if self.only_through(o) != rid}
        if len(others) == 1:
            (host,) = others
            if host not in self.crossed and self.uses.get(host) not in BEYOND:
                return host
        return None

    def chain(self, rid) -> list | None:
        """The rooms a room reached only through another leaves through, in order, ending at the first with a door to
        a corridor or lobby; None when there is no such line of rooms."""
        got, before, at = [], rid, self.leaves_by(rid)
        while at is not None and len(got) < 4:
            if at in got or at == rid or self.shapes.get(at) is None or self.geo[at].get("open"):
                return None
            got.append(at)
            if any(o in self.crossed for _, o in self.of.get(at, [])):
                return got
            on = {o for _, o in self.of.get(at, []) if o and o != before and o not in got and self.only_through(o) != at}
            before, at = at, next(iter(on)) if len(on) == 1 else None      # one way on, or it isn't known which
        return None

    def _door(self, d) -> str:
        return (d.get("name") or "").strip() or "A door"

    def out(self, rid) -> bool:
        """Whether the room has a door of its own known to lead out: to a corridor or lobby, or a stair. A door with no
        room beyond isn't known to (a closet with no Room placed reads the same): its people stay with the outer room."""
        return any(o in self.crossed or self.uses.get(o) in BEYOND for _, o in self.of.get(rid, []) if o is not None)

    def through(self, rid) -> set:
        """The rooms whose people leave through this one (1004.2.1): every room with no door of its own to a corridor,
        a stair or outside that is reached from this room's doors, straight or through others like it. A room that
        could leave through two rooms counts in both (the cautious side). An elevator or a shaft holds nobody who
        leaves through a room: it is never one of them."""
        inner = lambda o: bool(o) and o not in self.crossed and self.uses.get(o) not in (*BEYOND, *QUIET) and not self.out(o)
        def reach(start, without=None):
            got, todo = set(), [start]
            while todo:
                for _, o in self.of.get(todo.pop(), []):
                    if inner(o) and o != start and o != without and o not in got:
                        got.add(o)
                        todo.append(o)
            return got
        got = reach(rid)
        if self.out(rid):
            return got
        # a room with no door out of its own (a back office, its closet): only the rooms that can't leave without it
        # and none through a dead end: people leave through this room only where something lies beyond it for them (a
        # door of its own to no room, or rooms on its far side with a door that may lead out); a store room between a
        # kitchen and a deeper store carries the deeper store's people, never the kitchen's
        may_lead = lambda x: any(n is None or not inner(n) for _, n in self.of.get(x, []) if n != rid)
        mine = any(n is None for _, n in self.of.get(rid, []))
        free = set()
        for o in got:
            near = reach(o, without=rid) | {o}
            if any(self.out(n) for x in near for _, n in self.of.get(x, []) if n and n != rid and n not in self.crossed):
                free.add(o)
            elif not mine and not any(may_lead(x) for x in got - near) and \
                    not any(n and n not in near and not inner(n) for _, n in self.of.get(rid, [])):
                free.add(o)
        return got - free

    def only_through(self, rid) -> str | None:
        """The one room this room opens into, when every door it has leads there and nowhere else (and that room is
        no corridor): it is reached only through it."""
        others = {other for _, other in self.of.get(rid, [])}
        if len(others) == 1 and None not in others:
            (host,) = others
            if host not in self.crossed and self.uses.get(host) not in BEYOND and rid not in self.crossed:
                return host
        return None


PLAIN = (("has no walk on the floor out to its rings' clear edge", "a spot of the floor right at a corner is cut off from the rest of the room"),
         ("rings round some corners have no clear edge with a route", "the floor at some corners is shut in, with no way to walk out of it"))


REWORDED = (      # the route code's reasons, each in words an architect can act on (Revit run part 4)
    (r"the story's routes aren't measured: ", "this floor's ways out couldn't be followed: "),
    (r"the door (.+?)'s opening doesn't sit in a wall of the room (.+?) \(its face, at half the wall's thickness from its centre, "
     r"isn't on that room's outline within 1/16 in\)",
     r"\1 doesn't sit in a wall of \2 (check the door is hosted in the wall that bounds that room, and that the room's boundary "
     r"runs along that wall)"),
    (r"part of the floor has no route to (.+?) \(a path 12 in clear of every corner, through door centres and rooms it may cross\)",
     r"part of the room's floor has no way to walk to \1"),
    (r"the door (.+?)'s centre is within 12 in of a corner other than its jambs: no route through it is defined \(decision \d+\)",
     r"\1 stands within 12 in of a corner of the room, too close to walk through it clear of that corner (move the door along its "
     r"wall, or check the room's outline beside it)"),
    (r"the routes to two exits from a point both go on along (?:the corridors? )?(.+?), whose dead ends aren't worked out.*",
     r"both ways out may run on together along \1: Gordium couldn't work out where along it they part for good. Measure this room's "
     r"path by hand, to where the two ways really separate."),
    (r"the door (.+?) is ([\d.]+) in clear, under 24 in: its centre is inside its jambs' 12-in rings",
     r"\1 is \2 in clear, under the 24 in Gordium needs to measure a path through a door (check the door's width, or measure "
     r"this room by hand)"),
    (r"a point measured from is within 12 in of a corner: no route is defined from there \(decision \d+\); the story's figure "
     r"covers it by its ring cluster's bound \(decision \d+\)",
     r"the point measured from is within 12 in of a corner, too close to measure a path from"),
    (r"the shortest route found from a point goes back into a 12-in ring it had left \(or into the room it started in\): the "
     r"route the definition allows is longer, and isn't measured yet",
     r"the shortest path found from a point doubles back past a corner it had already cleared (or into the room it started in): "
     r"the true path is longer, and Gordium can't measure it yet. Measure this room by hand"),
    (r"an opening too narrow for NFPA 7\.6\.1's 12-in clearance from both sides", "an opening too narrow to walk through 12 in clear of both sides"),
    (r"a gap too narrow for the 12-in clearance", "a gap too narrow to walk through 12 in clear of both sides"),
    (r"more than (\d+) routes from one point are equally short \(within 1e-6 ft\): too many to list \(.*?decision \d+\)",
     r"more than \1 paths from one point are equally short: too many to list"),
    (r" ?\(open question \d+\)", ""),
    (r", decision \d+\w?(?:, amended [\d-]+)?(?=\))", ""),
    (r" ?\(decision \d+\w?(?:, amended [\d-]+)?\)", ""),
    (r" ?\(decision \d+\)", ""),               # Gordium's own decision numbers mean nothing on a card
)


def _plain(problem: str) -> str:
    """The route code's reason in words an architect uses: its own terms (rings, clear edges, decision numbers) are never shown."""
    for theirs, ours in PLAIN:
        if theirs in problem:
            return f"Gordium couldn't measure it: {ours}."
    for theirs, ours in REWORDED:
        problem = re.sub(theirs, ours, problem)
    return problem


def _to_do(problem: str, picked: bool) -> str:
    """What the architect can do about a reason the route code gives in its own terms (corners, rings, clear edges)."""
    if "other than its jambs" in problem or \
            not any(w in problem for w in ("within 12 in of a corner", "has no route to the exit door", "no clear edge", "shut in")):
        return ""                                      # a door too near a corner has its own advice (REWORDED)
    return (" What to do: " + ("move the point measured from away from the corner, or " if picked else "") +
            "check the room's walls close with no gap or sliver at a corner, that each of its doors sits in its wall, and that "
            "nothing fixed (casework, a column) boxes in part of the floor; then check again.")


def _hash(obj) -> str:
    return hashlib.sha1(json.dumps(obj, sort_keys=True, default=str).encode()).hexdigest()


# ---- the step ----------------------------------------------------------------------------------------------------------

def _building_mixed(read, rooms) -> bool | None:
    """Whether the building holds more than one occupancy group: True as soon as two are approved; False only when
    every room read has its group and no floor is left unread."""
    groups = {r.approved for r in rooms if r.approved and r.approved != "none"}
    groups |= {str(e.get("group")).strip() for e in read.get("groups_elsewhere") or [] if str(e.get("group") or "").strip() in tables.groups()}
    if len(groups) > 1:
        return True
    unread = read.get("unread_levels")              # a floor not read may hold another group: not known, never "not mixed"
    everyone = all(r.approved for r in rooms) and isinstance(read.get("groups_elsewhere"), list) and unread == []
    return False if everyone and groups else None


def check(read: dict, levels: list, rooms: list, budget: float = BUDGET, occupants: list | None = None, traced=None) -> dict:
    """Step 06's answer: the sprinkler system, and one card for each room on the ticked floors. `traced`: Step 07's word
    on the two ways at a room's decision point (connect_rooms.tick), where its routes are traced."""
    b, shown = mixed_use.building(read)
    system = b.get("sprinkler_system")
    setup_problem = next((p for p in b.get("setup_problems") or [] if "sprinkler" in p.lower()), None)
    saved = picks((read.get("building") or {}).get(MARK))
    mixed = _building_mixed(read, rooms)
    ways_ok = _ways_said(saved.get(WAYS, {}).get("out"))   # the doors with no room beyond that the architect says lead to an exit
    plans = read.get("floors")
    held = held_doors(read)
    names = {r.id: r.name for r in rooms}
    uses = {r.id: r.use.id for r in rooms if r.use}
    floors, broken = {}, {}
    for f in plans if isinstance(plans, list) else []:
        if isinstance(f, dict) and f.get("level"):
            try:
                floors[f["level"]] = _Floor(f, uses, names, ways_ok, held)
            except Exception as x:                     # a floor Gordium can't make sense of is never guessed at
                broken[f["level"]] = f"{type(x).__name__}: {x}"
    level_ids = [l["id"] for l in levels]
    level_names = {l["id"]: l["name"] for l in levels}
    mine = [r for r in rooms if r.raw["state"] == "placed" and r.raw.get("level") in level_ids]
    listed = [r for r in mine if not (r.use and r.use.id in LEFT_OUT)]
    counted = {o.get("room"): o for o in occupants or [] if isinstance(o, dict)}          # none given: no room has a count
    own = {r.id: people_and_group(counted.get(r.id)) for r in mine}
    hosts = {}                                         # room -> the rooms whose people leave through it (1004.2.1)
    for r in mine:
        f = floors.get(r.raw.get("level"))
        if f:
            hosts[r.id] = sorted(f.through(r.id))

    def everyone(rid):
        """The room's people with those of the rooms that leave through it; None when one isn't known."""
        each = [own.get(x, (None, None, False))[0] for x in (rid, *hosts.get(rid, []))]
        return None if any(n is None for n in each) else sum(each)

    started, more, cards = time.monotonic(), False, []
    exit_measure.begin()
    deadline = started + min(budget, WAIT)
    def deep(r):
        f = floors.get(r.raw.get("level"))
        return len((f.chain(r.id) if f and f.leaves_by(r.id) else None) or ())
    stopped = {}                                       # room -> why its own path couldn't be measured (the route code's reason, said plainly)
    for r in sorted(listed, key=deep):                 # a room others leave through first: its reason is theirs too
        people, group, review = own[r.id]
        f = floors.get(r.raw.get("level"))
        pick = saved.get(r.id, {})
        card = {"id": f"exit:{r.id}", "room": r.id, "name": r.name, "level": r.raw.get("level"), "level_name": level_names.get(r.raw.get("level")),
                "group": group, "people": people, "mechanical": bool(r.use and r.use.id == MECHANICAL), "unoccupied": False, "confirmed": False,
                "can_confirm": False, "doors": 0, "start": "far", "used_ft": None, "far_ft": None, "mine_ft": None, "stops_at": None,
                "stop": None, "to": None, "lines": [], "box": None, "note": None, "measuring": False}
        problem, used, serves, unmeasured = None, None, [], None
        try:
            if r.raw.get("level") in broken:
                problem = f"The walls and doors of this floor couldn't be made sense of ({broken[r.raw.get('level')]})."
            elif f is None:
                problem = "The walls and doors of this floor weren't read: check again from this step."
            elif r.id not in f.geo or f.shapes.get(r.id) is None:
                problem = f.why.get(r.id) or "Its outline couldn't be read from the model."
            else:
                shape = f.shapes[r.id]
                xs, ys = [p[0] for p in shape[0]], [p[1] for p in shape[0]]
                card["box"] = [min(xs), min(ys), max(xs), max(ys)]
                mine_doors = f.of.get(r.id, [])
                card["doors"] = sum(1 for _, o in mine_doors if o is None or o in f.crossed or f.uses.get(o) in BEYOND)   # its own ways out
                serves = hosts.get(r.id, [])
                if serves:
                    people = everyone(r.id)
                    review = review or any(own.get(x, (None, None, False))[2] for x in serves)
                    card["people"] = people
                    card["note"] = ("With the people of " + ", ".join(names.get(s, "a room") for s in serves) + ", reached only through it (§1004.2.1)."
                                    if people is not None else None)
                to_corridor = [(d, o) for d, o in mine_doors if o in f.crossed]
                host = f.leaves_by(r.id)
                lobby = r.id in f.crossed                  # itself part of the way out: measured on the corridors' own routes
                unsure = [a["name"] for a in f.asks if not a["confirmed"]]
                asked = (" Not taken as a way out until confirmed at the top of this step: " + ", ".join(unsure[:6]) + "." if unsure else "") + \
                        (" Not read: " + "; ".join(f.notes[:3]) + "." if f.notes else "")
                if lobby:
                    card["doors"] = sum(1 for d in f.net_doors if d.get("exit_id") and r.id in d["sides"])
                sure = lambda o, d: o in f.crossed or (o is not None and f.uses.get(o) in BEYOND) or (o is None and f.sure(d))
                if not lobby:                              # only a door known to lead out counts: an unknown one never softens a fail
                    card["doors"] = sum(1 for d, o in mine_doors if sure(o, d))
                direct = [(d, o) for d, o in mine_doors if o is None and f.sure(d)]      # its own doors confirmed as leading to an exit
                unknown = [f._door(d) for d, o in mine_doors if o is None and not f.sure(d) and d["id"] not in f.void]
                void = [f"{f._door(d)}: {f.void[d['id']]}" for d, o in mine_doors if d["id"] in f.void]
                via = f.chain(r.id) if host else None      # the rooms it leaves through, to the first on a corridor
                job = None
                if f.geo[r.id].get("open") and not lobby:
                    problem = ("It is open to the next space with no wall or door between (a room separation line): which room the path "
                               "starts in isn't settled, so this version doesn't measure it.")
                elif not mine_doors:
                    problem = "No door found: Gordium reads a door from the rooms Revit says it opens from and to."
                elif serves and people is None:
                    lacking = [names.get(x, "a room") for x in serves if own.get(x, (None,))[0] is None]
                    problem = (f"{', '.join(lacking[:4]) or 'A room'}, reached only through this one, {'has' if len(lacking) < 2 else 'have'} no people count yet "
                               "(Step 05): their people leave through here (§1004.2.1).")
                elif not to_corridor and not lobby and direct and _stepped_onto(f.things, direct, shape):
                    onto = _stepped_onto(f.things, direct, shape)  # the path must end at a door a stair or ramp stands across: never measured
                    problem = "; ".join(f"{f._door(d)} opens onto a {'ramp' if 'ramp' in str(f.things[i].get('name') or '').lower() else 'stair'} "
                                        "that stands in the room's floor: Gordium can't measure past it. Measure this room by hand, or check "
                                        f"the {'ramp' if 'ramp' in str(f.things[i].get('name') or '').lower() else 'stair'}'s outline"
                                        for i, ds in list(onto.items())[:3] for d in ds[:1]) + "."
                elif not to_corridor and not lobby and direct:
                    kind, mine_out = "direct", direct      # it has reached an exit at its own door: the walk to that door
                elif not to_corridor and not lobby and void and not unknown and not host:
                    problem = "; ".join(void[:4]) + ". Until then it is never taken as a way out, and the room has no other."
                elif not to_corridor and not lobby and unknown and not host:
                    problem = (f"Its door has no room beyond ({', '.join(unknown[:4])}): tick it at the top of this step only if it opens "
                               "straight to the outside or into an exit stair, and the path is measured to it. If a corridor or another "
                               "space is beyond it, place a Room there and the path is measured along it.")
                elif host and not via:
                    unmeasured = (f"It opens only through {names.get(host, 'another room')}, and its path, which runs on through there, "
                                  "was not measured: a person's check.")
                elif not to_corridor and not lobby and not host:
                    beyond = sorted({names.get(o, "a room") for _, o in mine_doors if o})
                    unmeasured = (f"Its doors open into {', '.join(beyond)}: its path runs on through other rooms and was not measured: "
                                  "a person's check.")
                elif not f.ways:
                    problem = "No way out of the corridors is found on this floor (a door from a corridor to a stair, or one confirmed as leading to an exit)." + asked
                else:
                    kind, mine_out = ("lobby", []) if lobby else ("through", [(d, o) for d, o in mine_doors if o == host]) if host else ("room", to_corridor)
                if problem is None and unmeasured is None:
                    doors, bad, more_rooms, more_doors, off = [], None, [], [], []
                    try:
                        for d, o in mine_out:
                            door = {"id": d["id"], "name": f._door(d), "level": "L", "sides": [r.id, o or "outside"],
                                    "plan": _plan(d, [shape[0]] + ([f.shapes[o][0]] if o else []))}
                            if o is None:
                                door.update(exit_kind="exterior_at_discharge", exit_id=d["id"])
                            else:
                                off.append((_stands_off(d, door["plan"]), door["name"]))
                            doors.append(door)
                        if kind == "through":              # the rooms it leaves through are walked through, as the route code reads them
                            for h, nxt in zip(via, [*via[1:], None]):
                                more_rooms.append(_engine_room(h, names.get(h, "Room"), f.shapes[h], _fixed_in(f.shapes[h], f.things), "other"))
                                for d, o in f.of.get(h, []):
                                    if (o is not None and o == nxt) or (nxt is None and o in f.crossed):   # never its door to no room
                                        more_doors.append({"id": d["id"], "name": f._door(d), "level": "L", "sides": [h, o],
                                                           "plan": _plan(d, [f.shapes[h][0], f.shapes[o][0]])})
                                        off.append((_stands_off(d, more_doors[-1]["plan"]), more_doors[-1]["name"]))
                    except ValueError as x:
                        bad = f"{f._door(d)}: {x}."
                    point = pick.get("at") if pick.get("shape") == fingerprint(shape[0]) and pick.get("at") and _inside(shape[0], pick["at"]) else None
                    job = {"room": {"id": r.id} if lobby else _engine_room(r.id, r.name, shape, _fixed_in(shape, f.things), None),
                           "through": lobby, "direct": kind == "direct", "doors": doors, "rooms": [*f.rooms, *more_rooms],
                           "net_doors": [*f.net_doors, *more_doors], "passages": f.passages,
                           "ways": {**f.ways, **{d["id"]: f"{d['name']}, confirmed as leading to an exit" for d in doors if d.get("exit_id")}},
                           "point": list(point) if point else None}
                    if bad and kind == "through":
                        unmeasured, bad = (f"It opens only through {names.get(host, 'another room')}, and its path, which runs on through "
                                           f"there, was not measured (a door couldn't be read. {bad}): a person's check."), None
                        job = None
                if job is not None:
                    got = None
                    if bad:
                        problem = f"A door of the room couldn't be read. {bad}"
                    else:
                        def ask(j):
                            if exit_measure.BACKGROUND:
                                return exit_measure.get(j, deadline)
                            return exit_measure.get(j) if exit_measure.have(j) is not None or time.monotonic() - started <= budget else None
                        got = ask(job)
                        # where a hall's dead ends can't be worked out (an island in it, say) the route code stops and the
                        # room needs input: no second measuring with the hall as an open room, which twice gave a short figure
                    if bad:
                        pass
                    elif got is None:
                        problem, more, card["measuring"] = "Still measuring: Gordium is working through the rooms.", True, True
                    else:
                        if got.get("problem"):
                            problem = _plain(got["problem"]) + _to_do(got["problem"], card["start"] != "far") + (asked if got.get("one_way") else "")
                            if kind == "through":
                                # where a room it leaves through couldn't be measured itself, that room's reason is the one to act on
                                # (Revit part 5, D2: Master Bath was sent to look for a shut-in corner; the cause was the hall beyond)
                                first = next((h for h in via if h in stopped), None)
                                why = f"see {names.get(first, 'that room')}: {stopped[first]}" if first else problem
                                unmeasured, problem = (f"It opens only through {names.get(host, 'another room')}, and its path, which runs on "
                                                       f"through there, was not measured ({why}): a person's check."), None
                            else:
                                stopped[r.id] = problem.removeprefix("Gordium couldn't measure it: ").rstrip(".")
                        else:
                            card["far_ft"] = got["far_ft"]
                            card["lines"] = [{**got["far"], "mine": False}]
                            decides = got["far"]
                            used = got["far_ft"]
                            if got["mine"]:
                                card["start"], card["mine_ft"] = "mine", got["mine"]["ft"]
                                card["lines"].insert(0, {**{k: v for k, v in got["mine"].items() if k != "ft"}, "mine": True})
                                if got["mine"]["ft"] > used:
                                    used, decides = got["mine"]["ft"], got["mine"]
                            card["note"] = got["mine_note"] or card["note"]
                            extra, which = max(off, default=(0.0, None))
                            if extra:                      # a door standing off the outlines: the gap is counted in full
                                used += extra
                                card["note"] = (card["note"] + " " if card["note"] else "") + \
                                    (f"{which} stands off the outlines of the rooms it joins (a curtain wall): {extra:.1f} ft is added so "
                                     "the gap between them is counted in full.")
                            card["used_ft"], card["stops_at"], card["stop"] = used, decides["at"], decides["stop"]
                            ok = pick.get("ok")
                            card["to"] = decides["to"]         # the tick is for these two ways, at this place
                            # for Step 07's word: the ways out the two ways end at, the space the choice is in, and the very
                            # doors and rooms this line was measured through (its word is for this way and no other)
                            card["exits"] = decides.get("exits")
                            card["stop_in"] = _space_of(f, r.id, decides["stop"])
                            card["measured"] = {"doors": [d["id"] for d in doors], "via": list(via) if kind == "through" else [],
                                                "via_doors": [d["id"] for d in more_doors], "walk": sorted(f.crossed)}
                            card["confirmed"] = kind == "direct" or bool(ok and decides["stop"] and pick.get("to") == decides["to"]
                                                                         and math.dist(ok, decides["stop"]) <= NEAR)
                            card["direct"] = kind == "direct"
                            if kind == "through":
                                card["note"] = (card["note"] + " " if card["note"] else "") + \
                                    "Measured on through " + ", then ".join(names.get(h, "a room") for h in via) + "."
                            if len(doors) < len(mine_doors):
                                card["note"] = card["note"] or (
                                    f"{len(mine_doors)} doors: measured to the {'door' if len(doors) == 1 else 'doors'} ticked as leading to an exit."
                                    if kind == "direct" else
                                    f"{len(mine_doors)} doors: measured out the {'door' if len(doors) == 1 else 'doors'} to the corridor.")
                            if kind == "direct":           # said on the card: nothing past that door is measured
                                card["note"] = (card["note"] + " " if card["note"] else "") + \
                                    "The path ends at " + "; ".join(
                                        ", ".join(x["name"] for x in some) + ", ticked as " + what for some, what in (
                                            ([x for x in doors if x["id"] in held[2]], "leading out through an enclosed space marked \"Not a room\" in "
                                             "Step 01 (an exit only if that space is outdoors and leads away from the building)"),
                                            ([x for x in doors if x["id"] not in held[2]], "opening straight to the outside or into an exit stair"))
                                        if some) + f": nothing beyond {'it' if len(doors) == 1 else 'them'} is measured."
                            if void:                       # a door into a walled-in space: never a way out or a path's end, and said
                                card["note"] = (card["note"] + " " if card["note"] else "") + "; ".join(void[:4]) + ". It is not taken as a way out."
                            if kind == "direct":
                                pass
                            elif unknown:                  # a door to no room, not ticked: never a way out, and said
                                card["note"] = (card["note"] + " " if card["note"] else "") + \
                                    f"{', '.join(unknown[:4])} {'has' if len(unknown) == 1 else 'have'} no room beyond and {'is' if len(unknown) == 1 else 'are'}n't taken as a way out."
                            if len(doors) > 1:
                                card["note"] = (card["note"] + " " if card["note"] else "") + \
                                    f"The path out of each of its {len(doors)} {'ticked' if kind == 'direct' else 'corridor'} doors was measured; the longest decides" + ("." if kind == "direct" else ", and the tick is for all of them.")
        except Exception as x:                         # never a crash, and never a pass, on a plan the code didn't expect
            problem, used = f"Gordium couldn't measure it ({type(x).__name__}: {x}).", None
            card.update(used_ft=None, far_ft=None, mine_ft=None, stop=None, to=None, stops_at=None, lines=[], confirmed=False, start="far")
        card["unoccupied"] = bool(card["mechanical"] and pick.get("un"))
        # Step 07's word on the two ways (None wherever it can't say: then the architect's tick stays as it is)
        word, said = None, None
        if traced and card.get("measured"):
            try:
                word, said = traced(r.id, card["level"], card.get("stop_in") if card.get("stop") else None, card.get("exits"), ways_ok, card["measured"])
            except Exception:                          # never a tick made, or a crash, on something Step 07 can't follow
                word, said = None, None
        card["traced"] = word
        v = verdict(group=group, people=people, system=system, used_ft=used, doors=card["doors"], unoccupied=card["unoccupied"],
                    confirmed=word is True or card["confirmed"] and word is None and not said, mixed=mixed, use=r.use, review=review, area=r.area, problem=problem, setup_problem=setup_problem, unmeasured=unmeasured)
        lim = v.pop("limit")
        if said and v["k"] == "confirm":               # the ways don't lead to two exits, or the two steps disagree on a door: say so, never a pass
            v["why"] = said
        elif said and word is True and v["k"] == "pass":       # shown, not a silent pass: the limits above still decided
            card["note"] = (card["note"] + " " if card["note"] else "") + said
        if people is None and serves and own.get(r.id, (None,))[0] is not None and problem and v["k"] == "input" and "for this room" in v["why"]:
            v["why"] = problem                         # its own count is there: the one missing is a room's that leaves through it
        card.update(v)
        card["can_confirm"] = card["stop"] is not None and not card.pop("direct", False)
        card["limit"] = None if lim is None else {"most": lim.most, "feet": lim.best, "row": lim.row, "column": lim.column,
                                                 "words": f"{lim.most} people · " + ("not permitted" if lim.best is NP else f"{lim.best} ft")}
        if lim is None and group in rows():
            card["limit"] = {"most": rows()[group][1], "feet": None, "row": rows()[group][0], "column": None, "words": f"{rows()[group][1]} people"}
        cards.append(card)
    exit_measure.finish()
    left = len(mine) - len(listed)
    place = {r.id: i for i, r in enumerate(listed)}
    cards.sort(key=lambda c: place[c["room"]])         # shown in the order the rooms are listed, whatever order they were measured in
    counts = {k: sum(1 for c in cards if c["filter"] == k) for k in (FAIL, NEEDS, PASS, HANDED)}
    sprinkler = next((s for s in shown if s["key"] == "sprinkler_system"), None)
    asks = [{**a, "level": lid, "level_name": level_names.get(lid), "says": COURT_SAYS if a["id"] in held[2] else OWN_SAYS if a["own"] else None}
            for lid, f in floors.items() if lid in level_ids for a in f.asks]
    n = counts[HANDED]
    return {"sprinkler": sprinkler, "setup_problem": setup_problem, "rooms": cards, "counts": {**counts, "all": len(cards)},
            "more": more, "read": plans is not None, "ways": asks,
            "ways_ask": ("Which of these doors lead to an exit? Nothing is known beyond them, so none is taken as a way out until ticked. "
                         "A tick is for the door where it stands: move it and it is asked again." +
                         (" " + OWN_ASK if any(a["own"] for a in asks) else "")) if asks else None,
            "handed": f"{n} {'room is' if n == 1 else 'rooms are'} handed on to Step 09 and not checked here: not passes." if n else None,
            "left_out": f"Not listed here: {left} corridor, stair, elevator or shaft {'room' if left == 1 else 'rooms'} (the way out itself, or where nobody is)." if left else None,
            "not_read": "Walked round: walls, columns, casework, equipment, generic models, stairs, ramps, railings and floor openings of this "
                        "model. Not read: loose furniture, anything in a linked model, and walls too low to bound a room.",
            "reading": "A room over a limit needs two ways out (§1006.2.1). Gordium's reading, to confirm: the table's feet are also "
                       "the most a room's path to its first choice of two ways may be.",
            "code": [{"section": k, "quote": quote(k)} for k in ("202", "1006.2.1", "1006.2.1 exception 3")],
            "done": bool(cards) and not more and all(c["filter"] in (PASS, FAIL, HANDED) for c in cards)}


def write(read: dict, action: dict, answer: dict) -> tuple:
    """What a click in Step 06 writes: a room's point (value [x, y], or null for the farthest point again), its
    "unoccupied" tick, or its "each way leads to a different exit" tick (kept with the decision point it was made at).
    `answer`: the step's own answer for this read."""
    if action.get("key") == "way":
        door, value = action.get("door"), action.get("value")
        if not isinstance(value, bool) or not any(a["id"] == door for a in answer.get("ways") or []):
            raise ValueError("that door isn't one with nothing known beyond it: check again")
        all_ = picks((read.get("building") or {}).get(MARK))
        ask = next(a for a in answer["ways"] if a["id"] == door)
        said = _ways_said(all_.setdefault(WAYS, {}).get("out"))
        said.pop(door, None)
        if value:
            at = ask.get("at")
            if not (isinstance(at, (list, tuple)) and len(at) == 2 and all(isinstance(v, (int, float)) and math.isfinite(v) for v in at)):
                raise ValueError("where that door stands isn't read")
            said[door] = (float(at[0]), float(at[1]))
        all_[WAYS]["out"] = [f"{k}@{x:.2f}/{y:.2f}" for k, (x, y) in sorted(said.items())]
        from .actions import PROJECT
        return "This door leads to an exit", [(PROJECT, MARK, write_picks(all_))]
    card = next((c for c in answer["rooms"] if c["room"] == action.get("room")), None)
    if card is None:
        raise ValueError("that room isn't in the model any more: check again")
    key, value = action.get("key"), action.get("value")
    all_ = picks((read.get("building") or {}).get(MARK))
    mine = all_.setdefault(card["room"], {})
    if key == "point":
        if value is None:
            mine.pop("at", None), mine.pop("shape", None)
            undo = "Use the farthest point"
        else:
            geo = next((g for f in read.get("floors") or [] if f.get("level") == card["level"] for g in f.get("rooms") or [] if g.get("id") == card["room"]), None)
            shape = _shape(geo)[0] if geo else None
            ok = isinstance(value, (list, tuple)) and len(value) == 2 and all(isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v) for v in value)
            if shape is None or not ok or not _inside(shape[0], value):
                raise ValueError("that point isn't in the room: click inside it")
            mine["at"], mine["shape"] = (round(float(value[0]), 2), round(float(value[1]), 2)), fingerprint(shape[0])
            undo = "Set the room's point"
    elif key == "unoccupied" and isinstance(value, bool):
        if not card["mechanical"]:
            raise ValueError("only a mechanical room can be ticked unoccupied")
        mine["un"] = value
        undo = "Unoccupied mechanical room"
    elif key == "confirmed" and isinstance(value, bool):
        if value and not card.get("stop"):
            raise ValueError("there is no decision point to confirm yet")
        mine["ok"], mine["to"] = (tuple(card["stop"]), card.get("to")) if value else (None, None)
        undo = "Each way leads to a different exit"
    else:
        raise ValueError(f"{key}: {value} isn't an answer")
    from .actions import PROJECT
    return undo, [(PROJECT, MARK, write_picks(all_))]
