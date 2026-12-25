"""Measuring the inside of a house for egress (escape openings, stairs, guards, the exit door), from a host-neutral
interior description. Plain code written by engineers, no AI (principle 6): same description, same numbers.

    measure(description, whole=None, stated_stories=None)
        -> {"parts": {kind: [part, …] | None}, "problems": [...], "not_checked": [...], "refused"?: {kind: why}, …}

`parts` is exactly what rule_format.parts.rows reads: each part {"id", "name", "within"?, "measures"}, measures
named as rule_format/parts.yaml names them, in inches and square feet. A kind not given in the description is None
(not read, so its rules need review), never an empty list; [] means the description says there are none, unless
that is refused beside what it shows ("no stairs" beside more than one floor: _stairs_against_floors; the stairs
are then None and `refused` says why, {"stair": the reason}). A
measure the description can't settle is left out of `measures` and its reason put in `not_measured` (a rule
reading it then needs review). Other values worked out are in `more`, not yet handed to the rules; a parts.yaml
measure kept there says so in `not_measured` (and guards are their own kind). The input format: docs/interior/interior_description_format.md; each measure's definition:
docs/interior/interior_measurements.md.

What the description says the house has none of (`has_none`, has_none.py) makes that kind's parts an empty list, or
gives each escape opening a measure that follows from it, and is said in `has_none` ({kind: its source and words}) so
the checker shows every rule it sets aside. A part kind no list or claim speaks of is left out of `parts` (not read).

An enclosed space with no room drawn in it (`unknown_spaces`) may be a sleeping room nobody drew: it is given as a
sleeping room marked `maybe` (rule_format.parts: every row about it needs review), so the rooms that are drawn are
still checked and a rule over every sleeping room never passes while one may be missing.
"""

import math

from model_measurement.interior.doors import measure_door
from model_measurement.interior import has_none as none_of
from model_measurement.interior import moot
from model_measurement.interior.guards import measure_guard
from model_measurement.interior.openings import measure_opening
from model_measurement.interior.read import FORMAT, INCHES, Reader, name_of, tidy, yes_no
from model_measurement.interior.rooms import floor_elevation, measure_room
from model_measurement.interior.stairs import measure_stair
from model_measurement.interior.stops import STOPS, Stop, given_text

MEASURED_FORMAT = "gordium.interior_measured/1"
# {part kind: why its "has none" statement isn't used} (has_none.unused, GOD-223): words only
UNUSED = "has_none_unused"
# kind → (the description's key, the words for a list of them, the flag each must carry, what the flag asks)
KINDS = {
    "sleeping_room": ("rooms", "rooms", "sleeping", "a sleeping room"),
    "emergency_escape_opening": ("openings", "openings", "escape", "an emergency escape and rescue opening"),
    "stair": ("stairs", "stairs", None, None),
    "egress_door": ("doors", "doors", "exit", "the required exit door"),
    "guard": ("guards", "guards", None, None),
}


def asked_field(problem: str) -> str | None:
    """The interior description's field a problem of the description's (`problems`) asks the architect to state, read
    back from its words exactly as `_given` makes them: a flag one of a kind's entries doesn't give ("door D01 doesn't
    say whether it is the required exit door (yes or no)": "doors[].exit"), or a kind's list the description doesn't
    give at all ("the stairs weren't read: ...": "stairs"). None for any other words (never a guess): a host names
    its own mark from the field (the Revit add-in's Marks.cs `Feeds`)."""
    if not isinstance(problem, str):
        return None
    for key, words, flag, question in KINDS.values():
        if problem == Stop("not_read", what=words, key=key).reason:
            return key
        if flag:
            for stop in ("flag_missing", "flag_not_yes_no"):
                before, after = STOPS[stop].split("{what}")
                before = before + key[:-1] + " "
                head, _, tail = after.partition("{got}")
                head = head.format(question=f"it is {question}")
                if problem.startswith(before) and len(problem) > len(before) + len(head) and (
                        problem.endswith(head) if not tail else head in problem and problem.endswith(tail)):
                    return f"{key}[].{flag}"
    return None


def off_plan(room) -> bool:
    """A room the host says isn't on the plan where it can be read (`on_plan: false`: in Revit, a Room not enclosed,
    redundant, or unplaced and marked or named a sleeping room): sent so a person checks it, never measured."""
    return isinstance(room, dict) and room.get("on_plan") is False


