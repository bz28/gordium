"""Step 07, Connect rooms (2025 BCNYS 1016.2 items 2, 4, 5 and 6, and 1016.2.1; rules/connect_rooms.yaml).

Every door of a ticked floor is one record with the two spaces it joins (the read's `connect`, read_format.md). From each
room every way to every exit is followed at once, through doors, corridors and other rooms, and each way is judged:

    ok    every door on it can be passed by the room's people and every space on it may be crossed
    ask   the same, but for a room on it the architect hasn't answered for (can it be locked, may a way out pass through it)
    hold  something else isn't known: a door's access, whether a door is an exit, a use, a case this version doesn't trace
    cut   a door or a space on it rules it out, whatever is answered later

A room connects only by an `ok` way to a door the architect confirmed as an exit. Nothing unanswered ever counts: taking
an answer away, or saying a door or a room can be locked, can only take ways away (tests/test_step7.py).

Step 07 stands apart from Gordium Setup and Gordium Check: it reads only the steps' own marks, and measures no lengths.
"""
import heapq
import math
from dataclasses import dataclass, field

from . import tables
from .finding import FAILS, FIX, MARK, PASS, PASSES, REVIEW, ask, item

STEP = 7
CONNECT = "connect"                  # the mark's name in a write (DocJob.cs: "Gordium: Connect rooms")
OK, ASK, HOLD, CUT = "ok", "ask", "hold", "cut"
OUTSIDE = "outside"
FROM, OPEN_TO, YES_NO = "from", "open:", ("Yes", "No")      # kept in a room's mark beside its two answers (read_format.md)
NOT_FROM, ON, TO = "not_from", "on", "to"                   # on: the element the answers were given for; to: what the exit door led to
AT, MOVED = "at", 1.0                                       # at: where the exit door stood when answered; ft it may stand from there (Step 06's own rule)
_FREE = {"door": (ON, TO, AT), "room": (ON, FROM, NOT_FROM)}


def place(at) -> str | None:
    return f"{at[0]:.2f}/{at[1]:.2f}" if at else None


def _placed(text) -> tuple | None:
    try:
        x, y = (float(n) for n in str(text).split("/"))
    except ValueError:
        return None
    return (x, y) if math.isfinite(x) and math.isfinite(y) else None
PUBLIC, STAFF, LOCKED = "Public", "Staff only", "Can be locked"
CONNECTS, CROSSES, NO_ROUTE, NEEDS = "Connects", "Answer for the room it crosses", "No permitted route", "Needs input"


def _t() -> dict:
    return tables._read("connect_rooms")


def quote(key: str) -> str:
    return _t()["quotes"][key]


def _is(use, kind: str) -> bool:
    return use is not None and use.id in _t()["uses"][kind]


# ---- what the architect said ------------------------------------------------------------------------------------------

def said(text, scope: str) -> dict:
    """The answers kept on a door or a room, read strictly: an answer that isn't one of the listed ones, or a question
    answered twice differently, is left out, so it is asked again and never taken for another."""
    known, out, twice, free = _t()["answers"][scope], {}, set(), {}
    for part in (text if isinstance(text, str) else "").split(";"):
        key, eq, value = part.partition("=")
        key, value = key.strip(), value.strip()
        if eq and key in _FREE[scope]:
            free.setdefault(key, []).append(value)
        elif eq and (key in known and value in known[key]["answers"] or scope == "room" and _open_key(key) and value in YES_NO) \
                and out.setdefault(key, value) != value:
            twice.add(key)
    out = {k: v for k, v in out.items() if k not in twice}
    for key, given in free.items():
        if len(given) != 1 or not given[0]:
            continue                    # written twice, or empty: not an answer
        if key in (FROM, NOT_FROM):
            out[key] = tuple(sorted({v.strip() for v in given[0].split(",") if v.strip()}))
        else:
            out[key] = given[0]
    if out.get("pass_through") != "Yes":
        out.pop(FROM, None)             # the rooms a "Yes" was given for: it counts for no other room
    return out


def kept(text, scope: str, id_: str) -> dict:
    """The answers a door or a room keeps, only while the mark says they were given for this very element: Revit copies a
    mark to every copy of a door or a room, and a copy was never asked about."""
    got = said(text, scope)
    return got if got.get(ON) == id_ else {}


def _open_key(key) -> bool:
    return isinstance(key, str) and key.startswith(OPEN_TO) and len(key) > len(OPEN_TO)


def write_said(answers: dict, scope: str) -> str:
    parts = [f"{k}={answers[k]}" for k in _t()["answers"][scope] if answers.get(k) is not None]
    if scope == "room":
        if answers.get("pass_through") == "Yes" and answers.get(FROM):
            parts.append(f"{FROM}=" + ",".join(sorted(set(answers[FROM]))))
        if answers.get(NOT_FROM):
            parts.append(f"{NOT_FROM}=" + ",".join(sorted(set(answers[NOT_FROM]))))
        parts += [f"{k}={answers[k]}" for k in sorted(answers) if _open_key(k) and answers[k] is not None]
    elif answers.get("exit") is not None and answers.get(TO):
        parts.append(f"{TO}={answers[TO]}")
        if answers.get(AT):
            parts.append(f"{AT}={answers[AT]}")
    if parts and answers.get(ON):
        parts.append(f"{ON}={answers[ON]}")
    return "; ".join(parts)


# ---- the floor as doors and spaces ------------------------------------------------------------------------------------

def _point(p):
    ok = isinstance(p, (list, tuple)) and len(p) == 2 and all(isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v) for v in p)
    return (float(p[0]), float(p[1])) if ok else None


@dataclass
class Space:
    """A placed room of the floor, as a way out meets it."""
    id: str
    name: str
    use: object                     # tables.Use, or None while Step 01 hasn't confirmed it
    group: str | None               # its occupancy group as it stands (Step 02; "none": it needs none), None while not settled
    at: tuple | None
    said: dict

    @property
    def staff(self) -> bool:
        return _is(self.use, "staff")


def _both(d) -> str:
    """A door named as Step 06 shows it (by its Mark), and as Step 07 numbers it."""
    if d.join:
        return d.label
    return (f"Door {d.mark.strip()}" if d.mark and d.mark.strip() else "A door") + f" (Door {d.n} in Step 07)"


