"""What the model shows that a building checklist line's "none" can't be said over (GOD-124, GOD-83 and GOD-86): readings
for Setup, words only, never a verdict and never read by a rule.

- `stairs_through_floors`: each stair flight whose rise reaches a level above the floor it starts on, unless it stands in
  a room (at its foot, or on the level it reaches) a door marked an exit enclosure opens into. Such a stair needs an opening in the floor it reaches; drawn or not,
  an open stair's opening is one of the "Shafts or floor openings" line's (its own words: "no shaft and no other opening
  through a floor or roof (its interior exit stairways' and ramps' enclosures aside)", design_checker/code_scope.py
  WHERE_PROVIDED), so "None of the others" never states that line none beside it (GOD-83: a stair through an uncut floor
  read "none found" and the No set 713 aside).
- `levels_below_rooms`: each level the model lists below the lowest floor holding rooms (more than 6 in below it), with
  no room on it: a basement may stand there with its rooms not drawn, so the Basements line is never stated none beside
  it (GOD-86: a B1 level with plans and no rooms showed nothing, and bulk No set the basement escape rules aside).

Both only refuse a "none": they never say the building has a shaft or a basement. A description that can't be read
gives nothing here (its own problems are said elsewhere), never a "none".
"""

from __future__ import annotations

from model_measurement.interior.has_none import _name, _value, room_floors
from model_measurement.interior.read import INCHES

# how far a stair's top may stop short of a level and still reach it (a flight's last riser lands on the floor: its top
# nosing is a riser below the level), and how far below the lowest floor of rooms a level must be to count, in feet
REACH_FT = 1.0
BELOW_FT = 0.5
EXIT_ENCLOSURE = "exit_enclosure"


def _feet(description: dict) -> float | None:
    units = description.get("units")
    times, per = INCHES.get(units, (None, None)) if isinstance(units, str) else (None, None)
    return None if times is None else times / per / 12


def _levels(description: dict) -> list[tuple[str | None, str | None, float]]:
    """(id, name, elevation) of every level `all_levels` (else `levels`) gives that can be read, lowest first."""
    seen, out = set(), []
    for key in ("all_levels", "levels"):
        got = description.get(key)
        for lv in got if isinstance(got, list) else []:
            if not isinstance(lv, dict) or (z := _value(lv.get("elevation"))) is None:
                continue
            ident = lv.get("id") if isinstance(lv.get("id"), str) else None
            if ident is not None:
                if ident in seen:
                    continue             # `levels` repeats the levels `all_levels` gave
                seen.add(ident)
            out.append((ident, lv.get("name") if isinstance(lv.get("name"), str) else None, z))
    return sorted(out, key=lambda l: l[2])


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
            if isinstance(p, list) and len(p) >= 2 and all(isinstance(v, (int, float)) for v in p[:2]):
                pts.append((float(p[0]), float(p[1])))
    return pts


def _rise(stair: dict) -> tuple[float, float] | None:
    """(bottom, top) of a flight in the description's units: its bottom_elevation (else its lowest nosing) to its
    highest nosing; None where neither can be read."""
    zs = [float(p[2]) for nosing in stair.get("nosings") or [] if isinstance(nosing, list)
          for p in nosing if isinstance(p, list) and len(p) >= 3 and isinstance(p[2], (int, float))]
    bottom = _value(stair.get("bottom_elevation")) if stair.get("bottom_elevation") is not None else (min(zs) if zs else None)
    if bottom is None or not zs:
        return None
    return bottom, max(zs)


def _enclosed_rooms(description: dict) -> set[str]:
    """The rooms a door marked an exit enclosure opens into (either side: the stair's room is one of them)."""
    out = set()
    for d in description.get("doors") or [] if isinstance(description.get("doors"), list) else []:
        if isinstance(d, dict) and d.get("exit_kind") == EXIT_ENCLOSURE and isinstance(d.get("sides"), list):
            out.update(s for s in d["sides"] if isinstance(s, str) and s != "outside")
    return out


def _room_at(description: dict, plan: list, height: float, ft: float):
    """The room the flight stands in at `height`: the room on the highest floor at or below it (within a foot) whose
    outline holds the middle of the flight's plan points; None where none does."""
    if not plan:
        return None
    middle = (sum(p[0] for p in plan) / len(plan), sum(p[1] for p in plan) / len(plan))
    best = None
    for r, z in room_floors(description):
        floor = r.get("floor")
        if z > height + REACH_FT / ft or not isinstance(floor, list) or len(floor) < 3:
            continue
        try:
            if _inside(middle, floor) and (best is None or z > best[1]):
                best = (r, z)
        except (TypeError, ValueError, ZeroDivisionError, IndexError):
            continue
    return None if best is None else best[0]


def stairs_through_floors(description: dict) -> list[dict]:
    """Each flight reaching a level above the floor it starts on and not standing in an exit enclosure's room:
    {"stair": its name, "from": the level it starts at, "to": the level it reaches, "words"}; [] where none (or the
    description can't be read)."""
    if not isinstance(description, dict) or (ft := _feet(description)) is None:
        return []
    levels = _levels(description)
    enclosed = _enclosed_rooms(description)
    out = []
    for s in description.get("stairs") or [] if isinstance(description.get("stairs"), list) else []:
        if not isinstance(s, dict) or (rise := _rise(s)) is None:
            continue
        bottom, top = rise
        reached = [l for l in levels if bottom + REACH_FT / ft / 2 < l[2] <= top + REACH_FT / ft]
        if not reached:
            continue
        plan = _plan_points(s)
        room = _room_at(description, plan, bottom, ft)
        head = _room_at(description, plan, reached[-1][2], ft)
        if any(r is not None and r.get("id") in enclosed for r in (room, head)):
            continue                     # an interior exit stairway's enclosure: the Shafts line sets it aside
        under = [l for l in levels if l[2] <= bottom + REACH_FT / ft / 2]
        start = under[-1][1] if under else None
        to = reached[-1][1]
        where = f"{start or 'its floor'} to {to or 'the level above'}"
        named = list(dict.fromkeys(_name(r) for r in (room, head) if r is not None))
        why = (f"in {'room ' + named[0] if len(named) == 1 else 'rooms ' + ' and '.join(named)}, which no door marked "
               f"an exit enclosure opens into" if named else "in no room Gordium can place")
        out.append({"stair": _name(s), "from": start, "to": to,
                    "words": f"stair {_name(s)} runs {where}, {why}: the floor it reaches needs an opening"})
    return out


def levels_below_rooms(description: dict) -> list[dict]:
    """Each level listed more than 6 in below the lowest floor holding rooms, with no room on it:
    {"level": its name, "elevation" (feet), "rooms": 0, "words"}; [] where none (or no room's floor can be placed)."""
    if not isinstance(description, dict) or (ft := _feet(description)) is None:
        return []
    floors = room_floors(description)
    if not floors:
        return []
    low = min(z for _, z in floors)
    with_rooms = {r.get("level") for r, _ in floors}
    out = []
    for ident, name, z in _levels(description):
        if z >= low - BELOW_FT / ft or (ident is not None and ident in with_rooms):
            continue
        feet = z * ft
        label = name or "a level"
        out.append({"level": name, "elevation": feet, "rooms": 0,
                    "words": f"{label} ({feet:g} ft) is below the lowest floor of rooms ({low * ft:g} ft) and has no room "
                             f"drawn: a basement may stand there"})
    return out