def _given(description: dict, kind: str, problems: list, scope=None, aside=None):
    """The description's list for a kind, every entry a mapping carrying its flag; None (with a problem) if not. With
    `scope` (moot.Scope), an entry whose flag is left blank where the law makes it moot (moot.why_moot) is taken as
    given (its reason put in `aside`, {id: why}): never read as Yes, never asked."""
    key, words, flag, question = KINDS[kind]
    got = description.get(key)
    if got is None:
        problems.append(Stop("not_read", what=words, key=key).reason)
        return None
    if not isinstance(got, list):
        problems.append(Stop("not_a_list", key=key).reason)
        return None
    set_aside, whys = [], []
    for n, item in enumerate(got, 1):
        if not isinstance(item, dict):
            problems.append(Stop("not_a_mapping", what=key[:-1], n=n).reason)
            return None
        if key == "rooms" and off_plan(item):
            continue                       # a Room the host says isn't on the plan: whether it sleeps may be unsaid
        if key == "openings" and item.get("room") is not None and (said := [w for k, w in (("between_rooms", "it is between two rooms"),
                                                                             ("room_unsure", "its room isn't known"),
                                                                             ("room_candidates", "the rooms it may be in"))
                                                         if item.get(k) is not None]):
            # counted as its room's, it would be an escape opening that may be another's: the list unread (GOD-202)
            problems.append(Stop("room_and_unsure", what=f"opening {name_of(item)}", said=" and ".join(said)).reason)
            return None
        if flag:
            if scope is not None and item.get(flag) is None and (why := moot.why_moot(kind, item, scope)):
                set_aside.append(id(item))
                whys.append(why)
                if aside is not None:
                    aside[id(item)] = why
                continue
            try:
                yes_no(item, flag, f"{key[:-1]} {name_of(item)}", f"it is {question}", required=True)
            except Stop as s:
                problems.append(s.reason)
                return None
    if got and len(set_aside) == len(got):
        # every one set aside: the one to the outside may be drawn some other way (a curtain wall's door), so the
        # list is unread, never "none" (a fail of R318.2's or R319.1's none row)
        # its words name only the reasons given: a door's exit mark is set aside between two rooms only, and a window
        # of a room not used for sleeping only where the house's ticks are read, never under the Building Code (review
        # rounds 2 and 3)
        problems.append(Stop("all_set_aside", what=words, question=question,
                             where="between two rooms or in a room not used for sleeping"
                             if any("marked not a sleeping room" in w for w in whys) else "between two rooms",
                             one="door" if key == "doors" else "window or door").reason)
        return None
    return got


SAME_FLOOR = 0.5      # in: rooms' floors this close are one floor (a threshold's change in level, never a step)
LANDING_STEP = 8.25   # in: RCNYS R318.3.1's exception and R318.3.2, the most a door's outside landing may be below
#                       it; a floor farther above any ground given is reached by a stair or a ramp (or its own way
#                       out at grade, not shown)
# the house code's (RCNYS) landing bounds, (most below the floor, most above): the Building Code's are tighter
# (BUILDING_LANDING), and a check under it passes those (egress._stairs_and_guards)
GROUND_ABOVE = 1.5    # in: R318.3.1, the inside floor at most 1 1/2 in below the threshold, and no landing above it
#                       (a landing over the threshold is a riser, R202 STAIR): ground higher above the floor than this
#                       puts the landing below grade, so a ramp or a stairway to grade (R318.3.1's last sentence)


def _level_id(value):
    """A level's id as the description gives it: text with something in it, or a whole number (never a yes/no)."""
    return value if isinstance(value, str) and value.strip() or type(value) is int else None


HOUSE_LANDING = (LANDING_STEP, GROUND_ABOVE)
# BCNYS 1010.1.4: a door's floor or landing at the same elevation on each side, within 1/2 in (exception 4); its
# looser steps (exceptions 2, 3 and 6: 7 and 7 3/4 in) each turn on what the model doesn't show (a door off an
# accessible route and not swinging over the landing, units not required Accessible, Type A or B, an equipment
# space), so the strict 1/2 in; 1010.1.6: thresholds at most 1/2 in. Gordium's reading: within 1/2 in either way
BUILDING_LANDING = (0.5, 0.5)
_INCHES = {8.25: "8 1/4", 1.5: "1 1/2", 0.5: "1/2"}


def _inches(v: float) -> str:
    return _INCHES.get(v, f"{v:g}")


def _story_reading(whole, reader, stated_stories=None, apart=SAME_FLOOR):
    """(why the building may have more than one story, or None; its floors as (height in inches, whose), or None where
    the description isn't a mapping): the stated count, a level that can't be read, rooms, enclosed spaces or story
    outlines on two or more levels, a floor or level height that can't be read, or floors more than `apart` inches
    apart (_stairs_against_floors: SAME_FLOOR, a step; may_be_more_stories' callers: a story's height)."""
    count, said = stated_stories if isinstance(stated_stories, tuple) else \
        (stated_stories, "the check gives the building {n} stories")
    if (type(count) is int or type(count) is float and math.isfinite(count)) and count >= 2:   # any whole number
        n = str(count) if type(count) is int else f"{count:g}"
        return Stop("stairs_none_several_floors", what=said.format(n=n)).reason, None
    if not isinstance(whole, dict):
        return None, None
    rooms = [r for r in whole.get("rooms") if isinstance(r, dict)] if isinstance(whole.get("rooms"), list) else []
    spaces = [u for u in whole.get("unknown_spaces") if isinstance(u, dict)] \
        if isinstance(whole.get("unknown_spaces"), list) else []
    # each story's exterior walls (`story_outlines`, the Building Code's description): a story drawn with no room
    # placed yet is a floor too (the merge with #231's stair rules: upper walls drawn, rooms not yet)
    outlines = [o for o in whole.get("story_outlines") if isinstance(o, dict)] \
        if isinstance(whole.get("story_outlines"), list) else []
    odd = next((p for p in rooms + spaces + outlines if p.get("level") is not None and _level_id(p["level"]) is None),
               None)
    if odd is not None:                    # a level given that can't be read may be another floor (round 3)
        return Stop("stairs_none_several_floors", what=f"{name_of(odd)}'s level can't be read, so it may be on "
                                                       "another floor").reason, None
    on_rooms = {_level_id(r.get("level")) for r in rooms} - {None}
    levels = on_rooms | ({_level_id(u.get("level")) for u in spaces + outlines} - {None})
    listed = {}                        # the description's levels by id (`levels`: {id, name, elevation})
    for lv in whole.get("levels") if isinstance(whole.get("levels"), list) else []:
        if isinstance(lv, dict) and _level_id(lv.get("id")) is not None:
            listed[lv["id"]] = lv
    if len(levels) > 1:

        def named(level_id):
            lv = listed.get(level_id) or {}
            name = lv.get("name") if isinstance(lv.get("name"), str) and lv["name"].strip() else str(level_id)
            z = lv.get("elevation")
            return (0, z, name) if type(z) in (int, float) and math.isfinite(z) else (1, 0, name)
        order = [n for _, _, n in sorted(named(lv) for lv in levels)]
        shown = " and ".join(order) if len(order) <= 3 else ", ".join(order[:3]) + f" and {len(order) - 3} more"
        who = "its rooms are" if levels == on_rooms else \
            "its rooms, and enclosed spaces with no room drawn, are" if not outlines else \
            "its rooms, enclosed spaces with no room drawn and stories' exterior walls are"
        return Stop("stairs_none_several_floors", what=f"{who} on {len(order)} levels ({shown})").reason, None
    floors = []
    # a room with no floor given, or an enclosed space, stands at its level's height where `levels` gives one (rounds
    # 3 and 4): a height given that can't be read may be another floor, as a room's floor that can't be
    for p in spaces + [r for r in rooms if r.get("floor_elevation") is None]:
        lv = listed.get(_level_id(p.get("level"))) if _level_id(p.get("level")) is not None else None
        if lv is None or lv.get("elevation") is None:
            continue
        try:
            floors.append((reader.length(lv["elevation"], "a level's elevation"), name_of(p)))
        except Stop:
            return Stop("stairs_none_several_floors", what=f"the height of {name_of(p)}'s level can't be read, so "
                                                           "it may be on another floor").reason, None
    for r in rooms:
        if r.get("floor_elevation") is None:
            continue
        try:
            floors.append((floor_elevation(r, reader), name_of(r)))
        except Stop:
            return Stop("stairs_none_several_floors", what=f"{name_of(r)}'s floor height can't be read, so it may "
                                                           "be on another floor").reason, None
    if floors:
        (low, low_name), (high, high_name) = min(floors), max(floors)
        if high - low > apart:
            return Stop("stairs_none_several_floors", what=f"its rooms' floors are at different heights ({low_name}'s "
                                                           f"at {tidy(low):g} in, {high_name}'s at {tidy(high):g} "
                                                           "in)").reason, None
    return None, floors


