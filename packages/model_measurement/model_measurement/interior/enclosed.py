"""A story's enclosed areas with no Room, said together (the enclosed-areas PR, 2026-12-02: Europa's 111 such areas made
1,332 needs-review rows, one per area and rule). Where a story has two or more, the measuring gives one part for all of
them (a sleeping room, a space and a corridor that may be one), its rows needing review as each area's did, never a pass
and never a fail: the rows go from areas x rules to stories x rules. Words only here: what each says.

    sizes(spaces)          -> " (2 to 1,323 sq ft)", from each area's `area_sq_ft` (the host's own figure), or "" where
                              any area gives none
    by_level(spaces)       -> {level id: [spaces]} for the spaces with a level (text or a whole number)
    level_name(desc, id)   -> the level's name as the description gives it, else its id
"""

import math

TOGETHER = 2          # a story with this many enclosed areas or more gets one part for them all


def _figure(v):
    return v if type(v) in (int, float) and math.isfinite(v) and v >= 0 else None


def sizes(spaces) -> str:
    given = [_figure(s.get("area_sq_ft")) if isinstance(s, dict) else None for s in spaces]
    if not given or any(f is None for f in given):
        return ""                          # a size not given: none said, never a range that reads as every area's
    got = given
    lo, hi = min(got), max(got)
    say = lambda v: f"{v:,.0f}" if v >= 10 else f"{v:g}"
    return f" ({say(lo)} sq ft)" if lo == hi else f" ({say(lo)} to {say(hi)} sq ft)"


def _level(value):
    return value if isinstance(value, str) and value.strip() or type(value) is int else None


def alone(description) -> set:
    """The enclosed areas' ids never said together: an id anything else the description lists shares (another area, a
    room, a door, an opening, a stair, a guard, a level: every part's id is one part across every kind, so each such
    area stays its own part and the measuring's "two parts have the id" still holds its rows at review: review rounds
    2 to 4 of the enclosed-areas PR). A level listed in both `levels` and `all_levels` counts once."""
    seen = {}
    lists = description.items() if isinstance(description, dict) else []
    for key, got in lists:
        ids = {p["id"] for p in got if isinstance(p, dict) and isinstance(p.get("id"), str)}             if key in ("levels", "all_levels") and isinstance(got, list) else None
        for p in (got if isinstance(got, list) else []) if ids is None else []:
            if isinstance(p, dict) and isinstance(p.get("id"), str):
                seen[p["id"]] = seen.get(p["id"], 0) + 1
        for i in ids or ():
            seen.setdefault(("level", i), 1)
    levels = {k[1] for k in seen if isinstance(k, tuple)}
    return {i for i, n in seen.items() if isinstance(i, str) and (n > 1 or i in levels)}


def together(description, spaces) -> list:
    """The spaces that may be said with their story's: every one but those `alone` keeps apart."""
    apart = alone(description)
    return [s for s in spaces or [] if isinstance(s, dict) and isinstance(s.get("id"), str) and s["id"] not in apart]


def by_level(spaces, description=None) -> dict:
    """{level: [spaces]} for the spaces with a level that may be said together (with `description`: never one whose id
    another area or a room shares)."""
    out = {}
    for s in together(description, spaces) if description is not None else spaces or []:
        if isinstance(s, dict) and _level(s.get("level")) is not None:
            out.setdefault(s["level"], []).append(s)
    return out


def level_name(description, level) -> str:
    for key in ("levels", "all_levels"):
        got = description.get(key) if isinstance(description, dict) else None
        for lv in got if isinstance(got, list) else []:          # (a value that isn't a list: none, never a crash)
            if isinstance(lv, dict) and lv.get("id") == level and isinstance(lv.get("name"), str) and lv["name"].strip():
                return lv["name"]
    return str(level)


def part_id(level) -> str:
    """The one part's id for a story's enclosed areas (unique across every kind: a level's id with its reading)."""
    return f"{level} (enclosed areas)"


def to_place(description) -> dict | None:
    """What the pane's "Place Rooms for me" places in (the cards' one action, docs/decisions/
    2026-12-02_place_rooms_for_me.md), or None: `{"areas": [{id, level, level_name, area_sq_ft}]}`, each enclosed area
    with no Room the description sends, once, in its order, with an id that is text (`level` and `level_name` only where
    its level is text, `area_sq_ft` only where the host gave a figure); or, where the host read no room at all
    (`rooms_not_read`) and so sent no area, `{"every_level": true}`: every enclosed area of the model, found in Revit.
    Words only: the host finds each area again in Revit and places nothing the architect doesn't tick; no rule reads it."""
    if not isinstance(description, dict):
        return None
    spaces = description.get("unknown_spaces")
    out, seen = [], set()
    for s in spaces if isinstance(spaces, list) else []:
        if not isinstance(s, dict) or not isinstance(s.get("id"), str) or not s["id"].strip() or s["id"] in seen:
            continue
        seen.add(s["id"])
        one = {"id": s["id"]}
        if isinstance(s.get("level"), str) and s["level"].strip():
            one["level"] = s["level"]
            one["level_name"] = level_name(description, s["level"])
        if _figure(s.get("area_sq_ft")) is not None:
            one["area_sq_ft"] = s["area_sq_ft"]
        out.append(one)
    if out:
        return {"areas": out}
    unread = description.get("rooms_not_read")
    return {"every_level": True} if isinstance(unread, list) and unread else None
