"""Which rooms' egress passes through each door of a story: the rooms whose occupant loads make up the load the door
serves (2025 BCNYS 1004.2: "where egress from rooms, areas or spaces passes through an adjacent room ... the
cumulative occupant load"; 1010.1.2.1: "serving a room or area containing an occupant load of 50 or more").
design_checker/occupant_load.py adds the rooms' loads up into `moe_door_occupant_load`.

    door_serves(story, access, holding, anywhere, is_exit, unknown_here) -> {door id: Serves or Stop}

Worked on the story's rooms and doors as a graph, never guessed, as two sets, each a sound bound:

- **may**: every room from which a walk out MAY pass through the door: from room to room through any door or passage
  (whatever a room is stated to be: a person can walk through it, so a load made of these is never too small),
  ending at an exit: an exit door (`exit_kind`), a room that is itself an exit, or the outside through any door (an
  unmarked door out counts as a way out here: more rooms, never fewer). A room the door joins to a part of the story
  with no way out of its own counts where the other side has one.
- **must**: the rooms of `may` that no walk out takes past the door (the part of the story on their side of it holds
  no way out). A load made of these is never too large.

Another story's occupants may come through a door (1004.2.3, 1005.4, 1005.6): where a flight of stairs stands in a
room that isn't itself an exit (`holding`, stair_rooms.rooms_holding_stairs; every room where that isn't known, or a
ramp, alternating tread device or ship's ladder may stand anywhere: `anywhere`), or an exit stair may discharge
through this story's rooms: an exit room with a door of its own out of it (not one into it: that door carries the
exit's occupants, a stair's door to outside at its discharge too), or one whose way out
here isn't its own exterior exit door at discharge on a story that has a door to outside (as routes/__init__
`_egress_sides` reads a door into an exit: it may be the stair's discharge through a lobby or corridor, 1028.1). A
door whose `may` holds such a room says so (`other_levels`), and its load isn't worked out from this story's rooms.
`outside`: the rooms of `may` with a door to outside that isn't an exit, through which an occupied outdoor area's
occupants may come in (1004.7: the checker leaves the load unmeasured unless the building states none).

Not worked out (Stop): a story whose routes aren't measured, a room on it not read, an unknown space on it, a room
whose being an exit isn't known, or (for the doors it can reach) a part of the story with no way out at all. Plain
code, no AI.
"""

from dataclasses import dataclass, field

from model_measurement.routes.floor import OUTSIDE

ENTERED = ("exit_enclosure", "exit_passageway")    # an exit door these kinds name enters its exit_id as a room
from model_measurement.routes.stops import Stop

OUT = "\0outside"             # the outside as a node of the graph: an exit, never walked on from


@dataclass
class Serves:
    may: list                                   # room ids, sorted
    must: list                                  # room ids, sorted
    other_levels: list = field(default_factory=list)   # room ids of `may` another story's occupants may come from
    outside: list = field(default_factory=list)        # room ids of `may` with a door to outside that isn't an exit
    placed: list = field(default_factory=list)         # room ids of `other_levels` a placed stair or exit brings them to
    above: list = field(default_factory=list)          # groups of levels above whose occupants may arrive (routes._arrivals)
    below: list = field(default_factory=list)          # groups of levels below
    unplaced: list = field(default_factory=list)       # the ways between stories that may stand anywhere (their words)
    beside: list = field(default_factory=list)         # levels that may be one story with this one (split levels)
    one_way: bool = False                              # they arrive by one stairway only (routes: flights_by_room)