def may_be_more_stories(whole, reader, stated_stories=None, apart=SAME_FLOOR) -> str | None:
    """Why the building may have more than one story, in _stairs_against_floors' words, or None: its story part alone
    (never the landing or the ground's), shared with Setup's "what the model shows" (design_checker.model_shows, with
    `apart` a story's height), so the two read one building alike (the orchestrator's round 5 on #603)."""
    return _story_reading(whole, reader, stated_stories, apart)[0]


def _stairs_against_floors(whole, reader, stated_stories=None, landing=HOUSE_LANDING) -> str | None:
    """Why "no stairs" (an empty list of stairs) can't be taken beside what the description shows, or None. A stair
    or a ramp joins floors, or each floor has its own way out at grade, which the model doesn't show, so where the
    building may have more than one floor the claim needs review, never a stair rule set aside:
    - its rooms, enclosed spaces with no room drawn (`unknown_spaces`) or stories' exterior walls (`story_outlines`)
      are on two or more `level`s (as the Building Code's description and the Revit add-in place them), named from
      `levels` where it names them;
    - a level given that can't be read (it may be another floor);
    - its floors are more than 1/2 in apart (a room's `floor_elevation`, as a house's gives them; a room with none,
      and an enclosed space, at its level's height in `levels`; a change of floor that size is a step, or a ramp),
      or a floor or level height given can't be read (it may be on another floor);
    - a ground given outside the openings (`ground_outside`) is farther from a floor than a landing allows
      (`landing`: below the highest floor and above the lowest; HOUSE_LANDING, 8 1/4 in below and 1 1/2 in above,
      R318.3.1 and R318.3.2; BUILDING_LANDING, 1/2 in either way, BCNYS 1010.1.4 and 1010.1.6): only an upper floor
      drawn, a floor sunk below the ground, or sloped ground a landing can't meet. Which ground the way out is on
      isn't known, so every ground given must allow no stair; a ground given that can't be read may be any, so it
      refuses too (with no floor given, grounds farther apart than both bounds together, which no floor can meet);
    - the check gives two or more stories (`stated_stories`: a count, or (count, whose words with {n}),
      design_checker.egress._stated_stories).
    Rooms with neither level nor floor given show nothing against it (not given is never a second floor)."""
    why, floors = _story_reading(whole, reader, stated_stories)
    if why or floors is None:
        return why
    if floors:
        (low, low_name), (high, high_name) = min(floors), max(floors)
        below, above = landing
        grounds = _grounds(whole, reader)
        if grounds is None:
            return Stop("stairs_none_several_floors", what="the ground outside an opening can't be read, so it may "
                                                           "be farther from the floor than a landing can meet").reason
        if grounds and high - min(grounds) > below:            # the highest floor's way out, as any floor's
            return Stop("stairs_none_several_floors", what=f"its floor ({high_name}'s, at {tidy(high):g} in) is "
                                                           f"more than {_inches(below)} in above the ground outside "
                                                           f"an opening (at {tidy(min(grounds)):g} in)").reason
        if grounds and max(grounds) - low > above:
            return Stop("stairs_none_several_floors", what=f"its lowest floor ({low_name}'s, at {tidy(low):g} in) is "
                                                           f"more than {_inches(above)} in below the ground outside "
                                                           f"an opening (at {tidy(max(grounds)):g} in)").reason
        return None
    grounds = _grounds(whole, reader)          # no floor height given: ground farther apart than any one floor can
    if grounds is None:                        # meet needs a stair or a ramp; one that can't be read may be any
        return Stop("stairs_none_several_floors", what="the ground outside an opening can't be read, so it may "
                                                       "be farther from the floor than a landing can meet").reason
    if grounds and max(grounds) - min(grounds) > sum(landing):
        return Stop("stairs_none_several_floors", what=f"the ground outside its openings is {tidy(min(grounds)):g} "
                                                       f"in at one and {tidy(max(grounds)):g} in at another, more "
                                                       f"than any one floor can meet ({_inches(landing[0])} in "
                                                       f"above, {_inches(landing[1])} in below)").reason
    return None


