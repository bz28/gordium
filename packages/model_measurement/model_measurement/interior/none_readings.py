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
  `stairs_found`), each flight measured, its risers at most RISER_MOST and its treads at least TREAD_LEAST: a stairway's
  own limits (RCNYS R318.7.5.1, R318.7.5.2), so each is measured as a stairway, held to more than either device is
  (a ship's ladder's limits, RCNYS R318.7.13 and BCNYS 1011.15.2: treads 5 in, risers 9 1/2 in). Under 50 degrees too,
  so none is an alternating tread device by its definition (BCNYS 202: "A device that has a series of steps between 50
  and 70 degrees ... from horizontal"). Neither code defines a ship's ladder by its angle, so that reading rests on the
  limits. A device the model doesn't draw as a stair (to a roof hatch, a loft) is what the architect's click confirms.
"""

from __future__ import annotations

import math

from model_measurement.interior import has_none
from model_measurement.interior.read import INCHES

# a flight within these is measured as a stairway (the stair rules hold it), never one of the devices: 7 3/4 in risers
# and 10 in treads (RCNYS R318.7.5.1 and R318.7.5.2, the steepest stairway either code permits; the Building Code's own,
# 1011.5.2, are 7 in and 11 in) rise at 37.8 degrees, under BCNYS 202's 50 for an alternating tread device
RISER_MOST = 7.75       # in
TREAD_LEAST = 10.0      # in
ATD_LEAST_DEGREES = 50.0

KINDS = ("basement", "alternating_tread_device", "ships_ladder")


def _feet(description: dict) -> float | None:
    """One of the description's units, in feet, or None where its units can't be read."""
    units = description.get("units")
    times, per = INCHES.get(units, (None, None)) if isinstance(units, str) else (None, None)
    return None if times is None else times / per / 12


def _claimed(description: dict) -> set:
    """The kinds the description states anything of (a claim taken, refused or said twice): never read again here."""
    given = description.get(has_none.KEY)
    return {e.get("kind") for e in given if isinstance(e, dict)} if isinstance(given, list) else set()


def _basement(description: dict, ft: float) -> str | None:
    probe = {**description, has_none.KEY: [{"kind": "basement", "source": "a reading (not stated)"}]}
    claims, _ = has_none.read(probe)
    if "basement" not in claims:
        return None                                    # the claim wouldn't be taken: nothing to offer
    floors = has_none.room_floors(description)
    if not floors:
        return None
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
            f"(a stairway's limits, RCNYS R318.7.5; BCNYS 202: an alternating tread device is {ATD_LEAST_DEGREES:g} to 70 "
            "degrees)")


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
    open_stairs = [k for k in ("alternating_tread_device", "ships_ladder") if k not in claimed]
    if open_stairs and (why := _stairs(description)):
        out.update({k: why for k in open_stairs})
    return out


__all__ = ["ATD_LEAST_DEGREES", "KINDS", "RISER_MOST", "TREAD_LEAST", "readings"]
