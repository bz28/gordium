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

Lengths in inches, as interior/ reads them. Plain code, no AI.
"""

from model_measurement import fire_rating
from model_measurement.interior.doors import DRAWN, clear_height, clear_width, stated_clear
from model_measurement.interior.read import name_of, tidy
from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes.floor import EXIT_KINDS, OUTSIDE, SAME, USES, _reader
from model_measurement.routes import room_use, work_area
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


def _quoted(v) -> str:
    return f"\u201c{v}\u201d" if isinstance(v, str) else repr(v)


def enclosure_sides(doors: list, spaces: list, corridors: list, exit_rooms=frozenset(), stair_rooms=None,
                    not_occupied=frozenset(), units=None) -> None:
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
    round 2 of PR D).

    `units`: each room's unit mark (Gordium: Unit) as routes.dwelling_units reads one name, by room id (a Stop where
    the mark isn't one name; no entry where none is given). With it, `moe_door_corridor_unit_wall` (GOD-95): the door
    is in the wall between a rated corridor and a room of a dwelling unit, as the rooms show it, so the only roles
    its wall may have beside the corridor's are ones a building statement rules out (a fire wall, another fire
    barrier or fire partition: an elevator lobby's, units' 1-hour separations taken for 907.2.9.1's exception 1, 708.1
    item 7; the rule reads those). True only where the door has exactly two sides, both
    rooms on its story: one a corridor with a stated rating above 0, no unit mark, no exit and no flight in it; the
    other a room marked one dwelling unit, known no exit, not stated not occupied and holding no flight. Never
    false: anything else leaves it not measured, with its reason."""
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
        # wall is, are read from the model's rooms, which no pass rests on; the coordinator's redesign of PR D). The
        # corridor door rule's one other way to pass is moe_door_corridor_unit_wall with the building's statements
        # (GOD-95: the architect's marks and the door's two rooms, never a room's walls)
        part["not_measured"]["moe_door_required_rating_hours"] = Stop("door_required_rating_unread", name=name).reason
        if not sides:
            reason = Stop("door_sides_not_read", name=name).reason
            for k in ("moe_door_in_exit_enclosure", "moe_door_corridor_rating_hours", "moe_door_corridor_unit_wall"):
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
        _corridor_unit_wall(part, sides, space_by, corridor_by, exit_rooms, stair_rooms, not_occupied, units)


def _corridor_unit_wall(part, sides, space_by, corridor_by, exit_rooms, stair_rooms, not_occupied, units) -> None:
    """`moe_door_corridor_unit_wall` (enclosure_sides' words): measured True, or not measured with the first reason
    it can't be. BCNYS 420.2 (p.127) makes fire partitions of the walls between dwelling units, or between them and
    sleeping units or other occupancies, never of a unit's wall to its own building's corridor: that wall is the
    corridor's (708.1 item 3, 1020.2), whose doors Table 716.1(2) rates 20 minutes, unless the building takes another
    role for it (708.1 item 7: units' 1-hour separations from common areas taken for 907.2.9.1's exception 1), which
    the rule's statement rules out. A room marked a unit can't be a 1028.2 exception 2 vestibule either (2.4: used
    only for means of egress)."""
    name, m, why = part["name"], part["measures"], part["not_measured"]
    key = "moe_door_corridor_unit_wall"
    if (part.get("more") or {}).get("exit_kind") == "horizontal_exit":
        why[key] = Stop("door_horizontal_exit", name=name).reason
        return
    inside = [s for s in sides if s != OUTSIDE]
    if len(sides) != 2 or len(set(inside)) != 2:
        why[key] = Stop("door_not_corridor_unit", name=name, what="it doesn't join exactly two rooms").reason
        return
    corridor = [s for s in inside if s in corridor_by]
    if len(corridor) != 1:
        why[key] = Stop("door_not_corridor_unit", name=name,
                        what="it doesn't join one corridor to one room that isn't a corridor").reason
        return
    c, other = corridor_by[corridor[0]], next(s for s in inside if s not in corridor_by)
    p = space_by.get(other)
    unit = (units or {}).get(other)
    named = p["name"] if p else other
    if stair_rooms is None:
        reason = Stop("door_not_corridor_unit", name=name, what="where the stairs stand isn't worked out").reason
    elif c.get("within") != part.get("within") or p is None or p.get("within") != part.get("within"):
        reason = Stop("door_not_corridor_unit", name=name, what="a side isn't read on the door's story").reason
    elif not (c["measures"].get("corridor_fire_rating_hours") or 0) > 0:
        reason = Stop("door_not_corridor_unit", name=name,
                      what=f"the corridor {c['name']} isn't stated rated (its corridor fire rating)").reason
    elif (corridor[0] in exit_rooms or corridor[0] in stair_rooms or (units or {}).get(corridor[0]) is not None
          or corridor[0] in not_occupied):                   # stated not occupied: may be a shaft (review round 17)
        reason = Stop("door_not_corridor_unit", name=name,
                      what=f"the corridor {c['name']} is an exit, holds a flight, carries a unit mark or is stated "
                           "not occupied").reason
    elif isinstance(unit, Stop):
        reason = unit.reason
    elif not isinstance(unit, str):
        reason = Stop("door_not_corridor_unit", name=name,
                      what=f"{named} isn't marked a dwelling unit's room (Gordium: Unit)").reason
    elif (other in exit_rooms or p["measures"].get("space_is_exit") is not False or other in stair_rooms
          or other in not_occupied):
        reason = Stop("door_not_corridor_unit", name=name,
                      what=f"{named} may be an exit, holds a flight or is stated not occupied").reason
    else:
        m[key] = True
        return
    why[key] = reason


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


__all__ = ["door_parts", "KIND"]
