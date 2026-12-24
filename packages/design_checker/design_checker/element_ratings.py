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
  marked Not a story) but the lowest of them, the rated floors' plan outlines (their top faces, openings taken out),
  joined and cut to the story's inside outline (`story_outlines`' inner, exactly one for the level), cover COVER_SHARE
  of it, and no roof sits on a level below the top story (the Stack B eval's P0: a rated landing alone passed a story
  whose floor wasn't a rated Floor; review round 1 of its fixes: a balcony, or floors drawn into the walls or over one
  another, never pad out a story partly missing; a floor with no outline sent never passes; review rounds 2 to 4: an
  open parking story with
  nothing drawn below the lowest drawn story is a story under its floor); the upper floors' least, of
  those above the lowest story and at most the highest (a slab on the ground needs no rating, and a roof drawn as a
  floor above the stories is a roof's: neither is ever a fail).
- Roofs (GOD-100): every roof's least, with every Floor above the lowest level that may be a story (a roof drawn as a
  floor, or a floor that is a lower wing's roof, is roof construction too; a floor needs at least what a roof does in
  every column of Table 601, so counting floors can only hold a roof back), measured only where every roof's type's
  Gordium: Roof fire rating and every such floor's Fire Rating is read, no roof is in-place or imported (`roofs_other`,
  0), no Generic Model or Mass 6 ft tall stands (`generic_or_mass`), and over every level that may be a story the
  rated roofs (on its level or above) and the rated floors of the stories above it, openings never filled (a
  skylight's, a dormer's or a courtyard's roof isn't read), joined and cut to
  its inside outline, cover ROOF_COVER_SHARE of it: a story whose roof isn't drawn as rated Roof elements is never
  passed (a floor on a level marked Not a story never covers one: an unread roof may stand over it). Revit's roof types carry no Fire Rating (FIRE_RATING is null on every RoofType, checked
  live in Revit 2027.4, 2026-12-21), so the add-in reads Gordium's own mark on the roof type."""

from model_measurement.fire_rating import minutes

NAMES = ("table_601_exterior_walls_least_hours", "table_601_exterior_bearing_walls_least_hours",
         "table_601_interior_walls_least_hours", "table_601_interior_bearing_walls_least_hours",
         "table_601_floors_least_hours", "table_601_upper_floors_least_hours", "table_601_roofs_least_hours")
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
    roofs = ("the roofs' Gordium: Roof fire ratings, the walls' and floors' Fire Ratings aren't read ("
             + "; ".join(why) + ")")           # the roof row's own words (review round 3 of GOD-100)
    return {n: roofs if n == "table_601_roofs_least_hours" else said for n in NAMES}


def _hours(text):
    got = minutes(text)
    return None if got is None else got / 60


