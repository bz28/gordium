"""Sleeping rooms: the floor area (sleeping_room_floor_area), and the least ceiling height it depends on. Rooms in the
work area of work on an existing house: their least ceiling height and whether it is one flat height (R313.1.2,
BO105.9: measure_work_area_room).

R312.1 sets a habitable room's least floor area; R312.3 leaves out of it the parts under a sloping ceiling lower
than 5 ft or a furred ceiling lower than 7 ft. Which parts those are is not measured yet, so the floor area is given
only when no part of the ceiling is under 7 ft (then every part counts, whatever the ceiling's shape). Otherwise no
value: never the whole drawn area, which would be too much. Definitions: docs/interior/interior_measurements.md.
"""

import math

from model_measurement.interior.geometry import FLAT, Surface, corners, covers, least_gap, shapes
from model_measurement.interior.read import tidy, yes_no
from model_measurement.interior.stops import Stop

SEVEN_FEET = 84.0


def floor_elevation(room: dict, reader) -> float:
    return reader.length(room.get("floor_elevation"), "the room's floor elevation")


def least_ceiling(room: dict, reader, floor) -> float:
    """The least height from the finished floor to the finished ceiling over the whole room, in inches."""
    has_height, has_surfaces = room.get("ceiling_height") is not None, room.get("ceilings") is not None
    if has_height and has_surfaces:
        raise Stop("two_ceilings")
    if has_height:
        return reader.size(room["ceiling_height"], "the room's ceiling height")
    if not has_surfaces:
        raise Stop("no_ceiling")
    pieces = room["ceilings"]
    if not isinstance(pieces, list) or not pieces:
        raise Stop("not_a_polyline", what="the room's ceilings")
    level = floor_elevation(room, reader)
    surfaces = [Surface(reader.points(p, 3, f"ceiling piece {n}", 3), f"ceiling piece {n}")
                for n, p in enumerate(pieces, 1)]
    return least_gap(surfaces, [(floor, lambda x, y: level)], "the ceiling", "room")


def area_not_read(room: dict) -> str | None:
    """Why the room's floor area isn't the area of its `floor` outline, as the host says (`floor_area_not_read`: a
    column or chase inside it, or something standing on its floor, sent so its routes are walked round it), or None.
    Any value given counts (never read as "nothing"): words the host didn't give are said so. `holes` given and not
    an empty list (a column or chase inside the outline, or holes that can't be read) counts too, said so where the
    host gives no words of its own (#508 review round 1: a host sending holes without the field)."""
    said = []
    why = room.get("floor_area_not_read")
    if why is not None:
        words = why.strip() if isinstance(why, str) else ""
        said.append(words or "the model doesn't say why")
    holes = room.get("holes")
    if not said and holes is not None and holes != []:         # the host's own words already say why
        said.append("a column or a chase inside it (a hole in its outline) isn't taken off its floor area yet"
                    if isinstance(holes, list) else "the holes in its outline can't be read")
    built_in = _built_in(room.get("obstructions"))
    if not said and built_in:
        said.append(built_in)
    return Stop("floor_area_not_read", why=said[0]).reason if said else None


# A built-in standing on the floor (casework: a built-in wardrobe or closet; anything sent `fixed`) in a sleeping room:
# whether its footprint counts toward R312.1's "floor area of not less than 70 square feet" the Residential Code
# doesn't say, and commentary is split (docs/questions_for_architects.md 4.16). The Revit reader already sends a
# wardrobe drawn as a generic model with floor_area_not_read; the same wardrobe drawn as casework gives the same answer
# here: never a plain floor area until the architects decide. Loose furniture (a bed, a dresser: kind furniture, not
# fixed) stands on floor area; a piece hung off the floor (`hung`, open floor under it) leaves the floor under it.
BUILT_IN = ("a built-in standing on its floor ({name}): whether its footprint counts toward the floor area is an open "
            "question for the architects")


def _built_in(obstructions) -> str | None:
    """Why the room's floor area isn't read because of what stands on its floor (BUILT_IN), or None. What can't be
    read (not a list, a piece that isn't a mapping) may be a built-in: said so, never read as nothing."""
    if obstructions is None or obstructions == []:
        return None
    if not isinstance(obstructions, list):
        return "what stands on its floor can't be read"
    for ob in obstructions:
        if not isinstance(ob, dict):
            return "what stands on its floor can't be read"
        if ob.get("hung") is None and (ob.get("kind") == "casework" or ob.get("fixed") is True):
            name = ob.get("name") if isinstance(ob.get("name"), str) and ob["name"].strip() else ob.get("kind") or "a fixed piece"
            return BUILT_IN.format(name=name)
    return None


