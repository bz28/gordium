"""Sleeping rooms: the floor area (sleeping_room_floor_area), and the least ceiling height it depends on. Rooms in the
work area of work on an existing house: their least ceiling height and whether it is one flat height (R313.1.2,
BO105.9: measure_work_area_room).

R312.1 sets a habitable room's least floor area; R312.3 leaves out of it the parts under a sloping ceiling lower
than 5 ft or a furred ceiling lower than 7 ft. Which parts those are is not measured yet, so the floor area is given
only when no part of the ceiling is under 7 ft (then every part counts, whatever the ceiling's shape). Otherwise no
value: never the whole drawn area, which would be too much. Definitions: docs/interior/interior_measurements.md.
"""

import math

from model_measurement.interior.geometry import FLAT, Surface, corners, least_gap, shapes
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


def measure_room(room: dict, reader) -> tuple[dict, dict, dict]:
    """(measures, more, not_measured) for one sleeping room."""
    measures, more, stopped = {}, {}, {}
    try:
        floor = reader.outline(room.get("floor"), "the room's floor outline")
    except Stop as s:
        stopped["sleeping_room_floor_area"] = stopped["floor_area_drawn"] = s.reason
        return measures, more, stopped
    more["floor_area_drawn"] = tidy(floor.area / 144)
    try:
        ceiling = least_ceiling(room, reader, floor)
    except Stop as s:
        stopped["least_ceiling_height"] = stopped["sleeping_room_floor_area"] = s.reason
        return measures, more, stopped
    more["least_ceiling_height"] = tidy(ceiling)
    if tidy(ceiling) >= SEVEN_FEET:
        measures["sleeping_room_floor_area"] = tidy(floor.area / 144)
    else:
        stopped["sleeping_room_floor_area"] = Stop("low_ceiling", height=tidy(ceiling)).reason
    return measures, more, stopped


def ceiling_flat(room: dict, reader, floor) -> bool:
    """Whether everything over the whole room is at one height above its finished floor: a flat `ceiling_height`
    (the description says so), or ceiling pieces whose every corner over the floor is the same height, within FLAT
    (1/16 in). A sloped ceiling, or a beam, duct or soffit drawn lower than the rest (the Revit reader sends every
    downward face over the room: InteriorReader.Building), is not one height, and neither is a higher piece another
    hides (the cautious side: "not flat" never fails a room, R313.1.2's exceptions 1 and 2). Raises Stop where the
    ceiling can't be read, as least_ceiling does."""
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
    with shapes("the ceiling"):
        gaps = [s.z(x, y) - level for s in surfaces for x, y in corners(s.plan.intersection(floor))]
    if not gaps or not all(map(math.isfinite, gaps)):
        raise Stop("not_covered", what="the ceiling", region="room")
    return max(gaps) - min(gaps) <= FLAT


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