def _grounds(whole: dict, reader):
    """Every ground given outside an opening (`ground_outside`, one value or a list), in inches ([] where none is
    given); None where one given can't be read: then any ground may be there, so "no stairs" is never taken beside
    it (every ground must allow no stair, above or below the floor)."""
    got = []
    for o in whole.get("openings") if isinstance(whole.get("openings"), list) else []:
        if not isinstance(o, dict) or o.get("ground_outside") is None:
            continue
        for g in o["ground_outside"] if isinstance(o["ground_outside"], list) else [o["ground_outside"]]:
            try:
                got.append(reader.length(g, "the ground outside an opening"))
            except Stop:
                return None
    return got


def _unknown_spaces(description: dict, problems: list):
    """The enclosed spaces with no room drawn in them (`unknown_spaces`, [] when not given: the rooms are every
    room); None (with a problem: then no room is read) when the list or an entry can't be read."""
    got = description.get("unknown_spaces")
    if got is None:
        return []
    if not isinstance(got, list):
        problems.append(Stop("not_a_list", key="enclosed spaces with no room drawn in them").reason)
        return None
    for n, item in enumerate(got, 1):
        if not isinstance(item, dict) or not isinstance(item.get("id"), str) or not item["id"].strip():
            problems.append(Stop("unknown_spaces_entry", n=n).reason)
            return None
    return got


UNREAD_STORY = " (no rooms)"      # the id's end of a story listed with nothing on it read (_unread_stories)


def _unread_stories(description: dict, what: str = "a sleeping room") -> list[dict]:
    """A sleeping room that may be on each story listed (`levels`) with nothing on it read: no room drawn (indoors or
    out) and no enclosed space with no room. Unread (rule_format.parts `unread`): every rule over sleeping rooms, and
    over what sits in one, needs review in its words, never complying on the bedrooms drawn elsewhere (the no-rooms
    fix, 2026-12-01: a story with only a door read, its walls not enclosing an area the reader could find). A level
    that isn't a mapping with an id (text or a whole number) is no story listed here (the routes say it), nor one the architect states
    holds no room (`all_levels[].not_a_story` or `no_rooms`)."""
    from rule_format.parts import UNREAD
    from model_measurement.routes import stated_roomless      # a level the architect states holds no room: none
    from model_measurement.routes.outdoor import outdoor_ids  # an outdoor room is no indoor room (review round 4)
    try:
        outside = outdoor_ids(description)
    except Exception:                                         # never a crash: none taken as outdoors
        outside = set()
    taken = stated_roomless(description) | {_level_id(p.get("level")) for key in ("rooms", "unknown_spaces")
             for p in (description.get(key) if isinstance(description.get(key), list) else []) if isinstance(p, dict)
             and not (key == "rooms" and isinstance(p.get("id"), str) and p["id"] in outside)}
    out = []
    for lv in description.get("levels") if isinstance(description.get("levels"), list) else []:
        lid = _level_id(lv.get("id")) if isinstance(lv, dict) else None      # text, or a whole number (review 3)
        if lid is not None and lid not in taken:
            name = name_of(lv)
            out.append({"id": f"{lid}{UNREAD_STORY}", "name": name, "measures": {}, "not_measured": {}, "more": {},
                        UNREAD: Stop("unread_story", name=name, what=what).reason})
    return out


def _off_plan(room: dict) -> dict:
    """A room the host says isn't on the plan (off_plan), as a sleeping room that may not be one (`maybe`): every row
    about it, and about an opening in it, needs review, never a pass or a fail (review round 2 of the unplaced Rooms
    PR: sent with no floor and no opening, it failed R319.1 on "no escape opening"). One marked not a sleeping room
    is none."""
    from rule_format.parts import measure_kinds
    why = Stop("room_off_plan_sleeping" if room.get("sleeping") is True else "room_off_plan", name=name_of(room)).reason
    return {"id": room.get("id"), "name": name_of(room), "measures": {},
            "not_measured": {m: why for m in measure_kinds("sleeping_room")}, "more": {}, "maybe": why}


def _unknowns(description: dict, spaces: list) -> list[dict]:
    """The enclosed spaces with no room drawn, as sleeping rooms that may not be ones (`maybe`): one per space, but one
    for all of a story's where it has two or more (enclosed.py: the rows go from areas x rules to stories x rules; every
    row about the one part needs review as each area's did, never a pass or a fail)."""
    from model_measurement.interior import enclosed
    groups = enclosed.by_level(spaces, description)
    out, done = [], set()
    for s in spaces:
        level = s.get("level")
        here = groups.get(level) if enclosed._level(level) is not None else None
        if not here or len(here) < enclosed.TOGETHER or s not in here:
            out.append(_unknown(s))
        elif level not in done:
            done.add(level)
            out.append(_unknown_story(description, level, here))
    return out


