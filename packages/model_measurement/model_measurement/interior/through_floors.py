"""What the model shows that a building checklist line's "none" can't be said over (GOD-124, GOD-83 and GOD-86): readings
for Setup, words only, never a verdict and never read by a rule.

- `stairs_through_floors`: each stair flight whose rise reaches a floor above the one it starts on (a level, or the floor
  of rooms), unless it is an interior exit stairway's: it stands, at its foot and on every floor it reaches, in rooms a
  door marked an exit enclosure opens into, each the side of that door holding a stair. Such a stair needs an opening in the floor
  it reaches; drawn or not, an open stair's opening is one of the "Shafts or floor openings" line's (its own words: "no
  shaft and no other opening through a floor or roof (its interior exit stairways' and ramps' enclosures aside)",
  design_checker/code_scope.py WHERE_PROVIDED), so "None of the others" never states that line none beside it (GOD-83:
  a stair through an uncut floor read "none found" and the No set 713 aside). A flight whose rise can't be read (a
  curved or winding one sends no nosings) in a building of more than one floor may be one: said as such. So may a stair
  drawn as runs to landings (each run rises less than a story) where no floor is known at the top: runs that meet at a
  landing are judged together (review of #603, finding 2). And where the stairs aren't sent at all (`stairs` left out:
  none drawn, or not read; or only `stairs_found`, never every stair) in a building that may have more than one floor,
  a stair may run through a floor: said as such, never "no stairs" (review of #603, finding 1; the format's "a list
  left out entirely means that kind wasn't read", docs/interior/interior_description_format.md).
- `levels_below_rooms`: each level listed more than 6 in below the lowest floor holding rooms, with no room on it and
  not stated no story (`not_a_story`; a level stated to hold no rooms may still be an unfinished basement), and each
  level whose elevation can't be read: a basement may stand there with its rooms not drawn, so the Basements line is never stated none beside it (GOD-86: a B1 level with plans and no rooms showed
  nothing, and bulk No set the basement escape rules aside). With no room's floor read at all, every level below the
  highest may be one.

Both only refuse a "none": they never say the building has a shaft or a basement. Both read the stairs given or found
(`stairs`, else `stairs_found`), and a description that can't be read is never read as none (design_checker.model_shows
says what couldn't be read).
"""

from __future__ import annotations

import math

from model_measurement.interior.has_none import _name, _value, room_floors
from model_measurement.interior.read import INCHES

# how far a flight's top may stop short of a floor and still reach it, and how far below the lowest floor of rooms a
# level must be to count, in feet (the last nosing is the edge of the floor at the top, within a drawing's tolerance)
REACH_FT = 1.0
STORY_FT = 7.0                           # the least rise read as a story's, where no floor is known at a flight's top
HALF_STORY_FT = 4.0                      # floors more than this apart are two floors
BELOW_FT = 0.5
EXIT_ENCLOSURE = "exit_enclosure"


def _feet(description: dict) -> float | None:
    units = description.get("units")
    times, per = INCHES.get(units, (None, None)) if isinstance(units, str) else (None, None)
    return None if times is None else times / per / 12


def _elevation(description: dict, lv: dict) -> float | None:
    """A level's elevation in the description's units, or None where it can't be read: not a plain finite number, or
    one whose height in feet isn't finite (metres near the largest float: the answer must stay valid JSON, review of
    #603, finding 4)."""
    z = _value(lv.get("elevation"))
    ft = _feet(description)
    return None if z is None or (ft is not None and not math.isfinite(z * ft)) else z


def _ident(v) -> str | None:
    return v if isinstance(v, str) else None


def _levels(description: dict) -> list[tuple[str | None, str | None, float, dict]]:
    """(id, name, elevation, the level) of every level `all_levels` (else `levels`) gives whose elevation can be read,
    lowest first."""
    seen, out = set(), []
    for key in ("all_levels", "levels"):
        got = description.get(key)
        for lv in got if isinstance(got, list) else []:
            if not isinstance(lv, dict) or (z := _elevation(description, lv)) is None:
                continue
            ident = _ident(lv.get("id"))
            if ident is not None:
                if ident in seen:
                    continue             # `levels` repeats the levels `all_levels` gave
                seen.add(ident)
            out.append((ident, lv.get("name") if isinstance(lv.get("name"), str) else None, z, lv))
    return sorted(out, key=lambda l: l[2])


