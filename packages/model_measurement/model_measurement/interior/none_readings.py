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
door's exit mark shows or may show one. Each is a superset rule (review round 5: the cases kept coming, so only the
simple, certain building is read; anything else is left for the architect): horizontal exits (every wall's rating,
curtain walls too, typed and under 2 hours, BCNYS 1026.2; the words name its walkway exception), exterior exit
stairways (no stairs and no ramps, both stated by the architect, 1027.3). Special fire protectives (716) wait for a
door list known whole, and accessory occupancies (508.2) for more than rooms can show. The decision note says what
each needs and why.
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
# special fire protectives (BCNYS 716) wait for a door list known whole: the host sends doors even with a workset closed
# or a link unloaded (InteriorReader.WorksetAndLinkBlockers), so a rolling fire door may go unread (review round 4)
# accessory occupancies (BCNYS 508.2) wait too: rooms can't show what isn't one (open parking beside a lobby, a roof
# deck), so no "No" read from the rooms is certain (review round 5; GOD-96's follow-up)
BUILDING_KINDS = ("horizontal_exits", "exterior_exit_stairways")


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
    a word typed that isn't one (`exit_word_not_read`), or an exit named (`exit_id`) with no kind (routes/floor.py
    refuses it, review round 1)."""
    from model_measurement.routes.floor import EXIT_KINDS
    for d in doors:
        kind = d.get("exit_kind")
        if kind is None:
            if d.get("exit_id") is not None or d.get("exit_word_not_read") is not None:
                return False                           # a word typed that isn't one of the format's (the host sends it
            continue                                   # as typed, review round 5)
        if not isinstance(kind, str) or kind not in EXIT_KINDS or EXIT_KIND_FACT.get(kind) == fact:
            return False
    return True


def _horizontal_exits(description: dict) -> str | None:
    """Superset rule (review round 5, after four rounds of cases: blanks, Generic Models, curtain walls): every wall the
    model holds has a Fire Rating typed that reads as a duration under 2 hours, a curtain wall too; anything else (a
    blank, a rating that can't be read, a curtain wall with none typed, a tall Generic Model or Mass, a door marked one
    or a mark that can't be read) offers nothing. The words name what walls can't show: 1026.2's exception, a horizontal
    exit onto a pedestrian walkway needing no rating, which the architect's click confirms there's none of."""
    from model_measurement.fire_rating import minutes
    doors = _doors(description)
    if doors is None or not _exit_marks_clear(doors, "horizontal_exits"):
        return None
    ratings = description.get("fire_ratings")
    walls = ratings.get("walls") if isinstance(ratings, dict) else None
    if not isinstance(walls, list) or not walls or not all(isinstance(w, dict) for w in walls):
        return None                                    # every wall's rating not given (the host sends it whole or not)
    if ratings.get("generic_or_mass") != []:
        return None                                    # a tall Generic Model or Mass may stand for a wall, or the list
                                                       # wasn't read (element_ratings.py)
    for w in walls:
        got = minutes(w.get("fire_rating")) if _typed(w.get("fire_rating")) else None
        if got is None or got >= HORIZONTAL_EXIT_LEAST_MINUTES:
            return None                                # a blank (never a No), unreadable, or 2 hours or more: may be one
    n = len(walls)
    rated = "the 1 wall's type gives" if n == 1 else f"each of the {n} walls' types gives"
    return (f"{rated} a Fire Rating under 2 hours, and no door is marked a horizontal exit (BCNYS 1026.2: a horizontal "
            "exit's separation is rated 2 hours, except one onto a pedestrian walkway to a building more than 20 ft "
            "away: confirm there's none)")


def _exterior_exit_stairways(description: dict) -> str | None:
    """Superset rule (review round 5, after three rounds of geometry: porches by name, ceilings over each nosing, sloped
    ceilings): offered only where the description states no stairs at all (`stairs: []`, which the host sends only on
    the architect's "no stairs" tick with no stair drawn) and the architect's own "no ramps" tick is taken, and no door
    is marked one. A building with any stair offers nothing: whether a flight is open to the outside isn't read."""
    doors = _doors(description)
    if doors is None or not _exit_marks_clear(doors, "exterior_exit_stairways"):
        return None
    if description.get("stairs") != [] or description.get("stairs_found") or description.get("stairs_not_complete"):
        return None
    claims, _ = has_none.read(description)
    if "ramp" not in claims:
        return None                                    # a ramp outside isn't a room: only the architect's tick says none
    return ("you stated no stairs and no ramps, and no door is marked an exit to an exterior stair or ramp (BCNYS 1027.3: "
            "an exterior exit stairway or ramp is open on at least one side)")


_BUILDING_READ = {"horizontal_exits": _horizontal_exits, "exterior_exit_stairways": _exterior_exit_stairways}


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
