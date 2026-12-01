"""A stair that discharges through the level of exit discharge (BCNYS 2025 1028.2 exceptions 1 and 2, p.352).

1028.2: "Exits shall discharge directly to the exterior of the building", except that "not more than 50 percent of the
number and minimum width or required capacity of interior exit stairways and ramps" may egress through areas on the
level of exit discharge (exception 1, conditions 1.1 to 1.4) or through a vestibule (exception 2, conditions 2.1 to
2.4), the two together within the same 50 percent. A stair at the lowest level whose room has no door out of its own
but opens into the level's rooms is credited as discharging (traced) only where every condition is known to hold,
each from the model or from a fact the architect states; otherwise it isn't, and the reason says which condition is
not known (a fact by its mark, so the fact is asked only where it would change a row) or not met.

The credit stays off (CREDIT; EXCEPTION_2 is on behind it): #368 shipped it off and #374 added the last fixes still
off (the coordinator, 2026-12-01, under Ben's standing autonomy). fix/1028-credit-on switched it on for a review loop
of four rounds; every round found false passes (each fixed and pinned), so by the coordinator's rule it ships off
again with every fix, its tests run with the switch on. A later PR turns it on after a round finds none.

Gordium's readings, each shown to the architect to confirm:
- 1.1's "readily visible and identifiable from the point of termination of the enclosure": a straight line from the
  stair's door to an exterior exit door, inside the level's common rooms and their doorways (signs are 1013's rows).
- 1.1's "free and unobstructed path": the rooms between are ones a route may cross (decision 1a), none end-only.
- 2.4's "used only for means of egress": the vestibule's use is corridor or lobby (or Gordium: Function Vestibule
  on a room of no other use), and it opens only into the stair,
  the level's rooms and outside.
- The 50 percent of width: each stair's width from its drawn nosings (`stairs`); a nosing runs wall to wall, so the
  clear width may be up to 9 in less (two handrails, 4.5 in each, 1014.8). The share is known within 50 percent only
  where it holds with the credited stairs at their nosings and the others 9 in narrower; known over only where it is
  over with the credited 9 in narrower and the others at their nosings; between, it needs review.
"""
from __future__ import annotations

import itertools
import math
from dataclasses import dataclass

from shapely.geometry import LineString, MultiPoint, Point, Polygon
from shapely.ops import unary_union

from model_measurement.routes.floor import OUTSIDE, SAME, VESTIBULE

FT = 12.0
HANDRAILS = 9.0              # in: two handrails' projection, 4.5 in each (BCNYS 1014.8), a nosing may overstate by
CREDIT = False               # 1028.2 exceptions 1 and 2: still off (see above)
OFF = ("{stair} opens into the level of exit discharge with no door out of its own: discharging through the level "
       "(1028.2 exceptions 1 and 2) isn't checked by Gordium yet, so it is a person's check")
EXCEPTION_2 = True           # 1028.2 exception 2 (through a vestibule): on (see above)
UNCHECKED = ("{stair} opens only into {room}, which has an exterior exit door: if {room} is a vestibule, discharging "
             "through it (1028.2 exception 2) isn't checked by Gordium yet, so it is a person's check")
VESTIBULE_DEPTH = 10 * FT    # 2.2: "The depth from the exterior of the building is not greater than 10 feet"
VESTIBULE_LENGTH = 30 * FT   # and "the length is not greater than 30 feet"
ACCESS_STAIR_APART = 30 * FT  # 1.4: 30 ft, or a quarter of the building's greatest diagonal if less
COMMON_USES = ("corridor", "lobby")
CLEAR = 36.0                 # in: the path's clear width kept off anything drawn in the way (1.1, Gordium's reading)

# the facts (the building block's, code_scope.building_measures'), by their marks, as the architect is asked
SEPARATED = "discharge_level_separated_below"
PARTITION = "discharge_vestibule_fire_partition"
MARKS = {SEPARATED: "Gordium: Discharge level separated from below",
         PARTITION: "Gordium: Discharge vestibule fire partition",
         "sprinkler_system": "Gordium: Sprinkler system"}
# a fact not stated, as the reasons say it (design_checker.panel_data asks the fact's own card where a reason says it)
UNSTATED = {SEPARATED: f"isn't stated (the mark {MARKS[SEPARATED]})",
            PARTITION: f"is not stated (the mark {MARKS[PARTITION]})",
            "sprinkler_system": f"isn't stated (1.3; the mark {MARKS['sprinkler_system']})"}
LIMITS_13R = ("whether the NFPA 13R system stated counts as 903.3.1.2's isn't known (1.3: its limits aren't all "
              "stated)")                       # (round 3, R3-9: its own card, as 903.3.1.2's rows ask it)

READING_SEEN = ("{stair} is counted as an exit discharging through the level of exit discharge (BCNYS 1028.2 "
                "exception {n}): {how}; Gordium's reading, to confirm")
SEEN_HOW = ("its door{s} {sees} the exterior exit door {door} in a straight line across the level's common rooms (1.1's "
            "\"readily visible\"), by a way 36 in clear (1.1's \"free and unobstructed path\"), and no exit access "
            "stair drawn ends within 1.4's distance of its door{s}")