# a story's floors pass only where the rated Floor elements on its level, joined, cover this share of its inside outline
# (the Stack B eval's P0: a rated landing or balcony alone passed a story whose floor wasn't a rated Floor); a story
# whose floor openings (stairs, shafts) take more than the rest leaves the row a person's check, never a guess at them
COVER_SHARE = 0.95
# a story's roof passes only where rated Roof elements (and the floors of the stories above) cover this share of its
# inside outline, their openings never filled (a skylight's, a dormer's or a roof monitor's own roof isn't read:
# review rounds 2 and 3 of GOD-100, an opening of any size filled let a roof read only round its edge pass); unlike a
# floor's 5%, a roof's
# uncovered part can only be roof construction drawn as something else (a bay's or a dormer's roof in a family) whose
# rating isn't read (review round 1 of GOD-100); the 0.5% is the tessellation of curved faces' edges, never a piece
ROOF_COVER_SHARE = 0.995
# ...and no piece of it uncovered wider than this, in inches, whatever the story's size (review round 4: 0.5% of a
# 10,000 sq ft story let a 7 by 7 ft dormer's hole pass): the faceting of a curved edge is a sliver thinner than it
ROOF_GAP_INCHES = 1.0
# the names of the reasons each measure isn't measured, and of the walls and floors each names, beside the measures in
# the building's values (egress._law_values): for a row's words and its card's objects only, never a formula's
REASONS = "_table_601_reasons"
ELEMENTS = "_table_601_elements"
FIXES = "_table_601_fixes"            # {measure: [what to do in the model, one per reason]}, for the row's card
# what the architect does for each reason (review round 1 of the Stack B eval fixes: the Fire Rating's place only where
# a rating is blank or unread; every other reason its own fix)
FIX_WORDS = {
    "rating": "set each type's Fire Rating in Revit: select the wall or floor, Edit Type, Identity Data, Fire Rating, "
              "e.g. \"1 hr\"",
    "function": "set each wall type's Function (Edit Type, Construction, Function) to Exterior or Interior as the wall "
                "stands",
    "outline": "make the level's rooms close all round the building, so its outline is read",
    "redraw": "re-draw each as a Wall or a Floor with its rated type (a Generic Model or Mass's rating isn't read), or "
              "keep it out of the design checked",
    "not_counted": "the add-in couldn't list them: re-run the check, and if it stays, review this row",
    "roof_low": "a lower roof (a porch, a wing) is fine once its story's floors are drawn: draw that story's floor as "
                "Floor elements with a Fire Rating, or mark the roof's level Not a story if no story is under it",
    "floors_drawn": "draw each story's whole floor as Floor elements with a rated type (a landing or balcony alone "
                    "doesn't cover it)",
    "not_a_story": "mark the level Not a story (a roof or datum level), or place its rooms so its outline is read",
    # where no one fix is certain (review round 2 of the fixes): what wasn't read, and a person's check
    "story_by_hand": "review this story's floor",
    "shape": "review this row",      # never a guessed cause (review round 3 of the fixes)
    "outlines_sent": "update the Gordium add-in: this one doesn't send the floors' outlines",
    "level": "the add-in sent a level Gordium can't read: re-run the check with the current add-in",
    "nothing": "draw them as Revit Walls and Floors",
    # the roofs (GOD-100)
    "roof_rating": "set each roof type's Gordium: Roof fire rating (Revit's roof types have no Fire Rating of their "
                   "own): select the roof, Edit Type, Gordium: Roof fire rating, e.g. \"1 hr\"",
    "roof_redraw": "re-draw any roof among them as a Revit Roof with its rated type (an in-place, imported, Generic "
                   "Model or Mass roof's rating isn't read), or keep it out of the design checked",
    "roof_by_hand": "review this story's roof",
    "roofs_drawn": "draw the roof over each story as Roof elements with their Gordium: Roof fire rating set (a flat "
                   "roof drawn with the Floor tool isn't read as a roof)",
}
SAY_TYPES = 3                        # a reason names this many types at most
SAID = (NOT_READ, REASONS, ELEMENTS, FIXES)  # never a value a caller sends


def measures(interior) -> dict:
    """The Table 601 measures the description shows (module words); none where it sends no `fire_ratings`."""
    return _read(interior)[0]


def reasons(interior) -> tuple[dict, dict, dict]:
    """({measure: why it isn't measured}, {measure: [the ids of the walls or floors the reason names]}, {measure: [what
    to do, FIX_WORDS', one per reason]}) for each Table 601 measure the description's `fire_ratings` leaves out (the
    Stack B eval's P2: a row asked with no word of why); empty where it sends none (not_read gives the add-in's
    reasons then)."""
    _, why, ids, fixes = _read(interior)
    return why, ids, fixes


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


