"""Table 601's measures (Chapters 5 and 6's B4, docs/decisions/2026-12-15_ny_building_chapters_5_6.md): the least
fire-resistance rating, in hours, of the building's exterior and interior walls and floors, from the description's
`fire_ratings` (the Revit add-in's: each wall's and floor's type's Fire Rating as typed, the walls' from the one read
the doors' host walls use), read as a duration by model_measurement/fire_rating.py, the one reading of a rating every
rule shares. Plain code, no AI.

    measures(interior) -> {name: hours}   only the measures the description shows

Two of each, because the model rarely marks which walls bear (Revit's Structural Usage is often left Non-bearing on a
wall that bears): `*_walls_least_hours`, the least of every wall of that side (curtain walls aside: never one rated
assembly), only where every one of them is read (a blank or unread rating, or a wall whose Function isn't read, leaves
it out), so a pass holds whichever of them bear; and `*_bearing_walls_least_hours`, the least of those marked bearing
whose ratings are read, so a fail rests on a wall the model marks bearing. Floors likewise: every floor's least, and
the least of those read above the lowest story and at most the highest (a slab on the ground needs no rating, and a
roof drawn as a floor above the stories is a roof's: neither is ever a fail), and every floor's least only where every
story above the lowest has a floor on it (a story whose floor isn't drawn has no floor read: review round 2).

A wall's side is its type's Function (Exterior or Interior) only where the building's outline agrees (`on_outline`: the
wall bounds the building's outer outline Revit's rooms give a level, the same outline the stories' are): a Function
label is the architect's, never where the wall stands, so an Exterior wall inside the building, or an Interior one on
its outline, leaves the exterior walls' least unmeasured (review round 2). The interior walls' least is every wall's,
whichever side: Table 601 never asks an interior bearing wall more than an exterior one, so it holds whichever bear."""

from model_measurement.fire_rating import minutes

NAMES = ("table_601_exterior_walls_least_hours", "table_601_exterior_bearing_walls_least_hours",
         "table_601_interior_walls_least_hours", "table_601_interior_bearing_walls_least_hours",
         "table_601_floors_least_hours", "table_601_upper_floors_least_hours")
# the add-in's reasons the ratings weren't sent (its `fire_ratings_not_read`), by measure, for a row's words only
# (each_part._measures_why), never a formula's (review round 2)
NOT_READ = "_table_601_not_read"


def not_read(interior) -> dict:
    """{measure: why the add-in didn't send the ratings}, from the description's `fire_ratings_not_read`; {} where it
    sent them, or gave no reason."""
    if not isinstance(interior, dict) or isinstance(interior.get("fire_ratings"), dict):
        return {}
    why = interior.get("fire_ratings_not_read")
    if not isinstance(why, list) or not why or not all(isinstance(w, str) for w in why):
        return {}
    said = "the walls' and floors' Fire Ratings aren't read (" + "; ".join(why) + ")"
    return {n: said for n in NAMES}


def _hours(text):
    got = minutes(text)
    return None if got is None else got / 60


def measures(interior) -> dict:
    """The Table 601 measures the description shows (module words); none where it sends no `fire_ratings`."""
    block = interior.get("fire_ratings") if isinstance(interior, dict) else None
    if not isinstance(block, dict) or not isinstance(block.get("walls"), list) or not isinstance(block.get("floors"), list):
        return {}
    if any(not isinstance(w, dict) for w in block["walls"]) or any(not isinstance(f, dict) for f in block["floors"]):
        return {}                                        # what isn't read whole says nothing of the building
    out = {}
    walls = [w for w in block["walls"] if w.get("curtain") is not True]
    hours = [_hours(w.get("fire_rating")) for w in walls]
    # exterior: Function Exterior where the outline agrees; any wall whose Function or place isn't read, or where the
    # two disagree, leaves the every-wall least out (review rounds 1 and 2)
    agreed = all(w.get("exterior") in (True, False) and w.get("on_outline") is w.get("exterior") for w in walls)
    outer = [h for w, h in zip(walls, hours) if w.get("exterior") is True]
    if outer and agreed and all(h is not None for h in outer):
        out["table_601_exterior_walls_least_hours"] = min(outer)
    bearing = [h for w, h in zip(walls, hours) if w.get("exterior") is True and w.get("on_outline") is True
               and w.get("bearing") is True and h is not None]
    if bearing:
        out["table_601_exterior_bearing_walls_least_hours"] = min(bearing)
    # interior: every wall, whichever side (no column asks an interior bearing wall more than an exterior one)
    if walls and all(h is not None for h in hours):
        out["table_601_interior_walls_least_hours"] = min(hours)
    # a fail: a wall marked bearing other than one the outline and its Function both make exterior (any wall under the
    # interior column is under the exterior one too, so a wall that may be either fails whichever it is)
    bearing = [h for w, h in zip(walls, hours) if w.get("bearing") is True and h is not None
               and not (w.get("exterior") is True and w.get("on_outline") is True)]
    if bearing:
        out["table_601_interior_bearing_walls_least_hours"] = min(bearing)
    floors = block["floors"]
    hours = [_hours(f.get("fire_rating")) for f in floors]
    elevation, stories = _levels(interior)
    # every floor's least only where every story above the lowest has a floor on it (review round 2)
    on = {elevation[f["level"]] for f in floors if f.get("level") in elevation} if elevation else set()
    covered = bool(stories) and all(any(abs(z - e) < 1 / 192 for e in on) for z in stories if z > min(stories))
    if floors and covered and all(h is not None for h in hours):
        out["table_601_floors_least_hours"] = min(hours)
    if elevation and stories:
        # above the lowest story and at most the highest: never a slab on the ground (or under a footing level drawn
        # below it), never a roof drawn with the floor tool on a roof level above the stories (review round 1)
        lowest, highest = min(stories), max(stories)
        upper = [h for f, h in zip(floors, hours) if h is not None and f.get("level") in elevation
                 and lowest < elevation[f["level"]] <= highest]
        if upper:
            out["table_601_upper_floors_least_hours"] = min(upper)
    return out


def _levels(interior) -> tuple:
    """({level id: elevation} of every level the description lists (all_levels), [the stories' elevations] (its
    `levels`: never a roof or a datum)), or ({}, []) where any can't be read."""
    from model_measurement.interior.read import Reader
    levels, stories = interior.get("all_levels"), interior.get("levels")
    units = interior.get("units")
    if not isinstance(levels, list) or not levels or not isinstance(stories, list) or not stories \
            or not isinstance(units, str):
        return {}, []
    try:
        reader = Reader(units)
        return ({lv["id"]: reader.length(lv["elevation"], "a level's elevation") for lv in levels},
                [reader.length(lv["elevation"], "a story's elevation") for lv in stories])
    except Exception:
        return {}, []