LOBBY_SHARED = ("; also to confirm: an unmarked lobby ({names}) is counted as shared because other "
                "rooms carry unit marks; mark a unit's foyer if it isn't (Gordium: Unit)")   # (the coordinator, #374)
HERE = ("{stair} discharges through this level (1028.2): it leads only back into it, so it is no exit for this "
        "level's own rooms")
NOT_HERE = ("{stair} opens into the level of exit discharge with no door out of its own: whether or not it discharges "
            "through the level (1028.2), it leads only back into it, so it is no exit for this level's own rooms")
SEVERAL = ("{n} stair rooms of {story} are traced to {stair}'s discharge: several stairways through one discharge, "
           "whose capacity 1028.2's 50 percent counts together, which Gordium doesn't add up yet, so {stair} isn't "
           "credited")
SIDE_BY_SIDE = ("{stair}'s room on {story} holds flights side by side (a scissor, or two stairways in one room): their "
                "capacity together isn't worked out for 1028.2's 50 percent, so {stair} isn't credited")
ABOVE = ("{stair} is one stair enclosure with {other} above (one room over both), and {other} opens onto the level of "
         "exit discharge too without being credited itself, so {stair} isn't credited (1028.2 exception 1.1, from "
         "every point the enclosure ends)")
VESTIBULE_HOW = ("it opens into the vestibule {room}, {depth:g} ft deep and {length:g} ft long, used only for egress, "
                 "a way 36 in clear across it to its door out")
COMBINED = ("{stairs} discharge through the level by exceptions 1 and 2 together, whose combined use 1028.2 limits to 50 "
            "percent of the required exits (not of the exits drawn), a number Gordium doesn't work out here, so none of "
            "them is credited: a person's check")      # (round 4, R4-1: the half of the exits drawn was an unsaid
                                                        # reading, and a remoteness passed on it)


@dataclass
class Credit:
    ok: bool
    why: str = ""            # where not credited: what isn't known or isn't met
    reading: str = ""        # where credited: the reading it stands on
    drawn: bool = False      # met with every fact not stated taken as met (the trace's later checks then run on it
                             # dry, so a fact is asked only where they'd keep the credit: round 3, R3-8)


def credit(story, candidates, own_stairs, description, facts, inches_of, access_feet=(), diagonal=None,
           joined=None, unmeasured=()) -> dict:
    """{stair room id: Credit} for each candidate (a stair at the lowest level, at the ground, with no door out of its
    own). `own_stairs`: the level's stairs that discharge by their own door out; `facts`: the building's stated facts
    (None: none passed, nothing credited that rests on one); `inches_of`: a length in the description's units to
    inches, or None; `access_feet`: [[(x, y), ...]] in, the last tread (its nosing and the next) of each exit access
    stair drawn ending on this level (its nosings outside every exit room); `diagonal`: the building's greatest
    overall diagonal, in, every story's outline (None: not read); `joined`: {stair room: its group}, the level's exit
    rooms joined by a door or an opening (a stair whose foot opens into a credited one egresses through the level
    too: its share counted with it); `unmeasured`: the names of the other stories whose routes aren't measured (a
    door or passage that isn't read is filed on its own level's story, which may be another: then nothing is
    credited, as on this level's own problems)."""
    if not CREDIT:                                    # off: said, never credited, nothing asked
        return {e: Credit(False, OFF.format(stair=_name(story, e))) for e in candidates}
    facts = facts if isinstance(facts, dict) else {}
    if story.stops:                                   # a confirming skeptic: a door onto a room that isn't read is
        why = ("the level of exit discharge's routes aren't measured (" + "; ".join(story.stops) + "), so whether "
               "{name} discharges through it isn't known")   # dropped, so a vestibule's neighbour went unseen
        return {e: Credit(False, why.format(name=_name(story, e))) for e in candidates}
    if unmeasured:                                    # round 3: a door between the level's rooms filed on another
        why = ("the routes of " + ", ".join(sorted(unmeasured)) + " aren't measured, and a door or opening of the "
               "level of exit discharge may be among what isn't read, so whether {name} discharges through it isn't "
               "known")                                # story, its problem there and the door dropped here
        return {e: Credit(False, why.format(name=_name(story, e))) for e in candidates}
    exits = {d.exit_id for d in story.doors.values() if d.exit_kind and d.exit_id in d.sides}
    unread = _unread(description)
    stated = _Stated({r["id"]: r for r in (description.get("rooms") if isinstance(description, dict) else None) or []
                      if isinstance(r, dict) and isinstance(r.get("id"), str)})   # each room as the architect marks it
    block = description.get("building") if isinstance(description, dict) else None
    stated.within = block.get("corridors_within_dwelling_units") if isinstance(block, dict) else None
    stated.units = _units_settled(story, stated, exits)
    given = {**{SEPARATED: True, PARTITION: True, "sprinklered_903_3_1_1": True}, **{k: v for k, v in facts.items()
             if v is not None}}                       # the model's conditions, the facts not stated assumed (round 3:
                                                      # a fact stated no is said, never hidden by the share)
    if facts.get("nfpa_13r_stated") is True and facts.get("sprinklered_903_3_1_2") is None:
        given["sprinklered_903_3_1_2"] = True          # (round 4, R4-3: its limits not stated, taken as met here too)
    level_stairs = set(candidates) | set(own_stairs)   # the stairs read at this level (#374 round 1)
    joined = joined or {}
    named = {e: sorted({(s, story.rooms[q].name if story.rooms.get(q) is not None else q) for s in _group(e, joined)
                        for q in _openings_to(story, s) if q in exits and q not in _group(e, joined)})
             for e in candidates}                     # (fix/1028-credit-on round 2, and round 3, R3-1: each of the
                                                      # stairs joined at its foot too,
    alone = _as_one({e: _one(story, e, exits, given, access_feet, diagonal, unread, stated, level_stairs)
                     for e in sorted(candidates)}, story, exits, joined, own_stairs)   # alone first (round 2: a fact is
    drawn = {e for e, c in alone.items() if c.ok}     # asked only where it would change a row, never where the share
    found = _as_one({e: _one(story, e, exits, facts, access_feet, diagonal, unread, stated, level_stairs)   # keeps it
                     for e in sorted(candidates)}, story, exits, joined, own_stairs)                        # in review)
    for e in candidates:                              # R2-7: _links leaves them out, so 1.1 never saw that door)
        if named[e]:
            how = "; ".join((f"{_name(story, e)} opens into {q}" if s == e else
                             f"{_name(story, e)} is joined at its foot to {_name(story, s)}, which opens into {q}")
                            for s, q in named[e])   # (round 4, R4-4: the room that opens into it named)
            alone[e] = found[e] = Credit(False, f"{how}, which a door marks as an exit: discharging through the level by "
                                                "it isn't checked by Gordium, so it is a person's check")
    drawn = {e for e, c in alone.items() if c.ok}
    for e in candidates:                              # (fix/1028-credit-on round 2: nor where the stair fails with
        if e not in drawn:                            # every fact not stated taken as met: its reason then names what
            found[e] = alone[e]                       # fails, never a fact whose answer changes nothing)
        else:
            found[e].drawn = True
    if drawn:
        through = drawn | {s for s in joined if joined[s] in {joined.get(e) for e in drawn}}
        share = _share(story, through, set(own_stairs) - through, description, inches_of)
        if share:
            for e in drawn:
                found[e] = Credit(False, share)
    return found


