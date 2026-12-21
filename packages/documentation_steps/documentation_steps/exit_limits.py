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
import time
from dataclasses import dataclass
from functools import cache

from . import mixed_use, tables
from .finding import FAIL, NEEDS, PASS

MARK = "exit_limits"
NP = None                         # not permitted
CROSSED = ("corridor", "lobby")   # the rooms a way out runs through
BEYOND = ("stair",)               # a door from one of those into a stair is a way out
LEFT_OUT = ("corridor", "lobby", "stair", "elevator", "shaft")     # the way out itself, and where nobody is: no card
MECHANICAL = "mechanical"
BUDGET = 12.0                     # seconds of measuring in one check (the pane waits 30): the rest on the next check
NEAR = 1.0                        # ft: a tick holds while the decision point is within this of where it was made
WORDS = {"pass": "One way out works", "fail": "Needs two ways out", "exempt": "Not held to the path limit",
         "doors": "Two doors: see Step 09", "confirm": "Confirm the choice", "input": "Needs input", "person": "A person's check"}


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


def _occupant(r) -> dict:
    """Until Step 05 is stacked under this branch: the same entry from what the room already states (the load Step 02
    works out from its confirmed use and area, Table 1004.5; a range or an unknown load is no count; the approved group)."""
    return {"people": r.load[0] if r.load and r.load[0] is not None and r.load[0] == r.load[1] else None,
            "group": r.approved if r.approved and r.approved != "none" else None, "review": False, "scheduled": None,
            "scheduled_over": False}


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
            area=None, problem=None, setup_problem=None) -> dict:
    """The room's answer: `k` (pass, exempt, fail, doors, confirm, input, person), its words and why. `mixed`: whether
    the building holds more than one group (None: not known yet). `problem`: why no path was measured. Never a pass on
    a figure that isn't there."""
    def out(k, why, lim=None):
        return {"k": k, "title": WORDS[k], "why": why, "limit": lim,
                "filter": PASS if k in ("pass", "exempt") else FAIL if k == "fail" else NEEDS}
    def two(why, lim):
        """Over a limit: it needs two ways out; with two doors already, Step 09 says whether they will do."""
        return out("doors", why + " The room has two or more doors, so Step 09 checks they are far enough apart.", lim) \
            if doors >= 2 else out("fail", why, lim)
    if group is None:
        return out("input", "No occupancy group yet: approve one in Step 02.")
    if group not in rows():
        return out("input", f"Table 1006.2.1 has no row for {group}.")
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
    if system is None:
        return out("input", setup_problem or "The sprinkler system isn't answered: say it at the top of this step.")
    lim = limit(group, people, system)
    if lim.best is NP:
        return two(f"Not permitted: Group {group} may have one way out only in a building with a sprinkler system "
                   f"throughout (Table 1006.2.1, {name}: NP).", lim)
    big_plant = use is not None and use.id == MECHANICAL and (area is None or area > _t()["boiler_room_sf"])
    def passed(k, why):
        if lim.check and lim.worst is NP:
            return out("person", f"{lim.check}. Without it, one way out is not permitted for Group {group}.", lim)
        if review:
            return out("person", "Within the limits, but the room's people count stands on a person's check (Step 05): "
                                 "this can't pass until that count is settled.", lim)
        if big_plant:
            return out("person", f"Over {_t()['boiler_room_sf']} sq ft: a boiler, incinerator or furnace room this size may need "
                                 "two doorways whatever the table says (§1006.2.2.1), and a refrigeration machinery room "
                                 "over 1,000 sq ft does (§1006.2.2.2): a person's check.", lim)
        return out(k, why, lim)
    if problem:                 # a room with no door found or no path measured is never passed, held to the path or not
        return out("input", problem, lim)
    if used_ft is None:
        return out("input", "No path is measured yet.", lim)
    feet = _ft(used_ft)
    if unoccupied and use is not None and use.id == MECHANICAL:
        return passed("exempt", f"An unoccupied mechanical room (§1006.2.1, exception 3); its {_n(people)} {'is' if people == 1 else 'are'} within the {most}. "
                                f"Its {feet} ft path is shown, not checked.")
    if group == "R-3" and mixed is False:
        return passed("exempt", "The path limit applies to Group R-3 only in a mixed occupancy building (Table 1006.2.1 note e); "
                                f"its {_n(people)} {'is' if people == 1 else 'are'} within the {most}.")
    if used_ft > lim.best + 1e-9:
        if use is not None and use.id == "parking" and used_ft <= _t()["open_garage_ft"] + 1e-9:
            return out("input", f"The {feet} ft path is over the {lim.best} ft of Group {group}, but an open parking garage is allowed "
                                f"{_t()['open_garage_ft']} ft (Table 1006.2.1 note f): whether this is one isn't asked in this version.", lim)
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
        return out("confirm", "Within the limits. Tick that each way leads to a different exit.", lim)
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
        out[rid.strip()] = got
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
        if got is None or got[0] > (wall if isinstance(wall, (int, float)) and wall > 0 else 1.0) + 1.0:
            raise ValueError("it isn't in a wall of the room it is said to open from")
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
        thickness = float(wall)
        centre = (q[0] - normal[0] * inward * thickness / 2, q[1] - normal[1] * inward * thickness / 2)
    return {"centre": list(centre), "along": list(along), "clear_width": float(width), "wall_thickness": thickness}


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


