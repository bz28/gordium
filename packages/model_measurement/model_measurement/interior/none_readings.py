"""What the model shows none of, as readings for the architect to confirm (GOD-97; docs/decisions/
2026-12-21_none_as_reading.md). Plain code, no AI.

    readings(description) -> {kind: words}   # e.g. {"basement": "the ground read outside 35 openings ..."}

A reading is never a claim. The description's `has_none` (the architect's ticks) is what the rules read; a reading here
settles nothing. It goes back to the Revit Setup form, which offers it beside the tick ("Read from the model: none ·
<words>"), and only the architect's click states it: then it is their tick, read as any other. So a model that leaves a
basement out, or draws a ramp as a sloped floor, can never pass a rule through a reading (the coordinator's rule 3,
2026-12-21: every "none" is a reading the architect confirms; has_none.py: "absence is only ever stated").

A kind is read only where the description already claims nothing of it, and only where everything the model gives
agrees, so the offer is worth a click:
- basement (BCNYS 202 BASEMENT: "A story that is not a story above grade plane"; STORY ABOVE GRADE PLANE: "Any story
  having its finished floor surface entirely above grade plane ..."): the claim has_none.read would take beside the
  description (no room off the plan, no enclosed space of unknown use, no floor or stair foot below the ground given, no
  floor of rooms more than 4 ft below the way in); the ground given outside at least one opening, each value at or
  below the lowest floor of rooms; no level below that floor, and no stair whose foot is below it. Where the ground is
  read is said (only at the openings and doors where the host reads it, so the architect confirms the rest).
- alternating tread devices and ship's ladders: every stair given (`stairs`, the host's complete list: never
  `stairs_found`), the claim has_none.read would take (no list of the devices given), each flight measured, its risers
  at most RISER_MOST and its treads at least TREAD_LEAST: a stairway's own limits ([NY] RCNYS R318.7.5.1, R318.7.5.2), so each is measured as a stairway, held to more than either device is
  (a ship's ladder's limits, RCNYS R318.7.13 and BCNYS 1011.15.2: treads 5 in, risers 9 1/2 in). Under 50 degrees too,
  so none is an alternating tread device by its definition (BCNYS 202: "A device that has a series of steps between 50
  and 70 degrees ... from horizontal"). Neither code defines a ship's ladder by its angle, so that reading rests on the
  limits. A device the model doesn't draw as a stair (to a roof hatch, a loft) is what the architect's click confirms.
- ramp (BCNYS 202 RAMP: "A walking surface that has a running slope steeper than 1 unit vertical in 20 units
  horizontal"): the claim has_none.read would take; every room's floor read on its slab (`floor_elevation` given: the
  host reads it only where the slab tops under the room are found and none is steeper than 1:20, a ramp) and sloped
  1:20 or less (`floor_slope`), no enclosed space without a room, and the stairs given as every stair (`stairs`, no
  `stairs_not_complete`: the host's reasons a ramp, ladder or device may be drawn where it doesn't read one). What isn't a room (a walk or an entrance ramp
  outside) isn't read: the host's own read of its Ramp elements is said beside it (the Revit checklist offers this
  reading only where that read is sure and finds none), and the click confirms the rest.

The building checklist's facts (GOD-96), read "No" the same way, only where `building.<fact>` states nothing and no
door's exit mark shows or may show one: horizontal exits (every wall's rating given, none 2 hours or more, BCNYS
1026.2), exterior exit stairways (every stair stated, every flight in a room, none outdoors, the "no ramps" tick taken,
1027.3), accessory occupancies (one group stated, every room of it by its function or serving it, 508.2) and special
fire protectives (every door side-hinged; shutters, curtains and oversized doors are the click's, 716). The decision
note says what each needs and why.
"""

from __future__ import annotations

import math

from model_measurement.interior import has_none
from model_measurement.interior.read import INCHES

# a flight within these is measured as a stairway (the stair rules hold it), never one of the devices: 8 1/4 in risers
# and 9 in treads ([NY] RCNYS R318.7.5.1 "not more than 8 1/4 inches" and R318.7.5.2 "not less than 9 inches", the
# steepest stairway either New York code permits; the Building Code's own, 1011.5.2, are 7 in and 11 in) rise at 42.5
# degrees, under BCNYS 202's 50 for an alternating tread device
RISER_MOST = 8.25       # in
TREAD_LEAST = 9.0       # in
ATD_LEAST_DEGREES = 50.0

# BCNYS 202 RAMP and RCNYS R202 RAMP: "steeper than 1 unit vertical in 20 units horizontal"
WALKING_SLOPE_MOST = 1 / 20

KINDS = ("basement", "ramp", "alternating_tread_device", "ships_ladder")


