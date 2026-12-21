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
door's exit mark shows or may show one: horizontal exits (every wall's rating typed and under 2 hours, BCNYS
1026.2), exterior exit stairways (every stair stated, every nosing in a room read indoors and under its ceiling, the
"no ramps" tick taken, 1027.3), accessory occupancies (one group stated, every room of it by its function, serving
it, or an exit stair enclosure, 508.2). Special fire protectives (716) wait for a door list known whole. The decision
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
# their own): a corridor, lobby, toilet or closet (BCNYS 508.2: an accessory occupancy is ancillary to the
# main occupancy, classified on its own, 508.2.1; these are no occupancy of their own). A storeroom or workroom
# (accessory_storage, workroom: a storage or mechanical occupancy may be its own) or a day care isn't among them
PART_OF_ANY = ("corridor", "lobby", "toilet", "closet")
# a room of a group by its function may carry no Gordium: Use, or Other (the plain occupied room); any other use (a
# kitchen, which marks a commercial kitchen: room_use.READ_AS; a storeroom, workroom or day care) may be its own
# occupancy beside the function's (review round 1)
WITH_FUNCTION = (None, "other")
# the Table 1004.5 functions whose occupancy group a reading can name (BCNYS 310: Group R is residential): only these
# settle a room's group here; any other function may be an occupancy of its own, so no reading is offered. A
# Residential function names Group R, not which R (R-1 to R-4): the words say a Group R room and the stated group is
# the architect's; a dormitory is R-2 (BCNYS 310.4), so a building stated otherwise mixes two (review round 4)
FUNCTION_GROUP = {"residential": "R-", "dormitory": "R-2"}
# the code's occupancy groups (BCNYS 302.1), as design_checker.code_scope.GROUPS reads a stated one (a test keeps the
# two the same; measurement never imports the checker)
OCCUPANCY_GROUPS = ("A-1", "A-2", "A-3", "A-4", "A-5", "B", "E", "F-1", "F-2", "H-1", "H-2", "H-3", "H-4", "H-5", "I-1",
                    "I-2", "I-3", "I-4", "M", "R-1", "R-2", "R-3", "R-4", "S-1", "S-2", "U")
# special fire protectives (BCNYS 716) wait for a door list known whole: the host sends doors even with a workset closed
# or a link unloaded (InteriorReader.WorksetAndLinkBlockers), so a rolling fire door may go unread (review round 4)
BUILDING_KINDS = ("horizontal_exits", "exterior_exit_stairways", "accessory_occupancies")


def _stated(description: dict, fact: str) -> bool:
    """Whether the description states anything of `fact` (`building.<fact>`, any value, or a block that can't be read)."""
    block = description.get("building")
    return block is not None and (not isinstance(block, dict) or block.get(fact) is not None)


def _typed(text) -> bool:
    """A Fire Rating with something typed in it (a blank is never a No)."""
    return isinstance(text, str) and bool(text.strip()) or text is not None and not isinstance(text, str)


def _doors(description: dict):
    """The description's doors as a list of mappings, or None where they aren't given whole."""
    doors = description.get("doors")
    if not isinstance(doors, list) or not all(isinstance(d, dict) for d in doors):
        return None
    return doors