@dataclass
class Door:
    """A door, or a place two rooms meet with no door (`join`), recorded once with the two spaces it joins."""
    id: str
    level: str
    sides: tuple                    # a room's id, or None where no room is
    at: tuple | None
    said: dict
    join: bool = False
    n: int = 0                      # its number on the floor, 1 up; a join has none
    mark: str | None = None
    leads: str | None = None        # set for a door that may be an exit: OUTSIDE, or the stair's room id
    broken: str | None = None       # why nothing is followed through it
    court: bool = False             # it opens into an enclosed space Step 01 was told is not a room (a courtyard, a walled patio)
    void: bool = False              # its no-room side is, or may be, an enclosed space with no Room: never "outside", never an exit
    holder: str | None = None       # a join: the room whose mark keeps whether the two rooms are open to each other
    key: str | None = None          # a join: that answer's key in the mark ("open:<the other room's id>")

    @property
    def label(self) -> str:
        return "Opening" if self.join else f"Door {self.n}" + (f" ({self.mark})" if self.mark else "")

    @property
    def exit(self):
        """Yes, No, or None while not confirmed; only a door that may be an exit has an answer, and only while it leads
        where it led when the answer was given."""
        if not self.leads or self.said.get(TO) != self.leads:
            return None
        was = _placed(self.said.get(AT)) if self.said.get(AT) is not None else None
        still = self.at is None and self.said.get(AT) is None or self.at is not None and was is not None and math.dist(self.at, was) <= MOVED
        return self.said.get("exit") if still else None        # a door moved to another wall is asked again

    @property
    def access(self):
        return self.said.get("access")

    def other(self, space: str):
        return self.sides[1] if self.sides[0] == space else self.sides[0]


@dataclass
class Floor:
    level: dict
    spaces: dict = field(default_factory=dict)          # by room id
    doors: list = field(default_factory=list)           # doors, then joins
    of: dict = field(default_factory=dict)              # a space's doors and joins
    far: dict = field(default_factory=dict)             # stairs placed on another level that a door of this floor opens into: their names

    def name(self, space) -> str:
        if space in (None, OUTSIDE):
            return "outside"
        return self.spaces[space].name if space in self.spaces else self.far.get(space, "a room that wasn't read")

    def open_stair(self, space: str) -> bool:
        """A stair every door into which the architect said is no exit: crossed like any room. While one is an exit, or
        not answered, nothing crosses it."""
        return all(d.exit == "No" for d in self.of.get(space, []) if d.leads == space)


def _group(r) -> str | None:
    """The room's group as it stands: the one the architect approved, unless Step 02 works out that the code doesn't allow
    it; else the one group the code gives; None while it isn't settled."""
    o = r.decision.outcome if getattr(r, "decision", None) else None
    if r.approved:
        return r.approved if o is None or r.approved in o.groups else None
    return o.groups[0] if o is not None and len(o.groups) == 1 and o.settled else None


def floors(read: dict, levels: list[dict], rooms: list) -> dict | None:
    """Each ticked level's doors and spaces; None when the read has no doors (an add-in from before Step 07)."""
    got = read.get(CONNECT)
    if not isinstance(got, dict) or any(not isinstance(got.get(k), list) for k in ("doors", "joins", "rooms")):
        return None                     # no doors read, or a read that isn't in its format: the page stops, nothing is traced
    points = {r.get("id"): r for r in got.get("rooms") or [] if isinstance(r, dict)}
    every = {r.id: r for r in rooms}
    into, untold, courts = _no_room(read)
    out = {}
    for lv in levels:
        f = Floor(lv)
        for r in rooms:
            if r.raw.get("level") == lv["id"] and r.raw["state"] == "placed":
                mine = points.get(r.id) or {}
                f.spaces[r.id] = Space(r.id, r.name, r.use, _group(r), _point(mine.get("at")), kept(mine.get(CONNECT), "room", r.id))
        seen = set()
        for join, listed in ((False, got.get("doors")), (True, got.get("joins"))):
            for d in listed or []:
                if not isinstance(d, dict) or d.get("level") != lv["id"] or not isinstance(d.get("id"), str) or d["id"] in seen:
                    continue
                seen.add(d["id"])
                sides = d.get("sides") if isinstance(d.get("sides"), list) and len(d["sides"]) == 2 else [None, None]
                sides = tuple(s if isinstance(s, str) and s else None for s in sides)
                mark = d.get("mark").strip() if isinstance(d.get("mark"), str) and d.get("mark").strip() else None
                f.doors.append(Door(d["id"], lv["id"], sides, _point(d.get("at")), {} if join else kept(d.get(CONNECT), "door", d["id"]), join, mark=mark))
        doors = sorted((d for d in f.doors if not d.join), key=lambda d: (d.at or (math.inf, math.inf), d.id))
        for n, d in enumerate(doors, 1):
            d.n = n
        f.doors.sort(key=lambda d: (d.join, d.n))           # the doors in their order on the floor, then the joins
        for d in f.doors:
            a, b = d.sides
            unread = [s for s in d.sides if s is not None and s not in f.spaces]
            far = every.get(unread[0]) if len(unread) == 1 and not d.join and d.other(unread[0]) in f.spaces else None
            if far is not None and far.raw.get("state") == "placed" and _is(far.use, "stair"):
                # a stair placed on another level that runs up past this one: the door may be an exit, as into any stair
                d.leads, f.far[far.id] = far.id, far.name
                f.of.setdefault(d.other(far.id), []).append(d)
                continue
            if unread:
                d.broken = "a room on one side of it wasn't read (it is on another floor, or not placed)"
            elif a is None and b is None:
                d.broken = "no room is on either side of it"
            elif a == b:
                d.broken = "the same room is on both sides of it"
            elif d.join and None in d.sides:
                d.broken = "a room is on one side of it only"
            if d.broken:
                continue
            for s in d.sides:
                if s is not None:
                    f.of.setdefault(s, []).append(d)
            if d.join:
                d.holder, other = sorted(d.sides)
                d.key = OPEN_TO + other
                d.said = {"open": f.spaces[d.holder].said.get(d.key)}
                continue
            stairs = [s for s in d.sides if s is not None and _is(f.spaces[s].use, "stair")]
            if None in d.sides and (d.id in into or untold is True or lv["id"] in untold):
                # no Room beyond it, and what is beyond is (or may be) a walled-in space, not the outside: it is never
                # offered as an exit, and whatever was answered on it doesn't count, until a Room is placed there
                d.void, d.broken = True, VOID if d.id in into else VOID_UNTOLD
                for s in d.sides:
                    if s is not None:
                        f.of[s].remove(d)
            elif None in d.sides:
                d.leads, d.court = OUTSIDE, d.id in courts
            elif len(stairs) == 1:
                d.leads = stairs[0]
        out[lv["id"]] = f
    return out