def _group(e, joined) -> set:
    """The stair rooms joined at the foot with `e` (by a door or an opening), `e` among them."""
    return {s for s in joined if joined[s] == joined.get(e, e)} | {e}


def _clear_way(area, a, b) -> bool:
    """Whether a way CLEAR wide joins the points a and b (each just inside a door) across `area`: the area shrunk by
    half that width, one piece of it within reach of both (fix/1028-credit-on round 3: a slot left by casework, an
    opening or a room's own walls narrower than that is no free and unobstructed path, 1.1 and 2.4)."""
    core = area.buffer(-CLEAR / 2)
    if core.is_empty:
        return False
    reach = CLEAR / 2 + 2.0
    return any(g.distance(Point(a)) <= reach and g.distance(Point(b)) <= reach
               for g in (core.geoms if hasattr(core, "geoms") else [core]))


def _as_one(found, story, exits, joined, own_stairs) -> dict:
    """`found` with stairs joined at the foot by a door or an opening taken as one enclosure (1006.3; fix/1028-credit-on
    round 1, F4): each of them that opens onto the level must be credited itself, or none of them is."""
    found = dict(found)
    changed = True
    while changed:
        changed = False
        for e in sorted(found):
            if not found[e].ok:
                continue
            for x in sorted(s for s in joined if s != e and joined[s] == joined.get(e) and s not in own_stairs):
                if _openings_to(story, x) - _group(e, joined) and not (x in found and found[x].ok):   # (round 3,
                                                      # R3-1: into any room outside the group, an exit's too)
                    said = ("isn't credited itself (its reason is given)" if x in found
                            else "isn't checked as discharging through the level")   # (round 2: its reason once)
                    found[e] = Credit(False, f"{_name(story, e)} is joined at its foot to {_name(story, x)}, which "
                                             f"opens onto the level of exit discharge too and {said}")
                    changed = True
                    break
    return found


