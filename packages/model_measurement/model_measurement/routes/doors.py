"""The doors of a commercial story as the Building Code's door rules read them (section group 6a of
docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md): one `means_of_egress_door` part
(rule_format/parts.yaml) for every door the interior description gives, whatever the routes made of it, so a door
the routes couldn't read is still a part whose sizes need review, never one left out of a rule that could then pass
on the others.

    door_parts(description, floor) -> [part, ...]     (None where the description's doors aren't read)

Each part says:

- `moe_door_clear_width` and `moe_door_clear_height` (inches): ONLY the maker's stated clear opening
  (`stated_clear`, read and refused as model_measurement.interior.doors.stated_clear reads it), the confirmed
  figure the routes pass the door by. Never the door's size, its leaf, or a plan width alone: a door with no stated
  clear opening (or a malformed one) has neither size measured, so BCNYS 1010.1.1 needs review for it, never a
  pass. Every other figure given for a size, the plan's clear width (the routes' figure) and the drawn door where
  its drawing is given (its stops, hinge pin and closed leaf; its threshold and head stop, measured as the house
  reading measures them, model_measurement.interior.doors), must agree with the maker's within 1/16 in, and the
  drawing must be measurable, or that size isn't measured (which figure is the door's is unclear); where they
  agree, the smallest counts.
- `moe_door_leaves` (count): the description's `leaves` (1, or 2 for a pair with no mullion; a pair with a mullion
  is two openings, each needing the 32 in: 1 only where its stated clear width is the narrower leaf's own opening,
  else 2): 1010.1.1 asks one leaf of a pair for the 32 in, which a pair's clear opening doesn't show. Not given: not
  measured.
- `moe_door_exit`: the door is marked an exit (`exit_kind`); `moe_door_exterior`: one side is outside;
  `moe_door_to_corridor`: one side is a room marked `corridor`; `moe_door_to_room_under_10_sf`: one side is a room
  under 10 sq ft inside its walls (1010.1.1 exception 3's storage closets). Each from the door's own sides, as the
  routes read them; a side that isn't a room read (or a room with no use given, for the corridor) leaves it not
  measured, never a guess.
- `moe_door_latched`, `moe_door_panic_hardware` and `moe_door_electric_lock` (section group 6e, BCNYS 1010.2.8):
  the description's `hardware`, what latches or locks the door: `panic` (its only latch or lock is panic hardware or
  fire exit hardware), `panic_electric` (panic or fire exit hardware, and an electric lock it releases: 1010.2.8
  exception 2 allows that only in Groups A and E, per 1010.2.10, which excludes Group H), `latch` (another latch or
  lock) or `none` (no latch or lock). Not given, or not one of those: none is measured; `latch` leaves the electric
  lock unmeasured (it may be one; 1010.2.8 asks it only of a door with panic hardware).

- `moe_door_within_dwelling_unit` (GOD-106, 1005.7.1 exception 2): both sides are rooms carrying the same unit mark
  (`rooms[].unit`, Gordium: Unit, the architect's statement naming the dwelling unit the room belongs to); no where a
  side is outside or the two sides carry two different unit names; else not measured (a blank mark is never a No).
- `moe_door_encroachment_most` (GOD-106, 1005.7.1): the most the door reaches, in any position, into the width beside
  it: 0 for a pocket door (it slides into its wall); every other door's leaf, hinge side and how far it opens (90 or
  180 degrees) aren't sent, so not measured, and 1005.7.1 needs review for it, never a pass.
- `moe_door_floor_step` (GOD-106, 1010.1.4, `floor_steps`): how far apart, in inches, the floors on the door's two
  sides are, each a room on the door's own level whose one floor elevation the host confirmed against the slab top
  under the whole room (`floor_elevation`, sent only then), level (no `floor_slope`), with no floor on no slab
  (`floor_unconfirmed` empty) and no change in level read in it (`level_change_reading`), and no flight of stairs
  standing in it (the door may open onto a stair's step or landing: 1010.1.4 exception 1; where the flights stand
  not known, none is compared), and no ramp, alternating tread device or ship's ladder not ruled out (one may stand
  at the door: its list given empty, or the house's Gordium: This house has no ... tick); 0 where within 1/16 in.
  A door to the outside isn't measured: the ground or landing outside a door isn't read yet.

Lengths in inches, as interior/ reads them. Plain code, no AI.
"""

from model_measurement import fire_rating
from model_measurement.interior.doors import DRAWN, clear_height, clear_width, stated_clear
from model_measurement.interior.read import name_of, tidy
from model_measurement.interior.rooms import floor_elevation
from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes.floor import EXIT_KINDS, OUTSIDE, SAME, USES, _reader
from model_measurement.routes import dwelling_units, room_use, work_area
from model_measurement.routes.stops import Stop