def _unknown_story(description: dict, level, spaces: list) -> dict:
    from model_measurement.interior import enclosed
    from rule_format.parts import measure_kinds
    name = enclosed.level_name(description, level)
    why = Stop("unknown_spaces_story", n=len(spaces), name=name, sizes=enclosed.sizes(spaces)).reason
    return {"id": enclosed.part_id(level), "name": f"{len(spaces)} enclosed areas with no Room on {name}",
            "measures": {}, "not_measured": {m: why for m in measure_kinds("sleeping_room")},
            "more": {"enclosed_areas": [s["id"] for s in spaces], "enclosed_area_names": [name_of(s) for s in spaces]},
            "maybe": why}


def _unknown(space: dict) -> dict:
    """An enclosed space whose use isn't known, as a sleeping room that may not be one (`maybe`, rule_format.parts:
    every row about it needs review, never a pass or a fail): nothing of it is measured."""
    from rule_format.parts import measure_kinds
    why = Stop("unknown_space").reason
    return {"id": space["id"], "name": name_of(space), "measures": {},
            "not_measured": {m: why for m in measure_kinds("sleeping_room")}, "more": {"enclosed_areas": [space["id"]]},
            "maybe": why}


def _part(item: dict, measured, within=None) -> dict:
    measures, more, stopped = measured[:3]
    # a last guard for every kind: a value that isn't a finite number is no value (read.FAR keeps this unreachable)
    for got in (measures, more):
        for name in [n for n, v in got.items() if isinstance(v, float) and not math.isfinite(v)]:
            del got[name]
            stopped.setdefault(name, Stop("not_finite").reason)
    part = {"id": item.get("id"), "name": name_of(item)}
    if within is not None or "room" in item:
        part["within"] = within
    part.update(measures=measures, not_measured=stopped, more=more)
    return part


def _door(item: dict, measured) -> dict:
    """An exit door's part, with `from`: for each clear size it has, whether it came from the drawing, the maker's
    stated size, or both (the less favourable), with each value and the maker's source."""
    part = _part(item, measured)
    part["from"] = {name: came for name, came in measured[3].items() if name in part["measures"]}
    return part