def _unread(description) -> str:
    """'' where every exit access stair and ramp that may end on the level is drawn; else why 1.4 can't be checked
    (round 2, skeptic A: a flight sent without nosings, Revit's when it can't read them, read as no stair; ramps never
    read, the format's silence "not read")."""
    stairs = description.get("stairs") if isinstance(description, dict) else None
    for st in stairs if isinstance(stairs, list) else []:
        nosings = st.get("nosings") if isinstance(st, dict) else None
        name = st.get("name") if isinstance(st, dict) and isinstance(st.get("name"), str) else "a stair"
        if not isinstance(nosings, list) or not nosings:
            return f"{name}'s treads aren't drawn, so where it ends isn't known (1.4)"
        if not all(_nosing_read(description, n) for n in nosings):   # (a confirming skeptic: a tread that can't be
            return (f"some of {name}'s treads can't be read, so where it ends isn't known (1.4)")   # read was dropped)
    ramps = description.get("ramps") if isinstance(description, dict) else None
    from model_measurement.interior.has_none import read as has_none
    try:                                              # the format's own reading of the claims (round 3: one refused,
        claims, _ = has_none(description)             # contradicted, given twice or a reading, isn't "none")
    except (TypeError, AttributeError, KeyError, ValueError):
        claims = {}
    if ramps == [] or (ramps is None and (claims.get("ramp") or {}).get("reading") is False):
        return ""
    return "whether an exit access ramp ends on the level isn't read (1.4: the model's ramps aren't read yet)"


def _nosing_read(description, nosing) -> bool:
    """Whether a stair nosing reads as its two ends, each a point of three numbers in the description's units (as
    routes._treads reads it)."""
    from model_measurement.interior.read import Reader
    from model_measurement.interior.stops import Stop as InteriorStop
    from model_measurement.routes.stops import Stop
    try:
        reader = Reader(description["units"])
        ends = [reader.point(q, 3, "a stair nosing") for q in nosing] if isinstance(nosing, list) else []
    except (KeyError, TypeError, ValueError, InteriorStop, Stop):
        return False
    return len(ends) == 2 and all(isinstance(c, (int, float)) and not isinstance(c, bool) and math.isfinite(c)
                                  for q in ends for c in q)


def _one(story, e, exits, facts, access_feet, diagonal, unread="", stated=None, level_stairs=()) -> Credit:
    links = _links(story, e, exits)
    if not links:
        return Credit(False, f"{_name(story, e)} opens into no room on the level of exit discharge")
    starts = {r for r, _ in links}
    tried = []
    if len(starts) == 1:
        (v,) = starts
        if EXCEPTION_2:
            tried.append(_vestibule(story, e, v, exits, facts, stated or {}, level_stairs))
            if tried[-1].ok:
                return tried[-1]
        elif _doors_out(story, {v}):                  # off: said, never credited
            tried.append(Credit(False, UNCHECKED.format(stair=_name(story, e), room=story.rooms[v].name)))
    tried.append(_areas(story, e, links, exits, facts, access_feet, diagonal, unread, stated or {}))
    if tried[-1].ok:
        return tried[-1]
    return Credit(False, "; ".join(c.why for c in tried))


def _openings_to(story, e) -> set:
    """Every room a door or an opening of the stair's room joins it to (never outside)."""
    got = {s for d in story.doors.values() if e in d.sides for s in d.sides if s not in (e, OUTSIDE)}
    return got | {b if a == e else a for a, b, _ in story.passages if e in (a, b)}


def _links(story, e, exits) -> list:
    """[(room, point)]: the level's rooms (not exit rooms) the stair's room opens into, each with the point of its
    door's centre or its opening's middle."""
    out = []
    for d in story.doors.values():
        if e in d.sides and OUTSIDE not in d.sides:
            other = next((s for s in d.sides if s != e), None)
            if other and other not in exits and story.rooms.get(other) is not None:
                out.append((other, _past(d, other)))
    for a, b, line in story.passages:
        if e in (a, b):
            other = b if a == e else a
            if other not in exits and story.rooms.get(other) is not None:
                mid = line.interpolate(0.5, normalized=True)
                out.append((other, (mid.x, mid.y)))
    return out


def _past(d, room) -> tuple:
    """The point just past a door's wall, 1 in, on `room`'s side (skeptic B: from the door's centre, in the wall, a
    line at a slant clipped the corridor's wall: a 72.5 ft corridor read as not seeing its end doors)."""
    side = d.face.get(room, 0)
    reach = d.thickness / 2 + 1
    return (d.centre[0] + side * d.normal[0] * reach, d.centre[1] + side * d.normal[1] * reach)


def _door_rect(d) -> Polygon:
    (cx, cy), (ax, ay), (nx, ny) = d.centre, d.along, d.normal
    w, t = d.width / 2, d.thickness / 2 + SAME
    return Polygon([(cx + ax * w + nx * t, cy + ay * w + ny * t), (cx - ax * w + nx * t, cy - ay * w + ny * t),
                    (cx - ax * w - nx * t, cy - ay * w - ny * t), (cx + ax * w - nx * t, cy + ay * w - ny * t)])


def _common(story, starts, exits, stated=None) -> set:
    """The level's rooms reached from `starts` through rooms a route may cross, never through an exit room."""
    seen, todo = set(), [r for r in starts if _crossable(story, r, stated)]
    while todo:
        r = todo.pop()
        if r in seen:
            continue
        seen.add(r)
        for d in story.doors.values():
            if r in d.sides and OUTSIDE not in d.sides:
                q = next((s for s in d.sides if s != r), None)
                if q and q not in exits and q not in seen and _crossable(story, q, stated):
                    todo.append(q)
        for a, b, _ in story.passages:
            if r in (a, b):
                q = b if a == r else a
                if q not in exits and q not in seen and _crossable(story, q, stated):
                    todo.append(q)
    return seen