KIND = "means_of_egress_door"
SQ_IN = 144.0
CLOSET_MOST = 10.0                       # sq ft: 1010.1.1 exception 3, "storage closets less than 10 square feet"
LEAVES = (1, 2)
SIZES = ("moe_door_clear_width", "moe_door_clear_height")
SWINGING = {"side_hinged": True, "sliding": False, "folding": False, "pocket": False}   # 1010.1.2's door types
# (latched, panic hardware, electric lock): 1010.2.8 (review round 1 of group 6e: an electric lock released by the
# panic hardware is a lock other than panic hardware, allowed only by exception 2 in Groups A and E)
HARDWARE = {"panic": (True, True, False), "panic_electric": (True, True, True), "latch": (True, False, None),
            "none": (False, False, False)}
HARDWARE_MEASURES = ("moe_door_latched", "moe_door_panic_hardware", "moe_door_electric_lock")


def door_parts(description, floor, toward=None, serves=None) -> list | None:
    """Every door's part, in the description's order; None where the doors (or the description) can't be read.
    `toward`: each door's egress side (routes/__init__ _egress_sides); `serves`: whose egress passes through it
    (routes/serves.py), for the checker to add their occupant loads up (design_checker/occupant_load.py)."""
    if not isinstance(description, dict):
        return None
    doors = description.get("doors")
    if not isinstance(doors, list) or not all(isinstance(d, dict) for d in doors):
        return None
    try:
        reader = _reader(description)
    except Stop:
        return None
    rooms = {r["id"]: r for r in (description.get("rooms") if isinstance(description.get("rooms"), list) else [])
             if isinstance(r, dict) and isinstance(r.get("id"), str)}
    read = {}                                         # room id -> Room (None: known, not read), across every story
    for story in floor.stories.values():
        read.update(story.rooms)
    unknown = {u.get("id") for u in (description.get("unknown_spaces") if isinstance(description.get(
        "unknown_spaces"), list) else []) if isinstance(u, dict) and isinstance(u.get("id"), str)}
    levels = set(floor.stories)
    level_names = {lv.get("id"): name_of(lv) for key in ("levels", "all_levels") for lv in
                   (description.get(key) if isinstance(description.get(key), list) else [])
                   if isinstance(lv, dict) and isinstance(lv.get("id"), str)}
    level_names.update({k: st.name for k, st in floor.stories.items()})
    out, seen = [], set()
    for n, item in enumerate(doors, 1):
        did = item.get("id")
        pid = did if isinstance(did, str) and did.strip() and did not in seen else f"door #{n}"
        seen.add(pid)
        part = {"id": pid, "name": name_of(item)}
        if isinstance(item.get("level"), str) and item["level"] in levels:
            part["within"] = item["level"]
        part.update(measures={}, not_measured={}, more={})
        _sizes(part, item, reader)
        _leaves(part, item)
        _sides(part, item, rooms, read, unknown)
        _operation(part, item)
        _swing(part, item, (toward or {}).get(did) if isinstance(did, str) else None)
        _serves(part, (serves or {}).get(did) if isinstance(did, str) else None, rooms, level_names)
        _hardware(part, item)
        _fire_rating(part, item)
        _wall_rating(part, item)
        _within_unit(part, item, rooms, floor)
        _encroachment(part, item)
        out.append(part)
    return out


def _fire_rating(part, item) -> None:
    """`moe_door_fire_rating_hours` (the building facts' marks, PR D): the door type's Fire Rating as the architect
    typed it (the description's `fire_rating`), read as a duration (model_measurement.fire_rating). Not given, or not a
    duration Gordium reads: not measured, so a rule asking it needs review, never a pass or a fail."""
    got = item.get("fire_rating")
    if got is None:
        part["not_measured"]["moe_door_fire_rating_hours"] = Stop("door_fire_rating_not_given", name=part["name"]).reason
        part["not_measured"]["moe_door_fire_rating_minutes"] = part["not_measured"]["moe_door_fire_rating_hours"]
    elif (n := fire_rating.minutes(got)) is not None:
        part["measures"]["moe_door_fire_rating_hours"] = n / 60          # hours, as Table 716.1(2) states them
        part["measures"]["moe_door_fire_rating_minutes"] = n              # minutes, as 716.2.2.1 states its 20
        part["more"]["fire_rating"] = got
    else:
        part["not_measured"]["moe_door_fire_rating_hours"] = Stop("door_fire_rating_not_read", name=part["name"],
                                                                    got=_quoted(got)).reason
        part["not_measured"]["moe_door_fire_rating_minutes"] = part["not_measured"]["moe_door_fire_rating_hours"]


