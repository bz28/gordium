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
roof drawn as a floor above the stories is a roof's: neither is ever a fail)."""

from model_measurement.fire_rating import minutes

NAMES = ("table_601_exterior_walls_least_hours", "table_601_exterior_bearing_walls_least_hours",
         "table_601_interior_walls_least_hours", "table_601_interior_bearing_walls_least_hours",
         "table_601_floors_least_hours", "table_601_upper_floors_least_hours")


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
    unknown_side = any(w.get("exterior") not in (True, False) for w in walls)
    for side, exterior in (("exterior", True), ("interior", False)):
        mine = [w for w in walls if w.get("exterior") is exterior]
        hours = [_hours(w.get("fire_rating")) for w in mine]
        if mine and not unknown_side and all(h is not None for h in hours):
            out[f"table_601_{side}_walls_least_hours"] = min(hours)
        bearing = [h for w, h in zip(mine, hours) if w.get("bearing") is True and h is not None]
        if bearing:
            out[f"table_601_{side}_bearing_walls_least_hours"] = min(bearing)
    floors = block["floors"]
    hours = [_hours(f.get("fire_rating")) for f in floors]
    if floors and all(h is not None for h in hours):
        out["table_601_floors_least_hours"] = min(hours)
    elevation, stories = _levels(interior)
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