def _exit_marks_clear(doors: list, fact: str) -> bool:
    """No door marked one of `fact`, and no exit mark that can't be read (it may be one): a kind outside the format's,
    or an exit named (`exit_id`) with no kind (routes/floor.py refuses it, review round 1)."""
    from model_measurement.routes.floor import EXIT_KINDS
    for d in doors:
        kind = d.get("exit_kind")
        if kind is None:
            if d.get("exit_id") is not None:
                return False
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
    if ratings.get("generic_or_mass") != []:
        return None                                    # a tall Generic Model or Mass may stand for a wall, its rating not
                                                       # read (element_ratings.py), or the list wasn't read (review round 3)
    curtain = 0
    for w in walls:
        got = minutes(w.get("fire_rating"))
        if w.get("curtain") is True and got is None and not _typed(w.get("fire_rating")):
            curtain += 1
            continue                                   # a curtain wall with no rating typed: glazing, no separation; a
                                                       # rated curtain wall system is read as any wall (review round 4)
        if got is None or got >= HORIZONTAL_EXIT_LEAST_MINUTES:
            # a blank (no Fire Rating typed: a blank is never a No, review round 1), a rating that can't be read, or a
            # 2-hour wall: may be one
            return None
    n = len(walls) - curtain
    if n == 0:
        return None                                    # only curtain walls: no rating read at all
    rated = "the 1 wall's type gives" if n == 1 else f"each of the {n} walls' types gives"
    glass = "" if not curtain else f" ({curtain} curtain {'wall' if curtain == 1 else 'walls'} besides)"
    return (f"{rated} a Fire Rating under 2 hours{glass}, and no door is marked a horizontal exit (BCNYS 1026.2: a "
            "horizontal exit's separation is rated 2 hours)")


def _exterior_exit_stairways(description: dict) -> str | None:
    doors = _doors(description)
    if doors is None or not _exit_marks_clear(doors, "exterior_exit_stairways"):
        return None
    stairs = description.get("stairs")
    if not isinstance(stairs, list) or not stairs or description.get("stairs_not_complete"):
        return None                                    # not every stair given
    claims, _ = has_none.read(description)
    if "ramp" not in claims:
        return None                                    # a ramp outside isn't a room: only the architect's tick says none
    if not _flights_under_ceilings(description, stairs):
        return None
    n = len(stairs)
    return (f"each of the {n} {'flight' if n == 1 else 'flights'} drawn (every stair, as stated) stands in a room read "
            "indoors, under its ceiling, and you stated no ramps (BCNYS 1027.3: an exterior exit stairway or ramp is "
            "open on at least one side)")


def _flights_under_ceilings(description: dict, stairs: list) -> bool:
    """Every nosing end of every flight stands in a room read indoors (routes/outdoor.outdoors: False, never one it
    can't tell, nor a porch by its name) and under that room's ceiling over it (a ceiling piece covering it in plan): the room whose floor is the highest at
    or below the nosing and whose outline covers it, as stair_rooms places a flight. A nosing over no room, a room with
    no ceiling read, or one the nosing stands above (a stoop over a basement room, a roof-deck stair over a room
    below) leaves it unsure (review round 1: covered in plan is not indoors)."""
    from shapely.geometry import Point
    from model_measurement.interior.read import Reader
    from model_measurement.interior.rooms import floor_elevation
    from model_measurement.interior.stops import Stop as Unread
    from model_measurement.routes.outdoor import outdoors
    from model_measurement.routes.stair_rooms import TOUCH
    try:
        reader = Reader(description["units"])
        rooms = []
        from shapely.geometry import Polygon
        for r in has_none._rooms(description):
            ceilings = r.get("ceilings")
            pieces = []                                # each ceiling piece: its plan, its highest point
            for c in ceilings if isinstance(ceilings, list) else []:
                pts = reader.points(c, 3, "a ceiling", 3)
                # its lowest point: a sloped piece (a shed roof, a cathedral ceiling) may be lower over the nosing than
                # at its peak (review round 3)
                pieces.append((Polygon([(x, y) for x, y, _ in pts]).buffer(TOUCH), min(z for _, _, z in pts)))
            rooms.append((r, reader.outline(r.get("floor"), "the room's floor").buffer(TOUCH), floor_elevation(r, reader), pieces))
        for st in stairs:
            given = st.get("nosings") if isinstance(st, dict) else None
            if not isinstance(given, list) or not given:
                return False
            for n, nosing in enumerate(given, 1):
                for x, y, z in reader.points(nosing, 3, f"nosing {n}", 2):
                    here = Point(x, y)
                    under = [(r, lv, pieces) for r, floor, lv, pieces in rooms if lv <= z + TOUCH and floor.covers(here)]
                    if not under:
                        return False
                    high = max(lv for _, lv, _ in under)
                    for r, lv, pieces in under:
                        # the ceiling over this nosing (review round 2: a room's highest ceiling elsewhere, a vault,
                        # isn't over a roof-deck stair above its flat part)
                        over = [top for plan, top in pieces if plan.covers(here)]
                        if lv >= high and (outdoors(r) is not False or not over or z > max(over) + TOUCH):
                            return False
        return True
    except (Unread, KeyError, TypeError, ValueError):
        return False