def _feet(description: dict) -> float | None:
    """One of the description's units, in feet, or None where its units can't be read."""
    units = description.get("units")
    times, per = INCHES.get(units, (None, None)) if isinstance(units, str) else (None, None)
    return None if times is None else times / per / 12


def _claimed(description: dict) -> set:
    """The kinds the description states anything of (a claim taken, refused or said twice): never read again here."""
    given = description.get(has_none.KEY)
    return {e.get("kind") for e in given if isinstance(e, dict)} if isinstance(given, list) else set()


def _taken(description: dict, kind: str) -> bool:
    """Whether has_none.read would take a claim of `kind` beside the description (what may hide one, said nowhere)."""
    claims, _ = has_none.read({**description, has_none.KEY: [{"kind": kind, "source": "a reading (not stated)"}]})
    return kind in claims


def _basement(description: dict, ft: float) -> str | None:
    if not _taken(description, "basement"):
        return None                                    # the claim wouldn't be taken: nothing to offer
    if not isinstance(description.get("all_levels"), list) or not description["all_levels"]:
        return None                                    # the model's levels not read: a roomless one below isn't seen
    floors = has_none.room_floors(description)
    if not floors or len(floors) != len(has_none._rooms(description)):
        return None                                    # a room whose floor can't be placed could be the lowest
    low = min(z for _, z in floors)
    grounds, where = [], 0
    for o in description.get("openings") or []:
        g = o.get("ground_outside") if isinstance(o, dict) else None
        if g is None:
            continue
        got = [has_none._value(v) for v in (g if isinstance(g, list) else [g])]
        if not got or None in got:
            return None
        grounds += got
        where += 1
    if not grounds or max(grounds) > low:
        return None                                    # no ground read, or some ground above the lowest floor
    for key in ("levels", "all_levels"):
        for lv in description.get(key) or [] if isinstance(description.get(key), list) else []:
            z = has_none._value(lv.get("elevation")) if isinstance(lv, dict) else None
            if z is not None and z < low - 1e-9:
                return None                            # a level below the lowest rooms: a basement may be drawn roomless
    for st in description.get("stairs") or description.get("stairs_found") or []:
        z = has_none._value(st.get("bottom_elevation")) if isinstance(st, dict) else None
        if z is not None and z < low - 1e-9:
            return None
    drop = (low - max(grounds)) * ft * 12
    return (f"the lowest floor of rooms is {drop:.1f} in or more above the ground read outside {where} "
            f"{'opening' if where == 1 else 'openings'}, no level or stair is below it, and every room is read "
            "(BCNYS 202: a basement is a story not above grade plane)")


# what each device is, said after the stairs' reading (review round 3: a ship's ladder isn't defined by an angle)
_DEVICE_WORDS = {
    "alternating_tread_device": f"BCNYS 202: an alternating tread device is {ATD_LEAST_DEGREES:g} to 70 degrees",
    "ships_ladder": "a ship's ladder's treads may be 5 in, under a stairway's least, RCNYS R318.7.13.1",
}


def _stairs(description: dict) -> str | None:
    from model_measurement.interior.stairs import Flight
    from model_measurement.interior.read import Reader
    from model_measurement.interior.stops import Stop
    stairs = description.get("stairs")
    if not isinstance(stairs, list) or not stairs:
        return None                                    # no complete list of stairs (stairs_found, or none drawn)
    reader = Reader(description["units"])
    steepest = 0.0
    for st in stairs:
        if not isinstance(st, dict):
            return None
        try:
            f = Flight(st, reader)
            f.plan()
        except Stop:
            return None                                # a flight not measured: its shape isn't known
        riser, tread = max(f.risers), min(f.treads)
        if riser > RISER_MOST + 1e-9 or tread < TREAD_LEAST - 1e-9:
            return None
        steepest = max(steepest, math.degrees(math.atan2(riser, tread)))
    if steepest >= ATD_LEAST_DEGREES:
        return None
    n = len(stairs)
    return (f"each of the {n} {'flight' if n == 1 else 'flights'} drawn (every stair, as stated) is a stairway: risers "
            f"at most {RISER_MOST:g} in, treads at least {TREAD_LEAST:g} in, at most {steepest:.0f} degrees "
            "(a stairway's limits, RCNYS R318.7.5")