def _units_settled(story, stated, exits) -> bool:
    """Whether the level's own rooms are marked by their units (Gordium: Unit) and those marks settle as the
    dwelling-units count reads them (dwelling_units: every lived-in room marked, each unit's rooms joined, no unit's
    room left unmarked), so a lobby with no mark is read as shared (#374 round 4, skeptic A: marks on another story,
    or marks the count refuses on this one, let a unit's foyer be crossed)."""
    from model_measurement.routes import dwelling_units
    from model_measurement.routes.stops import Stop
    try:
        if not dwelling_units.marked(story, stated):
            return False
        dwelling_units._marked(story, stated, lambda _s, rid: rid in exits)
    except (Stop, TypeError, AttributeError, KeyError, ValueError):
        return False
    return True


class _Stated(dict):
    """{room id: the room as the description gives it}, with the building's `corridors_within_dwelling_units`
    (`within`) and whether any room is marked Gordium: Unit (`units`)."""
    within = None
    units = False


def _crossable(story, r, stated=None) -> bool:
    """A room of the level's common way: a corridor or lobby a route may cross (skeptic A: a unit's living room,
    crossable, is no free path, 1016.2.1, its front door locked), never a unit's (#374 round 2, skeptic A: a lobby
    marked Gordium: Unit was crossed; 1016.2.1 forbids egress through dwelling units)."""
    room = story.rooms.get(r)
    item = (stated or {}).get(r) if isinstance(stated, dict) else None
    if room is None or not room.crossable or room.end_only_stated or room.lockable is True \
            or room.use not in COMMON_USES or (item or {}).get("unit") not in (None, ""):
        return False
    # #374 round 3 (skeptic A): never a hall that may be inside a dwelling unit, as the 1031.2 reach reads it: a
    # corridor only where the building states none is (corridors_within_dwelling_units false); a lobby (it may be a
    # unit's foyer) only where, too, the rooms are marked by their units (Gordium: Unit) and it carries none
    within, units = getattr(stated, "within", None), getattr(stated, "units", False)
    return within is False and (room.use == "corridor" or units is True)


def _doors_out(story, rooms) -> list:
    """The exterior exit doors from these rooms: marked an exterior exit door at the level of exit discharge."""
    return [d for d in story.doors.values() if OUTSIDE in d.sides and set(d.sides) & rooms
            and d.exit_kind == "exterior_at_discharge"]


def _separated(facts) -> str:
    """'' where the level is stated separated from below; else why (the mark, so the fact is asked)."""
    v = facts.get(SEPARATED)
    if v is True:
        return ""
    if v is False:
        return f"the level of exit discharge is stated not separated from the areas below (the mark {MARKS[SEPARATED]})"
    return f"whether the level of exit discharge is separated from the areas below {UNSTATED[SEPARATED]}"


