"""Windows (2025 Building Code of New York State 1015.8, window openings): for every window the description's
`openings` give (every opening whose operation isn't a door's), whether it opens, how high the bottom of its clear
opening stands above its room's finished floor and above the finished grade or other surface below it outside,
whether a 4-inch sphere passes through it fully open, and what the architect states of its fall prevention.

The clear opening is the escape openings' own (openings.clear_opening: the frame less its sashes fully open, or the
maker's stated net clear opening), each figure taken the cautious way for 1015.8, which asks the most of a low sill
high above the ground:
  - above the floor: the LOWEST bottom the clear opening could have (the drawn one and the maker's, where both are
    given and agree within 1/16 in) less the room's finished floor;
  - above the grade: the HIGHEST bottom less the LOWEST ground given outside (`ground_outside`), or the floor of the
    area well drawn outside it where that is lower. The ground is the surface below, as the Revit reader reads it 1 in
    beyond the wall; a roof, deck or balcony below the window that stands higher than the ground makes the true drop
    smaller, so the figure is never too small (never a window set aside that 1015.8 reaches);
  - above the floor: not known where a stair stands in the room (the floor below the window may be a landing or a
    step: Gordium's reading, the 36 inches is from the walking surface below it) or the stairs aren't given;
  - item 2's least is given only under 75 ft (a roof or balcony between can only lower it); at 75 ft or more it
    isn't known unless nothing stands between, which no host says yet (review round 2);
  - a 4-inch sphere: passes (yes) where the clear opening is 4 in or more in both width and height; doesn't (no) where
    nothing opens, where a sliding window's opening (the frame less its sashes, exactly as drawn) is under 4 in either
    way, or where the frame itself is; otherwise not known (a hinged or maker-stated opening is seen straight on, and a
    sphere may pass at a slant past an open sash).
Unless the description states `openings_complete: true` (every window of the building is in its openings), one more
part stands for the windows it may leave out, nothing measured, so 1015.8 never passes the building on the windows
sent alone (review round 2: the Revit reader sends openings with a closed workset's or an unloaded link's left out).
Whether a window's room is in a basement isn't worked out yet (item 1.1's proviso: 1031.2 asks basements an escape
opening). A window whose operation names a door (`side_hinged_door`, `sliding_door`) isn't a window; one whose operation
doesn't say (fixed, pivot, tilt-turn, other) is measured as a window, since it may be one (more windows, never fewer).
Plain code, no AI.
"""

from model_measurement.interior.openings import (AGREE, IS_DOOR, NONE, OPERATIONS, SLIDING, clear_opening,
                                                 grounds)
from model_measurement.interior.read import Reader, choice, name_of, tidy
from model_measurement.interior.rooms import floor_elevation
from model_measurement.interior.stops import Stop

SPHERE = 4.0            # in: 1015.8 items 1.1 and 2.2, "a 4-inch-diameter (102 mm) sphere"
# in: a margin for a floor finish not drawn (GOD-99): the format's floor_elevation is the finished floor, but Revit
# reads it as the level and its offset, confirmed against the slab top, so a finish on the slab may stand above it. A thick tile mortar bed runs to 2 in at most (ANSI A108.1A's thick-bed method, 1 1/4 in least and
# 2 in most, as JLC's "Q&A: Reinforcing Mud-Bed Tile Floors" reads it,
# https://www.jlconline.com/how-to/interiors/q-a-reinforcing-mud-bed-tile-floors_o/, read 2026-12-21), with the tile
# or stone on it about 3/4 in more; taken as 6 in, more than twice that, so a finish never closes the margin
FLOOR_FINISH_MOST = 6.0
BELOW = 1 / 16          # in: a clear opening's bottom this far under its room's floor is drawing noise (read as 0)
# the description's `fall_prevention` (what the architect states of the window), and the measures each sets true
FALL_PREVENTION = {
    "astm_f2090_fall_prevention_device": "window_fall_prevention_device_f2090",
    "astm_f2090_opening_control_device": "window_opening_control_device_f2090",
    "astm_f2006_fall_prevention_device": "window_fall_prevention_device_f2006",
    "none": None,
}
STATED = ("window_fall_prevention_device_f2090", "window_opening_control_device_f2090",
          "window_fall_prevention_device_f2006")
