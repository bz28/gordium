"""What the model shows that a building checklist line's "none" can't be said over (GOD-124, GOD-83 and GOD-86): readings
for Setup, words only, never a verdict and never read by a rule.

- `stairs_through_floors`: each stair flight whose rise reaches a floor above the one it starts on (a level, or the floor
  of rooms), unless it is an interior exit stairway's: it stands, at its foot and where it arrives, in rooms a door marked
  an exit enclosure opens into, each the side of that door holding a stair. Such a stair needs an opening in the floor
  it reaches; drawn or not, an open stair's opening is one of the "Shafts or floor openings" line's (its own words: "no
  shaft and no other opening through a floor or roof (its interior exit stairways' and ramps' enclosures aside)",
  design_checker/code_scope.py WHERE_PROVIDED), so "None of the others" never states that line none beside it (GOD-83:
  a stair through an uncut floor read "none found" and the No set 713 aside). A flight whose rise can't be read (a
  curved or winding one sends no nosings) in a building of more than one floor may be one: said as such.
- `levels_below_rooms`: each level listed more than 6 in below the lowest floor holding rooms, with no room on it and
  not stated a level with no rooms or no story (`no_rooms`, `not_a_story`): a basement may stand there with its rooms not
  drawn, so the Basements line is never stated none beside it (GOD-86: a B1 level with plans and no rooms showed
  nothing, and bulk No set the basement escape rules aside). With no room's floor read at all, every level below the
  highest may be one.

Both only refuse a "none": they never say the building has a shaft or a basement. Both read the stairs given or found
(`stairs`, else `stairs_found`), and a description that can't be read is never read as none (design_checker.model_shows
says what couldn't be read).
"""

from __future__ import annotations

from model_measurement.interior.has_none import _name, _value, room_floors
from model_measurement.interior.read import INCHES

# how far a flight's top may stop short of a floor and still reach it, and how far below the lowest floor of rooms a
# level must be to count, in feet (the last nosing is the edge of the floor at the top, within a drawing's tolerance)
REACH_FT = 1.0
BELOW_FT = 0.5
EXIT_ENCLOSURE = "exit_enclosure"


def _feet(description: dict) -> float | None:
    units = description.get("units")
    times, per = INCHES.get(units, (None, None)) if isinstance(units, str) else (None, None)
    return None if times is None else times / per / 12


def _ident(v) -> str | None:
    return v if isinstance(v, str) else None


def _levels(description: dict) -> list[tuple[str | None, str | None, float, dict]]:
    """(id, name, elevation, the level) of every level `all_levels` (else `levels`) gives whose elevation can be read,
    lowest first."""
    seen, out = set(), []
    for key in ("all_levels", "levels"):
        got = description.get(key)
        for lv in got if isinstance(got, list) else []:
            if not isinstance(lv, dict) or (z := _value(lv.get("elevation"))) is None:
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


def _stairs(description: dict) -> list:
    given = description.get("stairs")
    if isinstance(given, list):
        return given
    found = description.get("stairs_found")
    return found if isinstance(found, list) else []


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


def _rise(stair: dict) -> tuple[float, float] | None:
    """(bottom, top) of a flight in the description's units, from its nosings (its bottom_elevation where it can be
    read); None where its nosings can't be read."""
    zs = [float(p[2]) for nosing in stair.get("nosings") or [] if isinstance(stair.get("nosings"), list)
          and isinstance(nosing, list) for p in nosing if isinstance(p, list) and len(p) >= 3 and type(p[2]) in (int, float)]
    if not zs:
        return None
    given = _value(stair.get("bottom_elevation")) if stair.get("bottom_elevation") is not None else None
    return (given if isinstance(given, (int, float)) and given <= min(zs) else min(zs)), max(zs)


def _room_at(floors: list, plan: list, height: float, ft: float):
    """The room the flight stands in at `height`: the room on the highest floor at or below it (within a foot) whose
    outline holds the middle of the flight's plan points; None where none does."""
    if not plan:
        return None
    middle = (sum(p[0] for p in plan) / len(plan), sum(p[1] for p in plan) / len(plan))
    best = None
    for r, z in floors:
        floor = r.get("floor")
        if z > height + REACH_FT / ft or not isinstance(floor, list) or len(floor) < 3:
            continue
        try:
            if _inside(middle, floor) and (best is None or z > best[1]):
                best = (r, z)
        except (TypeError, ValueError, ZeroDivisionError, IndexError):
            continue
    return None if best is None else best[0]