def _areas(story, e, links, exits, facts, access_feet, diagonal, unread="", stated=None) -> Credit:
    """Exception 1: through areas on the level of exit discharge."""
    name = _name(story, e)
    rooms = _common(story, {r for r, _ in links}, exits, stated)
    if not rooms:
        return Credit(False, f"{name} opens into no room a route may cross (1.1's free and unobstructed path)"
                      + ("" if getattr(stated, "within", None) is False and getattr(stated, "units", False) else
                         ": a hall may be inside a dwelling unit (1016.2.1) until the building states none is "
                         "(the mark Gordium: Corridors within dwelling units, No), and a lobby until the rooms are "
                         "marked by their units (Gordium: Unit)"))
    doors = _doors_out(story, rooms)
    if not doors:
        return Credit(False, f"no exterior exit door is reached from {name} through the level's common rooms (1.1)")
    ends = {d.id for d in doors} | {d.id for d in story.doors.values() if e in d.sides}   # (round 3: through the
    area = unary_union([story.rooms[r].outline for r in rooms]      # stair's door and the door out only, never a
                       + [_door_rect(d) for d in story.doors.values()   # closed door between lobbies; an opening
                          if d.id in ends and set(d.sides) & rooms]     # between them seen through; never through a
                       + [line.buffer(SAME, cap_style="flat") for a, b, line in story.passages   # column,
                          if {a, b} <= rooms]).buffer(SAME)
    blocks = [x for r in rooms for x in (*story.rooms[r].holes, *story.rooms[r].obstructions)]   # a chase or anything
    if blocks:                                                  # drawn in the room's way)
        area = area.difference(unary_union(blocks).buffer(CLEAR / 2))   # (fix/1028-credit-on round 2, R2-8: kept half
                                                                        # a 36 in clear width off it: a slot isn't a
                                                                        # free and unobstructed path)
    if any(r not in rooms for r, _ in links):        # (fix/1028-credit-on round 1, F3: each door or opening of the
        off = sorted({story.rooms[r].name for r, _ in links if r not in rooms})                                  # stair
        return Credit(False, f"{name} opens onto the level of exit discharge into {', '.join(off)} too, a room a "  # onto
                             "route may not cross (1.1's free and unobstructed path, from every point the enclosure "
                             "ends)")
    sees = [next((d for d in sorted(doors, key=lambda x: x.name)    # the level is a point of termination of the
                  if area.covers(LineString([p, _past(d, next(s for s in d.sides if s != OUTSIDE))]))), None)  # enclosure:
            for _, p in links]                                       # each must see a door out, not one of them)
    if any(d is None for d in sees):
        into = sorted({story.rooms[r].name for (r, _), d in zip(links, sees) if d is None})   # (round 2, R2-9: which)
        return Credit(False, f"no exterior exit door is seen in a straight line from {name}'s door"
                             f"{' or opening into ' + ', '.join(into) if len(sees) > 1 else ''} (1.1's readily "
                             "visible, Gordium's reading)")
    way = unary_union([story.rooms[r].outline for r in rooms]   # (round 3, R3-2: the rooms and the openings
                      + [line.buffer(CLEAR / 3, cap_style="flat") for a, b, line in story.passages   # between them,
                         if {a, b} <= rooms])                    # as wide as drawn; anything drawn in the way out)
    if blocks:
        way = way.difference(unary_union(blocks))
    narrow = sorted({story.rooms[r].name for (r, p), d in zip(links, sees)
                     if not _clear_way(way, p, _past(d, next(s for s in d.sides if s != OUTSIDE)))})
    if narrow:
        return Credit(False, f"no way {CLEAR:g} in clear is drawn from {name}'s door into {', '.join(narrow)} to the "
                             "exterior exit door it sees (1.1's free and unobstructed path, Gordium's reading)")
    seen = sees[0]
    apart = unread or _access_stairs(story, e, access_feet, diagonal)
    if apart:
        return Credit(False, apart)
    missing = [w for w in (_separated(facts), _sprinklered(facts)) if w]
    if missing:
        return Credit(False, f"{name} through the level of exit discharge (1028.2 exception 1): " + "; ".join(missing))
    lobbies = sorted(story.rooms[r].name for r in rooms if story.rooms.get(r) is not None
                     and story.rooms[r].use == "lobby")
    names = sorted({d.name for d in sees})
    return Credit(True, reading=READING_SEEN.format(stair=name, n=1, how=SEEN_HOW.format(
                      s="s" if len(sees) > 1 else "", sees="each see" if len(sees) > 1 else "sees",
                      door=" or ".join(names)))
                  + (LOBBY_SHARED.format(names=", ".join(lobbies)) if lobbies else ""))


def _sprinklered(facts) -> str:
    if facts.get("sprinklered_903_3_1_1") is True or facts.get("sprinklered_903_3_1_2") is True:
        return ""
    if facts.get("sprinklered_903_3_1_1") is False and facts.get("sprinklered_903_3_1_2") is not True and \
            facts.get("nfpa_13r_stated") is not True:
        return (f"the building is stated with no NFPA 13 or 13R sprinkler system (1.3: the egress path is to be "
                f"sprinklered; the mark {MARKS['sprinkler_system']})")
    if facts.get("nfpa_13r_stated") is True and facts.get("sprinklered_903_3_1_2") is False:   # (round 4, R4-2)
        return ("the NFPA 13R system stated doesn't count as 903.3.1.2's (one of its limits isn't met), so 1.3's "
                "sprinklered egress path isn't met")
    if facts.get("nfpa_13r_stated") is True:
        return LIMITS_13R
    return f"whether the egress path is sprinklered per 903.3.1.1 or 903.3.1.2 {UNSTATED['sprinkler_system']}"


def _access_stairs(story, e, near, diagonal) -> str:
    """1.4: an exit access stair ending on this level, anywhere on it (skeptic A: one in a room the path doesn't
    cross is still one), its last tread at least 30 ft, or a quarter of the building's greatest diagonal if less, from
    the stair's discharge door, nearest points (the door's opening to the tread's nosing); '' where none is drawn or
    each is far enough."""
    if not near:
        return ""
    if diagonal is None:
        return "an exit access stair ends on the level, and the building's diagonal isn't read (1.4)"
    need = min(ACCESS_STAIR_APART, diagonal / 4)
    doors = [_door_line(d) for d in story.doors.values() if e in d.sides and OUTSIDE not in d.sides]
    doors += [line for a, b, line in story.passages if e in (a, b)]
    for tread in near:
        shape = MultiPoint(tread).convex_hull if len(tread) >= 3 else LineString(tread[:2])   # (round 3: the
                                                      # next nosing's ends in either order)
        gap = min(shape.distance(d) for d in doors) if doors else 0.0
        if gap < need:
            return (f"an exit access stair ends {gap / FT:.1f} ft from {_name(story, e)}'s discharge door, under "
                    f"{need / FT:.1f} ft (1.4)")
    return ""