CLEAR = ("window_sill_above_floor", "window_sill_above_grade", "window_sill_above_grade_least",
         "window_admits_4_in_sphere")
LOW_FLOOR = "window_floor_above_grade_most"     # GOD-99: the most the room's floor stands over the surface below outside
# the rules read whether that bound is proved within each law's reach (1015.8: 36 in, the 36 in sill over 72 in; R321.2.1:
# 48 in, the 24 in sill over 72 in): yes only where proved, no otherwise (the bound over it, or not worked out), so a
# window whose sill is known is checked on its sill as before (review round 1: a bound not known made every such
# window's applies_when unknown, a pass became needs review). The bound itself and why it isn't known go in `more`
LOW_WITHIN = {"window_floor_proved_within_36": 36.0, "window_floor_proved_within_48": 48.0}
NOT_STATED = ("the window's fall prevention isn't stated (an ASTM F2090 window fall prevention device or window "
              "opening control device, an ASTM F2006 window fall prevention device, or none)")
NOT_A_LIST = "the windows weren't read: the model's openings aren't given as a list"
NOT_GIVEN = "the windows weren't read: the model doesn't give its openings (windows and doors)"
NOT_COMPLETE = ("the model doesn't say its openings are every window of the building (a window on a closed workset or "
                "in an unloaded link isn't sent), so windows it leaves out are a person's check")
COMPLETE_PART = "windows the model may leave out"
BASEMENT = ("whether the window's room is in a basement (a story that is not a story above grade plane, which 1031.2 "
            "asks an escape opening of) isn't worked out yet")
# said on the Building Code's 1015.8 rows and the Residential Code's R321.2.1 rows alike (window replacement, review
# round 4: "a stair stands" was said where the stairs only weren't read, and named 1015.8's 36 inches on R321.2.1's rows)
STAIR_IN_ROOM = ("a stair, ramp or ladder may stand in the window's room (one is drawn there, or they aren't all read), "
                 "so the floor below the window may be a landing or a step, not the room's floor: its sill above the "
                 "floor it stands over isn't known (Gordium's reading: a sill's height is from the walking surface below "
                 "the window)")
FLOOR_UNCONFIRMED = ("the window's room has no floor elevation confirmed by the slab under the whole room, so how high its "
                     "floor stands above the ground outside isn't known")
FLOOR_SLOPES = "the window's room has a sloping floor, so how high its floor stands at the window isn't known"
LOFT_MAY_STAND = ("a floor may stand within the window's room above its floor (the description doesn't say there are no "
                  "sleeping lofts, a room is drawn within another's height, or a thing with a flat top over 4 ft "
                  "stands in the room), so the walking surface below the window may be higher than the room's floor")
WELL_STATED = ("the window's area well marks are set (or a well is given without its floor), and a well's floor may be "
               "lower than the ground read outside, so how high the floor stands above the surface below the window isn't known")
LEAST_HIGH = ("the least the window's bottom stands above the ground is 75 feet or more, but a roof, deck or balcony "
              "below it would make it less, and the model doesn't say nothing stands between")
SPHERE_UNKNOWN = ("the window's clear opening is under 4 in one way, seen straight on, but a 4 in sphere may "
                  "still get through at a slant past its open sash: whether one does isn't known")