VOID = "it opens into an enclosed space with no Room: place a Room there"
VOID_UNTOLD = ("it has no Room beyond, and this floor has an enclosed space with no Room that Gordium couldn't tell its doors for: "
               "place a Room there, or check again")


def _no_room(read: dict) -> tuple:
    """The doors that open into an enclosed area with no Room (the read's `empty_areas[].doors`), and the levels where
    that can't be told: an area listed without its doors. True in place of the levels when the areas weren't read at all."""
    areas = read.get("empty_areas")
    if not isinstance(areas, list):
        return set(), True, set()
    # a space the architect said in Step 01 is "Not a room" (a courtyard, a walled patio) isn't waiting for a Room: a door
    # onto it is asked as any door with no Room beyond, an exit only on the architect's word that it leads outside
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
            continue                    # no doors told for it, and none to hold for it
        elif isinstance(a, dict) and isinstance(a.get("level"), str):
            untold.add(a["level"])
        else:
            return into, True, courts
    return into, untold, courts - into  # a door that also opens into a space still waiting for a Room is held


# ---- judging a door and a space, for the room the way out starts in ----------------------------------------------------

@dataclass(frozen=True)
class Said:
    """How a door or a space counts on a way out: its state, why in words, the code it stands on, and what to answer."""
    state: str
    why: str = ""
    cite: str = "1016.2"
    key: str | None = None          # the task that settles it (one answer settles it for every room that waits on it)
    kind: str = MARK
    room: str | None = None         # the room whose two answers decided it, or would
    elements: tuple = ()


GOOD = Said(OK)


def judge_door(f: Floor, o: Space, d: Door) -> Said:
    if d.join:
        # a room separation line both rooms share: Revit can't tell that no wall stands along it, so the architect says
        a, b = (f.name(s) for s in d.sides)
        if d.said.get("open") == "Yes":
            return GOOD
        if d.said.get("open") == "No":
            return Said(CUT, f"{a} and {b} aren't open to each other", elements=(d.holder,))
        return Said(HOLD, f"whether {a} and {b} are open to each other, with no wall between them, isn't answered yet", key="connect:opening", elements=(d.holder,))
    if d.access is None:
        return Said(HOLD, f"who can pass {d.label} isn't answered yet", key="connect:access", elements=(d.id,))
    if d.access == LOCKED:
        return Said(CUT, f"{d.label} can be locked", "1010.2", elements=(d.id,))
    if d.access == STAFF and not o.staff:
        return Said(CUT, f"{d.label} is staff only, and the public use {o.name} (Gordium's reading)", elements=(d.id,))
    return GOOD


