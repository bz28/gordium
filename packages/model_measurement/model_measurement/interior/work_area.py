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
  head (one tread on from the top nosing, at the top floor), and every room over the flight up to its overhead (whose
  floor, or what hangs from it, is the stair's headroom: review round 2). Each must be found and marked false; a point
  over no room, a room not marked, a flight with no overhead given, or anything that can't be read leaves the flight
  out (not known). The mark is read as the Revit tooltip gives it for a house: any alteration work in the room,
  incidental work included (wider than BO103.1's WORK AREA, which leaves incidental work out).
- `story_out_of_work_area`: whether every room on a room's story is marked not in the work area (and no enclosed
  space with no room drawn stands on it).

The rear addition (docs/decisions/2026-12-01_rear_addition.md) reads a second mark the same way, rooms[].in_addition
(Revit's Gordium: Addition: the room is new floor area an addition makes, R202 ADDITION, everything in it newly built):
- `addition_rooms`: each room marked in the addition, measured as R313.1 reads it for new construction (BO106.1): the
  `addition_room` parts the addition's ceiling-height rule repeats over, a mark that can't be read, or one left out
  where another room is marked, giving a part marked `maybe`, as `work_area_rooms` does. A room marked in the
  addition is no alteration work (BO103.1 WORK AREA), so leaving its work-area mark out is no gap in that mark.
- `stairs_in_addition`: the flights every room of which (as `stairs_out_of_work_area` finds them) is marked in the
  addition: new construction, which Appendix BO's rules for an existing stair (BO105.10.2 to BO105.10.4) don't reach.

Window replacement (docs/decisions/2026-12-01_window_replacement.md) reads a mark on the openings, openings[].replacement
(Revit's Gordium: Replacement window: an existing window, its sash and glazed portion, being replaced, BO102.6):
- `replacement_openings`: the openings marked true (each id given once): their R319 fails need review for a house stated
  existing (R319.5, BO105.2.2, BO105.2.3), and their R321.2.1 fails stand (BO102.6.3).
- `window_openings`: each window part (`WINDOW_AS`) with its opening and its room, for R321.2.1's rows.

The change of occupancy (docs/decisions/2026-12-01_change_of_occupancy.md), for a house whose work is stated one:
- `occupancy_rooms`: every room not marked in an addition, measured as a work-area room is: the `occupancy_room` parts
  BO107.2.3's ceiling-height rule repeats over; an enclosed space with no room drawn in it a part marked `maybe`.
- `openings_in_addition`: the openings in a room marked in an addition, which BO107.2.1 never relieves (new work)."""

from shapely.geometry import Point

from model_measurement.interior.read import Reader, flights_given, name_of, yes_no
from model_measurement.interior.rooms import floor_elevation, measure_work_area_room
from model_measurement.interior.stops import Stop

WORK = "in_work_area"
KIND = "work_area_room"
ADDITION = "in_addition"
ADDITION_KIND = "addition_room"
TOUCH = 1 / 16          # in: a point on a room's outline (a wall's face) is in that room
LEVEL = 0.5             # in: a floor this close to a stair's foot or head is that floor (interior.SAME_FLOOR)
MAYBE = "whether it is in the work area can't be read ({why})"
# a room not marked where others are: not known (review round 1: left out, a bedroom forgotten read as no room in the
# work area, its ceiling unchecked and its rule "not applicable")
NOT_MARKED = "whether it is in the work area isn't marked (Gordium: Work area), though other rooms are"
ADDITION_MAYBE = "whether it is in the addition can't be read ({why})"
ADDITION_NOT_MARKED = "whether it is in the addition isn't marked (Gordium: Addition), though other rooms are"
# a part's id: the room's, read as a room in the work area (ids are unique across every part of a building, and the
# room is a sleeping room's part too; a room read two ways carries its reading in brackets, as the routes' do)
AS = "{id} (work area)"
ADDITION_AS = "{id} (addition)"


def part_id(room: dict, kind: str = KIND):
    form = ADDITION_AS if kind == ADDITION_KIND else AS
    return form.format(id=room["id"]) if isinstance(room.get("id"), str) else room.get("id")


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
            # a room marked in an addition is new construction, no alteration work (BO103.1 WORK AREA, BO106.1): its
            # work-area mark left out is no gap (the addition's own rule reads its ceiling: addition_rooms)
            why = NOT_MARKED if marked is None and some and r.get(ADDITION) is not True else None
        if why:
            parts.append({"id": part_id(r), "name": name_of(r), "measures": {},
                          "not_measured": {n: why for n in names}, "more": {}, "maybe": why})
            continue
        if marked is True:
            measures, more, stopped = measure_work_area_room(r, reader)
            parts.append({"id": part_id(r), "name": name_of(r), "measures": measures, "not_measured": stopped,
                          "more": more})
    return parts + _unread_stories(description, KIND)


def addition_rooms(description) -> list | None:
    """The addition_room parts: one per room marked in the addition (rooms[].in_addition true), measured as the
    work-area rooms are (rooms.measure_work_area_room: the least ceiling height, whether it is one height, whether it is
    a sleeping room), under the addition's names; one marked `maybe` per room whose mark can't be read, or is left out
    where another room is marked. None where the rooms aren't read; [] where no room is marked in it."""
    reader, rooms = _reader(description), _rooms(description)
    if reader is None or rooms is None:
        return None
    names = {"work_area_room_ceiling_height": "addition_room_ceiling_height",
             "work_area_room_ceiling_flat": "addition_room_ceiling_flat",
             "work_area_room_sleeping": "addition_room_sleeping"}
    some = any(isinstance(r.get(ADDITION), bool) for r in rooms)
    parts = []
    for r in rooms:
        try:
            marked = yes_no(r, ADDITION, "it", "it is in the addition", required=False)
        except Stop as s:
            marked, why = None, ADDITION_MAYBE.format(why=s.reason)
        else:
            why = ADDITION_NOT_MARKED if marked is None and some else None
        if why:
            parts.append({"id": part_id(r, ADDITION_KIND), "name": name_of(r), "measures": {},
                          "not_measured": {n: why for n in names.values()}, "more": {}, "maybe": why})
            continue
        if marked is True:
            measures, more, stopped = measure_work_area_room(r, reader)
            parts.append({"id": part_id(r, ADDITION_KIND), "name": name_of(r),
                          "measures": {names[k]: v for k, v in measures.items()},
                          "not_measured": {names[k]: v for k, v in stopped.items()}, "more": more})
    return parts + _unread_stories(description, ADDITION_KIND)


def _unread_stories(description, kind) -> list:
    """A room of the work area (or of the addition) that may be on each story listed with nothing read on it
    (interior._unread_stories): its rules need review there, never "no work area rooms" (review round 2 of the
    no-rooms fix: R313.1.2 read not applicable with the basement's rooms not drawn). On a house stated new too: the
    house guard decides whether "new" is read (a room marked in the work area or the addition, or the check's values
    saying otherwise, unsettle it), and a shortcut here let BO106.1 pass on the rooms drawn (review round 4)."""
    from model_measurement.interior import _unread_stories as unread
    what = "a room of the addition" if kind == ADDITION_KIND else "a room in the work area"
    return [{**p, "id": part_id(p, kind)} for p in unread(description, what)]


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


def _overhead_top(st, reader):
    """The highest point of what the description gives over the flight (`overhead`), or None where it gives none or
    can't be read: the rooms up to it are the ones whose floor, or what hangs from it, is the stair's headroom."""
    pieces = st.get("overhead")
    if not isinstance(pieces, list) or not pieces:
        return None
    try:
        return max(p[2] for n, piece in enumerate(pieces, 1) for p in reader.points(piece, 3, f"overhead {n}", 3))
    except (Stop, TypeError, ValueError, IndexError):
        return None


def _above(rooms, reader, x, y, z, top):
    """Every room whose floor outline holds (x, y) with its floor above z and not above `top` (each within LEVEL):
    the rooms over the flight there, up to its overhead. None where a room can't be read."""
    found = []
    for r in rooms:
        try:
            outline = reader.outline(r.get("floor"), "the room's floor").buffer(TOUCH)
            if not outline.covers(Point(x, y)):
                continue
            floor = floor_elevation(r, reader)
        except Stop:
            return None
        if z + LEVEL < floor <= top + LEVEL:
            found.append(r)
    return found


def stairs_out_of_work_area(description) -> dict[str, bool]:
    """{flight id: True} for each flight every room of which (_flight_points) is found and marked not in the work
    area; a flight with any point over no room, a room not marked false, or anything that can't be read is left out.
    A flight id given twice is left out (which one a row is about isn't known)."""
    return _stairs_whose_rooms(description, lambda r: r.get(WORK) is False)


def stairs_in_addition(description) -> dict[str, bool]:
    """{flight id: True} for each flight every room of which (_flight_points: under each nosing, at its foot and its
    head, and over it up to its overhead) is found and marked in the addition (rooms[].in_addition true): a stair the
    addition builds new. Anything not found, not marked true, or that can't be read leaves the flight out; so does a
    room also marked in the work area, which says two things at once (all built new, and alteration work in it, a stair
    standing in it included: perhaps an existing stair being altered, which BO105.10.2 to BO105.10.4 reach), so neither
    is read (review round 1 of the rear addition), and one whose work-area mark can't be read ("yes", 1: it may say
    in the work area; review round 2). Only a work-area mark left out or said false is read as none."""
    return _stairs_whose_rooms(description, lambda r: r.get(ADDITION) is True
                               and (r.get(WORK) is None or r.get(WORK) is False))


def _flight_ends(st, reader, rooms) -> list[tuple[float, frozenset]] | None:
    """The flight's foot and head, each (its elevation, the ids of the rooms it stands in there), read where
    _flight_points reads them (one tread back from the first nosing, one tread on from the top nosing); None where
    the flight or a room can't be read."""
    pts = _flight_points(st, reader) if isinstance(st, dict) else None
    if not pts:
        return None
    ends = []
    for pair in (pts[-4:-2], pts[-2:]):
        ids = set()
        for x, y, z, low in pair:
            got = _covering(rooms, reader, x, y, z, low)
            if got is None:
                return None
            ids |= {r.get("id") for r in got if isinstance(r.get("id"), (str, int))}
        ends.append((pair[0][2], frozenset(ids)))
    return ends


def stairs_meeting_existing(description) -> set[str]:
    """The flights of stairs_in_addition that may carry on a stair the addition doesn't build: a foot or head in one
    room, at one elevation (within LEVEL), with a foot or head of a flight not in the addition, or of one that itself
    carries on such a stair. BO105.10.4: "Where risers are added to an existing stair, the tread and riser dimension
    of the added risers shall match the existing stair", which R318.7.5.1's limits (within any one flight) don't
    check: an 8 in riser carrying on a 7 1/4 in existing stair passes them. Whether a new flight in an addition
    carrying on an existing one is "risers added" is not settled by Appendix BO (BO106.1 holds an addition to new
    construction), so its passes are not kept: the guard holds, a person checks. A flight whose ends, or any other
    flight's, can't be read: not known, so it is listed too (never kept on a guess). Pushes only toward needs review."""
    new = set(stairs_in_addition(description))
    if not new:
        return set()
    reader, rooms = _reader(description), _rooms(description)
    stairs = [s for s in flights_given(description) or [] if isinstance(s, dict)]
    ends = {k: _flight_ends(s, reader, rooms) if reader is not None and rooms is not None else None
            for k, s in enumerate(stairs)}
    if any(e is None for e in ends.values()):
        return new
    met = set()
    while True:                 # carried on from an existing flight through one of the addition's: met too
        older = [k for k, s in enumerate(stairs) if s.get("id") not in new or s.get("id") in met]
        more = {s["id"] for k, s in enumerate(stairs) if s.get("id") in new and s["id"] not in met
                and any(abs(z - z2) <= LEVEL and ids & ids2 for z, ids in ends[k]
                        for j in older if j != k for z2, ids2 in ends[j])}
        if not more:
            return met
        met |= more


def _stairs_whose_rooms(description, marked) -> dict[str, bool]:
    """{flight id: True} for each flight every room of which is found and `marked`; see stairs_out_of_work_area."""
    reader, rooms = _reader(description), _rooms(description)
    stairs = flights_given(description)          # each flight alone: the stairs found too
    if reader is None or rooms is None or not isinstance(stairs, list):
        return {}
    ids = [s.get("id") for s in stairs if isinstance(s, dict)]
    out = {}
    for st in stairs:
        if not isinstance(st, dict) or not isinstance(st.get("id"), str) or ids.count(st["id"]) > 1:
            continue
        pts, top = _flight_points(st, reader), _overhead_top(st, reader)
        if not pts or top is None:
            continue
        seen = []
        for x, y, z, low in pts:
            got, over = _covering(rooms, reader, x, y, z, low), _above(rooms, reader, x, y, z, top)
            if not got or over is None:
                break
            seen += got + over
        else:
            if seen and all(marked(r) for r in seen):
                out[st["id"]] = True
    return out


def stair_rooms(description) -> dict[str, frozenset]:
    """{flight id: the ids of the rooms it stands in}: the room under each nosing, at its foot (one tread back from the
    first nosing) and at its head (one tread on from the top nosing), as _flight_points and _covering find them: the
    room under each point with the highest floor at or below it, on the story the point stands on (the highest level
    at or below it, of `levels` and `all_levels`), so a head on a mid-flight landing reads in the stair's room below it, and a
    point over no room on its own story is never read in a room on a story under it (review round 1 of part d4: a
    stair room not drawn upstairs read the changed one below). A flight with a point over no room on its story, a room
    with no id, no all_levels given or the levels' elevations not read, anything that can't be read, or an id given twice is left out (not
    known). Its overhead isn't read: which rooms a flight stands in, not those over it (the Existing Building
    Code's change of part of a building: design_checker/existing_work.py, part d4)."""
    reader, rooms = _reader(description), _rooms(description)
    stairs = flights_given(description)          # each flight alone: the stairs found too
    if reader is None or rooms is None or not isinstance(stairs, list):
        return {}
    ids = [s.get("id") for s in stairs if isinstance(s, dict)]
    # every level the model has, the stories (`levels`) and every other (`all_levels`: a story with nothing drawn on it
    # is only there; review round 2 of part d4: left out, a flight reaching it read the changed room on the story
    # below). A roof or datum among them only bounds more tightly; a level that can't be read, no flight known
    # without all_levels (an older host) a story with nothing drawn can't be told from none: no flight known, as
    # routes._discharging traces no stair without it (review round 3 of part d4)
    if not isinstance(description.get("all_levels"), list) or not description["all_levels"]:
        return {}
    levels = [lv for key in ("levels", "all_levels") for lv in (description.get(key) if isinstance(description.get(key), list)
                                                               else [])]
    if not all(isinstance(lv, dict) for lv in levels):
        return {}
    try:
        storeys = sorted(reader.length(lv.get("elevation"), "the level's elevation") for lv in levels)
    except Stop:
        return {}
    out = {}
    for st in stairs:
        if not isinstance(st, dict) or not isinstance(st.get("id"), str) or ids.count(st["id"]) > 1:
            continue
        pts = _flight_points(st, reader)
        if not pts:
            continue
        seen = set()
        for x, y, z, _ in pts:
            # the room each point stands over on the story it stands on: its floor the highest at or below the point
            # and not below that story's level (a head on a mid-flight landing stands in the stair's room below it,
            # the twelve-unit apartment's flights; a point over no room on its story finds none)
            under = [e for e in storeys if e <= z + LEVEL]
            if not under:
                break
            got = _covering(rooms, reader, x, y, z, under[-1])
            if not got or not all(isinstance(r.get("id"), str) for r in got):
                break
            seen |= {r["id"] for r in got}
        else:
            if seen:
                out[st["id"]] = frozenset(seen)
    return out


STORY_REACH = 72.0      # in: rooms whose floors are this close to the room's are read as on its story too (a split
#                         basement drawn on its own level id; 6 ft, R202 STORY ABOVE GRADE PLANE's own measure)


def story_out_of_work_area(description, room_id) -> bool:
    """Whether the room's story is wholly out of the work area: the room is found once; every room of the house says
    its story (`level`) and has a readable floor; every room on its story, and every room whose floor is within
    STORY_REACH of its floor (a split level on its own level id), is marked not in it; and no enclosed space with no
    room drawn stands on its story or says none (review round 2: a new bedroom drawn with no level, or on a level of
    its own beside the basement, let an existing bedroom's fail turn). Never for a room marked in an addition: new
    construction, whose sleeping rooms R319.6 asks an escape opening of whatever the work area (the rear addition)."""
    rooms, reader = _rooms(description), _reader(description)
    if rooms is None or reader is None or not isinstance(room_id, str):
        return False
    same = [r for r in rooms if r.get("id") == room_id]
    if len(same) != 1 or not all(isinstance(r.get("level"), str) for r in rooms):
        return False
    try:
        floors = [floor_elevation(r, reader) for r in rooms]
    except Stop:
        return False
    if same[0].get(ADDITION) is True:        # new construction: R319.6 asks each new sleeping room of an addition one
        return False
    mine = floors[rooms.index(same[0])]
    near = [r for r, f in zip(rooms, floors) if abs(f - mine) < STORY_REACH]
    if not all(r.get(WORK) is False for r in near):
        return False
    level = same[0]["level"]
    unknown = description.get("unknown_spaces") if isinstance(description, dict) else None
    if unknown is not None and not isinstance(unknown, list):
        return False
    # an enclosed space with no room drawn (it may be a new bedroom) blocks it unless it stands on another level whose
    # elevation (`levels`) is a story's reach away from the room's floor (review round 4: a split level beside it)
    elevations = {}
    for lv in description.get("levels") if isinstance(description.get("levels"), list) else []:
        if isinstance(lv, dict) and isinstance(lv.get("id"), str):
            try:
                elevations[lv["id"]] = reader.length(lv.get("elevation"), "the level's elevation")
            except Stop:
                pass

    def far(space) -> bool:
        lv = space.get("level") if isinstance(space, dict) else None
        return isinstance(lv, str) and lv != level and lv in elevations             and abs(elevations[lv] - mine) >= STORY_REACH
    if not all(far(s) for s in unknown or []):
        return False
    here = [r for r in rooms if r.get("level") == level]
    return bool(here) and all(r.get(WORK) is False for r in here)


# ---- window replacement (docs/decisions/2026-12-01_window_replacement.md) -----------------------------------------
# A window marked a replacement (openings[].replacement, Revit's Gordium: Replacement window: an existing window, its
# sash and glazed portion, being replaced, BO102.6), read the same way: only true counts, and only for an opening whose
# id is given once (which opening a row is about must be known). Each window part of the house law is named by its
# opening's id (WINDOW_AS: a part id is one part across every kind, and the opening's id is its escape opening's too).
REPLACEMENT = "replacement"
WINDOW_AS = "{id} (window)"


def _openings_once(description) -> dict[str, dict]:
    """{id: opening} for every opening given as a mapping whose id is text and given once."""
    openings = description.get("openings") if isinstance(description, dict) else None
    if not isinstance(openings, list):
        return {}
    ids = [o.get("id") for o in openings if isinstance(o, dict)]
    return {o["id"]: o for o in openings
            if isinstance(o, dict) and isinstance(o.get("id"), str) and ids.count(o["id"]) == 1}


def openings_once(description) -> dict[str, dict]:
    """{id: opening} for every opening given as a mapping whose id is text and given once."""
    return _openings_once(description)


def replacement_openings(description) -> set[str]:
    """The ids of the windows marked replacements (openings[].replacement true): a mark not true (false, left out, or
    one that can't be read) is no replacement, which leaves R319's rows about the opening as the code for new work gives
    them (a fail stands: never a false pass); R321.2.1's fail on an existing house is read apart (`window_openings`).
    A door marked one is none: R319.5 and BO105.2.3 relieve replacement windows only (review round 1 of window
    replacement; Revit's mark is a window's alone)."""
    from model_measurement.interior.openings import IS_DOOR
    return {i for i, o in _openings_once(description).items()
            if o.get(REPLACEMENT) is True and not (isinstance(o.get("operation"), str)
                                                   and IS_DOOR.get(o["operation"]) is True)}


def window_openings(description) -> dict[str, tuple[dict, dict | None]]:
    """{window part id (WINDOW_AS): (its opening, the room it opens from, or None where that room isn't found once)}:
    what R321.2.1's rows are about, for the house guard (a replacement, or a room of an addition)."""
    rooms = _rooms(description) or []
    ids = [r.get("id") for r in rooms]
    out = {}
    for i, o in _openings_once(description).items():
        room = o.get("room")
        found = next((r for r in rooms if r.get("id") == room), None) if ids.count(room) == 1 else None
        out[WINDOW_AS.format(id=i)] = (o, found)
    return out


# ---- the change of occupancy (docs/decisions/2026-12-01_change_of_occupancy.md) -------------------------------------
# BO107.2.3: "Where a habitable attic or habitable space exists or is created in an existing building, ceiling heights
# shall be not less than 6 feet 8 inches": every room of a house whose use changes (a one-family made two-family), not
# only the work area's. A room marked in an addition is new construction, held to R313.1 by the addition's own rule
# (BO106.1), so it is no part here; one whose addition mark can't be read is (the stricter reading, never left out).
OCCUPANCY_KIND = "occupancy_room"
OCCUPANCY_AS = "{id} (change of occupancy)"
OCCUPANCY_NAMES = {"work_area_room_ceiling_height": "occupancy_room_ceiling_height",
                   "work_area_room_ceiling_flat": "occupancy_room_ceiling_flat",
                   "work_area_room_sleeping": "occupancy_room_sleeping"}
# an enclosed space with no room drawn in it may be habitable space (a bedroom nobody drew): never left out
OCCUPANCY_UNKNOWN = ("an enclosed space with no room drawn in it: whether it is habitable space, and how high its "
                     "ceiling is, aren't known")


def occupancy_rooms(description) -> list | None:
    """The occupancy_room parts, for a house whose use the work changes (the caller reads that fact): one per room not
    marked in an addition (rooms[].in_addition true), measured as the work-area rooms are (rooms.measure_work_area_room:
    the least ceiling height, whether it is one height, whether it is a sleeping room), under its own names; one marked
    `maybe` per enclosed space with no room drawn in it (unknown_spaces). None where the rooms aren't read."""
    reader, rooms = _reader(description), _rooms(description)
    if reader is None or rooms is None:
        return None
    parts = []
    for r in rooms:
        if r.get(ADDITION) is True:
            continue
        measures, more, stopped = measure_work_area_room(r, reader)
        parts.append({"id": OCCUPANCY_AS.format(id=r["id"]) if isinstance(r.get("id"), str) else r.get("id"),
                      "name": name_of(r), "measures": {OCCUPANCY_NAMES[k]: v for k, v in measures.items()},
                      "not_measured": {OCCUPANCY_NAMES[k]: v for k, v in stopped.items()}, "more": more})
    spaces = description.get("unknown_spaces")
    for s in spaces if isinstance(spaces, list) else []:
        if isinstance(s, dict) and isinstance(s.get("id"), str):
            parts.append({"id": OCCUPANCY_AS.format(id=s["id"]), "name": name_of(s), "measures": {},
                          "not_measured": {n: OCCUPANCY_UNKNOWN for n in OCCUPANCY_NAMES.values()},
                          "more": {"enclosed_areas": [s["id"]]},     # the one card (panel_data: review round 2)
                          "maybe": OCCUPANCY_UNKNOWN})
    return parts


def openings_in_addition(description) -> set[str]:
    """The ids of the openings (each given once) whose room (given once) is marked in an addition: new construction
    (BO106.1), which BO107.2.1's relief for an existing escape opening never reaches."""
    rooms = _rooms(description) or []
    ids = [r.get("id") for r in rooms]
    added = {r["id"] for r in rooms if r.get(ADDITION) is True and isinstance(r.get("id"), str)
             and ids.count(r["id"]) == 1}
    return {i for i, o in _openings_once(description).items() if o.get("room") in added}