def measure_windows(description, stated_stories=None) -> dict:
    """{"parts": [window part, ...] or None, "problems": [...]}: one part per window of the description's openings, in
    the interior measuring's shape (id, name, measures, not_measured, more: its room's id as `room`). None, with the reason,
    where the openings aren't a list (every 1015.8 row then needs review)."""
    if not isinstance(description, dict) or description.get("openings") is None:
        return {"parts": None, "problems": [NOT_GIVEN]}
    if not isinstance(description.get("openings"), list):
        return {"parts": None, "problems": [NOT_A_LIST]}
    try:
        reader = Reader(description.get("units"))
    except (KeyError, TypeError):
        return {"parts": None, "problems": ["the windows weren't read: the description's units can't be read"]}
    rooms = description.get("rooms") if isinstance(description.get("rooms"), list) else None
    try:
        lofts = lofts_may_stand(description)
    except Exception:                                 # never a crash, never a guess
        lofts = "the rooms can't be read to tell"
    parts, problems = [], []
    for n, o in enumerate(description["openings"], 1):
        if not isinstance(o, dict):
            problems.append(f"opening {n} isn't a mapping: no window of it is measured")
            parts.append({"id": f"opening {n}", "name": f"opening {n}", "measures": {}, "more": {},
                          "not_measured": {m: "it isn't a mapping" for m in ("window_operable", *CLEAR, *STATED,
                                                                                      *LOW_WITHIN)}})
            continue
        try:
            operation = choice(o.get("operation"), OPERATIONS, "the opening's operation")
        except Stop:
            operation = None                         # it may be a window: measured as one, its operation unread
        if operation is not None and IS_DOOR.get(operation) is True:
            continue                                 # a door: 1015.8 is about windows
        parts.append(_window(o, operation, reader, rooms, stair_points(description, reader, stated_stories), lofts))
    # a window the model leaves out has no row of its own; `openings: []` says there are none at all (the format's own
    # claim of none), so only a list that holds some needs the statement that it holds every one
    if description["openings"] and description.get("openings_complete") is not True:
        parts.append({"id": COMPLETE_PART, "name": "Windows the model may leave out", "measures": {}, "more": {},
                      "not_measured": {m: NOT_COMPLETE for m in ("window_operable", *CLEAR, *STATED,
                                                                                *LOW_WITHIN)}})
    return {"parts": parts, "problems": problems}


def stair_points(description, reader, stated_stories=None):
    """Every plan point of every flight's nosings, or None where a stair or other way between floors may stand anywhere:
    the nosings can't be read; a ramp, alternating tread device or ship's ladder isn't said to be none (one in the room
    puts the walking surface below a window above its floor: Gordium's reading, as the stairs'); or "no stairs" is said
    where the building may have another floor: more than one level listed (`levels`, `all_levels`, as the routes count
    them: an id that can't be read is one more), a stated count of stories above one (the description's, or the
    check's `stated_stories`, as the stair rules read it), no level listed at all, or floors at different heights or a ground the Building Code's landing
    doesn't allow (as the interior measuring refuses the claim; review rounds 3 and 4)."""
    stairs = description.get("stairs")
    if not isinstance(stairs, list):
        return None
    if any(description.get(k) != [] for k in ("ramps", "alternating_tread_devices", "ships_ladders")):
        return None
    if not stairs:
        from model_measurement.interior import BUILDING_LANDING, _stairs_against_floors
        try:
            from model_measurement.routes import _levels_listed
            stories = (description.get("building") or {}).get("stories_above_grade_plane")
            if len(_levels_listed(description)) != 1 or (
                    stories is not None and not (type(stories) is int and stories <= 1)):
                return None                   # the levels as the routes count them, an unreadable one among them
            if _stairs_against_floors(description, reader, stated_stories, landing=BUILDING_LANDING):
                return None
        except Exception:                             # never a crash, never a guess
            return None
    out = []
    try:
        for st in stairs:
            for n, nosing in enumerate(st.get("nosings") or [], 1):
                out += [(x, y) for x, y, _ in reader.points(nosing, 3, f"nosing {n}", 2)]
            if not st.get("nosings"):
                return None
    except (Stop, AttributeError, TypeError):
        return None
    return out