def _ramp(description: dict) -> str | None:
    rooms = has_none._rooms(description)
    if not rooms or not _taken(description, "ramp") or description.get("unknown_spaces"):
        return None
    if not isinstance(description.get("stairs"), list) or description.get("stairs_not_complete"):
        return None                                    # what may be a ramp the host doesn't read (a generic model, a
                                                       # link): its stairs aren't every stair, so neither is this sure
    for r in rooms:
        if r.get("floor_elevation") is None:
            return None                                # its floor not read on a slab (one steeper than 1:20 among why)
        slope = has_none._value(r.get("floor_slope", 0))
        if slope is None or slope < 0 or slope > WALKING_SLOPE_MOST + 1e-12:
            return None
    n = len(rooms)
    return (f"each of the {n} {'room' if n == 1 else 'rooms'} has its floor read on its slab, none sloped more than 1:20 "
            "(BCNYS 202: a ramp is steeper than 1 in 20)")


# ---- the building checklist's facts (GOD-96): a reading of "No", the architect's to confirm -------------------------
# Each is read only where the description states nothing of the fact (`building.<fact>`), nothing it gives shows or may
# show one (a door marked one, a mark that can't be read), and everything it would rest on is given whole.

# BCNYS 1026.2: "The minimum fire-resistance rating of the separation shall be 2 hours."
HORIZONTAL_EXIT_LEAST_MINUTES = 120
# what each door exit mark shows of these facts (rooms' doors: doors[].exit_kind, the format's words; routes/floor.py)
EXIT_KIND_FACT = {"horizontal_exit": "horizontal_exits", "exterior_stair_or_ramp": "exterior_exit_stairways"}
# the rooms that are part of the occupancy they serve, whatever its group, by their Gordium: Use (with no function of
# their own): a corridor, lobby, toilet, closet or kitchen (BCNYS 508.2: an accessory occupancy is ancillary to the
# main occupancy, classified on its own, 508.2.1; these are no occupancy of their own). A storeroom or workroom
# (accessory_storage, workroom: a storage or mechanical occupancy may be its own) or a day care isn't among them
PART_OF_ANY = ("corridor", "lobby", "toilet", "closet", "kitchen")
# the Table 1004.5 functions whose occupancy group a reading can name (BCNYS 310: Group R is residential): only these
# settle a room's group here; any other function may be an occupancy of its own, so no reading is offered
FUNCTION_GROUP = {"residential": "R", "dormitory": "R"}
# a fire door that isn't side-hinged (BCNYS 716, the special fire protectives' list: a vertical sliding or rolling steel
# fire door, a horizontal sliding fire door); a side-hinged door is never one of them
SWINGING = "side_hinged"
BUILDING_KINDS = ("horizontal_exits", "exterior_exit_stairways", "accessory_occupancies", "special_fire_protectives")


def _stated(description: dict, fact: str) -> bool:
    """Whether the description states anything of `fact` (`building.<fact>`, any value, or a block that can't be read)."""
    block = description.get("building")
    return block is not None and (not isinstance(block, dict) or block.get(fact) is not None)


def _doors(description: dict):
    """The description's doors as a list of mappings, or None where they aren't given whole."""
    doors = description.get("doors")
    if not isinstance(doors, list) or not all(isinstance(d, dict) for d in doors):
        return None
    return doors


def _exit_marks_clear(doors: list, fact: str) -> bool:
    """No door marked one of `fact`, and no exit mark that can't be read (it may be one)."""
    from model_measurement.routes.floor import EXIT_KINDS
    for d in doors:
        kind = d.get("exit_kind")
        if kind is None:
            continue
        if not isinstance(kind, str) or kind not in EXIT_KINDS or EXIT_KIND_FACT.get(kind) == fact:
            return False
    return True


def _horizontal_exits(description: dict) -> str | None:
    from model_measurement.fire_rating import minutes
    doors = _doors(description)
    if doors is None or not _exit_marks_clear(doors, "horizontal_exits"):
        return None
    ratings = description.get("fire_ratings")
    walls = ratings.get("walls") if isinstance(ratings, dict) else None
    if not isinstance(walls, list) or not walls or not all(isinstance(w, dict) for w in walls):
        return None                                    # every wall's rating not given (the host sends it whole or not)
    blank = 0
    for w in walls:
        text = w.get("fire_rating")
        if text is None or (isinstance(text, str) and not text.strip()):
            blank += 1
            continue
        got = minutes(text)
        if got is None or got >= HORIZONTAL_EXIT_LEAST_MINUTES:
            return None                                # a rating that can't be read, or a 2-hour wall: may be one
    n = len(walls)
    typed = "" if not blank else f" ({blank} give{'s' if blank == 1 else ''} no Fire Rating)"
    return (f"none of the {n} {'wall' if n == 1 else 'walls'}' types gives a Fire Rating of 2 hours or more{typed}, and "
            "no door is marked a horizontal exit (BCNYS 1026.2: a horizontal exit's separation is rated 2 hours)")