def judge_space(f: Floor, o: Space, x: Space) -> Said:
    """Whether a way out from `o` may cross `x` (never asked of the room it starts in, nor of the exit it ends at)."""
    e = (x.id,)
    if x.use is None:
        return Said(HOLD, f"{x.name}'s use isn't confirmed yet (step 01)", key=f"use:{x.id}", elements=e)
    if _is(x.use, "corridor"):
        # a corridor inside one tenant's space or one dwelling is that tenant's (1016.2.1): only one every room on it shares is crossed freely
        if x.said.get("shared") == "Yes":
            return GOOD
        if x.said.get("shared") != "No":
            return Said(HOLD, f"whether {x.name} is shared by every room that opens onto it isn't answered yet", "1016.2.1", key="connect:corridor", elements=e)
    if _is(x.use, "elevator"):
        return Said(CUT, f"it crosses {x.name}, an elevator", "1003.7", elements=e)
    if _is(x.use, "not_traced"):
        return Said(HOLD, f"it crosses {x.name}: a way out through a shaft or void isn't followed in this version", key=f"connect:by_hand:{x.id}", elements=e)
    if _is(x.use, "stair") and not f.open_stair(x.id):
        return Said(HOLD, f"it crosses {x.name}: say of every door into this stair whether it is an exit", key=f"connect:stair:{x.id}", elements=e)
    home, part = _is(o.use, "home"), _is(o.use, "unit_part")
    if home and _is(x.use, "sleeping_or_bath"):
        return Said(CUT, f"from {o.name} it leads through {x.name}, a sleeping area, toilet room or bathroom", "1016.2 item 5", elements=e)
    if (_is(x.use, "sleeping_or_bath") or _is(x.use, "may_sleep")) and (home or part or _is(o.use, "may_sleep")):
        # item 5 has no exception, and an answer never overrides it: whether the room is part of a dwelling unit, or either
        # of the two a sleeping area (a patient room, a resident's bedroom, a cell), isn't known from its use
        return Said(HOLD, f"it leads through {x.name}, which is or may be a sleeping area, toilet room or bathroom: not allowed from a dwelling unit or a "
                          f"sleeping area, and this version can't tell whether {o.name} is one", "1016.2 item 5", key=f"connect:by_hand:{x.id}", elements=e)
    if _is(x.use, "kitchen"):
        if home:
            return Said(HOLD, f"it crosses {x.name}, a kitchen: allowed only inside the same dwelling or sleeping unit, which this version can't tell",
                        "1016.2 item 6 exception 1", key=f"connect:by_hand:{x.id}", elements=e)
        return Said(CUT, f"it crosses {x.name}, a kitchen", "1016.2 item 6", elements=e)
    if _is(x.use, "storage"):
        if "M" in (o.group, x.group) or None in (o.group, x.group):
            return Said(HOLD, f"it crosses {x.name}, a storage room: a Group M stockroom may be crossed on four conditions, which this version doesn't check",
                        "1016.2 item 6 exception 2", key=f"connect:by_hand:{x.id}", elements=e)
        return Said(CUT, f"it crosses {x.name}, a storage room", "1016.2 item 6", elements=e)
    if _is(x.use, "closet"):
        return Said(CUT, f"it crosses {x.name}, a closet", "1016.2 item 6", elements=e)
    if _is(x.use, "similar"):
        if _is(x.use, "similar_reading"):
            return Said(HOLD, f"it crosses {x.name}: Gordium reads a locker or cloak room, and library stacks, as spaces that may be \"used for similar "
                              "purposes\" to a storage room or closet (Gordium's reading, not the code's words), so whether a way out may cross this one is a person's call",
                        "1016.2 item 6", key=f"connect:by_hand:{x.id}", elements=e)
        return Said(HOLD, f"it crosses {x.name}: whether that is a space \"used for similar purposes\" to a kitchen, storage room or closet is a person's call",
                    "1016.2 item 6", key=f"connect:by_hand:{x.id}", elements=e)
    if _is(x.use, "unit") and not part:
        return Said(CUT, f"it crosses {x.name}, a dwelling or sleeping unit", "1016.2.1", elements=e)
    if _is(x.use, "unit_room") and not (home or part):
        # a room of a dwelling (its living room may be its kitchen, item 6): only the same unit's rooms may cross it
        return Said(HOLD, f"it crosses {x.name}, a room of a dwelling unit: only rooms of the same unit may, and this version can't tell that {o.name} is one",
                    "1016.2.1", key=f"connect:by_hand:{x.id}", elements=e)
    grouped = (o,) if _is(x.use, "corridor") else (o, x)       # a corridor has no group of its own: it takes that of the rooms it serves
    for s in grouped:
        if s.group is None:         # it may be Group H, which item 2 doesn't cover
            return Said(HOLD, f"{s.name}'s occupancy group isn't settled yet (step 02)", "1016.2 item 2", key=f"group:{s.id}", elements=(s.id,))
    if any(s.group.startswith("H-") for s in grouped):
        return Said(HOLD, f"it crosses {x.name}: Group H rooms follow 1016.2 item 3, which this version doesn't trace", "1016.2 item 3",
                    key=f"connect:by_hand:{x.id}", elements=e)
    if x.said.get("lockable") == "Yes":
        return Said(CUT, f"{x.name} can be locked", "1016.2 item 4", room=x.id, elements=e)
    if x.said.get("pass_through") == "No" or o.id in x.said.get(NOT_FROM, ()):
        return Said(CUT, f"a way out may not pass through {x.name}", "1016.2 item 2", room=x.id, elements=e)
    if x.said.get("lockable") is None or x.said.get("pass_through") is None or o.id not in x.said.get(FROM, ()):
        # item 2 and 1016.2.1 turn on the two rooms together, so a "Yes" counts only for the rooms it was given for
        return Said(ASK, f"nobody has answered for {x.name} yet", "1016.2 item 2", key=f"connect:room:{x.id}", room=x.id, elements=e)
    return Said(OK, room=x.id)


# ---- tracing ----------------------------------------------------------------------------------------------------------

_COST = {OK: (0, 0, 0, 1), ASK: (0, 0, 1, 1), HOLD: (0, 1, 0, 1), CUT: (1, 0, 0, 1)}
_NONE = (0, 0, 0, 0)


def _add(a: tuple, *more) -> tuple:
    for b in more:
        a = tuple(x + y for x, y in zip(a, b))
    return a


def _state(cost: tuple) -> str:
    return CUT if cost[0] else HOLD if cost[1] else ASK if cost[2] else OK


@dataclass
class Way:
    """The best way from a room to one exit door: fewest things that rule it out, then fewest things not known, then
    fewest doors."""
    exit: Door
    cost: tuple
    steps: list                     # (door, the space it leads into; None past the exit door), from the room outwards
    said: list                      # what was said of each door and space on it that isn't plainly fine, in order

    @property
    def state(self) -> str:
        return _state(self.cost)


def _search(f: Floor, o: Space, start: str, cost0: tuple = _NONE, banned=frozenset()):
    """Every space reached from `start`, and every exit door, each at its least cost (how many things on the way there
    rule it out, aren't known, are asked; then how many doors). Doors and spaces that rule a way out are still followed,
    at a cost, so that a room with no permitted way can be told why."""
    dist, prev, exits = {start: cost0}, {}, {}
    heap = [(cost0, start)]
    while heap:
        cost, s = heapq.heappop(heap)
        if cost > dist[s]:
            continue
        for d in f.of.get(s, []):
            through = _add(cost, _COST[judge_door(f, o, d).state])
            if d.leads and d.leads != s and d.exit != "No":
                # an exit, or a door that may be one: the way ends here, counted only once the architect confirms it
                arrive = through if d.exit == "Yes" else _add(through, (0, 1, 0, 0))
                if d.id not in exits or (arrive, s) < exits[d.id]:
                    exits[d.id] = (arrive, s)
                continue
            t = d.other(s)
            if t is None or t in banned or t not in f.spaces:       # a door the architect said is no exit, to the outside or a stair of another level, leads nowhere
                continue
            into = _add(through, (0, 0, 0, 0) if t == o.id else _COST[judge_space(f, o, f.spaces[t]).state][:3] + (0,))
            if t not in dist or into < dist[t]:
                dist[t], prev[t] = into, (s, d)
                heapq.heappush(heap, (into, t))
    return dist, prev, exits


def _steps(prev: dict, start: str, end: str) -> list:
    steps = []
    while end != start:
        s, d = prev[end]
        steps.append((d, end))
        end = s
    return steps[::-1]