def _door_line(d) -> LineString:
    (cx, cy), (ax, ay) = d.centre, d.along
    w = d.width / 2
    return LineString([(cx - ax * w, cy - ay * w), (cx + ax * w, cy + ay * w)])


def _vestibule(story, e, v, exits, facts, stated=None, level_stairs=()) -> Credit:
    """Exception 2: through a vestibule."""
    name, room = _name(story, e), story.rooms[v]
    if not _egress_only(room, (stated or {}).get(v), stated):
        return Credit(False, f"{room.name} isn't a vestibule used only for egress (2.4: its use is corridor or lobby "
                             "with no function stated, or it is marked Gordium: Function Vestibule with no other use; "
                             "no unit's, never a sleeping room or one that locks)")
    if not _doors_out(story, {v}):
        return Credit(False, f"{room.name} has no exterior exit door of its own (2.4: exits directly to the outside)")
    if story.outer is None:
        return Credit(False, f"the building's outline isn't read, so {room.name}'s depth isn't known (2.2)")
    if any(v in (a, b) for a, b, _ in story.passages):   # (#374 round 1, skeptic B: a lobby open to it, its size
        return Credit(False, f"{room.name} opens into the level without a door, so it isn't shown to be a vestibule "
                             "of its own, its size and its fire partition not known (2.2, 2.3)")   # read as its own)
    if room.holes or room.obstructions:              # (fix/1028-credit-on round 1, F1: casework or a chase drawn
        return Credit(False, f"something is drawn on {room.name}'s floor (a chase, a column, casework), so a clear "   # across
                             f"way from {name}'s door to its door out isn't shown (2.4: exits directly to the "         # it was
                             "outside)")                                                                                # credited)
    stair_doors = [d for d in story.doors.values() if set(d.sides) == {e, v}]
    if not stair_doors or not all(_clear_way(room.outline, _past(s, v), _past(o, v))
                                  for s in stair_doors for o in _doors_out(story, {v})):   # (round 3, R3-3)
        return Credit(False, f"no way {CLEAR:g} in clear is drawn across {room.name} from {name}'s door to its door out "
                             "(2.4: exits directly to the outside, Gordium's reading)")
    depths = [_depth(story, d, room) for d in _doors_out(story, {v})]
    if any(x is None for x in depths):
        return Credit(False, f"{room.name}'s door out isn't on the building's outline as read, so its depth from the "
                             "exterior isn't known (2.2)")
    depth = min(depths)
    others = {s for d in story.doors.values() if v in d.sides for s in d.sides}
    others -= {v, OUTSIDE} | set(level_stairs)      # (#374 round 1, skeptic A: only the stairs read at this level;
                                                      # a room a door marks a stair, a unit's room say, is checked as
                                                      # any other)
    if any(story.rooms.get(q) is None or not _egress_only(story.rooms[q], (stated or {}).get(q), stated) for q in others):
        return Credit(False, f"{room.name} opens into rooms other than the level's corridors and lobbies (2.4: used "
                             "only for means of egress)")
    box = room.outline.minimum_rotated_rectangle
    sides = [math.dist(a, b) for a, b in zip(box.exterior.coords, list(box.exterior.coords)[1:])]
    length = max(sides + [_along_wall(story, v, room)]) if sides else _along_wall(story, v, room)
    if depth > VESTIBULE_DEPTH + SAME or length > VESTIBULE_LENGTH + SAME:
        return Credit(False, f"{room.name} is {depth / FT:.1f} ft deep and {length / FT:.1f} ft long, over 2.2's 10 "
                             "and 30 ft")
    missing = [w for w in (_separated(facts),) if w]
    if facts.get(PARTITION) is not True:
        missing.append(f"whether {room.name} is separated from the rest of the level by a fire partition (708) "
                       + (f"is stated not so (the mark {MARKS[PARTITION]})" if facts.get(PARTITION) is False
                          else UNSTATED[PARTITION]))
    if missing:
        return Credit(False, f"{name} through the vestibule {room.name} (1028.2 exception 2): " + "; ".join(missing))
    lobbies = sorted(story.rooms[q].name for q in {v} | others if story.rooms.get(q) is not None
                     and story.rooms[q].use == "lobby" and story.rooms[q].function != VESTIBULE)   # (round 1, F2: taken
    return Credit(True, reading=READING_SEEN.format(stair=name, n=2, how=VESTIBULE_HOW.format(        # as shared on the
        room=room.name, depth=round(depth / FT, 1), length=round(length / FT, 1)))                    # unit marks: said)
                  + (LOBBY_SHARED.format(names=", ".join(lobbies)) if lobbies else ""))


