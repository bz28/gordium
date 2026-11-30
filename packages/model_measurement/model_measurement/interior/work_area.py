"""The work area of work on an existing house (the Residential Code's Appendix BO; docs/decisions/
2026-11-30_finished_basement_bedroom.md), read from the architect's marks on rooms (rooms[].in_work_area, Revit's
Gordium: Work area: BO103.1 WORK AREA, "That portion or portions of a building consisting of any alteration work as
indicated on the construction documents"). Plain code over the description, never a guess:

- `work_area_rooms`: each room marked in the work area, measured as R313.1.2 and BO105.9 read it (rooms.
  measure_work_area_room): the `work_area_room` parts the ceiling-height rule repeats over. A mark that can't be read
  (not true, false or left out), or one left out where another room is marked, gives a part marked `maybe`: whether
  the room is in the work area isn't known, so every row about it needs review. Where no room is marked at all, none
  is a part (the guard says so for a house stated existing: design_checker/existing_work.py).
- `stairs_out_of_work_area`: the flights whose every room is marked not in the work area: the rooms under each of
  its nosings, the room at its foot (one tread back from the first nosing, at the foot's floor) and the room at its
  head (one tread on from the top nosing, at the top floor). Each must be found and marked false; a point over no
  room, a room not marked, or a flight that can't be read leaves the flight out (not known).
- `story_out_of_work_area`: whether every room on a room's story is marked not in the work area (and no enclosed
  space with no room drawn stands on it)."""

from shapely.geometry import Point

from model_measurement.interior.read import Reader, name_of, yes_no
from model_measurement.interior.rooms import floor_elevation, measure_work_area_room
from model_measurement.interior.stops import Stop

WORK = "in_work_area"
KIND = "work_area_room"
TOUCH = 1 / 16          # in: a point on a room's outline (a wall's face) is in that room
LEVEL = 0.5             # in: a floor this close to a stair's foot or head is that floor (interior.SAME_FLOOR)
MAYBE = "whether it is in the work area can't be read ({why})"
# a room not marked where others are: not known (review round 1: left out, a bedroom forgotten read as no room in the
# work area, its ceiling unchecked and its rule "not applicable")
NOT_MARKED = "whether it is in the work area isn't marked (Gordium: Work area), though other rooms are"
# a part's id: the room's, read as a room in the work area (ids are unique across every part of a building, and the
# room is a sleeping room's part too; a room read two ways carries its reading in brackets, as the routes' do)
AS = "{id} (work area)"


def part_id(room: dict):
    return AS.format(id=room["id"]) if isinstance(room.get("id"), str) else room.get("id")


def _reader(description):
    if not isinstance(description, dict) or not isinstance(description.get("units"), str):
        return None
    try:
        return Reader(description["units"])
    except (KeyError, TypeError, ValueError, Stop):
        return None


def _rooms(description) -> list | None:
    rooms = description.get("rooms") if isinstance(description, dict) else None
    if not isinstance(rooms, list) or not all(isinstance(r, dict) for r in rooms):
        return None
    return rooms


def work_area_rooms(description) -> list | None:
    """The work_area_room parts: one per room marked in the work area, measured; one marked `maybe` per room whose
    mark can't be read. None where the rooms aren't read (a description that isn't one, or no list of rooms); []
    where no room is marked in it."""
    reader, rooms = _reader(description), _rooms(description)
    if reader is None or rooms is None:
        return None
    parts = []
    names = ("work_area_room_ceiling_height", "work_area_room_ceiling_flat", "work_area_room_sleeping")
    some = any(isinstance(r.get(WORK), bool) for r in rooms)
    for r in rooms:
        try:
            marked = yes_no(r, WORK, "it", "it is in the work area", required=False)
        except Stop as s:
            marked, why = None, MAYBE.format(why=s.reason)
        else:
            why = NOT_MARKED if marked is None and some else None
        if why:
            parts.append({"id": part_id(r), "name": name_of(r), "measures": {},
                          "not_measured": {n: why for n in names}, "more": {}, "maybe": why})
            continue
        if marked is True:
            measures, more, stopped = measure_work_area_room(r, reader)
            parts.append({"id": part_id(r), "name": name_of(r), "measures": measures, "not_measured": stopped,
                          "more": more})
    return parts