def _fixed_in(shape, things) -> list:
    """The parts of the fixed things (counters, casework, fixed equipment) that stand in this room."""
    if not things:
        return []
    from shapely.geometry import Polygon
    room = Polygon(shape[0], shape[1])
    out = []
    for t in things:
        ring = _ring(t.get("outline"))
        if ring is None:
            continue
        piece = Polygon(ring)
        if not piece.is_valid:
            piece = piece.buffer(0)
        got = room.intersection(piece)
        for g in getattr(got, "geoms", [got]):
            if g.geom_type == "Polygon" and g.area > 0.05:
                out.append([tuple(c) for c in g.exterior.coords[:-1]])
    return out


class _Floor:
    """One level as the add-in read it, made ready for the route code: the corridors and lobbies with the doors
    between them and out of them (the same for every room), and each room's own doors."""

    def __init__(self, floor: dict, uses: dict, names: dict):
        if not all(isinstance(floor.get(k), list) for k in ("rooms", "doors", "fixed")):
            raise ValueError("its rooms, doors or fixed things are missing from the read")   # missing is never "none there"
        self.names = names
        self.geo = {g["id"]: g for g in floor.get("rooms") or [] if isinstance(g, dict) and g.get("id")}
        self.shapes, self.why = {}, {}
        for rid, g in self.geo.items():
            self.shapes[rid], self.why[rid] = _shape(g)
        self.doors = [d for d in floor.get("doors") or [] if isinstance(d, dict) and d.get("id")]
        self.things = [t for t in floor.get("fixed") or [] if isinstance(t, dict)]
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
        self.notes = []                                # doors of the corridors left out, and why
        self.rooms, self.net_doors, self.ways = [], [], {}
        for rid in sorted(self.crossed):
            self.rooms.append(_engine_room(rid, names.get(rid, "Corridor"), self.shapes[rid], _fixed_in(self.shapes[rid], self.things),
                                           uses[rid]))
        seen = set()
        for rid in sorted(self.crossed):
            for d, other in self.of.get(rid, []):
                if d["id"] in seen:
                    continue
                link = other in self.crossed
                away = other is None or uses.get(other) in BEYOND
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

    def _door(self, d) -> str:
        return (d.get("name") or "").strip() or "A door"

    def out(self, rid) -> bool:
        """Whether the room has a door of its own to a corridor or lobby, a stair, or no room (outside)."""
        return any(o is None or o in self.crossed or self.uses.get(o) in BEYOND for _, o in self.of.get(rid, []))

    def through(self, rid) -> set:
        """The rooms whose people leave through this one (1004.2.1): every room with no door of its own to a corridor,
        a stair or outside that is reached from this room's doors, straight or through others like it. A room that
        could leave through two rooms counts in both (the cautious side)."""
        got, todo = set(), [rid]
        while todo:
            for _, o in self.of.get(todo.pop(), []):
                if o and o != rid and o not in got and o not in self.crossed and self.uses.get(o) not in BEYOND and not self.out(o):
                    got.add(o)
                    todo.append(o)
        return got

    def only_through(self, rid) -> str | None:
        """The one room this room opens into, when every door it has leads there and nowhere else (and that room is
        no corridor): it is reached only through it."""
        others = {other for _, other in self.of.get(rid, [])}
        if len(others) == 1 and None not in others:
            (host,) = others
            if host not in self.crossed and self.uses.get(host) not in BEYOND and rid not in self.crossed:
                return host
        return None