def _wall_rating(part, item) -> None:
    """`moe_door_wall_rating_hours`: the Fire Rating of the wall the door is in, as the architect typed its wall type's
    (the description's `wall_fire_rating`), read as a duration: Table 716.1(2) reads a door's required rating from the
    wall it is in, never the weakest wall of its room (review round 1 of PR D). Not given or not read: not measured."""
    got = item.get("wall_fire_rating")
    if got is None:
        part["not_measured"]["moe_door_wall_rating_hours"] = Stop("door_wall_rating_not_given", name=part["name"]).reason
    elif (n := fire_rating.minutes(got)) is not None:
        part["measures"]["moe_door_wall_rating_hours"] = n / 60
        part["more"]["wall_fire_rating"] = got
    else:
        part["not_measured"]["moe_door_wall_rating_hours"] = Stop("door_wall_rating_not_read", name=part["name"],
                                                                    got=_quoted(got)).reason


# the unit count's refusals about a room carrying no unit mark (dwelling_units._marked's last checks), which leave the
# units the marks do name as named
UNMARKED_ROOM = frozenset({"units_mark_left_out", "units_exit_function", "units_mark_hall_function"})


def _unit_name(room):
    """The unit a room's mark names, exactly as the unit count reads it (dwelling_units._name: spacing made single,
    capitals kept), None where it carries no mark, or the Stop where its mark isn't one name (unreadable, several)."""
    try:
        return dwelling_units._name((room or {}).get(dwelling_units.UNIT), name_of(room or {}))
    except Stop as s:
        return s


def _within_unit(part, item, rooms, floor) -> None:
    """`moe_door_within_dwelling_unit` (1005.7.1 exception 2: "doors within individual dwelling units and sleeping
    units of Group R-2 occupancies and dwelling units of Group R-3 occupancies"): yes only where both sides are rooms
    of the door's story whose unit marks name one unit, and that story's marks pass the unit count's own checks
    (dwelling_units._marked: no two marks alike but for spacing or capitals, none on an exit, each unit's rooms joined,
    not every room of it a use no dwelling has; review round 1); no where a side is outside or the two marks name two
    units; otherwise not measured (an unmarked side may be the unit's own room: a blank is never a No)."""
    sides = item.get("sides")
    name = part["name"]
    if not isinstance(sides, list) or len(sides) != 2 or not all(isinstance(s, str) for s in sides):
        part["not_measured"]["moe_door_within_dwelling_unit"] = Stop("door_sides_not_read", name=name).reason
        return
    if OUTSIDE in sides:
        part["measures"]["moe_door_within_dwelling_unit"] = False
        return
    units = [_unit_name(rooms.get(s)) for s in sides]
    bad = next((u for u in units if isinstance(u, Stop)), None)
    if bad is not None:                                  # a mark there, but not one unit's name (review round 3)
        part["not_measured"]["moe_door_within_dwelling_unit"] = bad.reason
        return
    if all(units) and units[0] == units[1]:
        from model_measurement.routes import _is_exit        # the routes' own exit test (imported here: no cycle)
        level = item.get("level")
        story = floor.stories.get(level) if floor is not None and isinstance(level, str) else None
        if story is None or not all(s in story.rooms for s in sides):
            part["not_measured"]["moe_door_within_dwelling_unit"] = Stop("door_unit_side_off_story", name=name).reason
            return
        if story.stops:                                  # a room of it not read (as units_on refuses: review round 2)
            part["not_measured"]["moe_door_within_dwelling_unit"] = Stop(
                "story_not_measured", reasons="; ".join(story.stops)).reason
            return
        try:
            dwelling_units._marked(story, rooms, _is_exit)
        except Stop as s:
            # the count's checks of what the marks name (two marks alike, one on an exit, a unit's rooms apart, a unit
            # of uses no dwelling has) say whether these two rooms are one dwelling unit; those of a room left unmarked
            # count the units, not this door's (an unmarked stair room beside them changes neither room's unit)
            if s.key not in UNMARKED_ROOM:
                part["not_measured"]["moe_door_within_dwelling_unit"] = s.reason
                return
        part["measures"]["moe_door_within_dwelling_unit"] = True
        part["more"]["dwelling_unit"] = units[0]
    elif all(units) and "".join(units[0].casefold().split()) == "".join(units[1].casefold().split()):
        # "Apt 1" and "APT1": one unit or two isn't known, as the count refuses them (review round 2)
        part["not_measured"]["moe_door_within_dwelling_unit"] = Stop(
            "units_mark_alike", names=", ".join(sorted(units))).reason
    elif all(units):
        part["measures"]["moe_door_within_dwelling_unit"] = False
    else:
        part["not_measured"]["moe_door_within_dwelling_unit"] = Stop("door_unit_not_marked", name=name).reason