def _read(interior) -> tuple[dict, dict, dict, dict]:
    block = interior.get("fire_ratings") if isinstance(interior, dict) else None
    if not isinstance(block, dict) or not isinstance(block.get("walls"), list) or not isinstance(block.get("floors"), list):
        return {}, {}, {}, {}
    if any(not isinstance(w, dict) for w in block["walls"]) or any(not isinstance(f, dict) for f in block["floors"]):
        return {}, {}, {}, {}                            # what isn't read whole says nothing of the building
    if any(f.get("level") is not None and not isinstance(f.get("level"), str) for f in block["floors"]) or \
            any(w.get("level") is not None and not isinstance(w.get("level"), str) for w in block["walls"]):
        why = "a wall's or floor's level isn't read"     # (the eval's P3: a level sent as a list crashed the measure)
        return {}, {n: why for n in NAMES}, {}, {n: [FIX_WORDS["level"]] for n in NAMES}
    out, why, ids, fixes = {}, {}, {}, {}

    def say(names, words, items=(), fix="rating"):
        for n in names:
            why[n] = f"{why[n]}; {words}" if n in why else words
            ids.setdefault(n, [])
            ids[n] += [i if isinstance(i, str) else i.get("id") for i in items
                       if (i if isinstance(i, str) else i.get("id")) not in ids[n]
                       and isinstance(i if isinstance(i, str) else i.get("id"), str)]
            fixes.setdefault(n, [])
            if FIX_WORDS[fix] not in fixes[n]:
                fixes[n].append(FIX_WORDS[fix])

    walls = [w for w in block["walls"] if w.get("curtain") is not True]
    hours = [_hours(w.get("fire_rating")) for w in walls]
    every_wall = ("table_601_exterior_walls_least_hours", "table_601_interior_walls_least_hours")
    # a bearing element drawn as a Generic Model or a Mass isn't a wall whose rating is read (the eval's probe): while
    # any stands, or they weren't counted, no every-wall least, so no wall row passes on the walls alone. Their ids
    # (review round 1 of the fixes), or a count (an add-in before it)
    other = block.get("generic_or_mass")
    if isinstance(other, list) and all(isinstance(i, str) for i in other):
        other_ids, other = other, len(other)
    else:
        other_ids = []
    if type(other) is int and other > 0:
        say(every_wall, "bearing elements not drawn as walls: "
            f"{_count(other, 'Generic Model or Mass element', 'Generic Model or Mass elements')} 6 ft tall or more "
            "may bear, and their ratings aren't read", other_ids, fix="redraw")
    elif type(other) is not int or other != 0:
        say(every_wall, "bearing elements not drawn as walls: the Generic Models and Masses weren't counted",
            fix="not_counted")
    # exterior: Function Exterior where the outline agrees; any wall whose Function or place isn't read, or where the
    # two disagree, leaves the every-wall least out (review rounds 1 and 2)
    agreed = all(w.get("exterior") in (True, False) and w.get("on_outline") is w.get("exterior") for w in walls)
    outer = [h for w, h in zip(walls, hours) if w.get("exterior") is True]
    if outer and agreed and all(h is not None for h in outer) and "table_601_exterior_walls_least_hours" not in why:
        out["table_601_exterior_walls_least_hours"] = min(outer)
    for test, (one, many), where, fix in (
            (lambda w: w.get("exterior") not in (True, False), ("wall's type has", "walls' types have"),
             "a Function other than Exterior or Interior", "function"),
            (lambda w: w.get("exterior") is True and w.get("on_outline") is False,
             ("wall typed Exterior stands", "walls typed Exterior stand"), "inside the building's outline", "function"),
            (lambda w: w.get("exterior") is False and w.get("on_outline") is True,
             ("wall typed Interior stands", "walls typed Interior stand"), "on the building's outline", "function"),
            (lambda w: w.get("exterior") in (True, False) and w.get("on_outline") is None,
             ("wall stands", "walls stand"), "on a level whose outline isn't read", "outline")):
        found = [w for w in walls if test(w)]
        if found:
            say(every_wall[:1], f"{_count(len(found), one, many)} {where}{_types(found)}", found, fix=fix)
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
        say(every_wall, "no wall is read", fix="nothing")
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
    # every floor's least only where on each level that may be a story but the lowest (each story, and each level the
    # architect hasn't marked Not a story: review rounds 2 to 4) the rated Floor elements' outlines, joined, cover
    # COVER_SHARE of the story's inside outline (the part inside it only: a balcony, or a floor drawn into the walls or
    # over another, adds nothing; the Stack B eval's P0 and review round 1 of its fixes), and no Roof element sits on a
    # level below the top story (a story's floor may be drawn as a roof); measured from the lowest level that may be a
    # story (an open parking story with nothing drawn under the lowest drawn story puts a story under that story's
    # floor: review round 4)
    floors_least = ("table_601_floors_least_hours",)
    blank = [f for f, h in zip(floors, hours) if h is None]
    if blank:
        say(floors_least, f"{_count(len(blank), 'floor has', 'floors have')} no Fire Rating read on "
            f"{_its(blank)}{_types(blank)}", blank)
    if not elevation or not stories:
        say(floors_least, "the levels aren't read", fix="level")
    else:
        maybe = stories + _unmarked(interior, elevation)
        lowest = min(maybe)
        inside = _inside(interior, elevation)
        shapes = [_shape(f, interior) for f in floors]
        # no `faces` key at all: an add-in before them, whose fix is certain; faces sent but unreadable: the shape's
        # (review round 2 of the fixes)
        unsent = [f for f, g in zip(floors, shapes) if g is None and "faces" not in f]
        unread = [f for f, g in zip(floors, shapes) if g is None and "faces" in f]
        if unsent:
            say(floors_least, _count(len(unsent), "floor's outline wasn't", "floors' outlines weren't")
                + f" sent{_types(unsent)}", unsent, fix="outlines_sent")
        if unread:
            say(floors_least, _count(len(unread), "floor's shape", "floors' shapes")
                + f" couldn't be read{_types(unread)}", unread, fix="shape")
        short, unoutlined = [], []
        for z in sorted({round(z, 6) for z in maybe if z > lowest + 1 / 16}):
            outline = inside.get(z)
            if outline is None:          # no rooms (or no one outline) read, yet it may be a story: drawing floors
                unoutlined.append(z)     # won't clear it (the live check of #510: a roof level with no rooms)
                continue
            from shapely.ops import unary_union
            rated = [g for f, h, g in zip(floors, hours, shapes) if h is not None and g is not None
                     and f.get("level") in elevation and abs(elevation[f["level"]] - z) < 1 / 16]
            covered = unary_union(rated).intersection(outline).area if rated else 0.0
            if covered < COVER_SHARE * outline.area:
                short.append(z)
        if short:
            said = ", ".join(names.get(z) or f"the level at {z / 12:g} ft" for z in short)
            say(floors_least, f"the floors of {said} aren't all drawn as Floor elements with a Fire Rating",
                fix="floors_drawn")
        # a level with nothing drawn (only _unmarked's) may be a roof or datum level: Not a story is its fix; a story
        # with rooms whose one inside outline isn't read is a person's check,
        # never "mark it Not a story" (review round 2 of the fixes)
        drawn = {round(z, 6) for z in stories}
        bare = [z for z in unoutlined if z not in drawn]
        unread = [z for z in unoutlined if z in drawn]
        if bare:
            said = ", ".join(names.get(z) or f"the level at {z / 12:g} ft" for z in bare)
            say(floors_least, f"{said} {'has' if len(bare) == 1 else 'have'} no rooms or outline read but "
                "counts as a story, so its floor can't be checked", fix="not_a_story")
        if unread:
            said = ", ".join(names.get(z) or f"the level at {z / 12:g} ft" for z in unread)
            say(floors_least, f"the inside outline of {said} isn't read",
                fix="story_by_hand")          # never a guessed cause (review round 3 of the fixes)
        roofs = block.get("roofs")
        top = max(stories)
        if not isinstance(roofs, list) or any(not isinstance(r, dict) for r in roofs):
            say(floors_least, "the roofs' levels weren't read, so a story's floor drawn as a roof can't be told",
                fix="not_counted")
        else:
            low = [r for r in roofs if not isinstance(r.get("level"), str) or r["level"] not in elevation
                   or elevation[r["level"]] < top - 1 / 16]
            if low:
                where = sorted({names.get(round(elevation[r["level"]], 6)) or "a level below the top story"
                                if isinstance(r.get("level"), str) and r["level"] in elevation
                                else "a level not read" for r in low})
                say(floors_least, f"{_count(len(low), 'Roof element sits', 'Roof elements sit')} on "
                    f"{', '.join(where)}, below the top story: part of a story's floor may be drawn as a roof", low,
                    fix="roof_low")
    if floors and "table_601_floors_least_hours" not in why and all(h is not None for h in hours):
        out["table_601_floors_least_hours"] = min(hours)
    elif not floors:
        say(floors_least, "no floor is read", fix="nothing")
    _roofs(block, interior, floors, hours, elevation, stories, names, say, out)
    if elevation and stories:
        # above the lowest story and at most the highest: never a slab on the ground (or under a footing level drawn
        # below it), never a roof drawn with the floor tool on a roof level above the stories (review round 1)
        lowest, highest = min(stories), max(stories)
        upper = [h for f, h in zip(floors, hours) if h is not None and f.get("level") in elevation
                 and lowest < elevation[f["level"]] <= highest]
        if upper:
            out["table_601_upper_floors_least_hours"] = min(upper)
    return (out, {n: w for n, w in why.items() if n not in out}, {n: v for n, v in ids.items() if n not in out and v},
            {n: v for n, v in fixes.items() if n not in out and v})