def _window(o: dict, operation, reader, rooms, stairs=(), lofts="not worked out") -> dict:
    measures, stopped, more = {}, {}, {}
    if operation is None:
        try:
            choice(o.get("operation"), OPERATIONS, "the opening's operation")
        except Stop as s:
            stopped["window_operable"] = s.reason
    else:
        measures["window_operable"] = operation != "fixed"
    if isinstance(o.get("escape"), bool):
        measures["window_marked_escape"] = o["escape"]
    else:
        stopped["window_marked_escape"] = "it isn't said whether the window is an emergency escape and rescue opening"
    try:
        room = _room_of(o.get("room"), rooms)
        if not isinstance(room.get("sleeping"), bool):
            raise Stop("flag_missing", what="the window's room", question="it is a sleeping room")
        measures["window_room_sleeping"] = room["sleeping"]
    except Stop as s:
        stopped["window_room_sleeping"] = s.reason
    try:
        clear, bottoms = clear_opening(o, reader)
    except Stop as s:
        clear, bottoms = None, []
        for m in CLEAR:
            stopped[m] = s.reason
        if operation == "fixed" and s.key == "clear_differs":   # marked fixed, but the maker's opening opens
            measures.pop("window_operable", None)
            stopped["window_operable"] = f"the window is marked fixed, but its clear opening says otherwise: {s.reason}"
    if clear == NONE:
        measures["window_admits_4_in_sphere"] = False                  # nothing opens: no sphere passes
        for m in ("window_sill_above_floor", "window_sill_above_grade", "window_sill_above_grade_least"):
            stopped[m] = "the window has no clear opening (it doesn't open)"
    elif clear is not None:
        left, right, bottom, top = clear
        low, high = min(bottoms or [bottom]), max(bottoms or [bottom])
        try:
            sill = low - _floor_of(o.get("room"), rooms, reader)
            if _stair_in(o.get("room"), rooms, reader, stairs):
                raise _Unknown(STAIR_IN_ROOM)
            if sill < -BELOW:
                raise Stop("sill_below_floor", sill=tidy(sill))
            measures["window_sill_above_floor"] = tidy(max(sill, 0.0))
        except (Stop, _Unknown) as s:
            stopped["window_sill_above_floor"] = s.reason
        try:
            below = grounds(o, reader)
            well = o.get("area_well")
            if isinstance(well, dict) and well.get("floor_elevation") is not None:
                below.append(reader.length(well.get("floor_elevation"), "the area well's floor"))
            measures["window_sill_above_grade"] = tidy(high - min(below))
            least = low - max(grounds(o, reader))
            if least < 900 - 1e-9:                    # a surface between only lowers it: still under 75 ft
                measures["window_sill_above_grade_least"] = tidy(least)
            else:
                stopped["window_sill_above_grade_least"] = LEAST_HIGH
        except Stop as s:
            stopped["window_sill_above_grade"] = stopped["window_sill_above_grade_least"] = s.reason
        try:
            passes = _sphere(o, operation, reader, right - left, top - bottom)
            if passes is None:
                stopped["window_admits_4_in_sphere"] = SPHERE_UNKNOWN
            else:
                measures["window_admits_4_in_sphere"] = passes
        except Stop as s:
            stopped["window_admits_4_in_sphere"] = s.reason
    stopped["window_room_basement"] = BASEMENT
    try:
        bound = _floor_above_grade_most(o, rooms, reader, stairs, lofts)
        more[LOW_FLOOR] = bound
    except (Stop, _Unknown) as s:
        bound = None
        more[LOW_FLOOR + "_not_known"] = s.reason
    measures.update({m: bound is not None and bound <= most for m, most in LOW_WITHIN.items()})
    stated = o.get("fall_prevention")
    if stated is None:
        stopped.update({m: NOT_STATED for m in STATED})
    elif isinstance(stated, str) and stated in FALL_PREVENTION:
        measures.update({m: m == FALL_PREVENTION[stated] for m in STATED})
        more["fall_prevention"] = stated
    else:
        why = (f"the window's fall prevention ({stated!r}) isn't one Gordium knows: one of "
               + ", ".join(FALL_PREVENTION))
        stopped.update({m: why for m in STATED})
    if isinstance(o.get("room"), str):
        more["room"] = o["room"]
    part = {"id": o.get("id"), "name": name_of(o)}
    part.update(measures=measures, not_measured=stopped, more=more)
    return part