def _encroachment(part, item) -> None:
    """`moe_door_encroachment_most` (1005.7.1): 0 for a pocket door, which slides into its wall and so never reaches
    into the width beside it, open or part open. Any other door: not measured (a swinging door's leaf, its hinge side
    and how far it opens, 90 or 180 degrees, aren't sent; a sliding door may run on the face of a wall; a folding one
    folds out into the opening), never a guess."""
    got = item.get("operation")
    if got == "pocket":
        part["measures"]["moe_door_encroachment_most"] = 0.0
    elif got is None:
        part["not_measured"]["moe_door_encroachment_most"] = Stop("door_operation_not_given", name=part["name"]).reason
    else:
        part["not_measured"]["moe_door_encroachment_most"] = Stop("door_encroachment_not_read",
                                                                  name=part["name"]).reason


def floor_steps(doors: list, description: dict, floor, holding, ways=()) -> None:
    """Each door part's `moe_door_floor_step` (1010.1.4: "a floor or landing on each side of a door. Such floor or
    landing shall be at the same elevation on each side of the door. Landings shall be level"), once the routes have
    read the floors: the inches between the floors either side, each a room read on the door's own level, its one
    elevation confirmed by the host against the slab under the whole room, level, every part of it on a slab, no
    change in level read in it, no ramp, alternating tread device or ship's ladder not ruled out (`ways`: each one's
    words and whether it is drawn), and no flight standing in it (`holding`: stair_rooms.rooms_holding_stairs; None,
    not known, measures none). 0 where the two are within 1/16 in (SAME). Anything else: not measured, with why: a side's
    own floor first, then where the flights stand (review round 1: one room's floor not confirmed leaves every
    flight unplaced, which is the architect's to fix, so said so, naming that room)."""
    items = {r["id"]: r for r in (description.get("rooms") if isinstance(description.get("rooms"), list) else [])
             if isinstance(r, dict) and isinstance(r.get("id"), str)}
    blank = next((r for r in items.values() if r.get("floor_elevation") is None), None)

    def unplaced(name):
        if blank is not None:
            return Stop("door_step_stairs_floor_unconfirmed", name=name, room=name_of(blank)).reason
        return Stop("door_step_stairs_unplaced", name=name).reason
    read = {}
    for story in floor.stories.values():
        read.update(story.rooms)
    try:
        reader = _reader(description)
    except Stop:
        reader = None
    given = description.get("doors") if isinstance(description.get("doors"), list) else []
    # door_parts gives one part per door, in order: paired by place, so a door with no id or a repeated one is its own
    # (review round 3)
    paired = list(zip(doors, given)) if doors is not None and len(doors) == len(given) else []
    for part, item in paired or [(p, None) for p in doors or []]:
        name, why = part["name"], part["not_measured"]
        item = item if isinstance(item, dict) else None
        sides = (part.get("more") or {}).get("sides")
        if item is None or not sides:
            why["moe_door_floor_step"] = Stop("door_sides_not_read", name=name).reason
            continue
        if OUTSIDE in sides:
            why["moe_door_floor_step"] = Stop("door_step_outside", name=name).reason
            continue
        # each side's own floor first, both sides, then where the flights stand (review round 2)
        got = [_floor_of(side, item, items, read, reader, name) for side in sides]
        stop = next((g for g in got if isinstance(g, str)), None)
        if stop is None and ways:                        # a ramp, alternating tread device or ship's ladder not
            # ruled out may stand at the door, its floor there the way's, not the room's (review round 3: as the routes'
            # loads read them, routes._ways_not_ruled_out)
            drawn = [w for w, d in ways if d]
            stop = (Stop("door_step_way_drawn", name=name, ways=", ".join(drawn)) if drawn else
                    Stop("door_step_way_unplaced", name=name, ways=", ".join(w for w, _ in ways))).reason
        if stop is None:
            stop = next((w for w in (_stair_beside(side, items, holding, name, unplaced(name)) for side in sides)
                         if w is not None), None)
        if stop is not None:
            why["moe_door_floor_step"] = stop
            continue
        step = abs(got[0] - got[1])
        part["measures"]["moe_door_floor_step"] = 0.0 if step <= SAME else tidy(step)


def _floor_of(side, item, items, read, reader, name):
    """The confirmed, level floor elevation (in) of the room on one side of the door, or why not (a reason's words)."""
    raw, room = items.get(side), read.get(side)
    if raw is None or room is None or reader is None:
        return Stop("door_step_room_not_read", name=name, room=name_of(raw) if raw else side).reason
    rname = name_of(raw)
    if not isinstance(item.get("level"), str):
        return Stop("door_level_not_given", name=name).reason
    if raw.get("level") != item.get("level"):
        return Stop("door_step_other_level", name=name, room=rname).reason
    if raw.get("floor_elevation") is None:
        return Stop("door_step_floor_unconfirmed", name=name, room=rname).reason
    if room.slope or room.unconfirmed is not None or room.level_reading:
        return Stop("door_step_floor_not_level", name=name, room=rname).reason
    try:
        return floor_elevation(raw, reader)
    except InteriorStop:
        return Stop("door_step_floor_unconfirmed", name=name, room=rname).reason