def _roofs(block, interior, floors, floor_hours, elevation, stories, names, say, out) -> None:
    """table_601_roofs_least_hours (module words, GOD-100), into `out`, or its reasons through `say`."""
    least = ("table_601_roofs_least_hours",)
    held = []                            # any reason said holds the measure out

    def say(names, words, items=(), fix="rating", _say=say):
        held.append(words)
        _say(names, words, items, fix)

    roofs = block.get("roofs")
    if not isinstance(roofs, list) or any(not isinstance(r, dict) for r in roofs):
        say(least, "the roofs weren't read", fix="not_counted")
        return
    hours = [_hours(r.get("fire_rating")) for r in roofs]
    blank = [r for r, h in zip(roofs, hours) if h is None]
    if blank:
        say(least, f"{_count(len(blank), 'roof has', 'roofs have')} no Gordium: Roof fire rating read on "
            f"{_its(blank)}{_types(blank)}", blank, fix="roof_rating")
    # roof construction drawn as a Generic Model or Mass (a bay's or dormer's roof, an imported roof) isn't a roof
    # whose rating is read: while any 6 ft tall stands, or they weren't counted, no least (as the every-wall least;
    # review round 1 of GOD-100)
    tall = block.get("generic_or_mass")
    tall_ids = tall if isinstance(tall, list) and all(isinstance(i, str) for i in tall) else []
    tall_n = len(tall) if tall_ids or tall == [] else tall
    if type(tall_n) is int and tall_n > 0:
        say(least, f"{_count(tall_n, 'Generic Model or Mass element', 'Generic Model or Mass elements')} 6 ft tall "
            "or more may be roof construction, and their ratings aren't read", tall_ids, fix="roof_redraw")
    elif type(tall_n) is not int or tall_n != 0:      # a negative count is no count (review round 2)
        say(least, "the Generic Models and Masses weren't counted", fix="not_counted")
    other = block.get("roofs_other")
    if type(other) is not int or other < 0:
        say(least, "the roofs that aren't Revit roofs weren't counted", fix="not_counted")
    elif other > 0:
        say(least, f"{_count(other, 'in-place or imported roof', 'in-place or imported roofs')}: "
            f"{'its rating isn' if other == 1 else 'their ratings aren'}'t read", fix="roof_redraw")
    if not elevation or not stories:
        say(least, "the levels aren't read", fix="level")
        return
    maybe = sorted({round(z, 6) for z in stories + _unmarked(interior, elevation)})
    lowest = maybe[0]
    # every floor above the lowest level that may be a story is roof construction where nothing stands over it: each
    # must be read, and counts in the least (a floor needs at least a roof's rating in every column)
    above = [(f, h) for f, h in zip(floors, floor_hours)
             if isinstance(f.get("level"), str) and f["level"] in elevation and elevation[f["level"]] > lowest + 1 / 16]
    unread = [f for f in floors if not isinstance(f.get("level"), str) or f["level"] not in elevation]
    blank_floors = [f for f, h in above if h is None]
    # each says exactly what is missing (the live eval of GOD-100: levels read, ratings not, said "or level")
    if blank_floors:
        say(least, f"{_count(len(blank_floors), 'floor above the lowest story has', 'floors above the lowest story have')} "
            f"no Fire Rating read{_types(blank_floors)}: a floor may be a roof", blank_floors)
    if unread:
        say(least, f"{_count(len(unread), 'floor has', 'floors have')} no level read{_types(unread)}: one above the "
            "lowest story may be a roof", unread, fix="level")
        unrated = [f for f, h in zip(floors, floor_hours) if h is None and f in unread]
        if unrated:
            say(least, f"{_count(len(unrated), 'of them has', 'of them have')} no Fire Rating read either"
                f"{_types(unrated)}", unrated)
    roof_shapes = [_shape(r, interior) for r in roofs]
    unshaped = [r for r, g in zip(roofs, roof_shapes) if g is None]
    if unshaped:
        say(least, _count(len(unshaped), "roof's outline wasn't", "roofs' outlines weren't") + f" read{_types(unshaped)}",
            unshaped, fix="shape")
    floor_shapes = [_shape(f, interior) for f in floors]
    inside = _inside(interior, elevation)
    drawn = {round(z, 6) for z in stories}
    short, bare, unoutlined = [], [], []
    from shapely.ops import unary_union
    for z in maybe:
        outline = inside.get(z)
        if outline is None:
            (unoutlined if z in drawn else bare).append(z)
            continue
        # over the story: a rated Roof on its level or above, or the rated floor of a story above (a level that may be
        # a story). A Floor on a level marked Not a story (an attic's ceiling joists, a flat roof drawn as a floor)
        # never covers one: an unread roof may stand over it (review round 1 of GOD-100)
        # no opening is filled, a roof's or a floor's: under a skylight, a dormer, a courtyard or a light well, the roof
        # there isn't read (review rounds 2 and 3 of GOD-100); a floor's stairs and shafts lie under the roof above
        cover = [g for r, h, g in zip(roofs, hours, roof_shapes) if h is not None and g is not None
                 and isinstance(r.get("level"), str) and r["level"] in elevation and elevation[r["level"]] > z - 1 / 16]
        cover += [g for f, h, g in zip(floors, floor_hours, floor_shapes) if h is not None and g is not None
                  and isinstance(f.get("level"), str) and f["level"] in elevation
                  and round(elevation[f["level"]], 6) in maybe and elevation[f["level"]] > z + 1 / 16]
        over = unary_union(cover) if cover else None
        covered = over.intersection(outline).area if over is not None else 0.0
        gap = outline.difference(over) if over is not None else outline
        if covered < ROOF_COVER_SHARE * outline.area or not gap.buffer(-ROOF_GAP_INCHES / 2).is_empty:
            short.append(z)
    if short:
        said = ", ".join(names.get(z) or f"the level at {z / 12:g} ft" for z in short)
        say(least, f"what is over {said} isn't all drawn as rated Roof elements or the floors of stories above (an "
            "opening in a roof, a skylight or a dormer, is a person's check)", fix="roofs_drawn")
    if bare:
        said = ", ".join(names.get(z) or f"the level at {z / 12:g} ft" for z in bare)
        say(least, f"{said} {'has' if len(bare) == 1 else 'have'} no rooms or outline read but counts as a story, so "
            "its roof can't be checked", fix="not_a_story")
    if unoutlined:
        said = ", ".join(names.get(z) or f"the level at {z / 12:g} ft" for z in unoutlined)
        say(least, f"the inside outline of {said} isn't read", fix="roof_by_hand")
    if not held and hours + [h for _, h in above]:
        out[least[0]] = min(hours + [h for _, h in above])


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


