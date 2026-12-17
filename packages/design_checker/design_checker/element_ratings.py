"""Table 601's measures (Chapters 5 and 6's B4, docs/decisions/2026-12-15_ny_building_chapters_5_6.md): the least
fire-resistance rating, in hours, of the building's exterior and interior walls and floors, from the description's
`fire_ratings` (the Revit add-in's: each wall's and floor's type's Fire Rating as typed, the walls' from the one read
the doors' host walls use), read as a duration by model_measurement/fire_rating.py, the one reading of a rating every
rule shares. Plain code, no AI.

    measures(interior) -> {name: hours}   only the measures the description shows

Two of each, because the model rarely marks which walls bear (Revit's Structural Usage is often left Non-bearing on a
wall that bears), each every-element least measured only where every one of them is read (a blank or unread rating
leaves it out), so a pass holds whichever of them bear; and a bearing least of those marked bearing whose ratings are
read, so a fail rests on an element the model marks bearing. Curtain walls are left out (never one rated assembly).

- Exterior walls: every wall whose type's Function is Exterior, measured only where every wall's Function (Exterior
  or Interior) agrees with whether it bounds the building's outline (`on_outline`: the outer outline Revit's rooms give
  a level, the stories' own): a Function is the architect's label, never where the wall stands (review round 2). The
  bearing least: the walls marked bearing that both make exterior.
- Interior walls: every wall, whichever side, since no column of Table 601 asks an interior bearing wall more than an
  exterior one. The bearing least: the walls marked bearing, but those both their Function and the outline make
  exterior (a wall under the interior column is under either side's).
- Floors: every floor's least, measured only where every level that may be a story (each story, and each level not
  marked Not a story) has a floor on it, but the lowest of them (review rounds 2 to 4: an open parking story with
  nothing drawn below the lowest drawn story is a story under its floor); the upper floors' least, of
  those above the lowest story and at most the highest (a slab on the ground needs no rating, and a roof drawn as a
  floor above the stories is a roof's: neither is ever a fail)."""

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
    # every floor's least only where every level that may be a story but the lowest has a floor on it: each
    # story, and each level the architect hasn't marked Not a story (a story with nothing drawn isn't among the
    # stories; a roof level not so marked keeps the row a person's check) (review rounds 2 and 3)
    on = {elevation[f["level"]] for f in floors if f.get("level") in elevation} if elevation else set()
    # measured from the lowest level that may be a story: an open parking story with nothing drawn under the lowest
    # drawn story puts a story under that story's floor (review round 4)
    maybe = stories + _unmarked(interior, elevation)
    lowest = min(maybe) if stories else 0
    covered = bool(stories) and all(any(abs(z - e) < 1 / 192 for e in on) for z in maybe if z > lowest + 1 / 192)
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


def _unmarked(interior, elevation) -> list:
    """The elevations of the levels (all_levels) not marked Not a story (`not_a_story` true): each may be a story with
    nothing drawn on it (docs/interior/interior_description_format.md, `all_levels`)."""
    return [elevation[lv["id"]] for lv in interior.get("all_levels") or []
            if isinstance(lv, dict) and lv.get("id") in elevation and lv.get("not_a_story") is not True]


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