def _many_floors(description: dict, ft: float) -> bool:
    """More than one floor: two levels, or floors of rooms more than 4 ft apart."""
    zs = [z for _, z in _floors(description)]
    return len(zs) >= 2 and (max(zs) - min(zs)) * ft > 4


def stairs_through_floors(description: dict) -> list[dict]:
    """Each flight reaching a floor above the one it starts on and not an interior exit stairway's, and each flight whose
    rise can't be read in a building of more than one floor: {"stair": its name, "from", "to" (the levels' names, or
    None), "sure": False, "words"}; [] where none (or the description can't be read: model_shows says so)."""
    if not isinstance(description, dict) or (ft := _feet(description)) is None:
        return []
    floors = _floors(description)
    rooms = _room_floors(description)
    flights = []
    for s in _stairs(description):
        if not isinstance(s, dict):
            flights.append((s, None, None, None))
            continue
        rise = _rise(s)
        if rise is None:
            flights.append((s, None, None, None))
            continue
        plan = _plan_points(s)
        bottom, top = rise
        reached = [f for f in floors if bottom + REACH_FT / ft / 2 < f[1] <= top + REACH_FT / ft]
        foot = _room_at(rooms, plan, bottom, ft)
        head = _room_at(rooms, plan, reached[-1][1], ft) if reached else None
        flights.append((s, rise, foot, head if reached else None) if reached else (s, rise, foot, "none"))
    # an exit enclosure's room: the side of a door marked an exit enclosure that holds a stair, the other holding none
    holding = {_ident(r.get("id")) for _, _, foot, head in flights for r in (foot, head) if isinstance(r, dict)} - {None}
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
    for s, rise, foot, head in flights:
        if head == "none":
            continue                     # a flight within one floor reaches none
        name = _name(s) if isinstance(s, dict) else "(a stair that can't be read)"
        if rise is None:
            if many:
                out.append({"stair": name, "from": None, "to": None, "sure": False,
                            "words": f"stair {name}'s rise can't be read (no nosings sent), so it may run through a "
                                     f"floor"})
            continue
        stands = [r for r in (foot, head) if isinstance(r, dict)]
        if stands and all(_ident(r.get("id")) in enclosed for r in stands):
            continue                     # an interior exit stairway's enclosure: the Shafts line sets it aside
        bottom, top = rise
        start = next((f[0] for f in reversed(under) if f[1] <= bottom + REACH_FT / ft / 2 and f[0]), None)
        to = next((f[0] for f in reversed(under) if bottom + REACH_FT / ft / 2 < f[1] <= top + REACH_FT / ft and f[0]),
                  None)
        named = list(dict.fromkeys(str(_name(r)) for r in stands))
        open_ = [str(_name(r)) for r in stands if _ident(r.get("id")) not in enclosed]
        why = (f"in {'room ' + open_[0] if len(open_) == 1 else 'rooms ' + ' and '.join(open_)}, which no door marked "
               f"an exit enclosure opens into" if open_ else "in no room Gordium can place") if named else \
            "in no room Gordium can place"
        where = f"{start or 'its floor'} to {to or 'the floor above'}"
        out.append({"stair": name, "from": start, "to": to, "sure": False,
                    "words": f"stair {name} runs {where}, {why}: the floor it reaches needs an opening"})
    return out


def levels_below_rooms(description: dict) -> list[dict]:
    """Each level listed more than 6 in below the lowest floor holding rooms, with no room on it and not stated to hold
    none or to be no story: {"level": its name, "elevation" (feet), "rooms": 0, "words"}; with no room's floor read, each
    level below the highest; [] where none."""
    if not isinstance(description, dict) or (ft := _feet(description)) is None:
        return []
    levels = [l for l in _levels(description) if l[3].get("no_rooms") is not True and l[3].get("not_a_story") is not True]
    floors = _room_floors(description)
    if not floors:
        if len(levels) < 2:
            return []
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
    return out