def _hash(obj) -> str:
    return hashlib.sha1(json.dumps(obj, sort_keys=True, default=str).encode()).hexdigest()


_MEASURED: dict = {}             # a room's measurement by what it was measured from: the same plan gives the same answer
_ROUTES: dict = {}               # the route code's own objects, a few kept while a level's rooms are worked through
KEEP = 4000


def _routes(desc):
    from model_measurement.routes import decision_point
    key = _hash(desc)
    if key not in _ROUTES:
        if len(_ROUTES) >= 48:
            _ROUTES.clear()
        _ROUTES[key] = decision_point.story_routes(desc)
    return _ROUTES[key]


def _measure(room: dict, doors: list, floor: _Floor, point) -> dict:
    """The room's paths, in feet, from the route code: the farthest point's and, where one is set, the architect's.
    {"problem": why} when it gives none."""
    try:
        from model_measurement.routes import decision_point, remote
        from model_measurement.routes.stops import Stop
    except ImportError as x:
        return {"problem": f"Gordium's route code isn't installed here ({x}): no path is measured."}
    IN = 12.0
    try:
        alone = _routes(decision_point.room_alone(room, doors))
        far = remote.farthest(alone)
        whole = {d["id"]: _routes(decision_point.description([*floor.rooms, room], [d, *floor.net_doors], floor.passages)) for d in doors}

        def out_of(p):
            """From a point: the door nearest by the walk, and the path out of it."""
            walks = {d["id"]: alone.travel(p, [d["id"]]) for d in doors}
            nearest = min(walks, key=walks.get)
            return nearest, walks[nearest], decision_point.to_decision_point(whole[nearest], p)

        tails, ways = {}, []                           # each door's two ways: what the architect's tick is for
        for d in doors:                                # what each door adds beyond itself, the same from any point
            path = decision_point.to_decision_point(whole[d["id"]], far.at)
            if path.stop is None:
                return {"problem": "Only one way out is reached along the corridors from its door "
                                   f"({floor.ways.get(path.exits[0], 'a door') if path.exits else 'none'}): the first place with two ways to go "
                                   "isn't found."}
            tails[d["id"]] = max(0.0, path.length - alone.travel(far.at, [d["id"]]))
            ways.append([d["id"], *sorted(map(str, path.exits))])
        door, _, path = out_of(far.at)
        got = {"far_ft": float(far.figure + max(tails.values())) / IN, "far": _line(path, far.at, floor, ways), "mine": None, "mine_note": None}
        if point is not None:
            p = (point[0] * IN, point[1] * IN)
            try:
                _, _, mine = out_of(p)
                got["mine"] = {**_line(mine, p, floor, ways), "ft": float(mine.length) / IN}
            except Stop as s:
                got["mine_note"] = ("Your point is within 1 ft of a corner or of something fixed: the farthest point is used."
                                    if s.key == "inside_ring" else "Your point isn't on the room's floor: the farthest point is used."
                                    if s.key == "not_on_floor" else f"From your point: {s.reason}. The farthest point is used.")
        return got
    except Stop as s:
        return {"problem": f"Gordium couldn't measure it: {s.reason}."}
    except Exception as x:                             # the route code failing is a room not measured, never a pass
        return {"problem": f"Gordium couldn't measure it ({type(x).__name__}: {x})."}


def _line(path, start, floor: _Floor, ways) -> dict:
    ft = lambda p: [round(float(p[0]) / 12.0, 3), round(float(p[1]) / 12.0, 3)]
    names = [floor.ways.get(e, "a door") for e in path.exits]
    return {"from": ft(start), "line": [ft(p) for p in path.line], "stop": ft(path.stop) if path.stop else None,
            "ways": [[ft(p) for p in w] for w in path.ways], "to": _hash(sorted(ways))[:8],
            "at": "Where the ways part: one to " + " and one to ".join(names) if len(names) == 2 else None}