def _inside(interior, elevation) -> dict:
    """{elevation (6 places, inches as Reader reads it): the story's inside outline (a shapely polygon, inches)}: the
    inside of its exterior walls (`story_outlines`' inner outline, 202 FLOOR AREA, GROSS), for each level with exactly
    one outline read (a level with two or more has none: which is the story's isn't known, as the routes' outlines)."""
    from model_measurement.interior.read import Reader
    items = interior.get("story_outlines") if isinstance(interior, dict) else None
    if not isinstance(items, list):
        return {}
    try:
        reader = Reader(interior.get("units"))
    except Exception:
        return {}
    found, many = {}, set()
    for item in items:
        if not isinstance(item, dict) or not isinstance(item.get("level"), str) or item["level"] not in elevation:
            continue
        z = round(elevation[item["level"]], 6)
        if z in found or z in many:
            many.add(z)
            found.pop(z, None)
            continue
        try:
            found[z] = reader.outline(item.get("inner"), "the story's inner outline")
        except Exception:
            many.add(z)                  # an outline that can't be read: none for the level
    return found


def _shape(floor, interior):
    """A floor's plan (a shapely shape, inches): each of its top faces' outer loop less its other loops (its openings),
    joined; None where it sends no faces or any can't be read (an add-in before them: never a story's pass)."""
    from model_measurement.interior.read import Reader
    from shapely.ops import unary_union
    faces = floor.get("faces")
    if not isinstance(faces, list) or not faces:
        return None
    try:
        reader = Reader(interior.get("units"))
        parts = []
        for face in faces:
            if not isinstance(face, list) or not face:
                return None
            loops = sorted((reader.outline(loop, "a floor's outline") for loop in face), key=lambda g: -g.area)
            parts.append(loops[0].difference(unary_union(loops[1:])) if len(loops) > 1 else loops[0])
        shape = unary_union(parts)
    except Exception:
        return None
    return shape if shape.is_valid and shape.area > 0 else None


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