def ways(f: Floor, o: Space) -> list[Way]:
    """The best way from the room to each exit door it can reach at all, the doors in their order on the floor."""
    dist, prev, exits = _search(f, o, o.id)
    out = []
    for d in (d for d in f.doors if d.id in exits):
        cost, last = exits[d.id]
        steps = _steps(prev, o.id, last) + [(d, None)]
        notes = []
        for door, into in steps:
            notes.append(judge_door(f, o, door))
            if into is None and door.exit != "Yes":
                notes.append(Said(HOLD, f"{door.label} isn't confirmed as an exit yet", key=f"connect:exit:{door.id}", elements=(door.id,)))
            if into is not None:
                notes.append(judge_space(f, o, f.spaces[into]))
        out.append(Way(d, cost, steps, [n for n in notes if n.state != OK]))
    return out


def reached(f: Floor, o: Space) -> list[Door]:
    """The exit doors the room reaches by a way that counts."""
    return [w.exit for w in ways(f, o) if w.state == OK]


def _distinct(sets: list) -> bool:
    """Whether one exit can be taken from each set, no exit twice."""
    def pick(i, used):
        return i == len(sets) or any(pick(i + 1, used | {e}) for e in sorted(sets[i] - used))
    return pick(0, frozenset())


def different_exits(f: Floor, room: str, space: str, leave: list[list[str]], banned=frozenset(), start=None, ends=None) -> bool | None:
    """THE SEAM FOR STEP 06. Step 06 stops a room's path at its first decision point and asks the architect to tick that
    each way there leads to a different exit. Once the routes are traced this answers it, so Step 06's tick can be made
    (True) or cleared (False) by Gordium; None while an unanswered door or room on those ways leaves it open (the tick
    stays the architect's, and is never made).

    `room`: the room the path starts in. `space`: the space the decision point is in (the room itself, or a corridor).
    `leave`: for each way at the point, the ids of the doors or joins of `space` that way goes on through (a door that is
    an exit counts as that exit). True only when each way reaches, by ways that count for this room and without coming
    back through `space`, an exit the other ways don't need: one different exit for each way."""
    if len(leave) < 2 or room not in f.spaces or space not in f.spaces:
        raise ValueError("a decision point has a room, a space and two ways or more")
    if any(d not in {x.id for x in f.of.get(space, [])} for way in leave for d in way) or not all(leave):
        raise ValueError("a way at a decision point goes on through doors of that space")
    o = f.spaces[room]
    if start is None:               # `start`: what the way from the room to the point costs, when the caller has judged that very way
        to_space, _, _ = _search(f, o, o.id)
        if space not in to_space:
            return False
        start = to_space[space]
    sure, may, through_ = [], [], []
    for n, way in enumerate(leave):
        got, crossed = {}, set()
        for d in (d for d in f.of.get(space, []) if d.id in way):
            through = _add(start, _COST[judge_door(f, o, d).state])
            if d.leads and d.leads != space and d.exit != "No":
                found = {d.id: (through if d.exit == "Yes" else _add(through, (0, 1, 0, 0)), space)}
            else:
                t = d.other(space)
                if t is None or t in banned:        # `banned`: spaces no way on may go through
                    continue
                into = through if t == o.id else _add(through, _COST[judge_space(f, o, f.spaces[t]).state][:3] + (0,))
                reach, _, found = _search(f, o, t, into, frozenset({space}) | banned)
                crossed |= {s for s, c in reach.items() if _state(c) != CUT}
            for e, (cost, _) in found.items():
                if e not in got or cost < got[e]:
                    got[e] = cost
        if ends is not None:        # `ends`: the exit doors each way was found to end at; another exit it could reach is not that way's
            got = {e: c for e, c in got.items() if e in ends[n]}
        # an exit is what the door leads to: two doors into one stair are one exit. Two doors straight to the outside may
        # be one way out or two (how far apart they are isn't looked at here), so they never make the tick
        led = {d.id: d.leads for d in f.doors}
        sure.append({led[e] for e, c in got.items() if _state(c) == OK})
        may.append({e if led[e] == OUTSIDE else led[e] for e, c in got.items() if _state(c) != CUT})
        through_.append(crossed)
    if not _distinct(may):
        return False
    # two ways that meet again past the point may share their last door: then the real decision point is further on, which
    # this doesn't work out, so the tick is never made
    apart = all(not (a & b) for i, a in enumerate(through_) for b in through_[i + 1:])
    return True if apart and _distinct(sure) else None