def _floors(description: dict) -> list[tuple[str | None, float]]:
    """(name, height) of every floor a flight may reach: each level, and each floor of rooms (a level not sent, or one
    whose elevation can't be read, still has its rooms' floors)."""
    out = [(name, z) for _, name, z, _ in _levels(description)]
    names = {}
    for r, z in _room_floors(description):
        names.setdefault(round(z, 3), None)
    out += [(None, z) for z in names]
    return sorted(out, key=lambda f: f[1])


def _room_floors(description: dict) -> list[tuple[dict, float]]:
    try:
        return [(r, z) for r, z in room_floors(description) if isinstance(r, dict)]
    except (TypeError, AttributeError, ValueError):
        return []


def _stairs(description: dict) -> list | None:
    """The flights given (`stairs`), else found (`stairs_found`); None where what is sent can't be read (never "no
    stairs": review round 3)."""
    given = description.get("stairs")
    if isinstance(given, list):
        return given
    if given is not None:
        return None
    found = description.get("stairs_found")
    if found is not None and not isinstance(found, list):
        return None
    return found or []


def _inside(point, outline) -> bool:
    """Whether a plan point lies inside a closed outline (even-odd)."""
    x, y = point
    hit = False
    n = len(outline)
    for i in range(n):
        (x1, y1), (x2, y2) = outline[i][:2], outline[(i + 1) % n][:2]
        if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / (y2 - y1) + x1:
            hit = not hit
    return hit


def _plan_points(stair: dict) -> list[tuple[float, float]]:
    pts = []
    for nosing in stair.get("nosings") or [] if isinstance(stair.get("nosings"), list) else []:
        for p in nosing if isinstance(nosing, list) else []:
            if isinstance(p, list) and len(p) >= 2 and all(type(v) in (int, float) for v in p[:2]):
                pts.append((float(p[0]), float(p[1])))
    return pts


def _rise(stair: dict, ft: float = 1.0) -> tuple[float, float] | None:
    """(bottom, top) of a flight in the description's units, from its nosings (its bottom_elevation where it can be
    read); None where its nosings can't be read (a height not a finite number, or one whose feet aren't: review round 3
    of #603's fixes)."""
    nosings = stair.get("nosings")
    if not isinstance(nosings, list) or not nosings:
        return None
    zs = []
    for nosing in nosings:
        if not isinstance(nosing, list) or not nosing:
            return None                  # a nosing that can't be read: the rise can't be told (review round 2)
        for p in nosing:
            if not (isinstance(p, list) and len(p) >= 3 and type(p[2]) in (int, float)
                    and (z := _value(p[2])) is not None and math.isfinite(z * ft)):
                return None
            zs.append(float(p[2]))
    given = _value(stair.get("bottom_elevation")) if stair.get("bottom_elevation") is not None else None
    return (given if isinstance(given, (int, float)) and given <= min(zs) else min(zs)), max(zs)


def _room_at(floors: list, plan: list, height: float, ft: float, exact: bool = False):
    """The room the flight stands in at `height`: the room on the highest floor at or below it (within a foot) whose
    outline holds the middle of the flight's plan points; with `exact`, only a room on that very floor (within a foot:
    where it arrives, never the room below again, review round 2); None where none does."""
    if not plan:
        return None
    middle = (sum(p[0] for p in plan) / len(plan), sum(p[1] for p in plan) / len(plan))
    best = None
    for r, z in floors:
        floor = r.get("floor")
        if z > height + REACH_FT / ft or (exact and z < height - REACH_FT / ft) or not isinstance(floor, list) \
                or len(floor) < 3:
            continue
        try:
            if _inside(middle, floor) and (best is None or z > best[1]):
                best = (r, z)
        except (TypeError, ValueError, ZeroDivisionError, IndexError):
            continue
    return None if best is None else best[0]


def _many_floors(description: dict, ft: float) -> bool:
    """More than one floor: levels or floors of rooms more than 4 ft apart, a level stated no story (`not_a_story`: a
    roof or datum level the architect marks) left out (review round 4 of #603's fixes)."""
    zs = [z for _, _, z, lv in _levels(description) if lv.get("not_a_story") is not True] + \
        [z for _, z in _room_floors(description)]
    return len(zs) >= 2 and (max(zs) - min(zs)) * ft > HALF_STORY_FT