def _stair_beside(side, items, holding, name, unplaced):
    """Why the floor of one side may be a stair's step or landing (None: it isn't): where the flights stand isn't
    known, or one stands in the side's room."""
    if holding is None:
        return unplaced
    if side in holding:
        return Stop("door_step_stair_room", name=name, room=name_of(items[side])).reason
    return None


def _quoted(v) -> str:
    return f"\u201c{v}\u201d" if isinstance(v, str) else repr(v)


def enclosure_sides(doors: list, spaces: list, corridors: list, exit_rooms=frozenset(), stair_rooms=None,
                    not_occupied=frozenset()) -> None:
    """Each door part's sides as Table 716.1(2) reads them (the building facts' marks, PR D), once the spaces and
    corridors are measured: `moe_door_in_exit_enclosure` (a side is itself an exit: a space with `space_is_exit`, or a
    room a door marked an exit enclosure or exit passageway enters, `exit_rooms`, a corridor-marked passageway too), and
    `moe_door_corridor_rating_hours` (the larger of its corridor sides' stated `corridor_fire_rating_hours`). A side
    whose exit status isn't known, or that is read on another story than the door (a room drawn taller than its story),
    leaves the measure not measured, never a guess; outside is no enclosure. The wall the door is in has its own
    measure (`moe_door_wall_rating_hours`, _wall_rating), never an enclosure's weakest wall (review round 1 of PR D).
    `stair_rooms`: the rooms a flight stands in (stair_rooms.rooms_holding_stairs; None: not worked out), and
    `not_occupied` the rooms stated not occupied: a side that isn't an exit but is one of those may be a shaft or a
    stairway's enclosure (Table 716.1(2)'s rows for shafts), so it never makes the door "not in an enclosure" (review
    round 2 of PR D)."""
    space_by = {p["id"]: p for p in spaces or []}
    for p in spaces or []:                  # an enclosed area said with its story's: that part, by the area's own id
        for aid in (p.get("more") or {}).get("enclosed_areas") or []:
            if isinstance(aid, str):
                space_by.setdefault(aid, p)
    corridor_by = {}
    for c in corridors or []:
        corridor_by.setdefault(c["id"], c)              # a corridor's first part holds its stated facts
    for part in doors or []:
        sides = (part.get("more") or {}).get("sides")
        m, why, name = part["measures"], part["not_measured"], part["name"]
        # the rating Table 716.1(2) asks of this door: never measured yet (which wall the door is in, and what that
        # wall is, are read from the model's rooms, which no pass rests on; the coordinator's redesign of PR D)
        part["not_measured"]["moe_door_required_rating_hours"] = Stop("door_required_rating_unread", name=name).reason
        if not sides:
            reason = Stop("door_sides_not_read", name=name).reason
            for k in ("moe_door_in_exit_enclosure", "moe_door_corridor_rating_hours"):
                why[k] = reason
            continue
        exits, open_exit = [], None
        corridor_ratings, open_corridor = [], None
        inside = [s for s in sides if s != OUTSIDE]
        if (part.get("more") or {}).get("exit_kind") == "horizontal_exit":
            # a horizontal exit's separation is a 2-hour fire barrier (1026.2), never a corridor's wall
            open_corridor = Stop("door_horizontal_exit", name=name).reason
        if open_corridor is None and len(inside) > 1 and all(s in corridor_by and s not in exit_rooms for s in inside):
            # across a corridor or between two (a cross-corridor door, a horizontal exit): not in a corridor's wall, so
            # never the corridor row's 20 minutes on its say, nor a fail (review round 4 of PR D)
            open_corridor = Stop("door_between_corridors", name=name).reason
        for side in sides:
            if side == OUTSIDE:
                continue
            if side in corridor_by:
                c = corridor_by[side]
                if side in exit_rooms:                    # an exit passageway marked corridor: an exit all the same
                    exits.append(side)
                elif stair_rooms is None or side in stair_rooms:
                    # a corridor a flight stands in (a stair hall), or may: it may be a stair's enclosure, so the door
                    # is never read as in no enclosure's wall (the second skeptics' check of PR D)
                    open_exit = open_exit or Stop("door_side_may_be_shaft", name=name, room=c["name"]).reason
                if c.get("within") != part.get("within"):
                    open_corridor = open_corridor or Stop("door_side_other_story", name=name, room=c["name"]).reason
                elif "corridor_fire_rating_hours" in c["measures"]:
                    corridor_ratings.append(c["measures"]["corridor_fire_rating_hours"])
                else:
                    open_corridor = open_corridor or Stop("door_side_rating_unknown", name=name, room=c["name"],
                                                          what="corridor walls",
                                                          reason=c["not_measured"].get("corridor_fire_rating_hours",
                                                                                       "not stated")).reason
                continue
            p = space_by.get(side)
            if p is not None and p.get("within") != part.get("within"):
                open_exit = open_exit or Stop("door_side_other_story", name=name, room=p["name"]).reason
            elif side in exit_rooms or (p is not None and p["measures"].get("space_is_exit") is True):
                exits.append(side)
            elif p is None or "space_is_exit" not in p["measures"]:
                open_exit = open_exit or Stop("door_side_exit_unknown", name=name,
                                              room=p["name"] if p else side).reason
            elif stair_rooms is None or side in stair_rooms or side in not_occupied:
                open_exit = open_exit or Stop("door_side_may_be_shaft", name=name, room=p["name"]).reason
                # a shaft's wall asks its own rating (Table 716.1(2)'s shaft rows), never the corridor row's
                open_corridor = open_corridor or open_exit
        # a side known an exit settles it yes; else any side unknown leaves it not measured. Both sides exits (a stair
        # into an exit passageway): 1023.3.1 may make them one enclosure with no separation between, so whether the
        # door is in an enclosure's wall isn't known (review round 4 of PR D)
        if len(set(exits)) > 1:
            why["moe_door_in_exit_enclosure"] = Stop("door_between_exits", name=name).reason
        elif exits:
            m["moe_door_in_exit_enclosure"] = True
        elif open_exit is None:
            m["moe_door_in_exit_enclosure"] = False
        else:
            why["moe_door_in_exit_enclosure"] = open_exit
        if corridor_ratings and open_corridor is None:
            m["moe_door_corridor_rating_hours"] = max(corridor_ratings)
        elif open_corridor:
            why["moe_door_corridor_rating_hours"] = open_corridor