def _measured(room, doors, floor, point):
    key = _hash([floor.key, room, doors, point])
    if key not in _MEASURED:
        if len(_MEASURED) >= KEEP:
            _MEASURED.clear()
        _MEASURED[key] = _measure(room, doors, floor, point)
    return _MEASURED[key]


def _is_measured(room, doors, floor, point) -> bool:
    return _hash([floor.key, room, doors, point]) in _MEASURED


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


def check(read: dict, levels: list, rooms: list, budget: float = BUDGET, occupants: list | None = None) -> dict:
    """Step 06's answer: the sprinkler system, and one card for each room on the ticked floors."""
    b, shown = mixed_use.building(read)
    system = b.get("sprinkler_system")
    setup_problem = next((p for p in b.get("setup_problems") or [] if "sprinkler" in p.lower()), None)
    saved = picks((read.get("building") or {}).get(MARK))
    mixed = _building_mixed(read, rooms)
    plans = read.get("floors")
    names = {r.id: r.name for r in rooms}
    uses = {r.id: r.use.id for r in rooms if r.use}
    floors, broken = {}, {}
    for f in plans if isinstance(plans, list) else []:
        if isinstance(f, dict) and f.get("level"):
            try:
                floors[f["level"]] = _Floor(f, uses, names)
            except Exception as x:                     # a floor Gordium can't make sense of is never guessed at
                broken[f["level"]] = f"{type(x).__name__}: {x}"
    level_ids = [l["id"] for l in levels]
    level_names = {l["id"]: l["name"] for l in levels}
    mine = [r for r in rooms if r.raw["state"] == "placed" and r.raw.get("level") in level_ids]
    listed = [r for r in mine if not (r.use and r.use.id in LEFT_OUT)]
    counted = {o.get("room") or o.get("id"): o for o in occupants if isinstance(o, dict)} if occupants is not None else None
    own = {r.id: people_and_group(_occupant(r) if counted is None else counted.get(r.id)) for r in mine}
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
    for r in listed:
        people, group, review = own[r.id]
        f = floors.get(r.raw.get("level"))
        pick = saved.get(r.id, {})
        card = {"id": f"exit:{r.id}", "room": r.id, "name": r.name, "level": r.raw.get("level"), "level_name": level_names.get(r.raw.get("level")),
                "group": group, "people": people, "mechanical": bool(r.use and r.use.id == MECHANICAL), "unoccupied": False, "confirmed": False,
                "can_confirm": False, "doors": 0, "start": "far", "used_ft": None, "far_ft": None, "mine_ft": None, "stops_at": None,
                "stop": None, "to": None, "lines": [], "box": None, "note": None, "measuring": False}
        problem, used, serves = None, None, []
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
                    card["note"] = ("With the people of " + ", ".join(names.get(s, "a room") for s in serves) + ", reached only through it (§1004.2.1)"
                                    if people is not None else None)
                to_corridor = [(d, o) for d, o in mine_doors if o in f.crossed]
                host = f.only_through(r.id)
                if f.geo[r.id].get("open"):
                    problem = ("It is open to the next space with no wall or door between (a room separation line): which room the path "
                               "starts in isn't settled, so this version doesn't measure it.")
                elif not mine_doors:
                    problem = "No door found: Gordium reads a door from the rooms Revit says it opens from and to."
                elif host:
                    problem = f"It opens only through {names.get(host, 'another room')}: rooms reached through another room are Step 07's."
                elif serves and people is None:
                    problem = "A room reached only through this one has no people count yet (Step 05): their people leave through here (§1004.2.1)."
                elif not to_corridor:
                    beyond = sorted({names.get(o, "a room") if o else "no room (outside, or a space with no room placed)" for _, o in mine_doors})
                    problem = f"Its path reaches no corridor: its door opens to {', '.join(beyond)}. This version measures to a corridor."
                elif not f.ways:
                    problem = "No way out of the corridors is found on this floor (a door from a corridor to a stair, or to outside)." + \
                              (" Not read: " + "; ".join(f.notes[:3]) + "." if f.notes else "")
                else:
                    room = _engine_room(r.id, r.name, shape, _fixed_in(shape, f.things), None)
                    doors, bad = [], None
                    for d, o in to_corridor:
                        try:
                            doors.append({"id": d["id"], "name": f._door(d), "level": "L", "plan": _plan(d, [shape[0], f.shapes[o][0]]), "sides": [r.id, o]})
                        except ValueError as x:
                            bad = f"{f._door(d)}: {x}."
                    point = pick.get("at") if pick.get("shape") == fingerprint(shape[0]) and pick.get("at") and _inside(shape[0], pick["at"]) else None
                    if bad:
                        problem = f"A door of the room couldn't be read. {bad}"
                    elif not _is_measured(room, doors, f, point) and time.monotonic() - started > budget:
                        problem, more, card["measuring"] = "Not measured yet: Gordium is still working through the rooms.", True, True
                    else:
                        got = _measured(room, doors, f, point)
                        if got.get("problem"):
                            problem = got["problem"]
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
                            card["used_ft"], card["stops_at"], card["stop"] = used, decides["at"], decides["stop"]
                            ok = pick.get("ok")
                            card["to"] = decides["to"]         # the tick is for these two ways, at this place
                            card["confirmed"] = bool(ok and decides["stop"] and pick.get("to") == decides["to"]
                                                     and math.dist(ok, decides["stop"]) <= NEAR)
                            if len(doors) < len(mine_doors):
                                card["note"] = card["note"] or f"{len(mine_doors)} doors: measured out the {'door' if len(doors) == 1 else 'doors'} to the corridor."
                            if len(doors) > 1:
                                card["note"] = (card["note"] + " " if card["note"] else "") + \
                                    f"The path out of each of its {len(doors)} corridor doors was measured; the longest decides, and the tick is for all of them."
        except Exception as x:                         # never a crash, and never a pass, on a plan the code didn't expect
            problem, used = f"Gordium couldn't measure it ({type(x).__name__}: {x}).", None
            card.update(used_ft=None, far_ft=None, mine_ft=None, stop=None, to=None, stops_at=None, lines=[], confirmed=False, start="far")
        card["unoccupied"] = bool(card["mechanical"] and pick.get("un"))
        v = verdict(group=group, people=people, system=system, used_ft=used, doors=card["doors"], unoccupied=card["unoccupied"],
                    confirmed=card["confirmed"], mixed=mixed, use=r.use, review=review, area=r.area, problem=problem, setup_problem=setup_problem)
        lim = v.pop("limit")
        card.update(v)
        card["can_confirm"] = card["stop"] is not None
        card["limit"] = None if lim is None else {"most": lim.most, "feet": lim.best, "row": lim.row, "column": lim.column,
                                                 "words": f"{lim.most} people · " + ("not permitted" if lim.best is NP else f"{lim.best} ft")}
        if lim is None and group in rows():
            card["limit"] = {"most": rows()[group][1], "feet": None, "row": rows()[group][0], "column": None, "words": f"{rows()[group][1]} people"}
        cards.append(card)
    left = len(mine) - len(listed)
    counts = {k: sum(1 for c in cards if c["filter"] == k) for k in (FAIL, NEEDS, PASS)}
    sprinkler = next((s for s in shown if s["key"] == "sprinkler_system"), None)
    return {"sprinkler": sprinkler, "setup_problem": setup_problem, "rooms": cards, "counts": {**counts, "all": len(cards)},
            "more": more, "read": plans is not None,
            "left_out": f"Not listed here: {left} corridor, lobby, stair, elevator or shaft {'room' if left == 1 else 'rooms'} (the way out itself, or where nobody is)." if left else None,
            "reading": "A room over a limit needs two ways out (§1006.2.1). Gordium's reading, to confirm: the table's feet are also "
                       "the most a room's path to its first choice of two ways may be.",
            "code": [{"section": k, "quote": quote(k)} for k in ("202", "1006.2.1", "1006.2.1 exception 3")],
            "done": bool(cards) and not more and all(c["filter"] in (PASS, FAIL) for c in cards)}


def write(read: dict, action: dict, answer: dict) -> tuple:
    """What a click in Step 06 writes: a room's point (value [x, y], or null for the farthest point again), its
    "unoccupied" tick, or its "each way leads to a different exit" tick (kept with the decision point it was made at).
    `answer`: the step's own answer for this read."""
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