def _exterior_exit_stairways(description: dict) -> str | None:
    from model_measurement.routes.outdoor import OUTDOOR
    from model_measurement.routes.stair_rooms import rooms_holding_stairs
    doors = _doors(description)
    if doors is None or not _exit_marks_clear(doors, "exterior_exit_stairways"):
        return None
    stairs = description.get("stairs")
    if not isinstance(stairs, list) or not stairs or description.get("stairs_not_complete"):
        return None                                    # not every stair given
    claims, _ = has_none.read(description)
    if "ramp" not in claims:
        return None                                    # a ramp outside isn't a room: only the architect's tick says none
    held = rooms_holding_stairs(description)
    if not held:
        return None                                    # a flight over no room: it may stand outside
    rooms = {r.get("id"): r for r in has_none._rooms(description)}
    from model_measurement.routes.room_use import function_of
    if any(function_of(rooms.get(i)) in OUTDOOR for i in held):
        return None                                    # a stair on a porch, deck, balcony or terrace
    n = len(stairs)
    return (f"each of the {n} {'flight' if n == 1 else 'flights'} drawn (every stair, as stated) stands in a room, none "
            "a porch, deck, balcony or terrace, and you stated no ramps (BCNYS 1027.3: an exterior exit stairway or ramp "
            "is open on at least one side)")


def _accessory_occupancies(description: dict) -> str | None:
    from model_measurement.routes.room_use import function_of
    from model_measurement.routes.stair_rooms import rooms_holding_stairs
    block = description.get("building")
    groups = block.get("occupancy_groups") if isinstance(block, dict) else None
    if not isinstance(groups, list) or len(groups) != 1 or not isinstance(groups[0], str) or not groups[0].strip():
        return None                                    # one main occupancy, stated
    main = groups[0].strip().upper()
    rooms = has_none._rooms(description)
    if not rooms or description.get("unknown_spaces") or description.get("rooms_not_read"):
        return None
    stairs = rooms_holding_stairs(description) or set()
    for r in rooms:
        fn = function_of(r)
        if fn is not None:
            if r.get("function") is not None and fn not in FUNCTION_GROUP:
                return None                            # a function whose group isn't named here: may be its own
            if fn is not None and not main.startswith(FUNCTION_GROUP[fn]):
                return None                            # a room of another group than the building's
            continue
        if r.get("function") is not None:
            return None                                # a function that can't be read
        if r.get("use") in PART_OF_ANY or r.get("id") in stairs:
            continue
        return None                                    # a room with no function, of no use that is part of any
    n = len(rooms)
    return (f"each of the {n} {'room' if n == 1 else 'rooms'} is a {main} room by its Function, or a corridor, lobby, "
            f"toilet, closet, kitchen or stair room serving it, and the building's stated occupancy is {main} alone "
            "(BCNYS 508.2: an accessory occupancy is ancillary to the main occupancy, classified on its own)")


def _special_fire_protectives(description: dict) -> str | None:
    doors = _doors(description)
    if not doors or any(d.get("operation") != SWINGING for d in doors):
        return None                                    # a sliding, rolling or unread door may be one
    n = len(doors)
    return (f"each of the {n} {'door' if n == 1 else 'doors'} is side-hinged (no sliding or rolling fire door); fire "
            "shutters and curtains aren't doors in the model, and a door larger than its listing isn't read: confirm "
            "those (BCNYS 716)")


_BUILDING_READ = {"horizontal_exits": _horizontal_exits, "exterior_exit_stairways": _exterior_exit_stairways,
                  "accessory_occupancies": _accessory_occupancies,
                  "special_fire_protectives": _special_fire_protectives}


def readings(description) -> dict:
    """{kind: why the model shows none} for each kind of KINDS the description claims nothing of and the model's
    contents agree with none of; {} where none can be offered. Never a claim (module docstring)."""
    if not isinstance(description, dict):
        return {}
    ft = _feet(description)
    if ft is None:
        return {}
    claimed, out = _claimed(description), {}
    if "basement" not in claimed and (why := _basement(description, ft)):
        out["basement"] = why
    if "ramp" not in claimed and (why := _ramp(description)):
        out["ramp"] = why
    open_stairs = [k for k in ("alternating_tread_device", "ships_ladder") if k not in claimed and _taken(description, k)]
    if open_stairs and (why := _stairs(description)):
        out.update({k: f"{why}; {_DEVICE_WORDS[k]})" for k in open_stairs})
    for fact, read in _BUILDING_READ.items():
        if not _stated(description, fact) and (why := read(description)):
            out[fact] = why
    return out


__all__ = ["ATD_LEAST_DEGREES", "BUILDING_KINDS", "HORIZONTAL_EXIT_LEAST_MINUTES", "KINDS", "RISER_MOST", "TREAD_LEAST", "WALKING_SLOPE_MOST", "readings"]