def _sizes(part, item, reader) -> None:
    m, why = part["measures"], part["not_measured"]
    name = part["name"]
    try:
        maker = stated_clear(item, reader)
    except InteriorStop as s:
        for k in SIZES:
            why[k] = Stop("door_clear_not_read", name=name, reason=s.reason).reason
        return
    if maker is None:
        for k in SIZES:
            why[k] = Stop("door_no_stated_clear", name=name).reason
        return
    stated = {"width": tidy(maker["width"]), "height": tidy(maker["height"])}
    part["more"]["stated_clear"] = {**stated, "source": maker["source"]}
    # every other figure the description gives for a size must agree with the maker's (within 1/16 in), else the
    # size isn't measured: the drawn door (as the house reading draws it: its stops, hinge pin and closed leaf; its
    # threshold and head stop) and, for the width, the plan's clear width the routes pass it by. Where they agree, the
    # smallest counts (drawing noise read on the cautious side, as the house reading reads it). Never the larger of
    # two figures, and never a size taken from anything but the maker's within 1/16 in (review rounds 1 and 2 of
    # section group 6a: a door drawn 70 in high was measured at its stated 84; one drawn 79 31/32 in at its 80)
    plan = item.get("plan")
    others = {"width": [("plan", plan.get("clear_width") if isinstance(plan, dict) else None, None)],
              "height": []}
    for key, fn in (("width", clear_width), ("height", clear_height)):
        if any(item.get(k) is not None for k in DRAWN[key]):
            others[key].append(("drawing", None, fn))
    for key, name_ in (("width", "moe_door_clear_width"), ("height", "moe_door_clear_height")):
        why_not, least = None, stated[key]
        for where, value, fn in others[key]:
            if value is None and fn is None:
                continue
            try:
                got = tidy(fn(item, reader) if fn else reader.size(value, f"the door's {where} clear {key}"))
            except InteriorStop as s:
                why_not = Stop("door_clear_not_read", name=name, reason=s.reason).reason
                break
            part["more"][f"{where}_clear_{key}"] = got
            if abs(got - stated[key]) > SAME:
                why_not = Stop("door_clear_disagree", name=name, where=where, size=key, other=got,
                               stated=stated[key]).reason
                break
            least = min(least, got)          # within 1/16 in: the less favourable counts (review round 2)
        if why_not:
            why[name_] = why_not
        else:
            m[name_] = least


def _leaves(part, item) -> None:
    got = item.get("leaves")
    if got is None:
        part["not_measured"]["moe_door_leaves"] = Stop("door_leaves_not_given", name=part["name"]).reason
    elif isinstance(got, bool) or got not in LEAVES:
        part["not_measured"]["moe_door_leaves"] = Stop("door_leaves_not_read", name=part["name"], got=got).reason
    else:
        part["measures"]["moe_door_leaves"] = int(got)


def _operation(part, item) -> None:
    """`moe_door_swinging` (section group 6b, 1010.1.2): side-hinged is a swinging door; sliding, folding and pocket
    doors aren't; `other` may be a pivoted or balanced door (swinging) or not: not measured."""
    got = item.get("operation")
    if got is None:
        part["not_measured"]["moe_door_swinging"] = Stop("door_operation_not_given", name=part["name"]).reason
    elif got == "other":
        part["not_measured"]["moe_door_swinging"] = Stop("door_operation_other", name=part["name"]).reason
    elif got in SWINGING:
        part["measures"]["moe_door_swinging"] = SWINGING[got]
    else:
        part["not_measured"]["moe_door_swinging"] = Stop(
            "door_clear_not_read", name=part["name"],
            reason=f"its operation is given as {got!r}, not one of side_hinged, sliding, folding, pocket, other").reason