def tick(f: Floor | None, room: str, space: str | None, ways, ticked=(), measured: dict | None = None) -> tuple:
    """Step 07's word on Step 06's tick "each way leads to a different exit", for the very way Step 06 measured.

    `measured`: the doors of the room its line goes out through (`doors`), the rooms it runs on through and their doors
    for a room reached only through others (`via`, `via_doors`), and the spaces Step 06 walks a way on through (`walk`:
    its corridors). `space`: the space the decision point is in; `ways`: the two ways out the ways end at
    ("stair:<room id>", or a door's id); `ticked`: the doors Step 06 has ticked as leading to an exit.

    (False, words): a door or room on the measured line is ruled out for this room's people (it can be locked, is staff
    only, may not be crossed), naming it; or the ways on don't lead to two exits that count: no tick stands.
    (True, words): every door and room on the measured line counts, and each way on from the point reaches a different
    exit through the spaces Step 06 walks, never back through the room or the point's space.
    (None, words): a door ticked in Step 06 is "not an exit" here, to be settled.
    (None, None): it can't say (anything unanswered, a line whose doors it can't tell), and the architect's tick stays."""
    try:
        if f is None or room not in f.spaces or not isinstance(measured, dict):
            return None, None
        if f.spaces[room].use is None or any(_is(f.spaces[room].use, k) for k in ("corridor", "stair", "elevator", "not_traced")):
            return None, None                   # a room Step 07 has no row for: it has no word on it
        o, by_id = f.spaces[room], {d.id: d for d in f.doors if not d.join}
        doors, via = [*measured.get("doors", []), *measured.get("via_doors", [])], list(measured.get("via", []))
        # a door Step 06 measured to, or has ticked as leading to an exit, that opens into a walled-in space with no Room:
        # nothing beyond it is known, so no tick passes it
        ended = [w.split(":", 1)[1] if isinstance(w, str) and w.startswith("stair:") else w for w in (ways if isinstance(ways, list) else [])]
        for d in (by_id[d] for d in [*doors, *ended] if isinstance(d, str) and d in by_id):
            if d.void:
                return False, f"{d.label}: {d.broken}. Until then a tick here can't pass it (see Step 07)."
        if not measured.get("doors") or any(d not in by_id or by_id[d].broken for d in doors) or any(v not in f.spaces for v in via) \
                or any(room not in by_id[d].sides for d in measured["doors"]) or any(not set(via) & set(by_id[d].sides) for d in measured.get("via_doors", [])):
            return None, None                   # which doors the line used can't be told
        unknown = False
        # everything on the way that Step 07's own row for this room would judge: the doors, the rooms it runs on through,
        # and the space the decision point is in (a corridor not said to be shared is no way out yet)
        on_the_way = [*via, *([space] if space is not None and space != room and space not in via else [])]
        if any(s not in f.spaces for s in on_the_way):
            return None, None
        for said_ in [judge_door(f, o, by_id[d]) for d in doors] + [judge_space(f, o, f.spaces[s]) for s in on_the_way]:
            if said_.state == CUT:
                return False, f"Step 06 measured the way out through a door or room that Step 07 rules out: {said_.why}. See Step 07; a tick here can't pass it."
            unknown = unknown or said_.state != OK
        # a door on the measured line that Step 06 has ticked as leading to an exit and Step 07 answers "not an exit"
        # (a room's own outside door has no two ways to be looked at below)
        for d in (by_id[d] for d in doors):
            if d.leads and d.id in ticked and d.exit == "No":
                return None, (f"{_both(d)} is ticked in this step as leading to an exit, but in Step 07 it is answered \"not an exit\": "
                              "settle which it is before this can pass.")
        ends = []
        for w in ways if isinstance(ways, list) and space is not None else []:
            stair = w[len("stair:"):] if w.startswith("stair:") else None
            found = [d for d in by_id.values() if not d.broken and (d.leads == stair if stair else d.id == w and d.leads)]
            if not found:
                return None, None
            said_no = [d for d in found if d.id in ticked and d.exit == "No"]
            if said_no:
                return None, (f"{_both(said_no[0])} is ticked in this step as leading to an exit, but in Step 07 it is answered \"not an exit\": "
                              "settle which it is before this choice can be confirmed.")
            ends.append({d.id for d in found})
        reached = {room, *via, *(s for d in doors for s in by_id[d].sides if s is not None)}
        if unknown or len(ends) != 2 or len(set(ways)) != 2 or space not in f.spaces or space not in reached:
            return None, None
        # a way on is Step 06's: through the spaces it walks only, never back through the room, the rooms it came through or the point's space
        walk = set(measured.get("walk") or [])
        if space != room and space not in walk:
            return None, None                   # a point in a space Step 06 doesn't walk: not its line
        banned = frozenset(s for s in f.spaces if s not in walk or s == room or s in via) - {space}
        leave = []
        for mine in ends:
            on = []
            for d in f.of.get(space, []):
                if d.leads and d.leads != space:
                    if d.id in mine:
                        on.append(d.id)
                    continue
                t = d.other(space)
                if t in f.spaces and t not in banned and mine & set(_search(f, o, t, _NONE, frozenset({space}) | banned)[2]):
                    on.append(d.id)
            if not on:
                return None, None
            leave.append(on)
        got = different_exits(f, room, space, leave, banned, _NONE, ends)
    except Exception:
        return None, None
    if got is True:
        return True, "Gordium traced both ways in Step 07: they lead to two different exits."
    if got is False:
        return False, ("Step 07 traced the two ways at this choice: they don't lead to two different exits that count (the same exit, or one "
                       "that is locked, not an exit, or not reached). See Step 07; a tick here can't pass it.")
    return None, None


# ---- the answer -------------------------------------------------------------------------------------------------------

def _names(words: list[str]) -> str:
    if len(words) > 4:
        words = [*words[:3], f"{len(words) - 3} more"]
    return words[0] if len(words) == 1 else ", ".join(words[:-1]) + " and " + words[-1]


def _exit_name(f: Floor, d: Door) -> str:
    return f"{d.label} to " + ("the outside" if d.leads == OUTSIDE else f.name(d.leads))


def _door_view(f: Floor, d: Door) -> dict:
    joins = " – ".join(f.name(s) for s in d.sides)
    out = {"id": d.id, "n": d.n, "label": d.label, "joins": joins, "level": d.level, "at": list(d.at) if d.at else None,
           "access": d.access, "broken": d.broken, "exit": None}
    if d.leads:
        # no Room on a side isn't proof of the outside (a space with no room has none either): the architect says
        out["exit"] = {"value": d.exit, "leads": d.leads, "to": "Opens into an enclosed space marked \"Not a room\" in Step 01: an exit only if that space is outdoors and leads away from the building" if d.court
                       else "No room on its far side: an exit only if it leads outside" if d.leads == OUTSIDE else f"Opens into {f.name(d.leads)}"}
    return out


def _points(o: Space, w: Way) -> list:
    return [list(p) for p in [o.at, *(d.at for d, _ in w.steps)] if p is not None]


def _cite(key: str) -> tuple:
    return key.split()[0], quote(key)