def _egress_only(room, item=None, stated=None) -> bool:
    """2.4's "used only for means of egress", as the model shows it: its use corridor or lobby with no function stated
    (a lobby stating business or assembly is occupied), or Gordium: Function Vestibule on a room of no use or a lobby
    (#371; a function never overrides another stated use); no unit's (Gordium: Unit), never a room stated a sleeping
    room or one that locks (skeptics on the vestibule function: each was credited; floor's vestibules refuse a
    sleeping room too). `item`: the room as the description gives it."""
    item = item if isinstance(item, dict) else {}
    if (room.end_only_why == "a sleeping room" or room.lockable is True or room.end_only_stated
            or item.get("pass_through") is False or item.get("unit") not in (None, "")):   # (confirming skeptics:
        return False                                  # someone's room, or one stated no route crosses it)
    if room.function == VESTIBULE:
        return room.use in (None, "lobby")
    # #374 round 4 (skeptic B): a corridor or lobby with no vestibule mark may be inside a dwelling unit, as
    # exception 1's halls (_crossable): a corridor only where the building states none is, a lobby only where the
    # level's own unit marks settle too
    within, units = getattr(stated, "within", None), getattr(stated, "units", False)
    return room.use in COMMON_USES and item.get("function") is None and within is False and (
        room.use == "corridor" or units is True)


def _along_wall(story, v, room) -> float:
    """The vestibule's extent along the wall of each of its doors out, the greatest (#374 round 2, skeptic B: an
    angled vestibule ran 30.5 ft along its wall while its least rectangle's longest side read 29.9)."""
    out = 0.0
    for d in _doors_out(story, {v}):
        ux, uy = d.along
        proj = [x * ux + y * uy for x, y in room.outline.exterior.coords]
        out = max(out, max(proj) - min(proj))
    return out


def _depth(story, d, room):
    """2.2's depth "from the exterior of the building": the vestibule's farthest point from the stretch of the
    building's outline its door out stands in (#374 round 1, skeptic A: from the endless line through it, a vestibule
    running past a corner of an L read 8.8 ft for 21.5). None where the door isn't on the outline (within 2 ft)."""
    rings = [story.outer.exterior] + list(story.outer.interiors) if hasattr(story.outer, "exterior") else []
    edges = [LineString([a, b]) for r in rings for a, b in zip(list(r.coords), list(r.coords)[1:])]
    if not edges:
        return None
    c = Point(d.centre)
    edge = min(edges, key=lambda s: s.distance(c))
    if edge.distance(c) > 2 * FT:
        return None
    return max(max(edge.distance(Point(p)), _from_wall(d, p)) for p in room.outline.exterior.coords)


def _from_wall(d, p) -> float:
    """A point's distance from the line of the wall a door stands in (the exterior, at a door out: 2.2's depth "from
    the exterior of the building", skeptic A: corners near another face of a wing read 0.5 ft for 11.8)."""
    (cx, cy), (nx, ny) = d.centre, d.normal
    return abs((p[0] - cx) * nx + (p[1] - cy) * ny)


def _widths(story, e, description, inches_of, shapes=None) -> tuple | None:
    """(least, greatest) nosing length, in inches, of the stair runs drawn in the stair's room, or None. `shapes`:
    {stair room: its rooms on every story it is traced through} (round 3: a narrower flight above, outside the
    lowest room's outline, was never read)."""
    stairs = description.get("stairs") if isinstance(description, dict) else None
    shape, got = (shapes or {}).get(e) or story.rooms[e].outline, []
    for st in stairs if isinstance(stairs, list) else []:
        for nosing in (st.get("nosings") if isinstance(st, dict) else None) or []:
            try:
                (a, b) = [tuple(inches_of(c) for c in q[:2]) for q in nosing]
            except (TypeError, ValueError):
                return None                           # (a confirming skeptic: a tread that can't be read, never
            if None in a or None in b or not all(math.isfinite(c) for c in a + b):   # skipped: its stair's width
                return None                           # may be the narrower)
            if shape.contains(Point((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)):
                got.append(math.dist(a, b))
    return (min(got), max(got)) if got else None


def _share(story, credited, own, description, inches_of, counted=True, shapes=None) -> str:
    """'' where the credited stairs are known within 1028.2's 50 percent of the number and width; else why.
    `counted` False: the width alone (the number is the caller's, by distinct exits)."""
    total = len(credited) + len(own)
    if counted and 2 * len(credited) > total:
        return (f"{len(credited)} of the level's {total} interior exit stairs would discharge through it, over 1028.2's "
                "50 percent of their number")
    w = {s: _widths(story, s, description, inches_of, shapes) for s in credited | own}
    if any(v is None for v in w.values()):
        return "the stairs' widths aren't drawn (their nosings), so 1028.2's 50 percent of width isn't known"
    hi = sum(w[s][1] for s in credited)
    lo_rest = sum(max(w[s][0] - HANDRAILS, 0) for s in own)
    if hi <= (hi + lo_rest) / 2:
        return ""
    lo = sum(max(w[s][0] - HANDRAILS, 0) for s in credited)
    hi_rest = sum(w[s][1] for s in own)
    if lo > (lo + hi_rest) / 2:
        return "the stairs through the level are over 1028.2's 50 percent of the width"
    return ("the stairs through the level are within a handrail's allowance of 1028.2's 50 percent of the width (their "
            "nosings, not their clear widths, are drawn)")


def _name(story, e) -> str:
    room = story.rooms.get(e)
    return room.name if room is not None else e