def _swing(part, item, toward) -> None:
    """`moe_door_swings_with_egress` (section group 6b, 1010.1.2.1): the side the door swings into (`swings_into`,
    stated) is the side egress travel goes into through it (the routes: model_measurement/routes/__init__.py
    _egress_sides). Either one not known: not measured."""
    m, why = part["measures"], part["not_measured"]
    name = part["name"]
    into, sides = item.get("swings_into"), item.get("sides")
    if into is None:
        why["moe_door_swings_with_egress"] = Stop("door_swing_not_given", name=name).reason
        return
    if not isinstance(sides, list) or not isinstance(into, str) or into not in sides:
        why["moe_door_swings_with_egress"] = Stop("door_swing_not_read", name=name, got=into).reason
        return
    part["more"]["swings_into"] = into
    if isinstance(toward, Stop):
        why["moe_door_swings_with_egress"] = toward.reason
    elif toward is None:
        why["moe_door_swings_with_egress"] = Stop("door_not_on_routes", name=name).reason
    else:
        part["more"]["egress_into"] = toward
        m["moe_door_swings_with_egress"] = into == toward


def _serves(part, got, rooms=None, levels=None) -> None:
    """Whose egress passes through the door (routes/serves.py), for `moe_door_occupant_load`: `more["egress_through"]`
    {"may": room ids, "must": room ids, "outside": room ids}, which design_checker/occupant_load.py adds the rooms'
    loads of; or why it isn't known (not measured). A door on the path from where another story's occupants arrive (a
    stair or other way between stories standing in a room of its `may`, or an exit stair discharging through them) to
    an exit or its discharge (1004.2.3, 1005.4, 1005.6, 1028.2) says so too, `egress_through["other_levels"]`: the
    rooms they arrive in, the levels above and below theirs may come from, and the ways that may stand anywhere
    (serves.Serves); every other door keeps its own story's rooms alone. Its load isn't worked out from this story's
    rooms (not measured, naming the rooms and levels by their names, and the ticks that rule out a way that may stand
    anywhere where only such a way brings them)."""
    name = part["name"]
    if got is None:
        part["not_measured"]["moe_door_occupant_load"] = Stop("door_load_not_on_routes", name=name).reason
    elif isinstance(got, Stop):
        part["not_measured"]["moe_door_occupant_load"] = got.reason
    else:
        part["more"]["egress_through"] = {"may": list(got.may), "must": list(got.must), "outside": list(got.outside)}
        if got.other_levels:
            part["more"]["egress_through"]["other_levels"] = {
                "rooms": list(got.other_levels), "placed": list(got.placed), "above": list(got.above),
                "below": list(got.below), "unplaced": list(got.unplaced), "one_way": got.one_way,
                "beside": list(got.beside)}
            part["not_measured"]["moe_door_occupant_load"] = other_levels_reason(name, got, rooms or {}, levels or {})


def other_levels_reason(name, got, rooms: dict, levels: dict) -> str:
    """Why another story's occupants may pass through the door, in words: the rooms they may arrive in (by name), the
    levels they may come from, and, where no placed stair or exit brings them (only a way that may stand anywhere),
    the ticks that rule those ways out."""
    def said(ids, names):
        return ", ".join(names.get(i, i) for i in ids)
    rooms_named = {k: name_of(v) for k, v in rooms.items()}
    if got.placed and not got.unplaced:
        how = Stop("door_load_other_levels", name=name, rooms=said(got.placed, rooms_named)).reason
    else:   # a way that may stand anywhere: its words name the tick that settles it (the live re-check of #520:
        #     with the stairs not all given, every room is "placed" and the tick was never named)
        how = Stop("door_load_other_levels_unplaced", name=name, ways=_or(got.unplaced) or "a way between stories",
                   rooms=said(got.other_levels, rooms_named)).reason
    flat = [x for g in got.above + got.below for x in g] + list(got.beside)
    come = list(dict.fromkeys(flat))
    return how + (Stop("door_load_from_levels", levels=said(come, levels)).reason if come else "")


def _or(words) -> str:
    words = list(words)
    if not words:
        return ""
    return words[0] if len(words) < 2 else ", ".join(words[:-1]) + " or " + words[-1]