def _room(f: Floor, o: Space) -> dict:
    lv = f.level
    more = {"room": o.id, "level": [lv["id"]], "elements": [o.id], "used_by": "Staff" if o.staff else "The public"}

    def needs(reason, key, headline, kind=MARK, elements=(), cite="1016.2", **also):
        section, words = _cite(cite)
        return item(f"connect:{o.id}", STEP, "connect_rooms", o.name, REVIEW, section, words, reason=reason, verdict=also.pop("verdict", NEEDS),
                    asks=[ask(kind, key, headline, elements or [o.id])], **more, **also)

    if o.use is None:
        return needs("Its use isn't confirmed yet (step 01).", f"use:{o.id}", "Confirm its use in step 01", ways=[], doors=[], crossed=[], reaches=[])
    found = ways(f, o)
    doors, crossed = {}, {}
    for w in found:
        for d, into in w.steps:
            if not d.join:
                doors.setdefault(d.id, _door_view(f, d))
            if into is not None:
                x = f.spaces[into]
                s = judge_space(f, o, x)
                passes = "No" if x.said.get("pass_through") == "No" or o.id in x.said.get(NOT_FROM, ()) else "Yes" if o.id in x.said.get(FROM, ()) else None
                same = "they are rooms of the same dwelling or sleeping unit" if _is(x.use, "unit") or _is(x.use, "unit_room") else "the same tenant's, and one serves the other"
                crossed.setdefault(x.id, {"room": x.id, "name": x.name, "corridor": _is(x.use, "corridor") and s.room is None, "asked": s.room is not None,
                                          "lockable": x.said.get("lockable"), "pass_through": passes, "for": [o.id],
                                          "ask_pass": f"A way out from {o.name} may pass through {x.name} ({same})",
                                          "state": s.state, "why": s.why or None})
    shown = [{"exit": w.exit.id, "label": _exit_name(f, w.exit), "state": w.state, "points": _points(o, w),
              "stops": [list(p) for n in w.said if n.state == CUT for p in [_at(f, n)] if p]} for w in found]
    more.update(ways=shown, doors=list(doors), crossed=list(crossed.values()))      # the doors by id: each is listed once, in its level's `marks`
    good = [w for w in found if w.state == OK]
    if good:
        names = _names([_exit_name(f, w.exit) for w in good])
        exits = {w.exit.id if w.exit.leads == OUTSIDE else w.exit.leads for w in good}     # two doors into one stair are one exit
        reason = f"Reaches {names}." if len(exits) > 1 else f"Reaches {names} only. Step 09 checks how many exits are needed."
        return item(f"connect:{o.id}", STEP, "connect_rooms", o.name, PASSES, *_cite("1016.2"), reason=reason, verdict=CONNECTS,
                    reaches=[_exit_name(f, w.exit) for w in good], **more)
    more["reaches"] = []
    asking = [w for w in found if w.state == ASK]
    if asking:
        rooms = list(dict.fromkeys(n.room for n in min(asking, key=lambda w: w.cost).said if n.state == ASK))     # the shortest way's, not every way's
        names = _names([f.spaces[r].name for r in rooms])
        return needs(f"Its way out crosses {names}: say {'of each ' if len(rooms) > 1 else ''}whether it can be locked, and whether a way out may pass through it.",
                     f"connect:room:{rooms[0]}", f"Answer for {names}", elements=rooms, cite="1016.2 item 2", verdict=CROSSES)
    holding = [w for w in found if w.state == HOLD]
    if holding:
        first = min(holding, key=lambda w: w.cost)
        n = next(n for n in first.said if n.state == HOLD)
        headline = {"connect:access": "Say who can pass each door", "connect:opening": "Say which rooms are open to each other",
                    "connect:corridor": "Say which corridors every room on them shares"}.get(n.key, n.why[0].upper() + n.why[1:])
        return needs(f"Its way out can't be counted yet: {n.why}.", n.key, headline, elements=n.elements, cite=n.cite)
    unjudged = _unjudged(f, o, needs)
    if unjudged:                    # never a fail while a way this version can't follow is still open
        return unjudged
    if found:
        first = min(found, key=lambda w: w.cost)
        n = next(n for n in first.said if n.state == CUT)
        section, words = _cite(n.cite)
        return item(f"connect:{o.id}", STEP, "connect_rooms", o.name, FAILS, section, words, reason=f"Its way out doesn't count: {n.why}.",
                    verdict=NO_ROUTE, **more)
    return _no_way(f, o, needs)


def _at(f: Floor, n: Said):
    """Where on the plan a thing that rules a way out is: the door, or the room's own point."""
    for e in n.elements:
        if e in f.spaces:
            return f.spaces[e].at
        d = next((d for d in f.doors if d.id == e), None)
        if d is not None:
            return d.at
    return None


def _unjudged(f: Floor, o: Space, needs):
    """A way on from the room that this version can't follow: an open stair (to another floor), or a door into a room
    that wasn't read. None when there is none."""
    reach, _, _ = _search(f, o, o.id)
    live = {s for s, c in reach.items() if _state(c) != CUT}
    stairs = [f.spaces[s].name for s in reach if s in live and s != o.id and _is(f.spaces[s].use, "stair")]
    if stairs:
        return needs(f"It reaches {_names(stairs)}, which isn't an exit (an open stair), and no exit that counts on this floor: this version doesn't "
                     "follow a way out to another floor.", f"connect:by_hand:{o.id}", "A way out by an open stair isn't followed in this version")
    unread = [d for d in f.doors if d.broken and any(s in live for s in d.sides)]
    if unread:
        return needs(f"{_names([d.label for d in unread])} on its way can't be followed: {unread[0].broken}.", "connect:unread",
                     "Doors that can't be followed: check the rooms on both sides", FIX, [d.id for d in unread])
    return None


def _no_way(f: Floor, o: Space, needs) -> dict:
    """No door of the floor that is, or may be, an exit is reached at all: never a fail on what the model may just not show."""
    lv = f.level["name"]
    if not f.of.get(o.id) and not any(d.broken and o.id in d.sides for d in f.doors):
        return needs("No door joins it to another space. Where it is open to the next room with no door, draw a room separation line there.",
                     "connect:no_door", "Rooms with no door: give each one, or check its walls", FIX)
    may = [d for d in f.doors if d.leads]
    if not may:
        return needs(f"No door on {lv} leads outside or into a stair.", f"connect:no_exit:{f.level['id']}",
                     f"{lv}: no door leads outside or into a stair", FIX, [])
    if all(d.exit == "No" for d in may):
        return needs(f"No door on {lv} is confirmed as an exit.", f"connect:no_exit:{f.level['id']}", f"{lv}: confirm which doors are exits",
                     elements=[d.id for d in may])
    return needs("No way from it to an exit was found.", f"connect:cut_off:{f.level['id']}", f"{lv}: rooms with no way to an exit", FIX)