def room_passed(story, access, holding, anywhere, is_exit, unknown_here=(), discharge=None) -> dict:
    """{room id: Serves, or the Stop why not}: whose egress passes through each room of the story that isn't itself an
    exit (1004.2: "where egress from rooms, areas or spaces passes through an adjacent room, area or space, the
    cumulative occupant load shall be the total of occupant loads of all spaces that egress through it"; GOD-130), as
    the doors' are worked out and as sound: `may`, every other room with a walk out through the room that never
    enters a room twice (_Graph.through: two doors onto one corridor, or a room joined to its neighbour and both to
    one corridor, are no way through for the corridor's people: review rounds 1 and 2 of #598); `must`, those of `may`
    with no way out at all once the room is taken away (every walk of theirs passes through it). The room itself is in
    neither. `other_levels`: the rooms of `may` (or the room itself) where another story's occupants may arrive;
    `outside`: those of `may` (or the room itself) with a door to outside that isn't an exit (1004.7). A story the
    doors can't be worked out on gives every room the story's own reason (never a door's: review round 1)."""
    why, exits = _story_why(story, access, is_exit, unknown_here)
    if why is not None:
        return {r: why for r in story.rooms}
    return _Graph(story, exits, holding, anywhere, discharge).rooms_passed()


def door_serves(story, access, holding, anywhere, is_exit, unknown_here=(), discharge=None) -> dict:
    """{door id: Serves, or the Stop why not} for each door the story holds. `discharge`: whether this story may be a
    stair's level of discharge (None: one with a door marked an exterior exit door at discharge, _Graph's own test)."""
    why, exits = _story_why(story, access, is_exit, unknown_here)
    if why is not None:
        return {d: why for d in story.doors}
    return _Graph(story, exits, holding, anywhere, discharge).all()


def _story_why(story, access, is_exit, unknown_here=()) -> tuple:
    """(the Stop why the story's doors and rooms can't be worked out, or None; the rooms that are exits)."""
    why = None
    if access is None or story.stops:
        why = Stop("story_not_measured", reasons="; ".join(story.stops) or "its routes aren't measured")
    elif any(r is None for r in story.rooms.values()):
        why = Stop("door_load_rooms_unread", names=", ".join(sorted(k for k, r in story.rooms.items() if r is None)))
    elif unknown_here:
        why = Stop("door_load_unknown_space",
                   names=", ".join(sorted(str(u.get("name") or u.get("id")) for u in unknown_here)))
    exits = set()
    if why is None:
        try:
            exits = {rid for rid in story.rooms if is_exit(story, rid)}
        except Stop as s:
            why = s
    return why, exits