def _hardware(part, item) -> None:
    """`moe_door_latched`, `moe_door_panic_hardware` and `moe_door_electric_lock` (section group 6e, 1010.2.8) from
    the description's `hardware`: panic (latched by panic or fire exit hardware only), panic_electric (that, and an
    electric lock it releases), latch (latched by something else: whether electrically isn't asked) or none. Not
    given or not one of those: none measured, so a rule asking them needs review, never a pass."""
    got = item.get("hardware")
    if isinstance(got, str) and got in HARDWARE:
        for k, v in zip(HARDWARE_MEASURES, HARDWARE[got]):
            if v is None:
                part["not_measured"][k] = Stop("door_electric_lock_not_asked", name=part["name"]).reason
            else:
                part["measures"][k] = v
        return
    if got is None:
        reason = Stop("door_hardware_not_given", name=part["name"]).reason
    else:
        reason = Stop("door_hardware_not_read", name=part["name"], got=got).reason
    for k in HARDWARE_MEASURES:
        part["not_measured"][k] = reason


NO_USE = object()                                 # a side with no use marked: said once both sides are read (_no_use)


def _no_use(name, rooms) -> str:
    """Why a door's side to a corridor isn't known when no use is marked on a side: that room, by its use read from
    its function where one is (room_use.py), or both rooms where neither side has a use marked (the cold review's
    finding 5, 2026-12-02: the reason named only the room with a reading, its card only that room)."""
    if len(rooms) == 1:
        r = rooms[0]
        return (Stop("door_side_use_read", name=name, room=name_of(r), reading=room_use.reading(r)).reason
                if room_use.read_use(r) else Stop("door_side_no_use", name=name, room=name_of(r)).reason)
    if not any(room_use.read_use(r) for r in rooms):
        return Stop("door_side_no_use", name=name, room=name_of(rooms[0])).reason   # as before: no reading
    each = "; ".join(f"{name_of(r)}, {room_use.reading(r)}" if room_use.read_use(r) else f"{name_of(r)} has no use given"
                     for r in rooms)
    return Stop("door_sides_no_use", name=name, a=name_of(rooms[0]), b=name_of(rooms[1]), each=each).reason


def _sides(part, item, rooms, read, unknown) -> None:
    m, why = part["measures"], part["not_measured"]
    name = part["name"]
    kind = item.get("exit_kind")
    if kind is None:
        m["moe_door_exit"] = False
    elif isinstance(kind, str) and kind in EXIT_KINDS:
        m["moe_door_exit"] = True
        part["more"]["exit_kind"] = kind
    else:
        why["moe_door_exit"] = Stop("door_exit_kind_not_read", name=name, got=kind).reason
    sides = item.get("sides")
    if not isinstance(sides, list) or len(sides) != 2 or not all(isinstance(s, str) and s.strip() for s in sides):
        reason = Stop("door_sides_not_read", name=name).reason
        for k in ("moe_door_exterior", "moe_door_to_corridor", "moe_door_to_room_under_10_sf"):
            why[k] = reason
        return
    part["more"]["sides"] = list(sides)
    m["moe_door_exterior"] = OUTSIDE in sides
    corridor, small, open_corridor, open_small = False, False, None, None
    no_use = []                                   # the sides with no use marked, each (side, its use read or None)
    for side in sides:
        if side == OUTSIDE:
            continue
        if side in unknown or side not in rooms:
            what = "an enclosed space with no room drawn in it" if side in unknown else "not a room given"
            open_corridor = open_small = Stop("door_side", name=name, side=side, what=what).reason
            continue
        use = rooms[side].get("use")
        if use == "corridor":
            corridor = True
        elif use is None:                         # it may be a corridor (a use read from its function never rules
            no_use.append(side)                   # one out: room_use.py)
            open_corridor = open_corridor or NO_USE
        elif not (isinstance(use, str) and use in USES):   # "Corridor", "corridor ", 5: never read as no corridor
            open_corridor = open_corridor or Stop("door_side_use_not_read", name=name, room=name_of(rooms[side]),
                                                  got=use).reason
        room = read.get(side)
        if room is None:
            open_small = open_small or Stop("door_side_room_not_read", name=name, room=name_of(rooms[side])).reason
        elif room.outline.area / SQ_IN < CLOSET_MOST:
            small = True
    # a side known yes settles it yes; else any side unknown leaves it not measured
    if corridor or open_corridor is None:
        m["moe_door_to_corridor"] = corridor
    else:
        if open_corridor is NO_USE:
            open_corridor = _no_use(name, [rooms[s] for s in no_use])
            if any(room_use.read_use(rooms[s]) for s in no_use):   # the rooms whose Gordium: Use its card asks
                part["more"]["moe_door_to_corridor"] = {work_area.UNMARKED: no_use}   # (panel_data.causes)
        why["moe_door_to_corridor"] = open_corridor
    if small or open_small is None:
        m["moe_door_to_room_under_10_sf"] = small
    else:
        why["moe_door_to_room_under_10_sf"] = open_small


__all__ = ["door_parts", "floor_steps", "KIND"]
