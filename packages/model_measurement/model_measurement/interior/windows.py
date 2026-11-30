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
  - a 4-inch sphere: passes (yes) where the clear opening is 4 in or more in both width and height; doesn't (no) where
    nothing opens, where a sliding window's opening (the frame less its sashes, exactly as drawn) is under 4 in either
    way, or where the frame itself is; otherwise not known (a hinged or maker-stated opening is seen straight on, and a
    sphere may pass at a slant past an open sash).
A window whose operation names a door (`side_hinged_door`, `sliding_door`) isn't a window; one whose operation
doesn't say (fixed, pivot, tilt-turn, other) is measured as a window, since it may be one (more windows, never fewer).
Plain code, no AI.
"""

from model_measurement.interior.openings import (AGREE, IS_DOOR, NONE, OPERATIONS, SLIDING, clear_opening,
                                                 grounds)
from model_measurement.interior.read import Reader, choice, name_of, tidy
from model_measurement.interior.rooms import floor_elevation
from model_measurement.interior.stops import Stop

SPHERE = 4.0            # in: 1015.8 items 1.1 and 2.2, "a 4-inch-diameter (102 mm) sphere"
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
         "window_passes_4_in_sphere")
NOT_STATED = ("the window's fall prevention isn't stated (an ASTM F2090 window fall prevention device or window "
              "opening control device, an ASTM F2006 window fall prevention device, or none)")
NOT_A_LIST = "the windows weren't read: the model's openings aren't given as a list"
NOT_GIVEN = "the windows weren't read: the model doesn't give its openings (windows and doors)"
SPHERE_UNKNOWN = ("the window's clear opening is under 4 in one way, seen straight on, but a 4 in sphere may "
                  "still pass at a slant past its open sash: whether one passes isn't known")


def measure_windows(description) -> dict:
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
    parts, problems = [], []
    for n, o in enumerate(description["openings"], 1):
        if not isinstance(o, dict):
            problems.append(f"opening {n} isn't a mapping: no window of it is measured")
            parts.append({"id": f"opening {n}", "name": f"opening {n}", "measures": {}, "more": {},
                          "not_measured": {m: "it isn't a mapping" for m in ("window_operable", *CLEAR, *STATED)}})
            continue
        try:
            operation = choice(o.get("operation"), OPERATIONS, "the opening's operation")
        except Stop:
            operation = None                         # it may be a window: measured as one, its operation unread
        if operation is not None and IS_DOOR.get(operation) is True:
            continue                                 # a door: 1015.8 is about windows
        parts.append(_window(o, operation, reader, rooms))
    return {"parts": parts, "problems": problems}


def _window(o: dict, operation, reader, rooms) -> dict:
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
        if operation == "fixed":                     # marked fixed, but its opening can't be read: it may open
            measures.pop("window_operable", None)
            stopped["window_operable"] = f"the window is marked fixed, but its clear opening can't be read: {s.reason}"
    if clear == NONE:
        measures["window_passes_4_in_sphere"] = False                  # nothing opens: no sphere passes
        for m in ("window_sill_above_floor", "window_sill_above_grade", "window_sill_above_grade_least"):
            stopped[m] = "the window has no clear opening (it doesn't open)"
    elif clear is not None:
        left, right, bottom, top = clear
        low, high = min(bottoms or [bottom]), max(bottoms or [bottom])
        try:
            sill = low - _floor_of(o.get("room"), rooms, reader)
            if sill < -BELOW:
                raise Stop("sill_below_floor", sill=tidy(sill))
            measures["window_sill_above_floor"] = tidy(max(sill, 0.0))
        except Stop as s:
            stopped["window_sill_above_floor"] = s.reason
        try:
            below = grounds(o, reader)
            well = o.get("area_well")
            if isinstance(well, dict) and well.get("floor_elevation") is not None:
                below.append(reader.length(well.get("floor_elevation"), "the area well's floor"))
            measures["window_sill_above_grade"] = tidy(high - min(below))
            measures["window_sill_above_grade_least"] = tidy(low - max(grounds(o, reader)))
        except Stop as s:
            stopped["window_sill_above_grade"] = stopped["window_sill_above_grade_least"] = s.reason
        try:
            passes = _sphere(o, operation, reader, right - left, top - bottom)
            if passes is None:
                stopped["window_passes_4_in_sphere"] = SPHERE_UNKNOWN
            else:
                measures["window_passes_4_in_sphere"] = passes
        except Stop as s:
            stopped["window_passes_4_in_sphere"] = s.reason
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
