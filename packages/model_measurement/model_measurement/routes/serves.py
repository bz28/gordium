"""Which rooms' egress passes through each door of a story: the rooms whose occupant loads make up the load the door
serves (2025 BCNYS 1004.2: "where egress from rooms, areas or spaces passes through an adjacent room ... the
cumulative occupant load"; 1010.1.2.1: "serving a room or area containing an occupant load of 50 or more").
design_checker/occupant_load.py adds the rooms' loads up into `moe_door_occupant_load`.

    door_serves(story, access, holding, anywhere, is_exit, unknown_here) -> {door id: Serves or Stop}

Worked on the story's rooms and doors as a graph, never guessed, as two sets, each a sound bound:

- **may**: every room from which a way out MAY pass through the door. A way out starts in the room, goes from room
  to room through doors and passages, and ends at an exit: an exit door (`exit_kind`, crossed only toward its exit,
  never back out of it), a room that is itself an exit, or the outside through any door (an unmarked door out is
  taken as a way out here: more rooms, never fewer). It may pass through any room but one stated end-only
  (sleeping, an end-only use, lockable, or stated not to be passed through: decision 1a's `end_only_stated`), and
  through those only where it is the starting room's own host (the room it opens into and is served through,
  decision 1a, and that room's host). So it holds every room a route of Gordium's passes the door from, and more: a
  load made of it is never too small.
- **must**: the rooms of `may` from which no way out avoids the door. A load made of it is never too large.

A way out of another story may also pass through a door: where a flight of stairs stands in a room (`holding`,
stair_rooms.rooms_holding_stairs; every room where that isn't known, or where a ramp, alternating tread device or
ship's ladder may stand anywhere: `anywhere`), or an exit room has a door out of it on this story (a stair's
discharge), that room's
occupants are other stories' (1004.2.3, 1005.4, 1005.6), which the story's rooms don't count. A door whose `may`
holds such a room says so (`other_levels`), and its load isn't worked out from this story's rooms alone.

Not worked out (Stop): a story whose routes aren't measured, a room on it not read, an unknown space on it (what it
holds and joins isn't known), or a room whose being an exit isn't known. Plain code, no AI.
"""

from dataclasses import dataclass, field

from model_measurement.routes.floor import OUTSIDE
from model_measurement.routes.stops import Stop

EXIT = "exit"                 # where a way across ends at an exit (an exit door, or a door to outside)


@dataclass
class Serves:
    may: list                                   # room ids, sorted
    must: list                                  # room ids, sorted
    other_levels: list = field(default_factory=list)   # room ids of `may` another story's occupants may come from


def door_serves(story, access, holding, anywhere, is_exit, unknown_here=()) -> dict:
    """{door id: Serves, or the Stop why not} for each door the story holds."""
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
    if why is not None:
        return {d: why for d in story.doors}
    sources = set(story.rooms) if holding is None or anywhere else {rid for rid in story.rooms if rid in holding}
    return _Graph(story, exits).all(sources)


class _Graph:
    def __init__(self, story, exits):
        self.story, self.rooms, self.exits = story, story.rooms, exits
        self.hosts = {}
        for rid in self.rooms:
            chain, h = set(), story.served_by.get(rid)
            while h is not None and h not in chain:
                chain.add(h)
                h = story.served_by.get(h)
            self.hosts[rid] = chain
        self.ways = {rid: [] for rid in self.rooms}     # room -> [(door id or None for a passage, room or EXIT)]
        for d in story.doors.values():
            for here, there in (d.sides, d.sides[::-1]):
                if here not in self.rooms:
                    continue
                if d.exit_kind:
                    if d.exit_id == here:                # never back out of the exit it enters
                        continue
                    self.ways[here].append((d.id, EXIT))
                elif there == OUTSIDE:
                    self.ways[here].append((d.id, EXIT))
                elif there in self.rooms:
                    self.ways[here].append((d.id, there))
        for a, b, _ in story.passages:
            if a in self.rooms and b in self.rooms:
                self.ways[a].append((None, b))
                self.ways[b].append((None, a))

    def enter(self, start, x) -> bool:
        """Whether a way out begun in `start` may go into room x."""
        return x in self.exits or not self.rooms[x].end_only_stated or x in self.hosts[start]

    def walk(self, start, at, banned) -> tuple:
        """(the rooms a way out begun in `start`, now in `at`, may stand in without crossing door `banned`, whether it
        reaches an exit)."""
        seen, todo, out = {at}, [at], False
        while todo:
            r = todo.pop()
            if r in self.exits and r != start:
                out = True                               # an exit room is where the way ends
                continue
            for did, x in self.ways[r]:
                if did is not None and did == banned:
                    continue
                if x == EXIT:
                    out = True
                elif x not in seen and self.enter(start, x):
                    seen.add(x)
                    todo.append(x)
        return seen, out

    def passes(self, d, start) -> bool:
        """Whether a way out from `start` may cross door d: it may stand on one side without crossing it, cross into
        the other (toward an exit it enters, or outside, or into a room it may enter), and go on from there to an
        exit without crossing it again."""
        stand, _ = self.walk(start, start, d.id)
        for here, there in (d.sides, d.sides[::-1]):
            if here not in stand or (here in self.exits and here != start):
                continue
            if d.exit_kind:
                if d.exit_id != here:
                    return True
            elif there == OUTSIDE:
                return True
            elif there in self.rooms and self.enter(start, there) and self.walk(start, there, d.id)[1]:
                return True
        return False

    def all(self, sources) -> dict:
        rooms, exits = self.rooms, self.exits
        sources = set(sources) | {rid for rid in exits if any(x == EXIT or x not in exits for _, x in self.ways[rid])}
        out_at_all = {rid for rid in rooms if rid not in exits and self.walk(rid, rid, None)[1]} | (sources & exits)
        got = {}
        for d in self.story.doors.values():
            may, must = set(), set()
            for rid in out_at_all:
                if rid in exits and rid not in sources:
                    continue
                if self.passes(d, rid):
                    may.add(rid)
                    if not self.walk(rid, rid, d.id)[1]:
                        must.add(rid)
            got[d.id] = Serves(sorted(may), sorted(must), sorted(may & sources))
        return got