def measure_room(room: dict, reader) -> tuple[dict, dict, dict]:
    """(measures, more, not_measured) for one sleeping room."""
    measures, more, stopped = {}, {}, {}
    try:
        floor = reader.outline(room.get("floor"), "the room's floor outline")
    except Stop as s:
        stopped["sleeping_room_floor_area"] = stopped["floor_area_drawn"] = s.reason
        return measures, more, stopped
    more["floor_area_drawn"] = tidy(floor.area / 144)
    # the outline holds what stands in it (GOD-14 C): never its floor area, whatever the ceiling
    not_area = area_not_read(room)
    try:
        ceiling = least_ceiling(room, reader, floor)
    except Stop as s:
        stopped["least_ceiling_height"] = s.reason
        stopped["sleeping_room_floor_area"] = not_area or s.reason
        return measures, more, stopped
    more["least_ceiling_height"] = tidy(ceiling)
    if not_area is not None:
        stopped["sleeping_room_floor_area"] = not_area
    elif tidy(ceiling) >= SEVEN_FEET:
        measures["sleeping_room_floor_area"] = tidy(floor.area / 144)
    else:
        stopped["sleeping_room_floor_area"] = Stop("low_ceiling", height=tidy(ceiling)).reason
    return measures, more, stopped


def ceiling_flat(room: dict, reader, floor) -> bool:
    """Whether what is over the whole room, seen from its finished floor, is at one height: a flat `ceiling_height`
    (the description says so), or ceiling pieces that, within FLAT (1/16 in) of the least height over the floor
    (least_gap), cover the whole floor, each wholly at that height. The pieces above them (the slab, floors and roof
    the Revit reader sends too: InteriorReader.Building) are hidden by them. A sloped ceiling, or a beam, duct or
    soffit drawn lower than the rest, is not one height (the cautious side: "not one height" never fails a room,
    R313.1.2's exceptions 1 and 2). Raises Stop where the ceiling can't be read, as least_ceiling does."""
    has_height, has_surfaces = room.get("ceiling_height") is not None, room.get("ceilings") is not None
    if has_height and has_surfaces:
        raise Stop("two_ceilings")
    if has_height:
        reader.size(room["ceiling_height"], "the room's ceiling height")
        return True
    if not has_surfaces:
        raise Stop("no_ceiling")
    pieces = room["ceilings"]
    if not isinstance(pieces, list) or not pieces:
        raise Stop("not_a_polyline", what="the room's ceilings")
    level = floor_elevation(room, reader)
    surfaces = [Surface(reader.points(p, 3, f"ceiling piece {n}", 3), f"ceiling piece {n}")
                for n, p in enumerate(pieces, 1)]
    least = least_gap(surfaces, [(floor, lambda x, y: level)], "the ceiling", "room")
    # what is seen from the floor is the lowest surface: one height where the pieces horizontal at the least height
    # cover the whole floor (a slab, floor or roof above a flat ceiling is hidden by it; review round 1: every piece's
    # corners read a 6 ft ceiling under the floor above as not one height, so it never failed)
    with shapes("the ceiling"):
        low = []
        for s in surfaces:
            heights = [s.z(x, y) - level for x, y in corners(s.plan.intersection(floor))]
            if heights and all(map(math.isfinite, heights)) and max(heights) - least <= FLAT:
                low.append(s)
        return bool(low) and covers(low, [floor])


def measure_work_area_room(room: dict, reader) -> tuple[dict, dict, dict]:
    """(measures, more, not_measured) for one room marked in the work area: its least ceiling height over the whole
    room (least_ceiling: whatever is over it, beams and ducts drawn included), whether that is one flat height, and
    whether it is a sleeping room (habitable space, R202), as the architect labels it."""
    measures, more, stopped = {}, {}, {}
    try:
        measures["work_area_room_sleeping"] = yes_no(room, "sleeping", "it", "it is a sleeping room", required=True)
    except Stop as s:
        stopped["work_area_room_sleeping"] = s.reason
    try:
        floor = reader.outline(room.get("floor"), "the room's floor outline")
        measures["work_area_room_ceiling_height"] = tidy(least_ceiling(room, reader, floor))
        measures["work_area_room_ceiling_flat"] = ceiling_flat(room, reader, floor)
    except Stop as s:
        for name in ("work_area_room_ceiling_height", "work_area_room_ceiling_flat"):
            if name not in measures:
                stopped[name] = s.reason
    return measures, more, stopped