class _Graph:
    def __init__(self, story, exits, holding, anywhere, discharge=None):
        self.story, self.rooms, self.exits = story, story.rooms, exits
        rooms = self.rooms
        # a story an exit stair may discharge on: one with a door marked an exterior exit door at discharge (a balcony's
        # or patio's door, not marked, is no level of exit discharge: exits are marked, never guessed)
        outdoors = discharge if discharge is not None else any(
            OUTSIDE in d.sides and d.exit_kind == "exterior_at_discharge" for d in story.doors.values())
        own_out = {x for x in exits for d in story.doors.values()
                   if x in d.sides and OUTSIDE in d.sides and d.exit_kind == "exterior_at_discharge"}
        passaged = {x for a, b, _ in story.passages for x in (a, b) if x in exits}
        # an exit whose occupants (another story's, coming down it) leave it through this story's rooms
        self.discharging = set()
        for x in exits:
            doors = [d for d in story.doors.values() if x in d.sides]
            if any(not _enters(d, x) and OUTSIDE not in d.sides for d in doors) or x in passaged:
                self.discharging.add(x)                 # a door of its own out of it into a room, or open to one
            elif outdoors and x not in own_out:
                self.discharging.add(x)                 # its way out may be back through a door into it (1028.1)
        placed = set(rooms) if holding is None else {r for r in rooms if r in holding}
        stairs = set(rooms) if anywhere else placed
        self.sources = (stairs - exits) | self.discharging
        self.placed = (placed - exits) | self.discharging  # where a stair placed (or not placed: holding None) arrives
        self.sinks = exits - self.discharging       # an exit reached: never walked on from
        self.edges = {}                             # door id (or a passage's index) -> (side, side) as nodes
        self.adj = {r: [] for r in rooms}
        self.adj[OUT] = []
        self.outside_rooms = set()
        for d in story.doors.values():
            a, b = (OUT if s == OUTSIDE else s for s in d.sides)
            if a not in self.adj or b not in self.adj or a == b:
                continue
            if OUTSIDE in d.sides and not d.exit_kind:
                self.outside_rooms |= {s for s in (a, b) if s != OUT}
            self.edges[d.id] = (a, b)
            self.adj[a].append((d.id, b))
            self.adj[b].append((d.id, a))
        for n, (a, b, _) in enumerate(story.passages):
            if a in self.adj and b in self.adj:
                key = ("passage", n)
                self.edges[key] = (a, b)
                self.adj[a].append((key, b))
                self.adj[b].append((key, a))

    def ends(self, node) -> bool:
        """An exit reached: the outside, or an exit room its occupants don't leave on this story."""
        return node == OUT or node in self.sinks

    def part(self, start, banned) -> tuple:
        """(the rooms reached from `start` without crossing `banned`, never walking on from an exit reached; whether
        an exit is among them, or the start is one)."""
        if self.ends(start):
            return set(), True
        seen, todo, out = {start}, [start], start in self.exits
        while todo:
            r = todo.pop()
            for key, x in self.adj[r]:
                if key == banned:
                    continue
                if self.ends(x):
                    out = True
                    continue
                if x not in seen:
                    seen.add(x)
                    out = out or x in self.exits
                    todo.append(x)
        return seen, out

    def through(self) -> dict:
        """{room: the rooms a walk from which may pass through it on its way out}, exactly, as simple walks (a walk
        out never enters a room twice): x is on such a walk from s exactly when, the ways out merged into one end T,
        x lies in a block of the graph (a part no one room cuts in two) on the way from s to T in the tree of blocks
        (a block of three or more rooms holds a walk between any two of them through any third). Rooted at T, that
        is every room below the first room of x's highest block in one depth-first walk (review round 2 of #598,
        finding 1: a kitchen and dining room joined to each other and both off a corridor; the corridor's other
        rooms never pass through the kitchen, only the dining room does). An exit room its occupants leave through
        this story's rooms is an end and a room both: walks through it are kept, so the most stays a superset."""
        end = OUT
        nbr = {end: set()}
        for r in self.rooms:
            if self.ends(r):
                continue
            nbr.setdefault(r, set())
            for _, y in self.adj[r]:
                z = end if self.ends(y) else y
                if z != r:
                    nbr[r].add(z)
                    nbr.setdefault(z, set()).add(r)
            if r in self.discharging:
                nbr[r].add(end)
                nbr[end].add(r)
        order, low, parent, done = {end: 0}, {end: 0}, {end: None}, {}
        head = {}                                   # room -> the first room of its highest block (its block's child)
        edges, walk = [], [(end, iter(sorted(nbr[end], key=str)))]
        while walk:
            u, it = walk[-1]
            for v in it:
                if v not in order:
                    parent[v] = u
                    order[v] = low[v] = len(order)
                    edges.append((u, v))
                    walk.append((v, iter(sorted(nbr[v], key=str))))
                    break
                if v != parent[u] and order[v] < order[u]:
                    low[u] = min(low[u], order[v])
                    edges.append((u, v))
            else:
                walk.pop()
                done[u] = len(done)
                p = parent[u]
                if p is None:
                    continue
                low[p] = min(low[p], low[u])
                if low[u] >= order[p]:              # a block ends: its rooms but p hang below u
                    while True:
                        a, b = edges.pop()
                        for w in (a, b):
                            if w != p and parent.get(w) is not None and (parent[w], w) == (a, b):
                                head[w] = u
                        if (a, b) == (p, u):
                            break
        result = {}
        for x, u in head.items():
            result[x] = {w for w in order if w != end and w != x and order[w] >= order[u] and done[w] <= done[u]}
        return result

    def into(self, x, banned) -> set:
        """The rooms from which a walk may reach exit room x (through any door or passage but `banned`, never on
        from another exit reached): its occupants, as the exit carries them out."""
        seen, todo = set(), [x]
        while todo:
            r = todo.pop()
            for key, y in self.adj[r]:
                if key == banned or y == OUT or y in seen or y == x:
                    continue
                if y in self.sinks:                   # another exit: its occupants leave by it
                    continue
                seen.add(y)
                todo.append(y)
        return seen

    def all(self) -> dict:
        shut = {}                                   # room -> the rooms with no way out at all it is among
        for r in self.rooms:
            if r in shut or self.ends(r):
                continue
            got, out = self.part(r, None)
            if not out:
                for x in got:
                    shut[x] = got
        result = {}
        for d in self.story.doors.values():
            if d.id not in self.edges:
                result[d.id] = Stop("door_load_not_on_routes", name=d.name)
                continue
            a, b = self.edges[d.id]
            if any(s in shut for s in (a, b)):
                names = sorted(self.rooms[x].name for s in (a, b) if s in shut for x in shut[s])
                result[d.id] = Stop("door_load_no_way_out", name=d.name, names=", ".join(names))
                continue
            (part_a, out_a), (part_b, out_b) = self.part(a, d.id), self.part(b, d.id)
            may, must = set(), set()
            for here, there, out_here, out_there in ((part_a, part_b, out_a, out_b), (part_b, part_a, out_b, out_a)):
                if out_there:                       # a walk from here may cross to there and on out
                    may |= here
                    if not out_here:
                        must |= here
            may -= self.sinks
            for x in (a, b):                        # a door out of an exit room carries that exit's occupants
                if x in self.exits and not _enters(d, x):
                    may.add(x)
                    # and every room of this story whose walk may end in that exit: their way out goes on through
                    # this door (1004.2.1, "cumulative ... to that point along the path"; GOD-19 live eval, #520:
                    # a stair's own door outside read none of its own story's people). The least is unchanged
                    may |= self.into(x, d.id)
            must &= may
            result[d.id] = Serves(sorted(may), sorted(must), sorted(may & (self.sources | self.exits)),
                                  sorted(may & self.outside_rooms), sorted(may & (self.placed | self.exits)))
        return result


    def out_without(self, room) -> set:
        """The rooms with a way out once `room` is taken away: every room a walk back from an exit reached (or the
        outside) comes to without crossing `room`, never walking on through an exit reached (an exit room's own
        occupants leave by it). One walk for every room at once (review round 1: one walk per room was cubic)."""
        seen, todo = set(), []
        for r in self.rooms:
            if r == room or r in seen:
                continue
            if r in self.exits or any(self.ends(x) for _, x in self.adj[r]):
                seen.add(r)
                todo.append(r)
        while todo:
            r = todo.pop()
            if self.ends(r):
                continue
            for _, x in self.adj[r]:
                if x == room or x == OUT or x in seen or self.ends(x):
                    continue
                seen.add(x)
                todo.append(x)
        return seen

    def rooms_passed(self) -> dict:
        """room_passed's result."""
        shut = set()
        for r in self.rooms:
            if r not in shut and not self.ends(r):
                got, out = self.part(r, None)
                if not out:
                    shut |= got
        through = self.through()
        result = {}
        for x in self.rooms:
            if x in self.exits:
                continue
            if x in shut:
                result[x] = Stop("passed_no_way_out", name=self.rooms[x].name if self.rooms[x] else x)
                continue
            may = set(through.get(x, ()))
            may -= self.sinks | {x}
            must = may - self.out_without(x) if may else set()
            mine = may | {x}                    # the room's own arrivals and door outside count too (round 1)
            result[x] = Serves(sorted(may), sorted(must), sorted(mine & (self.sources | self.exits)),
                               sorted(mine & self.outside_rooms), sorted(may & (self.placed | self.exits)))
        return result


def _enters(d, x) -> bool:
    """Whether door d is a way into exit room x (an exit enclosure's or passageway's door naming it), not out of it:
    a stair's own door to outside naming the stair is a way out of it."""
    return d.exit_kind in ENTERED and d.exit_id == x and OUTSIDE not in d.sides