def measure(description, whole=None, stated_stories=None, landing=HOUSE_LANDING, moot_claims=None,
            moot_none_of=moot.NONE_OF) -> dict:
    """The description measured (the module's account). An empty list of stairs is read against the floors
    (_stairs_against_floors): those of `whole`, where the description given isn't the whole one (the Building
    Code's stairs and guards are measured on a description with its rooms left out; None: the description itself),
    and `stated_stories`, the stories the check gives (a count, or (count, whose words with {n}); None: none);
    `landing`: how far (in) the ground may be below and above a floor with no stair (HOUSE_LANDING, the Residential
    Code's; BUILDING_LANDING for the Building Code's); `moot_claims`, `moot_none_of`: the has-none claims and the
    spaces besides sleeping rooms whose absence makes a room's blank escape mark moot (moot.Scope: None, the
    description's own claims and the house code's three; the Building Code's check gives the whole building's claims and
    moot.NONE_OF_BUILDING)."""
    out = {"format": MEASURED_FORMAT, "units": {"length": "in", "area": "sf"},
           "parts": {k: None for k in KINDS}, "problems": [], "not_checked": [], "has_none": {}}
    problems = out["problems"]
    if not isinstance(description, dict):
        problems.append(Stop("not_a_description").reason)
        return out
    if description.get("format") != FORMAT:
        problems.append(Stop("wrong_format", got=given_text(description.get("format"), "no form named")).reason)
        return out
    units = description.get("units")
    if not isinstance(units, str) or units not in INCHES:
        problems.append(Stop("units", units=given_text(units, "no unit named")).reason)
        return out
    reader = Reader(units)
    parts = out["parts"]
    claims, claims_refused = none_of.read(description)
    problems += claims_refused
    problems += none_of.held(description)[1]        # a malformed statement held back is said, never dropped (GOD-223)

    rooms = _given(description, "sleeping_room", problems)
    from model_measurement.routes import _host_words
    if rooms is None and description.get("rooms") is None and (host := _host_words(description)):
        # the host said why it read no room (`rooms_not_read`): every sleeping-room rule needs review in its words
        from rule_format.parts import UNREAD
        why = Stop("unread_model", reason=host, what="sleeping rooms").reason
        parts["sleeping_room"] = [{"id": "rooms not read", "name": "Rooms", "measures": {}, "not_measured": {},
                                   "more": {}, UNREAD: why}]
    spaces = _unknown_spaces(description, problems) if rooms is not None else None
    if rooms is not None and spaces is not None:
        parts["sleeping_room"] = [_off_plan(r) if off_plan(r) else _part(r, measure_room(r, reader)) for r in rooms
                                  if (r.get("sleeping") is not False if off_plan(r) else r["sleeping"])] \
            + _unknowns(description, spaces) + _unread_stories(description)
    every_room = description.get("rooms") if isinstance(description.get("rooms"), list) else None

    def same_id(room_id):
        """The rooms carrying this id: none for an id that isn't text (never a room without an id)."""
        if not isinstance(room_id, str):
            return []
        return [r for r in every_room or [] if isinstance(r, dict) and r.get("id") == room_id]

    def floor_of(room_id):
        if every_room is None:
            raise Stop("not_read", what="rooms", key="rooms")
        same = same_id(room_id)
        if not same:
            raise Stop("room_unknown")
        if len(same) > 1:
            raise Stop("room_twice", count=len(same), id=room_id)
        return floor_elevation(same[0], reader)

    def sleeping(room_id):
        """False only when the room is known, once, and said not to be a sleeping room."""
        same = same_id(room_id)
        return not (rooms is not None and len(same) == 1 and same[0].get("sleeping") is False)

    # an opening in an enclosed area that is one of a story's together sits in that story's one part (enclosed.py)
    from model_measurement.interior import enclosed
    together = {s["id"]: enclosed.part_id(lv) for lv, here in enclosed.by_level(spaces or [], description).items()
                if len(here) >= enclosed.TOGETHER for s in here}
    from rule_format.parts import MAY_BE_WITHIN
    asleep = {p["id"] for p in parts.get("sleeping_room") or [] if isinstance(p, dict) and isinstance(p.get("id"), str)}

    def beside(o):
        """The sleeping-room parts an opening whose room isn't known may be within: its `room_candidates`, every room
        the host found beside it in its wall (GOD-220), each a room given once, a sleeping room's part id (a story's
        one part where it is one of a story's together), a room said not to sleep left out. None (it may be any
        sleeping room's) where they aren't given, can't be read, or name a room not given once or a sleeping room
        with no part of its own: never a narrowing on a guess."""
        given = o.get("room_candidates")
        if rooms is None or not isinstance(given, list) or not given:
            return None
        ids = []
        for c in given:
            same = same_id(c)
            if len(same) != 1 or not isinstance(same[0], dict):
                return None
            if same[0].get("sleeping") is False:
                continue                                  # said not to be a sleeping room: never its escape opening
            pid = together.get(c, c)
            if pid not in asleep:
                return None
            ids.append(pid)
        return sorted(set(ids))

    # a blank escape or exit mark the law makes moot is set aside, never asked (moot.py; the labelling decision)
    # each set aside in `set_aside` ({kind, id, name, why}), never in `not_checked` (which the check shows as an
    # element marked an escape opening yet not checked, to review: review round 1); one record per kind, so
    # an opening set aside never takes a door that is the same object with it (round 1)
    scope, aside, aside_doors = moot.Scope(description, whole, claims if moot_claims is None else moot_claims,
                                           moot_none_of), {}, {}
    out["set_aside"] = []
    openings = _given(description, "emergency_escape_opening", problems, scope, aside)
    if openings is not None:
        parts["emergency_escape_opening"] = []
        for o in openings:
            if id(o) in aside:
                out["set_aside"].append({"kind": "emergency_escape_opening", "id": o.get("id"),
                                         "name": name_of(o), "why": aside[id(o)]})
                continue
            if not o["escape"]:
                continue
            if not sleeping(o.get("room")):
                out["not_checked"].append({"kind": "emergency_escape_opening", "id": o.get("id"),
                                           "name": name_of(o), "why": "in a room that isn't a sleeping room"})
                continue
            measured = measure_opening(o, reader, floor_of)
            part = _part(o, measured, together.get(o.get("room"), o.get("room")) if isinstance(o.get("room"), str)
                         else o.get("room"))
            if measured[3]:                                   # measures standing on Gordium's reading, to confirm
                part["confirm"] = {m: words for m, words in measured[3].items() if m in part["measures"]}
            if isinstance(o.get("room_unsure"), str) and o["room_unsure"].strip():
                part["more"]["room_unsure"] = o["room_unsure"]      # the host's words naming the rooms (GOD-202)
                if (near := beside(o)) is not None:
                    part[MAY_BE_WITHIN] = {"kind": "sleeping_room", "ids": near}
            parts["emergency_escape_opening"].append(part)

    stairs = _given(description, "stair", problems)
    found = None
    if "stairs" not in description and isinstance(description.get("stairs_found"), list) and description["stairs_found"]:
        # the stairs found, the model not saying they are all (the Revit reader's flights without the architect's tick,
        # or beside something that may be a stair it doesn't read): each flight measured as any, and one more part
        # stands for the stairs it may leave out, nothing measured, so no stair rule passes the building on the flights
        # found alone (as the windows' COMPLETE_PART). Never read as the building's stairs elsewhere (`stairs` stays
        # not given: a story reached, a room holding none, a window with none below are a whole list's questions)
        problems.remove(Stop("not_read", what="stairs", key="stairs").reason)
        found = _found(description, problems)
        stairs = found
    against = None
    if stairs == []:                                  # "no stairs": never beside rooms on more than one floor
        against = _stairs_against_floors(description if whole is None else whole, reader, stated_stories,
                                         landing)
        if against:
            problems.append(against)
            out.setdefault("refused", {})["stair"] = against     # the rows say "no stairs" wasn't taken, and why
            stairs = None
    flights = {}
    if stairs is not None:
        parts["stair"] = []
        for st in stairs:
            measured = measure_stair(st, reader)
            parts["stair"].append(_part(st, measured))
            if not isinstance(st.get("id"), str):
                continue                                         # no guard can name it (the checker flags it)
            if [s.get("id") for s in stairs].count(st.get("id")) > 1:
                flights[st.get("id")] = f"{len(stairs)} stairs given, more than one with this id"
            else:
                flight = measured[3]
                flights[st.get("id")] = (flight, st) if flight is not None else \
                    next(iter(measured[2].values()), "it couldn't be placed")
        if found is not None:
            parts["stair"].append(_left_out_part(description))

    doors = _given(description, "egress_door", problems, scope, aside_doors)
    if doors is not None:
        out["set_aside"] += [{"kind": "egress_door", "id": d.get("id"), "name": name_of(d), "why": aside_doors[id(d)]}
                             for d in doors if id(d) in aside_doors]
        parts["egress_door"] = [_door(d, measure_door(d, reader)) for d in doors
                                if id(d) not in aside_doors and d["exit"]]

    guards = _given(description, "guard", problems)
    if guards is not None:
        if stairs is None and any(g.get("stair") is not None for g in guards):
            why = against or Stop("not_read", what="stairs", key="stairs").reason   # "none" refused: says why
            flights = {g.get("stair"): why for g in guards if isinstance(g.get("stair"), str)}
        parts["guard"] = [_part(g, measure_guard(g, reader, flights)) for g in guards]
    _claimed(parts, claims)
    out["has_none"] = claims
    # each part kind whose "has none" statement isn't used, with why (held back by the host, or refused above): words
    # only, for its rows' reasons (GOD-223); none: left out, so an answer with none is as it was
    if unused := none_of.unused(description):
        out[UNUSED] = unused
    _not_measured_yet(parts)
    return out


