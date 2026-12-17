"""Table 601's measures (Chapters 5 and 6's B4, docs/decisions/2026-12-15_ny_building_chapters_5_6.md): the least
fire-resistance rating, in hours, of the building's exterior and interior walls and floors, from the description's
`fire_ratings` (the Revit add-in's: each wall's and floor's type's Fire Rating as typed, the walls' from the one read
the doors' host walls use), read as a duration by model_measurement/fire_rating.py, the one reading of a rating every
rule shares. Plain code, no AI.

    measures(interior) -> {name: hours}   only the measures the description shows
    reasons(interior) -> ({name: why}, {name: [ids]})   why each one left out isn't measured, and its elements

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
- Either side's every-wall least is never measured while a Generic Model or Mass 6 ft tall or more stands, or they
  weren't counted (`generic_or_mass`): one may be a bearing wall whose rating isn't read (the Stack B eval's probe).
- Floors: every floor's least, measured only where on every level that may be a story (each story, and each level not
  marked Not a story) but the lowest of them, the rated floors' areas cover the story's gross area (COVER_SHARE of its
  `story_outlines` inner outline), and no roof sits on a level below the top story (the Stack B eval's P0: a rated
  landing alone passed a story whose floor wasn't a rated Floor; review rounds 2 to 4: an open parking story with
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


# a story's floors pass only where the rated Floor elements on its level cover its gross floor area, within this share
# (the Stack B eval's P0: a rated landing or balcony alone passed a story whose floor wasn't a rated Floor); a story
# whose floor openings (stairs, shafts) take more than the rest leaves the row a person's check, never a guess at them
COVER_SHARE = 0.95
# the names of the reasons each measure isn't measured, and of the walls and floors each names, beside the measures in
# the building's values (egress._law_values): for a row's words and its card's objects only, never a formula's
REASONS = "_table_601_reasons"
ELEMENTS = "_table_601_elements"
SAY_TYPES = 3                        # a reason names this many types at most
SAID = (NOT_READ, REASONS, ELEMENTS)  # never a value a caller sends


def measures(interior) -> dict:
    """The Table 601 measures the description shows (module words); none where it sends no `fire_ratings`."""
    return _read(interior)[0]


def reasons(interior) -> tuple[dict, dict]:
    """({measure: why it isn't measured}, {measure: [the ids of the walls or floors the reason names]}) for each
    Table 601 measure the description's `fire_ratings` leaves out (the Stack B eval's P2: a row asked with no word of
    why); ({}, {}) where it sends none (not_read gives the add-in's reasons then)."""
    _, why, ids = _read(interior)
    return why, ids


def _types(items) -> str:
    """Up to SAY_TYPES of the items' types, named as Revit names them, and how many more."""
    names = list(dict.fromkeys(i.get("type") for i in items if isinstance(i.get("type"), str) and i.get("type")))
    if not names:
        return ""
    more = len(names) - SAY_TYPES
    return " (types: " + ", ".join(names[:SAY_TYPES]) + (f" and {more} more" if more > 0 else "") + ")"


def _its(items) -> str:
    return "its type" if len(items) == 1 else "their types"


def _count(n: int, one: str, many: str) -> str:
    return f"{n} {one if n == 1 else many}"


def _read(interior) -> tuple[dict, dict, dict]:
    block = interior.get("fire_ratings") if isinstance(interior, dict) else None
    if not isinstance(block, dict) or not isinstance(block.get("walls"), list) or not isinstance(block.get("floors"), list):
        return {}, {}, {}
    if any(not isinstance(w, dict) for w in block["walls"]) or any(not isinstance(f, dict) for f in block["floors"]):
        return {}, {}, {}                                # what isn't read whole says nothing of the building
    if any(f.get("level") is not None and not isinstance(f.get("level"), str) for f in block["floors"]) or \
            any(w.get("level") is not None and not isinstance(w.get("level"), str) for w in block["walls"]):
        why = "a wall's or floor's level isn't read"     # (the eval's P3: a level sent as a list crashed the measure)
        return {}, {n: why for n in NAMES}, {}
    out, why, ids = {}, {}, {}

    def say(names, words, items=()):
        for n in names:
            why[n] = f"{why[n]}; {words}" if n in why else words
            ids.setdefault(n, [])
            ids[n] += [i["id"] for i in items if isinstance(i.get("id"), str) and i["id"] not in ids[n]]

    walls = [w for w in block["walls"] if w.get("curtain") is not True]
    hours = [_hours(w.get("fire_rating")) for w in walls]
    every_wall = ("table_601_exterior_walls_least_hours", "table_601_interior_walls_least_hours")
    # a bearing element drawn as a Generic Model or a Mass isn't a wall whose rating is read (the eval's probe): while
    # any stands, or they weren't counted, no every-wall least, so no wall row passes on the walls alone
    other = block.get("generic_or_mass")
    if type(other) is not int or other != 0:
        say(every_wall, "bearing elements not drawn as walls: " + (
            f"{_count(other, 'Generic Model or Mass element', 'Generic Model or Mass elements')} may bear, and "
            "their ratings aren't read" if type(other) is int and other > 0 else
            "the Generic Models and Masses weren't counted"))
    # exterior: Function Exterior where the outline agrees; any wall whose Function or place isn't read, or where the
    # two disagree, leaves the every-wall least out (review rounds 1 and 2)
    agreed = all(w.get("exterior") in (True, False) and w.get("on_outline") is w.get("exterior") for w in walls)
    outer = [h for w, h in zip(walls, hours) if w.get("exterior") is True]
    if outer and agreed and all(h is not None for h in outer) and "table_601_exterior_walls_least_hours" not in why:
        out["table_601_exterior_walls_least_hours"] = min(outer)
    for test, (one, many), where in (
            (lambda w: w.get("exterior") not in (True, False), ("wall's type has", "walls' types have"),
             "a Function other than Exterior or Interior"),
            (lambda w: w.get("exterior") is True and w.get("on_outline") is False,
             ("wall typed Exterior stands", "walls typed Exterior stand"), "inside the building's outline"),
            (lambda w: w.get("exterior") is False and w.get("on_outline") is True,
             ("wall typed Interior stands", "walls typed Interior stand"), "on the building's outline"),
            (lambda w: w.get("exterior") in (True, False) and w.get("on_outline") is None,
             ("wall stands", "walls stand"), "on a level whose outline isn't read")):
        found = [w for w in walls if test(w)]
        if found:
            say(every_wall[:1], f"{_count(len(found), one, many)} {where}{_types(found)}", found)
    blank_outer = [w for w, h in zip(walls, hours) if w.get("exterior") is True and h is None]
    if blank_outer:
        say(every_wall[:1], f"{_count(len(blank_outer), 'exterior wall has', 'exterior walls have')} no Fire Rating "
            f"read on {_its(blank_outer)}{_types(blank_outer)}", blank_outer)
    bearing = [h for w, h in zip(walls, hours) if w.get("exterior") is True and w.get("on_outline") is True
               and w.get("bearing") is True and h is not None]
    if bearing:
        out["table_601_exterior_bearing_walls_least_hours"] = min(bearing)
    # interior: every wall, whichever side (no column asks an interior bearing wall more than an exterior one)
    if walls and all(h is not None for h in hours) and "table_601_interior_walls_least_hours" not in why:
        out["table_601_interior_walls_least_hours"] = min(hours)
    blank = [w for w, h in zip(walls, hours) if h is None]
    if blank:
        say(every_wall[1:], f"{_count(len(blank), 'wall has', 'walls have')} no Fire Rating read on "
            f"{_its(blank)}{_types(blank)}", blank)
    if not walls:
        say(every_wall, "no wall is read")
    # a fail: a wall marked bearing other than one the outline and its Function both make exterior (any wall under the
    # interior column is under the exterior one too, so a wall that may be either fails whichever it is)
    bearing = [h for w, h in zip(walls, hours) if w.get("bearing") is True and h is not None
               and not (w.get("exterior") is True and w.get("on_outline") is True)]
    if bearing:
        out["table_601_interior_bearing_walls_least_hours"] = min(bearing)
    floors = block["floors"]
    hours = [_hours(f.get("fire_rating")) for f in floors]
    elevation, stories = _levels(interior)
    names = _level_names(interior)
    # every floor's least only where each level that may be a story but the lowest (each story, and each level the
    # architect hasn't marked Not a story: review rounds 2 to 4) has its gross floor area covered by rated Floor
    # elements (the Stack B eval's P0), and no Roof element sits on a level below the top story (a story's floor may
    # be drawn as a roof); measured from the lowest level that may be a story (an open parking story with nothing drawn
    # under the lowest drawn story puts a story under that story's floor: review round 4)
    floors_least = ("table_601_floors_least_hours",)
    blank = [f for f, h in zip(floors, hours) if h is None]
    if blank:
        say(floors_least, f"{_count(len(blank), 'floor has', 'floors have')} no Fire Rating read on "
            f"{_its(blank)}{_types(blank)}", blank)
    if not elevation or not stories:
        say(floors_least, "the levels aren't read")
    else:
        maybe = stories + _unmarked(interior, elevation)
        lowest = min(maybe)
        gross = _gross(interior, elevation)
        short = []
        for z in sorted({round(z, 6) for z in maybe if z > lowest + 1 / 16}):
            rated = sum(f.get("area_sq_ft") for f, h in zip(floors, hours)
                        if h is not None and f.get("level") in elevation and abs(elevation[f["level"]] - z) < 1 / 16
                        and type(f.get("area_sq_ft")) in (int, float) and f["area_sq_ft"] > 0)
            need = gross.get(z)
            if need is None or rated < COVER_SHARE * need:
                short.append(z)
        if short:
            said = ", ".join(names.get(z) or f"the level at {z / 12:g} ft" for z in short)
            say(floors_least, f"the floors of {said} aren't all drawn as Floor elements with a Fire Rating")
        roofs = block.get("roofs")
        top = max(stories)
        if not isinstance(roofs, list) or any(not isinstance(r, dict) for r in roofs):
            say(floors_least, "the roofs' levels weren't read, so a story's floor drawn as a roof can't be told")
        else:
            low = [r for r in roofs if not isinstance(r.get("level"), str) or r["level"] not in elevation
                   or elevation[r["level"]] < top - 1 / 16]
            if low:
                where = sorted({names.get(round(elevation[r["level"]], 6)) or "a level below the top story"
                                if isinstance(r.get("level"), str) and r["level"] in elevation
                                else "a level not read" for r in low})
                say(floors_least, f"{_count(len(low), 'Roof element sits', 'Roof elements sit')} on "
                    f"{', '.join(where)}, below the top story: part of a story's floor may be drawn as a roof", low)
    if floors and "table_601_floors_least_hours" not in why and all(h is not None for h in hours):
        out["table_601_floors_least_hours"] = min(hours)
    elif not floors:
        say(floors_least, "no floor is read")
    if elevation and stories:
        # above the lowest story and at most the highest: never a slab on the ground (or under a footing level drawn
        # below it), never a roof drawn with the floor tool on a roof level above the stories (review round 1)
        lowest, highest = min(stories), max(stories)
        upper = [h for f, h in zip(floors, hours) if h is not None and f.get("level") in elevation
                 and lowest < elevation[f["level"]] <= highest]
        if upper:
            out["table_601_upper_floors_least_hours"] = min(upper)
    return out, {n: w for n, w in why.items() if n not in out}, {n: v for n, v in ids.items() if n not in out and v}


def _level_names(interior) -> dict:
    """{elevation (6 places, inches as Reader reads it): the level's name} of the description's levels, for a
    reason's words."""
    from model_measurement.interior.read import Reader
    out = {}
    try:
        reader = Reader(interior.get("units"))
        for lv in interior.get("all_levels") or []:
            if isinstance(lv, dict) and isinstance(lv.get("name"), str):
                out.setdefault(round(reader.length(lv["elevation"], "a level's elevation"), 6), lv["name"])
    except Exception:
        return {}
    return out


def _gross(interior, elevation) -> dict:
    """{elevation (6 places, inches as Reader reads it): the story's gross floor area, sq ft}: the inside of its
    exterior walls (`story_outlines`' inner outline, 202 FLOOR AREA, GROSS), for each story whose outline is read."""
    from model_measurement.interior.read import Reader
    out = {}
    items = interior.get("story_outlines") if isinstance(interior, dict) else None
    if not isinstance(items, list):
        return out
    try:
        reader = Reader(interior.get("units"))
    except Exception:
        return out
    for item in items:
        if not isinstance(item, dict) or not isinstance(item.get("level"), str) or item["level"] not in elevation:
            continue
        try:
            area = reader.outline(item.get("inner"), "the story's inner outline").area
        except Exception:
            continue
        out[round(elevation[item["level"]], 6)] = area / 144     # (Reader reads inches)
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