def _accessory_occupancies(description: dict) -> str | None:
    from model_measurement.routes.room_use import function_of
    block = description.get("building")
    groups = block.get("occupancy_groups") if isinstance(block, dict) else None
    if not isinstance(groups, list) or len(groups) != 1 or not isinstance(groups[0], str) or not groups[0].strip():
        return None                                    # one main occupancy, stated
    main = groups[0].strip().upper()
    if main not in OCCUPANCY_GROUPS:
        return None                                    # not one of the code's groups ("R-2, S-2" is two)
    rooms = has_none._rooms(description)
    if not rooms or description.get("unknown_spaces") or description.get("rooms_not_read"):
        return None
    enclosures = _exit_enclosures(description)
    for r in rooms:
        fn = function_of(r)
        if fn is not None:
            if fn not in FUNCTION_GROUP or not (main == FUNCTION_GROUP[fn] or FUNCTION_GROUP[fn].endswith("-")
                                                 and main.startswith(FUNCTION_GROUP[fn])):
                return None                            # a function whose group isn't named here, or another group
            if r.get("use") not in WITH_FUNCTION:
                return None                            # a use beside it that may be its own occupancy (a day care)
            continue
        if r.get("function") is not None:
            return None                                # a function that can't be read
        if r.get("use") in PART_OF_ANY or (r.get("use") in WITH_FUNCTION and isinstance(r.get("id"), str)
                                           and r["id"] in enclosures):
            continue
        return None                                    # a room with no function, of no use that is part of any
    n = len(rooms)
    return (f"each of the {n} {'room' if n == 1 else 'rooms'} is a Group R room by its Function, or a corridor, lobby, "
            f"toilet or closet serving it, or an exit stair enclosure, and the building's stated occupancy is {main} alone "
            "(BCNYS 508.2: an accessory occupancy is ancillary to the main occupancy, classified on its own)")


def _exit_enclosures(description: dict) -> set:
    """The ids of the exit stair enclosures: rooms a flight stands in (stair_rooms.rooms_holding_stairs) that a door
    marked an exit enclosure's (doors[].exit_kind exit_enclosure) opens onto. An interior exit stairway's enclosure is
    no occupancy of its own; a room only holding a stair (a basement or garage may) isn't one, nor the room on the
    marked door's other side."""
    from model_measurement.routes.stair_rooms import rooms_holding_stairs
    held = rooms_holding_stairs(description) or set()
    out = set()
    for d in _doors(description) or []:
        sides = d.get("sides")
        if d.get("exit_kind") == "exit_enclosure" and isinstance(sides, list):
            stairs = [s for s in sides if isinstance(s, str) and s in held]
            if len(stairs) == 1:                       # both sides hold a flight: which is the enclosure isn't known
                out.add(stairs[0])                     # (review round 2: a garage's open stair beside the enclosure)
    return out


_BUILDING_READ = {"horizontal_exits": _horizontal_exits, "exterior_exit_stairways": _exterior_exit_stairways,
                  "accessory_occupancies": _accessory_occupancies}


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
        try:
            why = None if _stated(description, fact) else read(description)
        except (TypeError, ValueError, KeyError, AttributeError):
            why = None                                 # a description in a shape these don't read: never a reading
        if why:
            out[fact] = why
    return out


__all__ = ["ATD_LEAST_DEGREES", "BUILDING_KINDS", "HORIZONTAL_EXIT_LEAST_MINUTES", "KINDS", "RISER_MOST", "TREAD_LEAST", "WALKING_SLOPE_MOST", "readings"]