def stairs_through_floors(description: dict, more_floors: bool = False) -> list[dict]:
    """Each flight reaching a floor above the one it starts on and not an interior exit stairway's; each flight rising a
    story to no floor known, alone or with the runs above it at its landings; each flight whose rise can't be read in a
    building of more than one floor or beside a run reaching no floor known; and, with the stairs not sent (`stairs` left
    out) in a building that may have more than one floor, "(the stairs)": {"stair": its name, "from", "to" (the levels'
    names, or None), "sure": False, "words"}; [] where none (or the description can't be read: model_shows says so).
    `more_floors`: the check is given more than one story (model_shows' story count), so a flight whose rise can't be
    read may run through a floor the model doesn't draw (the orchestrator's review of #603 at db2c86c)."""
    if not isinstance(description, dict) or (ft := _feet(description)) is None:
        return []
    floors = _floors(description)
    rooms = _room_floors(description)
    flights = []
    stairs = _stairs(description)
    if stairs is None:
        return [{"stair": "(the stairs)", "from": None, "to": None, "sure": False,
                 "words": "the model's stairs can't be read, so one may run through a floor"}]
    for s in stairs:
        if not isinstance(s, dict):
            flights.append((s, None, None, None))
            continue
        rise = _rise(s, ft)
        if rise is None:
            flights.append((s, None, None, None))
            continue
        plan = _plan_points(s)
        bottom, top = rise
        reached = [f for f in floors if bottom + REACH_FT / ft / 2 < f[1] <= top + REACH_FT / ft]
        # the room at its foot: on the floor it starts from, never the room a floor below (review round 3)
        start_floor = next((f[1] for f in reversed(floors) if f[1] <= bottom + REACH_FT / ft / 2), bottom)
        foot = _room_at(rooms, plan, start_floor, ft, exact=True)
        if not reached:
            # rising a story (7 ft or more) with no floor known at its top (that level not sent, or unread): it may
            # reach one, whatever floors are known (review round 2); a run to a landing is judged below, with the
            # runs above it
            flights.append((s, "no floor", foot, None) if (top - bottom) * ft >= STORY_FT else (s, rise, foot, "none"))
            continue
        # the room it stands in on every floor it reaches, each on that very floor (None: none there holds it)
        heights = sorted({round(f[1], 6) for f in reached})
        flights.append((s, rise, foot, [_room_at(rooms, plan, h, ft, exact=True) for h in heights]))
    # an exit enclosure's room: the side of a door marked an exit enclosure that holds a stair, the other holding none
    holding = {_ident(r.get("id")) for _, _, foot, heads in flights
               for r in [foot, *(heads if isinstance(heads, list) else [])] if isinstance(r, dict)} - {None}
    enclosed = set()
    for d in description.get("doors") or [] if isinstance(description.get("doors"), list) else []:
        if isinstance(d, dict) and d.get("exit_kind") == EXIT_ENCLOSURE and isinstance(d.get("sides"), list):
            sides = [x for x in d["sides"] if isinstance(x, str) and x != "outside"]
            with_stair = [x for x in sides if x in holding]
            if len(with_stair) == 1:
                enclosed.add(with_stair[0])
    out = []
    many = _many_floors(description, ft)
    under = sorted(floors, key=lambda f: f[1])
    climbs = _climbs([(rise, _riser(s)) for s, rise, _, heads in flights if heads == "none"], ft)
    for s, rise, foot, heads in flights:
        name = str(_name(s) or "(unnamed)") if isinstance(s, dict) else "(a stair that can't be read)"
        if heads == "none":
            # a run reaching no floor Gordium knows: within one floor, unless with the runs above it at its landings it
            # rises a story (two half-story runs, review of #603, finding 2)
            if (climbs[rise] - rise[0]) * ft >= STORY_FT:
                out.append({"stair": name, "from": None, "to": None, "sure": False,
                            "words": f"stair {name} rises a story with the runs above its landing but reaches no floor "
                                     f"Gordium knows (its level not sent or not read), so it may run through a floor"})
            continue
        if rise == "no floor":
            out.append({"stair": name, "from": None, "to": None, "sure": False,
                        "words": f"stair {name} rises a story but reaches no floor Gordium knows (its level not sent or "
                                 f"not read), so it may run through a floor"})
            continue
        if rise is None:
            # beside a run reaching no floor known, it may be that stair's other part, so the two may rise a story
            # together (review rounds 1 and 2 of #603's fixes)
            if many or more_floors or not floors or _unread_levels(description) or _rooms_unplaced(description, rooms) \
                    or climbs:
                out.append({"stair": name, "from": None, "to": None, "sure": False,
                            "words": f"stair {name}'s rise can't be read, so it may run through a floor"})
            continue
        stands = [r for r in [foot, *heads] if isinstance(r, dict)]
        # an interior exit stairway's enclosure, the Shafts line sets aside: only with its room found at its foot and on
        # every floor it reaches, each an enclosure's (review round 2: one room found never excuses it alone)
        if foot is not None and all(r is not None for r in heads) \
                and all(_ident(r.get("id")) in enclosed for r in stands):
            continue
        bottom, top = rise
        start = next((f[0] for f in reversed(under) if f[1] <= bottom + REACH_FT / ft / 2 and f[0]), None)
        to = next((f[0] for f in reversed(under) if bottom + REACH_FT / ft / 2 < f[1] <= top + REACH_FT / ft and f[0]),
                  None)
        open_ = list(dict.fromkeys(str(_name(r) or "(unnamed)") for r in stands
                                   if _ident(r.get("id")) not in enclosed))
        missing = (foot is None) + sum(r is None for r in heads)
        why = "; ".join(x for x in (
            f"in {'room ' + open_[0] if len(open_) == 1 else 'rooms ' + ' and '.join(open_)}, which no door marked an "
            f"exit enclosure opens into" if open_ else "",
            f"with no room found around it on {missing} of the floors it stands on" if missing else "") if x) \
            or "in rooms Gordium can't tell are its enclosure"
        where = f"from {start or 'its floor'} to {to or 'the floor above'}"
        out.append({"stair": name, "from": start, "to": to, "sure": False,
                    "words": f"stair {name} runs {where}, {why}: the floor it reaches needs an opening"})
    if not isinstance(description.get("stairs"), list) and _may_be_floors(description, ft, rooms):
        # the stairs not sent (none drawn, or not read), or only those found (never every stair): one not read may run
        # through a floor wherever the building may have more than one (never "no stairs": review of #603, finding 1)
        found = isinstance(description.get("stairs_found"), list) and bool(description["stairs_found"])
        out.append({"stair": "(the stairs)", "from": None, "to": None, "sure": False,
                    "words": "the stairs found may not be every stair of the model, so another may run through a floor "
                             "(if they are, tick Gordium: These are all the stairs)"
                    if found else "the model's stairs aren't read (none drawn, or they can't be read), so one may run "
                                  "through a floor (if it has none, say so in Setup; a roof or datum level can be "
                                  "marked Gordium: Not a story)"})
    return out