STAIRS_LEFT_OUT = "stairs the model may leave out"
# the host's mark saying the stairs are all (Revit: a reason "Gordium: These are all the stairs is not set ..." or "is
# No ..."), and the left-out part's `more` key saying it is among the reasons (the pane's card asks for it)
ALL_STAIRS_TICK = "These are all the stairs is "
TICK_ASKED = "stairs_tick_asked"


def _found(description: dict, problems: list) -> list | None:
    """The description's `stairs_found`, every entry a mapping; None (with a problem) if not."""
    for n, item in enumerate(description["stairs_found"], 1):
        if not isinstance(item, dict):
            problems.append(Stop("not_a_mapping", what="stairs_found", n=n).reason)
            return None
    return description["stairs_found"]


def _left_out_part(description: dict) -> dict:
    """The part standing for the stairs the model may leave out: every stair measure not measured, with why (the
    host's own reasons, `stairs_not_complete`, the first three named)."""
    from rule_format.parts import measure_kinds
    given = description.get("stairs_not_complete")
    said = [w for w in given if isinstance(w, str) and w.strip()] if isinstance(given, list) else []
    why = ("; ".join(said[:3]) + (f"; and {len(said) - 3} more" if len(said) > 3 else "")) if said \
        else "the model doesn't say these are all its stairs"
    reason = Stop("stairs_left_out", why=why).reason
    # the architect's tick is what's missing (Revit's "Gordium: These are all the stairs" not Yes), or the host gave no
    # reason: the tick is asked; else the tick is set and only the model's own reasons are left (a blocker, a link...)
    asked = not said or any(ALL_STAIRS_TICK in w for w in said)
    return {"id": STAIRS_LEFT_OUT, "name": "Stairs the model may leave out", "measures": {},
            "more": {TICK_ASKED: asked}, "not_measured": {m: reason for m in measure_kinds("stair")}}


OPENINGS_LEFT_OUT = "escape openings the model may leave out"
OPENINGS_LEFT_OUT_WHY = ("the model doesn't say its openings are every window and door of the building (one on a "
                         "closed workset or in an unloaded link isn't sent), so an escape window or door it leaves out "
                         "isn't checked: review that every sleeping room's escape windows and doors are in the model sent")


def openings_left_out(description) -> dict | None:
    """The part standing for the escape openings the model may leave out (GOD-214, as the windows' COMPLETE_PART and
    the stairs' STAIRS_LEFT_OUT), or None where the description states `openings_complete: true` (every window and door
    of the building is in its openings) or gives no openings to add to: `openings: []` is the format's own claim of
    none, and openings not given (or not a list) leave every escape-opening rule unread already. Nothing of it is
    measured and it is within no room (it may be any sleeping room's): rule_format.parts gives each rule one row of it
    in its words (LEFT_OUT), a review unless the rule doesn't apply to it wherever it sits. The Building Code's check
    adds it (design_checker.egress._escape_openings); the house check adds openings_left_out_in's instead."""
    from rule_format.parts import LEFT_OUT, measure_kinds
    if not isinstance(description, dict) or not isinstance(description.get("openings"), list) \
            or not description["openings"] or description.get("openings_complete") is True:
        return None
    return {"id": OPENINGS_LEFT_OUT, "name": "Escape openings the model may leave out", "measures": {}, "more": {},
            LEFT_OUT: OPENINGS_LEFT_OUT_WHY,
            "not_measured": {m: OPENINGS_LEFT_OUT_WHY for m in measure_kinds("emergency_escape_opening")}}


# a room the house code asks for one escape opening, given none by the model sent (GOD-217): its words, with the room's
# name once (review round 3) and, for a space that may not be a sleeping room at all (`maybe`), "if it is one" (its: ITS
# or ITS_MAYBE); resting on Gordium's reading that only a room's required opening must meet R319.2 to R319.4
# (docs/decisions/2026-12-24_extra_escape_openings_r319.md), so it is said as a reading to confirm
ITS, ITS_MAYBE, ITS_UNREAD = "its", "if it is a sleeping room, its", "if a sleeping room is on it, its"
OPENINGS_LEFT_OUT_ROOM_WHY = (
    "the model sends no escape window or door for {room} and doesn't say its openings are every window and door of "
    "the house (one on a closed workset or in an unloaded link isn't sent), so {its} required escape opening may "
    "be one it leaves out, unchecked: review that it is in the model sent (Gordium's reading, to confirm: only a "
    "room's required escape opening must meet the size, sill and area-well rules, so a room with one sent needs no "
    "more; decision of 2026-12-24 on extra escape openings)")