def _floor_above_grade_most(o, rooms, reader, stairs, lofts) -> float:
    """The most the finished floor of the window's room can stand above the lowest finished grade or other surface
    below the window outside (GOD-99, 1015.8): the room's floor elevation (the slab top the host confirmed under the
    whole room) plus FLOOR_FINISH_MOST for a finish not drawn, less the lowest ground given outside the window (or an
    area well's floor drawn there, where lower). Where this is 36 in or less, the window's bottom can't be both under
    36 in above the floor and over 72 in above the surface outside, whatever its clear opening: 1015.8 doesn't apply,
    with no sill measured at all. Not known where the room's floor isn't one confirmed level elevation (not given, or
    sloping), a stair, ramp or ladder may stand in the room (the walking surface below the window may be a landing
    higher than the floor), no ground is given, or the window's own marks state an area well (its floor may be lower
    than any ground read). Nor where a floor may stand within the room above its floor (`lofts`: why one may, from
    lofts_may_stand; review round 1 of GOD-99: a loft's floor would be the surface below a high window), and never
    below 0 (a floor below the ground outside: at most 0 in above it)."""
    room = _room_of(o.get("room"), rooms)
    if room.get("floor_elevation") is None:
        raise _Unknown(FLOOR_UNCONFIRMED)
    if room.get("floor_unconfirmed") not in (None, []):
        raise _Unknown(FLOOR_UNCONFIRMED)            # part of the floor on no slab, or a step between slab tops
    if room.get("floor_slope") not in (None, 0):
        raise _Unknown(FLOOR_SLOPES)
    if _stair_in(o.get("room"), rooms, reader, stairs):
        raise _Unknown(STAIR_IN_ROOM)
    if lofts is not None or room.get("high_top_reading") is not None:
        raise _Unknown(LOFT_MAY_STAND)
    if o.get("stated_well") not in (None, {}):
        raise _Unknown(WELL_STATED)
    below = grounds(o, reader)
    well = o.get("area_well")
    if isinstance(well, dict) and well.get("floor_elevation") is not None:
        below.append(reader.length(well.get("floor_elevation"), "the area well's floor"))
    elif well is not None:
        raise _Unknown(WELL_STATED)
    return tidy(max(0.0, floor_elevation(room, reader) + FLOOR_FINISH_MOST - min(below)))


def lofts_may_stand(description) -> str | None:
    """Why a floor may stand within a room above its floor, for the window bound (None: none may): the description
    doesn't list its sleeping lofts as none (`sleeping_lofts: []`, which a house's trusted "no sleeping lofts" claim
    stands for), a room is drawn within another room's height or can't be read to tell (has_none.room_within), a room
    is drawn with no floor read (room_within leaves those out: a loft drawn as a room whose floor wasn't read; review
    round 3), or an enclosed space has no room drawn in it or a room isn't on the plan (as has_none.read refuses the
    house's claim beside them)."""
    if description.get("sleeping_lofts") != []:
        return "sleeping lofts not said to be none"
    if description.get("unknown_spaces"):
        return "an enclosed space has no room drawn in it"
    for r in description.get("rooms") or []:
        if not isinstance(r, dict) or r.get("on_plan") is False:
            return "a room isn't on the plan"
        if r.get("floor") is None or r.get("floor_elevation") is None or r.get("floor_not_read") is not None:
            return f"room {name_of(r)}'s floor isn't read, to tell whether it stands within another room"
    from model_measurement.interior.has_none import room_within
    return room_within(description)


def _sphere(o, operation, reader, width, height):
    """Whether a 4-inch sphere passes the clear opening fully open (True, False), or None where that isn't known."""
    if width >= SPHERE - 1e-9 and height >= SPHERE - 1e-9:
        return True
    if operation in SLIDING and o.get("frame") is not None and o.get("stated_clear") is None:
        return False                                  # the frame less its sashes, exactly as drawn
    if o.get("frame") is not None:
        left, right, bottom, top = reader.rectangle(o.get("frame"), "the opening's frame")
        if right - left < SPHERE - AGREE or top - bottom < SPHERE - AGREE:
            return False                              # the frame's own opening is under 4 in
    return None


class _Unknown(Exception):
    """A figure that isn't known, with its reason."""

    def __init__(self, reason):
        self.reason = reason
        super().__init__(reason)


def _stair_in(room_id, rooms, reader, stairs) -> bool:
    """Whether a stair may stand in the room: a nosing point within its floor (1 in to spare), or the stairs unread."""
    if stairs is None:
        return True
    try:
        floor = reader.outline(_room_of(room_id, rooms).get("floor"), "the room's floor").buffer(1.0)
    except Stop:
        return True
    from shapely.geometry import Point
    return any(floor.covers(Point(x, y)) for x, y in stairs)


def _room_of(room_id, rooms) -> dict:
    if rooms is None:
        raise Stop("not_read", what="rooms", key="rooms")
    same = [r for r in rooms if isinstance(r, dict) and isinstance(room_id, str) and r.get("id") == room_id]
    if not same:
        raise Stop("room_unknown")
    if len(same) > 1:
        raise Stop("room_twice", count=len(same), id=room_id)
    return same[0]


def _floor_of(room_id, rooms, reader) -> float:
    return floor_elevation(_room_of(room_id, rooms), reader)