def _riser(stair: dict) -> float:
    """A flight's riser, from its nosings' spacing (0 where it can't be told): with no bottom_elevation a run's bottom
    is its first nosing, and its top may be its last, each up to a riser short of the landing."""
    zs = sorted({p[2] for n in stair.get("nosings") or [] for p in n})
    return (zs[-1] - zs[0]) / (len(zs) - 1) if len(zs) > 1 else 0.0


def _climbs(rises: list[tuple[tuple[float, float], float]], ft: float) -> dict:
    """Each run's (bottom, top) mapped to the highest top reached by climbing from it through the runs starting at its
    top (within REACH_FT and a riser of each run: a landing between them, each run read from its nosings), so runs to a
    landing are judged as one stair."""
    reach = REACH_FT / ft
    riser = {}
    for r, up in rises:
        riser[r] = max(riser.get(r, 0.0), up)
    out = {}
    for r in sorted(riser, key=lambda r: -r[1]):                # the highest first: a run above is climbed already
        out[r] = max([r[1], *(out[o] for o in out
                              if o[1] > r[1] and abs(o[0] - r[1]) <= reach + riser[r] + riser[o])])
    return out


def _may_be_floors(description: dict, ft: float, rooms: list) -> bool:
    """Whether the building may have more than one floor: floors more than 4 ft apart (each level not stated no story,
    `not_a_story`: a roof or datum level the architect marks, and each floor of rooms), none known at all, a level whose
    elevation can't be read, a room whose floor can't be placed, or rooms, enclosed spaces with no room drawn or stories'
    exterior walls on two or more levels. A level with nothing drawn on it, not so marked, may be a story (the format's
    `not_a_story`), so it counts (review round 2 of #603's fixes)."""
    zs = [z for _, _, z, lv in _levels(description) if lv.get("not_a_story") is not True] + [z for _, z in rooms]
    if len(zs) >= 2 and (max(zs) - min(zs)) * ft > HALF_STORY_FT or not zs or _unread_levels(description) \
            or _rooms_unplaced(description, rooms):
        return True
    on = set()
    for key in ("rooms", "unknown_spaces", "story_outlines"):
        got = description.get(key)
        for p in got if isinstance(got, list) else []:
            if isinstance(p, dict) and p.get("level") is not None:
                on.add(p["level"] if isinstance(p["level"], (str, int)) and not isinstance(p["level"], bool) else "?")
    return len(on) >= 2