def check(read: dict, levels: list[dict], rooms: list) -> dict:
    """Step 07's answer: a row for each room of each ticked floor, and each floor's doors."""
    answers = _t()["answers"]
    out = {"read": False, "items": [], "levels": [], "done": False, "note": _t()["staff_only_note"] + " " + _t()["lock_note"],
           "answers": {scope: {k: {"ask": a["ask"], "answers": a["answers"]} for k, a in said_.items()} for scope, said_ in answers.items()}}
    all_ = floors(read, levels, rooms)
    if all_ is None:
        return out
    out["read"] = True
    for lv in levels:
        f = all_[lv["id"]]
        doors = [d for d in f.doors if not d.join]
        out["levels"].append({"id": lv["id"], "name": lv["name"], "doors": len(doors), "joins": len(f.doors) - len(doors),
                              "unanswered": [d.id for d in doors if d.access is None],
                              "exits": [_door_view(f, d) for d in doors if d.leads],
                              "openings": [{"id": d.id, "element": d.holder, "key": d.key, "joins": " and ".join(f.name(s) for s in d.sides),
                                            "value": d.said.get("open"), "level": d.level, "at": list(d.at) if d.at else None}
                                           for d in f.doors if d.join and not d.broken],
                              "corridors": [{"id": s.id, "name": s.name, "value": s.said.get("shared")} for s in f.spaces.values() if _is(s.use, "corridor")],
                              "wall_openings": sum(1 for w in got if isinstance(w, dict) and w.get("level") == lv["id"])
                              if isinstance(got := read[CONNECT].get("wall_openings"), list) else None,
                              "marks": [_door_view(f, d) for d in doors]})
        for r in rooms:
            if r.raw.get("level") != lv["id"]:
                continue
            o = f.spaces.get(r.id)
            if o is not None and not any(_is(o.use, k) for k in ("corridor", "stair", "elevator", "not_traced")):
                out["items"].append(_room(f, o))
            elif r.raw["state"] == "not_enclosed":      # no area, so no sides to its doors: never left out of the count of rooms that connect
                out["items"].append(item(f"connect:{r.id}", STEP, "connect_rooms", r.name, REVIEW, *_cite("1016.2"), verdict=NEEDS,
                                         reason="It isn't enclosed, so the doors that lead out of it can't be told.", room=r.id, level=[lv["id"]],
                                         elements=[r.id], asks=[ask(FIX, "connect:not_enclosed", "Rooms not enclosed: close their walls", [r.id])],
                                         used_by="Staff" if _is(r.use, "staff") else "The public", ways=[], doors=[], crossed=[], reaches=[]))
    out["done"] = bool(out["items"]) and all(i["filter"] == PASS for i in out["items"])
    return out


# ---- what a click writes ----------------------------------------------------------------------------------------------

def element(read: dict, id_: str) -> tuple:
    """The door or the room a mark is kept on, as the read lists it, and which of the two it is."""
    got = read.get(CONNECT) if isinstance(read.get(CONNECT), dict) else {}
    for scope, key in (("door", "doors"), ("room", "rooms")):
        for e in got.get(key) if isinstance(got.get(key), list) else []:
            if isinstance(e, dict) and e.get("id") == id_:
                return e, scope
    raise ValueError("that door or room isn't in the model any more: check again")


def writes(read: dict, action: dict) -> tuple:
    """One answer on one door or room (value null takes it back); or `all_public`: every door on the levels given that
    has no answer yet is Public, the one click before the exceptions are changed."""
    if action.get("all_public"):
        on = action.get("levels")
        got = read.get(CONNECT) if isinstance(read.get(CONNECT), dict) else {}
        doors = [d for d in (got.get("doors") if isinstance(got.get("doors"), list) else [])
                 if isinstance(d, dict) and (on is None or d.get("level") in on) and not _mentions(d.get(CONNECT), "access")]
        if not doors:
            raise ValueError("every door already has an answer")
        return "Doors: all public, none lockable", [(d["id"], CONNECT, write_said({**kept(d.get(CONNECT), "door", d["id"]), "access": PUBLIC, ON: d["id"]}, "door"))
                                                    for d in doors if isinstance(d.get("id"), str)]
    e, scope = element(read, action.get("element"))
    key, value = action.get("key"), action.get("value")
    known = _t()["answers"][scope].get(key)
    listed = read[CONNECT].get("rooms")
    rooms = {r.get("id") for r in (listed if isinstance(listed, list) else []) if isinstance(r, dict)}
    if known is None and scope == "room" and _open_key(key) and key[len(OPEN_TO):] in rooms - {e["id"]}:
        known = {"short": "Rooms open to each other", "answers": list(YES_NO)}
    if known is None or value is not None and value not in known["answers"]:
        raise ValueError(f"{known['short'] if known else key}: {value} isn't an answer")
    now = kept(e.get(CONNECT), scope, e["id"])      # a copied element's answers aren't its own: the click starts it afresh
    now[ON] = e["id"]
    if key == "pass_through":
        # the answer is for the rooms the page named, and no other: Yes for some rooms and No for others both stand
        given = action.get("for")
        if not (isinstance(given, list) and given and all(isinstance(g, str) and g in rooms - {e["id"]} for g in given)):
            raise ValueError("Way out through room: say which rooms the answer is for")
        yes, no = set(now.get(FROM, ())) - set(given), set(now.get(NOT_FROM, ())) - set(given)
        yes, no = (yes | set(given) if value == "Yes" else yes), (no | set(given) if value == "No" else no)
        now[FROM], now[NOT_FROM], value = tuple(sorted(yes)), tuple(sorted(no)), "Yes" if yes else None
    if key == "exit":
        # kept with what the door led to when it was answered (the page's own words), so a door that leads elsewhere later is asked again
        if value is not None and not (isinstance(action.get("to"), str) and action["to"]):
            raise ValueError("Exit door: say what it leads to")
        now[TO] = action.get("to") if value is not None else None
        now[AT] = place(_point(e.get("at"))) if value is not None else None        # and where the door stood
    now[key] = value
    return known["short"], [(e["id"], CONNECT, write_said(now, scope))]


def _mentions(text, key: str) -> bool:
    """Whether a mark's text has that answer in any spelling, read or not: one that can't be read is asked again by
    itself, never written over by a click that answers many doors."""
    return any(part.partition("=")[0].strip().casefold() == key for part in (text if isinstance(text, str) else "").split(";"))