def openings_left_out_in(description, rooms, openings, claims=None) -> list[dict]:
    """Under the house code (GOD-217): one part for the escape openings the model may leave out in each room given no
    escape opening at all (`within` it), where the description doesn't state `openings_complete: true` (as
    openings_left_out). A room with one sent needs none: only its required opening must meet R319.2 to R319.4
    (Gordium's reading, to confirm), so an opening left out of it is an extra. rooms: the room parts asked for one
    (the rules' own shape decides which: design_checker.egress); openings: the escape openings measured; claims: the
    house's has-none claims taken (measure's `has_none`), whose opening measures speak of every escape opening of the
    house, one left out too (no patio cover, no deck over one: review round 1 of GOD-217), so each stand-in takes them
    as _claimed gives them to the openings sent."""
    from rule_format.parts import LEFT_OUT, UNREAD, measure_kinds
    if openings_left_out(description) is None or not isinstance(openings, list):
        return []
    withins = [o.get("within") for o in openings if isinstance(o, dict)]
    sent = {w for w in withins if isinstance(w, str)}
    ids = [r.get("id") if isinstance(r, dict) else None for r in rooms or []]
    # every room and enclosed space of the description, by id: an id in two (a closet sharing a bedroom's) lets a
    # window sent in one count for the other (review round 5)
    given = [p.get("id") for key in ("rooms", "unknown_spaces") for p in (description.get(key) if isinstance(
        description.get(key), list) else []) if isinstance(p, dict)]
    areas = lambda r: (r.get("more") or {}).get("enclosed_areas") if isinstance(r.get("more"), dict) else None
    # where the rooms can't all be told apart, one stand-in within no room, in GOD-214's words, beside any room's
    # (review round 5: each slipped by, R319.2 passing on the windows sent): the room list not read (None), a room
    # that isn't a mapping or whose id isn't text, two rooms sharing an id (a window sent in one counts for both), or
    # enclosed areas counted together with a window sent in one (each of the others may be a bedroom sent none)
    # (also an opening whose room isn't text, and the rooms not read at all: an unread part that is no level's)
    doubt = rooms is None or any(not isinstance(i, str) for i in ids) or len(set(ids)) != len(ids) \
        or any(w is not None and not isinstance(w, str) for w in withins) \
        or any(isinstance(i, str) and given.count(i) > 1 for i in sent) \
        or any(isinstance(r, dict) and r.get("id") in sent and (not isinstance(areas(r), list) or len(areas(r)) > 1)
               and areas(r) is not None for r in rooms) \
        or any(isinstance(r, dict) and isinstance(r.get(UNREAD), str)
               and not str(r.get("id")).endswith(UNREAD_STORY) for r in rooms)
    out, seen = [], set()
    for room in rooms or []:
        rid = room.get("id") if isinstance(room, dict) else None
        if not isinstance(rid, str) or rid in sent or rid in seen:
            continue
        seen.add(rid)
        name = room.get("name") or rid
        # a part standing for what wasn't read (a level with no room read, the rooms not read: UNREAD) is no room
        # read: the stand-in sits within none (one row of each rule in its words, as GOD-214's), never "within" a
        # part its rules don't take as a room (review round 4: a garbled row, and a level called a room)
        unread = isinstance(room.get(UNREAD), str)
        if unread and not rid.endswith(UNREAD_STORY):
            continue                             # the rooms not read: the one within no room (doubt) stands for it
        why = OPENINGS_LEFT_OUT_ROOM_WHY.format(
            room=name, its=ITS_UNREAD if unread else ITS_MAYBE if room.get("maybe") else ITS)
        # its name without the room's: every place it is shown puts the room it sits in first (review round 1)
        out.append({"id": f"{OPENINGS_LEFT_OUT} ({rid})",
                    "name": f"Escape openings the model may leave out ({name})" if unread else
                    "Escape openings the model may leave out", **({} if unread else {"within": rid}),
                    "measures": {}, "more": {}, LEFT_OUT: why,
                    "not_measured": {m: why for m in measure_kinds("emergency_escape_opening")}})
    if doubt:
        out.append(openings_left_out(description))
    if isinstance(claims, dict) and out:
        _claimed({"emergency_escape_opening": out}, {k: {**c, "parts": [], "stairs": {}} for k, c in claims.items()
                                                     if isinstance(c, dict) and isinstance(c.get("openings"), dict)})
    return out


def _claimed(parts: dict, claims: dict) -> None:
    """Each claim taken: its part kinds an empty list, and its measures on every escape opening measured (each part
    says, in `stated`, which claim gave it which measure)."""
    for kind, claim in claims.items():
        for k in claim["parts"]:
            parts[k] = []
        for each, given in (("emergency_escape_opening", claim["openings"]), ("stair", claim["stairs"])):
            for part in parts.get(each) or []:
                for name, value in given.items():
                    part["measures"][name] = value
                    part["not_measured"].pop(name, None)
                    part.setdefault("stated", {})[name] = kind


def _not_measured_yet(parts: dict) -> None:
    """A measure parts.yaml lists for a kind that this code doesn't work out yet gets a reason, never silent
    absence: a rule reading it then needs review. (parts.yaml can gain measures before the measuring code does.)
    Guards are their own kind here, outside parts.yaml."""
    from rule_format.parts import measure_kinds
    for kind, got in parts.items():
        if kind == "guard" or not got:
            continue
        for part in got:
            for name in measure_kinds(kind):
                if name not in part["measures"] and name not in part["not_measured"]:
                    # worked out already but kept in `more` (not yet handed to the rules), or not worked out at all
                    part["not_measured"][name] = Stop("in_more_not_rules" if name in part["more"]
                                                      else "not_measured_yet").reason


def measure_file(path) -> dict:
    import yaml
    with open(path, encoding="utf-8") as f:
        return measure(yaml.safe_load(f))


__all__ = ["measure", "measure_file", "MEASURED_FORMAT", "KINDS", "OPENINGS_LEFT_OUT", "openings_left_out",
           "openings_left_out_in", "OPENINGS_LEFT_OUT_ROOM_WHY"]