def levels_below_rooms(description: dict) -> list[dict]:
    """Each level listed more than 6 in below the lowest floor holding rooms, with no room on it and not stated to hold
    none or to be no story: {"level": its name, "elevation" (feet), "rooms": 0, "words"}; with no room's floor read, each
    level below the highest; [] where none."""
    if not isinstance(description, dict) or (ft := _feet(description)) is None:
        return []
    # a level stated no story isn't one; a level stated to hold no room still may be a basement story (an unfinished
    # basement, a mechanical level: review round 2)
    levels = [l for l in _levels(description) if l[3].get("not_a_story") is not True]
    unread = _unread_levels(description)
    floors = _room_floors(description)
    if not floors:
        if len(levels) < 2:
            return unread
        return [{"level": name, "elevation": z * ft, "rooms": 0,
                 "words": f"{name or 'a level'} ({z * ft:g} ft) is below the top level and no room's floor can be read, "
                          f"so a basement may stand there"} for _, name, z, _ in levels[:-1]]
    low = min(z for _, z in floors)
    with_rooms = {_ident(r.get("level")) for r, _ in floors} - {None}
    out = []
    for ident, name, z, _ in levels:
        if z >= low - BELOW_FT / ft or (ident is not None and ident in with_rooms):
            continue
        out.append({"level": name, "elevation": z * ft, "rooms": 0,
                    "words": f"{name or 'a level'} ({z * ft:g} ft) is below the lowest floor of rooms ({low * ft:g} ft) "
                             f"and has no room drawn: a basement may stand there"})
    return out + unread


def _rooms_unplaced(description: dict, placed: list) -> bool:
    """Whether a room is sent whose floor can't be placed (it may stand on another floor: review round 4)."""
    sent = description.get("rooms")
    return isinstance(sent, list) and sum(isinstance(r, dict) for r in sent) > len(placed)


def _unread_levels(description: dict) -> list[dict]:
    """Each level whose elevation can't be read (not stated no story): it may stand below the rooms."""
    out = []
    for key in ("all_levels", "levels"):
        got = description.get(key)
        for lv in got if isinstance(got, list) else []:
            if isinstance(lv, dict) and lv.get("not_a_story") is not True and _elevation(description, lv) is None:
                name = lv.get("name") if isinstance(lv.get("name"), str) else None
                if any(o["level"] == name for o in out):
                    continue
                out.append({"level": name, "elevation": None, "rooms": 0,
                            "words": f"{name or 'a level'}'s elevation can't be read, so a basement may stand there"})
    return out


def rises_to_another_floor(description: dict) -> bool:
    """Whether a stair the model shows (`stairs`, else `stairs_found`) is read reaching another floor: a floor known
    more than HALF_STORY_FT above the one it starts on, or a rise of a story (STORY_FT), alone or with the runs above
    its landings. A flight that can't be read, a step or a short run reaches none. Model_shows' superset rule reads it:
    a story count of more than one beside no stair reaching another floor leaves Shafts may-be, whatever the stairs'
    list holds (the orchestrator's review of #603, round 2: simple and safe over special cases)."""
    if not isinstance(description, dict) or (ft := _feet(description)) is None:
        return False
    stairs = _stairs(description)
    floors = _floors(description)
    runs = []
    for s in stairs if isinstance(stairs, list) else []:
        rise = _rise(s, ft) if isinstance(s, dict) else None
        if rise is None:
            continue
        bottom, top = rise
        start = next((f[1] for f in reversed(floors) if f[1] <= bottom + REACH_FT / ft / 2), bottom)
        if any(bottom + REACH_FT / ft / 2 < f[1] <= top + REACH_FT / ft and (f[1] - start) * ft > HALF_STORY_FT
               for f in floors):
            return True
        runs.append((rise, _riser(s)))
    return any((top - bottom) * ft >= STORY_FT for (bottom, _), top in _climbs(runs, ft).items())