def _covering(rooms, reader, x, y, z, low):
    """The rooms whose floor outline holds (x, y) (on its edge counts) with the highest finished floor at or below z
    and not below `low` (each within LEVEL): the room a point at that height stands in, on the floor the point is
    read at, never a room on a story under it standing in for one not drawn (review round 1). None where a room's
    outline or floor can't be read (never a room left out)."""
    found = []
    for r in rooms:
        try:
            outline = reader.outline(r.get("floor"), "the room's floor").buffer(TOUCH)
            if not outline.covers(Point(x, y)):
                continue
            floor = floor_elevation(r, reader)
        except Stop:
            return None
        if low - LEVEL <= floor <= z + LEVEL:
            found.append((floor, r))
    if not found:
        return []
    top = max(f for f, _ in found)
    return [r for f, r in found if f >= top - LEVEL]


def _flight_points(st, reader) -> list[tuple] | None:
    """(x, y, z, low) points the flight's rooms are read at, each with the lowest floor its room may have: every
    nosing's two ends at the nosing's height, on the foot's floor or above it (the top nosing, the head's floor edge,
    on the head's floor only); its foot one tread back from the first nosing, on the foot's floor; its head one tread
    on from the top nosing, on the head's floor."""
    nosings = st.get("nosings")
    if not isinstance(nosings, list) or len(nosings) < 2:
        return None
    try:
        lines = [reader.points(n, 3, f"nosing {k}", 2) for k, n in enumerate(nosings, 1)]
        bottom = reader.length(st.get("bottom_elevation"), "the flight's foot")
    except Stop:
        return None
    if any(len(ln) != 2 for ln in lines):
        return None
    pts = [(*p, bottom) for ln in lines[:-1] for p in ln] + [(*p, p[2]) for p in lines[-1]]
    (a0, a1), (b0, b1) = lines[0], lines[1]
    (y0, y1), (z0, z1) = lines[-1], lines[-2]
    for (p, q) in ((a0, b0), (a1, b1)):            # one tread back from the first nosing, at the foot
        pts.append((2 * p[0] - q[0], 2 * p[1] - q[1], bottom, bottom))
    for (p, q) in ((y0, z0), (y1, z1)):            # one tread on from the top nosing, at the top floor
        pts.append((2 * p[0] - q[0], 2 * p[1] - q[1], p[2], p[2]))
    return pts


def stairs_out_of_work_area(description) -> dict[str, bool]:
    """{flight id: True} for each flight every room of which (_flight_points) is found and marked not in the work
    area; a flight with any point over no room, a room not marked false, or anything that can't be read is left out.
    A flight id given twice is left out (which one a row is about isn't known)."""
    reader, rooms = _reader(description), _rooms(description)
    stairs = description.get("stairs") if isinstance(description, dict) else None
    if reader is None or rooms is None or not isinstance(stairs, list):
        return {}
    ids = [s.get("id") for s in stairs if isinstance(s, dict)]
    out = {}
    for st in stairs:
        if not isinstance(st, dict) or not isinstance(st.get("id"), str) or ids.count(st["id"]) > 1:
            continue
        pts = _flight_points(st, reader)
        if not pts:
            continue
        seen = []
        for x, y, z, low in pts:
            got = _covering(rooms, reader, x, y, z, low)
            if not got:
                break
            seen += got
        else:
            if seen and all(r.get(WORK) is False for r in seen):
                out[st["id"]] = True
    return out


def story_out_of_work_area(description, room_id) -> bool:
    """Whether the room's story is wholly out of the work area: the room is found once, on a story (`level`), and
    every room on that story is marked not in it, with no enclosed space with no room drawn on it."""
    rooms = _rooms(description)
    if rooms is None or not isinstance(room_id, str):
        return False
    same = [r for r in rooms if r.get("id") == room_id]
    if len(same) != 1 or not isinstance(same[0].get("level"), str):
        return False
    level = same[0]["level"]
    unknown = description.get("unknown_spaces") if isinstance(description, dict) else None
    if unknown is not None and not isinstance(unknown, list):
        return False
    if any(not isinstance(s, dict) or s.get("level") in (level, None) for s in unknown or []):
        return False
    here = [r for r in rooms if r.get("level") == level]
    return bool(here) and all(r.get(WORK) is False for r in here)
