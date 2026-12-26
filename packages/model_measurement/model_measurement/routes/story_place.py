"""Where each story sits against the grade plane, worked out from the model: the three story facts the 2025 Building
Code of New York State's single-exit tables read (Table 1006.3.4(1) and (2)): `story_first_above_or_below_grade`,
`story_second_above_grade_plane` and `story_fourth_or_higher_above_grade_plane` (rule_format/parts.yaml).

    places(description, reader, levels, stories, ground) -> {level id: {"measures": {...}, "not_measured": {...},
                                                             "more": {...}}}

The law (BCNYS 2025, Chapter 2, quoted from the book):
- GRADE PLANE (p.48 lines 35-38): "A reference plane representing the average of finished ground level adjoining the
  building at exterior walls. Where the finished ground level slopes away from the exterior walls, the reference plane
  shall be established by the lowest points within the area between the building and the lot line or, where the lot
  line is more than 6 feet (1829 mm) from the building, between the building and a point 6 feet (1829 mm) from the
  building."
- STORY ABOVE GRADE PLANE (p.63 lines 12-16): "Any story having its finished floor surface entirely above grade
  plane, or in which the finished surface of the floor next above is: 1. More than 6 feet (1829 mm) above grade plane;
  2. More than 12 feet (3658 mm) above the finished ground level at any point; or 3. More than 6 feet (1829 mm) above
  the finished ground level for more than 50 percent of the total building perimeter."
- BASEMENT (p.34 line 53): "A story that is not a story above grade plane".
- Table 1006.3.4(2) (p.317): "First story above or below grade plane", "Second story above grade plane"; Table
  1006.3.4(1): "Basement, first, second or third story above grade plane" and "Fourth story above grade plane and
  higher".

How (docs/decisions/2026-11-25_story_facts_from_the_model.md):
- The stories placed are the levels with rooms, each with the range of its rooms' finished floor elevations and its
  level's own elevation (a sunken room widens it; an enclosed space with no room drawn in it stands on the level).
  Their floors must stack (one story's highest floor below the next one's lowest), else no place is measured (a split
  level). Every level of the model must be listed (`all_levels`: the Revit reader sends every one, one with nothing
  drawn on it too), else nothing is placed: an open parking story with nothing drawn would make the first rooms the
  second story. A level with no rooms (not at a story's floor) may be a story nobody drew rooms on (a garage, a
  lobby) or no story (a roof, a datum): both are tried, so a place is measured only where it is the same either way.
  A level the architect states is no story (`all_levels[].not_a_story` true: Revit's level mark Gordium: Not a
  story) is never tried, nor read as a level within a story's floors or as the lowest level: the places are those of
  the model without it, and the levels set aside are said (`levels_not_stories`). Rooms or an enclosed space with no
  room on such a level disagree with the mark: nothing is placed.
  A description not read whole (a room on no level read) places nothing.
- The ground is only what the architect stated: flat ground (one elevation: the grade plane and the finished ground
  everywhere), or spot grades outside the walls. Spot grades are samples: Gordium's reading is that the ground
  between two spots lies between their values (the usual surveying reading, shown with every figure measured from
  spots), so the average along the walls is at most the highest finished spot grade; every wall of each
  story's own outline (a courtyard's too) must have one within 2 ft of each of its ends, outside that story and the
  stories below it, else nothing is measured, and the reason names each wall and the ends it needs (_bare_walls,
  _bare_words: a corner spot serves both walls there; a curved wall's short pieces held in runs; an upper wall over
  a lower story or on its wall's line needs none, and where the floors can't be read every story is held alone;
  the ground floor's walls under an upper story's overhang keep their spots: GOD-251, GOD-258). A spot inside a story's outline is under it, not
  ground beside it. Outlines that come apart (two buildings) aren't placed: whose ground is whose isn't known. A
  spot is never item 2's "finished ground level at any point" (it may stand in an areaway or a window well: open
  question 4.6 of docs/questions_for_architects.md); only flat ground gives that point. The slope-away rule can only lower the grade plane, below any spot at the walls, so
  spots give no lower bound. No ground stated,
  or existing ground (not the finished ground the code measures from), or flat ground only assumed: nothing is
  measured.
- Each story is certainly above grade plane, or could be either (every threshold tested with 1/16 in to spare, so a
  floor on the line is "either"). A story is never proven a basement, on flat ground either: that needs the finished
  ground at every point beside the building, and every review round from 3 to 6 found another way the model can
  hold ground below the stated ground (an area well, a sill below it, a walk-out door, a double-height room over the
  floor next above). Proving a story above grade plane needs only the grade plane's top end, which the stated ground
  bounds. Below the top story, being above grade plane holds for
  every story above one that is (each test only gets easier higher up), so those readings are "the lowest b stories
  are basements"; the top story has no floor next above, so only its own floor decides it, whatever the stories
  under it are. Every reading is tried; a story under the grade plane above one that is above it isn't placed (the
  tables don't say what it is). A fact is measured only where it is the same in every reading; otherwise it is not
  measured and says which stories it could be. Never a guess: a wrong "first", "second" or "not fourth" could pass a
  story that one exit can't serve.
"""

import itertools
import math

from shapely.geometry import LineString, Point
from shapely.ops import linemerge, unary_union

from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes.stops import Stop

FIRST = "story_first_above_or_below_grade"
SECOND = "story_second_above_grade_plane"
FOURTH = "story_fourth_or_higher_above_grade_plane"
FACTS = (FIRST, SECOND, FOURTH)
FT = 12.0                    # in
SAME = 1 / 16                # in: a figure this close to a threshold could be either side of it
SPOT_REACH = 24.0            # in: a spot grade this close to a wall (in plan) is the ground at that wall (the
#                              zoning reader's own reach, places/ithaca_city/measure.py SPOT_REACH)
WALL_LEAST = 12.0            # in: a wall of the outline shorter than this needs no spot of its own
SPREAD = 48.0               # in: one level's floors this far apart may be two stories (a room drawn on a lower level
#                              with an offset): nothing placed; a sunken room is less
MOST_ROOMLESS = 8            # levels with no rooms tried both ways (2 ** 8 combinations); more: not placed
SPOTS_READING = ("Gordium's reading: the ground between two spot grades lies between their values (the usual "
                 "surveying reading), so the grade plane is at most the highest finished spot grade ({high}); the "
                 "slope-away rule (BCNYS 202 GRADE PLANE) can only lower it")
UNPLACED = "not placed (under the grade plane above a story that is above it)"
MEZZANINE = "not placed (it may be a mezzanine, or the story one is part of: BCNYS 505.2)"
NOT_A_STORY = "not_a_story"            # all_levels[].not_a_story: the architect's level mark (Gordium: Not a story)
NOT_A_STORY_WORDS = ("the architect states these levels are no story (Gordium: Not a story: a datum, a reference or "
                     "a roof level), so they are never tried as one")
LEVELS_READING = ("Gordium's reading: a story stands where the model has a level for it (every level tried as a story "
                  "or not), or under the lowest level where that is more than 6 ft over the lowest ground stated (then "
                  "nothing is placed); a story with no level of its own below that isn't looked for")


# --- the ground the architect stated --------------------------------------------------------------------------------

# the lot facts ground_of reads (what the Setup form must keep asking wherever a code book's story places are measured)
GROUND_FACTS = ("grade_is", "grade_points", "grade_from", "ground_is_flat", "grade_elevation", "ground_assumed")


def ground_of(facts: dict | None, unsafe_flat: str | None = None) -> dict:
    """The ground the story places are worked out from, from the check's lot facts (feet): {"flat": elevation},
    {"spots": [[x, y, z], ...]}, or {"none": reason}. `unsafe_flat`: why flat ground the host only assumed can't be
    used (the zoning measuring's own flat_assumption_unsafe), or None."""
    facts = facts or {}
    if facts.get("grade_is") == "existing":
        # the words follow the source, as the zoning stop's (model_measurement/stops.py existing_spots)
        return {"none": Stop("ground_existing_spots" if facts.get("grade_from") == "spot" else "ground_existing").reason}
    points = facts.get("grade_points")
    if points:
        # spot grades are finished ground only where the host says so: Revit's "Finished spot grades", or ground the
        # architect states finished (Rhino's "No regrading near the house"); Revit's plain "Spot grades" are Rhino's
        # Grade layer's, the existing ground
        if facts.get("grade_from") != "finished_spots" and facts.get("grade_is") != "finished":
            spots = facts.get("grade_from") == "spot"      # the words follow the source (routes/stops.py)
            return {"none": Stop("ground_spots_not_finished" if spots else "ground_given_not_finished").reason}
        return {"spots": [list(p) for p in points]}
    if facts.get("ground_is_flat") is True and _number(facts.get("grade_elevation")):
        if facts.get("ground_assumed") is not None:          # the host's assumption, never the architect's word
            return {"none": Stop("ground_assumed", why=unsafe_flat or "assumed, not stated").reason}
        return {"flat": float(facts["grade_elevation"])}
    return {"none": Stop("no_ground").reason}


def _number(v) -> bool:
    try:
        return isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v)
    except OverflowError:                                # a whole number too big for a float: no length
        return False


# --- the stories ----------------------------------------------------------------------------------------------------

def places(description: dict, reader, levels: dict, stories: dict, ground: dict | None, problems=()) -> dict:
    """Each story's three place facts (see the module's words). `levels`: {level id: name} as read; `stories`: the
    routes' Story by level id (their outer outlines, read); `ground`: ground_of's; `problems`: the description's own
    (floor.read's stops: a room on no level read, levels not read...), any of which leaves every place unmeasured."""
    out = {lid: {"measures": {}, "not_measured": {}, "more": {}} for lid in stories}
    if not stories:
        return out

    def none(reason):
        for got in out.values():
            for f in FACTS:
                got["not_measured"].setdefault(f, reason)
        return out

    if problems:                                         # a room or space not placed on a level may be a story's
        return none(Stop("place_description", reasons="; ".join(problems)).reason)
    floors, why = _floors(description, reader, stories)
    if why:
        return none(why)
    for lid in stories:
        if lid not in floors:                                # a level with no rooms (a roof): not a story placed
            for f in FACTS:
                out[lid]["not_measured"][f] = Stop("place_story_no_rooms", name=stories[lid].name).reason
    listed, why = _every_level(description, reader, stories, floors)
    if why:
        return none(why)
    elevation, names, not_stories = listed
    for lid, (f_lo, f_hi) in list(floors.items()):       # the level's own floor too: an enclosed space with no
        z = elevation[lid]                               # room drawn in it is on it, its floor not given
        floors[lid] = (min(f_lo, z), max(f_hi, z))
    for lid, (f_lo, f_hi) in floors.items():
        if f_hi - f_lo > SPREAD:
            return none(Stop("place_story_spread", name=stories[lid].name, spread=f"{(f_hi - f_lo) / FT:g} ft").reason)
    order = sorted(floors, key=lambda lid: floors[lid][0])
    for a, b in zip(order, order[1:]):
        if floors[a][1] >= floors[b][0] - SAME:
            return none(Stop("place_split_level", a=stories[a].name, b=stories[b].name).reason)
    # a level with no rooms, not at a story's floor: a story nobody drew rooms on, or none (a roof, a datum)
    roomless = sorted(((z, lid) for lid, z in elevation.items() if lid not in floors and lid not in not_stories),
                      key=lambda e: e[0])
    # (a level said not a story is left out of roomless: never tried, never "within a story's floors")
    inside = [lid for z, lid in roomless if any(floors[r][0] + SAME < z < floors[r][1] - SAME for r in order)]
    if inside:                                           # a level within a story's floors: a story drawn on another
        return none(Stop("place_level_inside_story", name=names[inside[0]]).reason)
    roomless = [(z, lid) for z, lid in roomless
                if not any(floors[r][0] - SAME <= z <= floors[r][1] + SAME for r in order)]
    # a level with rooms whose outline is at most 2/3 of the story below's (BCNYS 505.2.1's most), or not given, may
    # be a mezzanine: part of the story below (505.2), so not "the floor next above"; tried both ways, never placed
    mezzanines = [b for a, b in zip(order, order[1:]) if _maybe_mezzanine(stories[b], stories[a])]
    if len(roomless) + len(mezzanines) > MOST_ROOMLESS:
        return none(Stop("place_too_many_levels", count=len(roomless) + len(mezzanines)).reason)
    plane, why = _plane(ground, stories, description, reader)
    if why:
        return none(why)
    lowest = min(z for lid, z in elevation.items() if lid not in not_stories)   # a datum under it shows no story
    if lowest > plane["lowest"] + 6 * FT + SAME:         # a story with no level of its own may stand under the lowest
        return none(Stop("place_under_lowest", gap=f"{(lowest - plane['lowest']) / FT:g} ft").reason)   # (an undercroft)
    seen = {lid: [] for lid in order}                    # every reading's facts (or UNPLACED) for each story placed
    for lid in mezzanines:                               # a possible mezzanine, and the story it would be part of (its
        seen[lid].append(MEZZANINE)                      # occupants then that story's, 505.2): never placed
        seen[order[order.index(lid) - 1]].append(MEZZANINE)
    for chosen in itertools.product((False, True), repeat=len(roomless)):
        for kept in itertools.product((True, False), repeat=len(mezzanines)):
            dropped = {m for m, k in zip(mezzanines, kept) if not k}
            stack = sorted([(floors[lid], lid) for lid in order if lid not in dropped] +
                           [((z, z), lid) for (z, lid), on in zip(roomless, chosen) if on], key=lambda s: s[0][0])
            for i, facts in _readings(stack, plane):
                lid = stack[i][1]
                if lid in seen:
                    seen[lid].append(facts)
    shown = {"grade_plane_top_ft": round(plane["high"] / FT, 4),
             "floors_ft": {lid: [round(floors[lid][0] / FT, 4), round(floors[lid][1] / FT, 4)] for lid in order},
             "levels_maybe_stories": [names[lid] for _, lid in roomless],
             "levels_maybe_mezzanines": [names[lid] for lid in mezzanines]}
    if not_stories:                                      # the architect's statement the places stand on
        shown["levels_not_stories"] = sorted(names[lid] for lid in not_stories)
        shown["levels_not_stories_said"] = NOT_A_STORY_WORDS
    shown["levels_reading"] = LEVELS_READING
    if plane.get("reading"):
        shown["reading"] = plane["reading"]
    maybe = ", ".join([names[lid] for _, lid in roomless] + [names[lid] for lid in mezzanines])
    for lid in order:
        got = out[lid]
        got["more"]["story_place"] = shown
        for f in FACTS:
            values = {e if isinstance(e, str) else e[f] for e in seen[lid]}
            if len(values) == 1 and not any(isinstance(v, str) for v in values):
                got["measures"][f] = values.pop()
                continue
            could = " or ".join(dict.fromkeys(e if isinstance(e, str) else e["said"] for e in seen[lid]))
            got["not_measured"][f] = (Stop("place_either_levels", name=stories[lid].name, could=could, levels=maybe)
                                      if maybe else Stop("place_either", name=stories[lid].name, could=could)).reason
    return out


# --- the building's levels: how many stories it can have, and nothing below its level of exit discharge ----------

ABOVE_LOWEST = "stories_above_lowest_at_most"
NONE_BELOW = "no_level_below_exit_discharge"
NO_INTERMEDIATE = "no_intermediate_level"
BUILDING_FACTS = (ABOVE_LOWEST, NONE_BELOW, NO_INTERMEDIATE)
STORIES_UNREAD = "can't be read"      # the words of a stated story count the check couldn't read (egress._routes_stories)
OUTSIDE = "outside"                    # a door's side that is the outside (routes/floor.py's OUTSIDE)
OUT_EXITS = ("exterior_at_discharge", "exterior_stair_or_ramp")   # an exit that leads out, whatever its sides say
BUILDING_READING = ("Gordium's reading: a story stands only where the model has a level for it (a level with nothing "
                    "drawn on it counted as one, unless the architect marks it Gordium: Not a story)")
COUNT_WORDS = ("every level of the model is listed ({levels}{set_aside}); counting each as a story, the building has "
               "at most {n} {stories}, so {above}")
BELOW_WORDS = ("nothing lies below {lowest} (no level, room floor or stair foot, every stair read and no ramp or "
               "ladder{set_aside}), and every door to the outside ({doors}) is on it at its floor, so it is the "
               "building's only level of exit discharge, with nothing below it")
SET_ASIDE = "; {names} set aside as no story, as the architect marks {them} with Gordium: Not a story"
INTERMEDIATE_WORDS = {1: "with one story, no level has stories both above and below it",
                      2: "with at most two stories and every door to the outside at the lowest one's floor, no level "
                         "has stories both above and below it"}


def building(description, reader, stories, ground, problems=(), stated=None, ways_unread=True) -> dict:
    """The building's level facts the flags of BCNYS 1005.6, 1009.2.1 and 1023.8 read, from the model's levels
    (rule_format's proposed measures): {"measures": {...}, "not_measured": {fact: why}, "more": {words, levels...}}.

    - stories_above_lowest_at_most: how many levels the model has, the levels the architect states are no story
      (`not_a_story`) left out, less one: every other level may be a story (one with nothing drawn on it too: an open
      parking story; a mezzanine's or a roof's level not marked counts too: only ever more), so no story stands more
      than that many stories above another, the lowest included (1009.2.1: "four or more stories above or below a
      level of exit discharge", "three or more stories above the level of exit discharge").
    - no_level_below_exit_discharge: true only where nothing lies below the lowest level (no other level, no room's
      floor, no stair's foot), rooms are drawn on it, and every door to the outside the model has (a door with
      `outside` on a side, or one marked an exterior exit, whatever its sides) is on it, its bottom (`sill_elevation`:
      its level and Sill Height, as the Revit reader sends it) and its room's floor at that level's own height: so the
      lowest story is the building's one level of exit discharge (BCNYS 202 LEVEL OF EXIT DISCHARGE: "The story at the
      point at which an exit terminates and an exit discharge begins": an exit ends where a door leads out), and no
      story or stairway is below it (1023.8). Never measured no: where any of that doesn't hold (a door out on an upper
      story: a hillside's second level of exit discharge, or a balcony's; a door out with its bottom between two
      floors: a split entry), it isn't measured.
    - no_intermediate_level: no level has stories both above and below it (1005.6: "the means of egress from stories
      above and below converge at an intermediate level"): true with one level that may be a story, or two where
      no_level_below_exit_discharge holds (a split entry's door between the two keeps it unmeasured). Never no.

    Each rests on the model holding every level of the building (`all_levels`: the Revit reader sends every level,
    one with nothing drawn on it too, and sends rooms only where no linked model, unloaded link or closed workset
    could hold one), and on BUILDING_READING (a story stands where the model has a level for it). None is measured
    where the description isn't read whole (`problems`, floor.read's stops), every level isn't listed or read, a
    level's rooms have floors more than SPREAD apart (two stories drawn on one level), the lowest level is more than
    6 ft above the lowest finished ground stated (an undercroft with no level may stand under it) or the highest more
    than 6 ft below the highest (a basement drawn alone), the stairs aren't read (`stairs` left out or not a list:
    "not read", never none; `[]` is none) or one goes below the lowest level or above the highest (a floor with no
    level of its own), or the check gives the building more stories than the model has levels (`stated`: (count,
    words), routes._stories_of: a model holding only some floors). And none where no finished ground is stated (flat
    ground or spot grades: routes.story_place.ground_of's; the story places need it too), so a model of some upper
    floors, or of a basement alone, is never taken for the whole building; nor where spot grades don't stand all round
    the building (_spots_round: a spot outside every wall, but where it stands over a lower roof; GOD-245), since spots on one side only
    may miss a walkout's or an undercroft's low ground on another; nor where a way to another floor may be
    anywhere (`ways_unread`, the routes' own _stair_points: the stairs not read, "no stairs" beside two or more
    levels, or a ramp, alternating tread device or ship's ladder not said none: 1023.8 names stairways and ramps)."""
    out = {"measures": {}, "not_measured": {}, "more": {}}

    def none(reason, facts=BUILDING_FACTS):
        for f in facts:
            out["not_measured"].setdefault(f, reason)
        return out

    if problems:                                         # a room or space not placed on a level may be a story's
        return none(Stop("place_description", reasons="; ".join(problems)).reason)
    if not stories:
        return none(Stop("place_no_rooms").reason)
    floors, why = _floors(description, reader, stories)
    if why:
        return none(why)
    listed, why = _every_level(description, reader, stories, floors)
    if why:
        return none(why)
    elevation, names, not_stories = listed
    for lid, (f_lo, f_hi) in list(floors.items()):       # the level's own floor too (an enclosed space on it)
        f_lo, f_hi = min(f_lo, elevation[lid]), max(f_hi, elevation[lid])
        if f_hi - f_lo > SPREAD:
            return none(Stop("place_story_spread", name=stories[lid].name, spread=f"{(f_hi - f_lo) / FT:g} ft").reason)
        floors[lid] = (f_lo, f_hi)
    maybe = {lid: z for lid, z in elevation.items() if lid not in not_stories}     # each may be a story
    low, high = min(maybe.values()), max(maybe.values())
    lows, why = _ground_ends(ground, description, reader)
    if why:
        return none(why)
    if not lows or not isinstance(ground, dict) or not ({"flat", "spots"} & set(ground)):   # no finished ground
        return none(ground.get("none") if isinstance(ground, dict) and isinstance(ground.get("none"), str)
                    else Stop("no_ground").reason)
    if "flat" not in ground:                             # spot grades: their lowest and highest are the ground's
        why = _spots_round(ground, stories, floors)      # only where they stand all round the building (GOD-245); on
        if why:                                          # one side only, the low ground on another (a walkout, an
            return none(why)                             # undercroft) may be missed
    block = description.get("building") if isinstance(description.get("building"), dict) else {}
    told = block.get("stories_above_grade_plane")
    if (told is not None and not _number(told)) or \
            (isinstance(stated, tuple) and len(stated) == 2 and STORIES_UNREAD in str(stated[1])):
        return none(Stop("levels_stories_unread").reason)     # a count that can't be read may be any count
    if ways_unread:                                      # a stair, ramp or ladder that may go anywhere
        return none(Stop("levels_stairs_not_read").reason)
    if lows and low > lows[0] + 6 * FT + SAME:          # an undercroft with no level may be under it
        return none(Stop("place_under_lowest", gap=f"{(low - lows[0]) / FT:g} ft").reason)
    if lows and high < lows[1] - 6 * FT - SAME:          # a basement drawn alone: stories with no level above it
        return none(Stop("levels_under_ground", gap=f"{(lows[1] - high) / FT:g} ft").reason)
    if lows and low < lows[1] - 6 * FT - SAME:           # the lowest level a basement: the story count stated above
        # grade plane can't be held against every level, and its door out may be an areaway's
        return none(Stop("levels_lowest_under_ground", gap=f"{(lows[1] - low) / FT:g} ft").reason)
    count = len(maybe)
    if isinstance(stated, tuple) and len(stated) == 2 and isinstance(stated[0], (int, float)) and stated[0] > count:
        return none(Stop("levels_fewer_than_stated", count=count, said=str(stated[1]).format(n=_count(stated[0]))).reason)
    feet, tops, why = _stair_ends(description, reader)
    if why:
        return none(why)
    order = sorted(maybe, key=lambda lid: (maybe[lid], names[lid]))
    if any(z < low - SAME for z in feet):
        return none(Stop("levels_stair_below", lowest=names[order[0]]).reason)
    if any(z > high + SAME for z in tops):               # a floor up there with no level: its doors out not read
        return none(Stop("levels_stair_above", highest=names[order[-1]]).reason)
    marked = sorted(names[lid] for lid in not_stories)
    set_aside = SET_ASIDE.format(names=" and ".join(marked), them="it" if len(marked) == 1 else "them") if marked else ""
    shown = {"levels": [names[lid] for lid in order], "level_ids": list(order),
             "level_elevations_ft": [round(maybe[lid] / FT, 6) for lid in order],
             # each level's lowest and highest floor (its rooms', its own height among them)
             "level_floors_ft": [[round(f / FT, 6) for f in floors.get(lid, (maybe[lid], maybe[lid]))] for lid in order],
             "levels_reading": BUILDING_READING}
    if not_stories:
        shown["levels_not_stories"] = marked
        shown["levels_not_stories_said"] = NOT_A_STORY_WORDS
    out["more"] = shown
    out["measures"][ABOVE_LOWEST] = count - 1
    shown["count_words"] = COUNT_WORDS.format(
        levels=", ".join(f"{names[lid]} at {maybe[lid] / FT:g} ft" for lid in order), set_aside=set_aside, n=count,
        stories="story" if count == 1 else "stories",
        above="no story is above another" if count == 1 else
        f"no story is more than {count - 1} {'story' if count == 2 else 'stories'} above another")
    why, doors = _nothing_below(description, reader, floors, elevation, names, maybe, low)
    at_ground = [names[lid] for lid in order if maybe[lid] > low + SAME and lows and maybe[lid] <= lows[1] + 6 * FT + SAME]
    if not why and at_ground:                            # an upper floor near the ground (a hillside): it may open onto
        why = Stop("levels_upper_at_ground", name=at_ground[0]).reason      # it, a level of exit discharge too
    if why:
        none(why, (NONE_BELOW,))
    else:
        out["measures"][NONE_BELOW] = True
        lowest = [lid for lid in order if maybe[lid] <= low + SAME]
        shown["lowest_story"] = " and ".join(names[lid] for lid in lowest)
        shown["doors_to_outside"] = doors
        shown["below_words"] = BELOW_WORDS.format(lowest=shown["lowest_story"], doors=", ".join(doors),
                                                  set_aside=set_aside)
    if count == 1 or count == 2 and out["measures"].get(NONE_BELOW) is True:
        out["measures"][NO_INTERMEDIATE] = True
        shown["intermediate_words"] = INTERMEDIATE_WORDS[count]
    else:
        none(why if count == 2 else Stop("levels_intermediate", n=count).reason, (NO_INTERMEDIATE,))
    return out


def _count(n) -> str:
    """A count in words a person reads ("3"), never a crash on a number too big for a float."""
    return str(n) if isinstance(n, int) else f"{n:g}"


def _nothing_below(description, reader, floors, elevation, names, maybe, low) -> tuple:
    """(None, the names of the doors to the outside) where nothing lies below the lowest level and every door to the
    outside is on it at its floor (building's words), else (why not, None)."""
    lowest = {lid for lid, z in maybe.items() if z <= low + SAME}
    if not lowest & set(floors):                         # a level with nothing drawn below the rooms: may be a story
        return Stop("levels_lowest_no_rooms", name=" and ".join(sorted(names[lid] for lid in lowest))).reason, None
    for lid, (f_lo, _) in floors.items():
        if f_lo < low - SAME:                            # a room's floor below the lowest level (a sunken room too)
            return Stop("levels_room_below", name=names[lid]).reason, None
    rooms = {r["id"]: r for r in description.get("rooms") or [] if isinstance(r, dict) and isinstance(r.get("id"), str)}
    known = set(rooms) | {u["id"] for u in description.get("unknown_spaces") or []
                          if isinstance(u, dict) and isinstance(u.get("id"), str)}
    doors = description.get("doors")
    if not isinstance(doors, list):
        return Stop("levels_doors_not_read").reason, None
    out = []
    for d in doors:
        name = d.get("name") if isinstance(d, dict) and isinstance(d.get("name"), str) else None
        name = name or (d.get("id") if isinstance(d, dict) and isinstance(d.get("id"), str) else None) or "?"
        sides = d.get("sides") if isinstance(d, dict) else None
        if not isinstance(d, dict) or d.get("level") not in elevation or not isinstance(sides, list) or \
                len(sides) != 2 or not all(isinstance(x, str) and (x == OUTSIDE or x in known) for x in sides):
            return Stop("levels_door_not_read", name=name).reason, None   # a side that is neither outside nor a room
        if OUTSIDE not in sides and d.get("exit_kind") not in OUT_EXITS:
            continue
        if d["level"] not in lowest:                     # a door out on another story: another level of exit discharge?
            return Stop("levels_door_outside_above", name=name, level=names[d["level"]]).reason, None
        try:
            bottom = reader.length(d.get("sill_elevation"), "the door's bottom")
        except InteriorStop:
            bottom = None
        if bottom is None or abs(bottom - low) > SAME:   # its bottom between two floors (a split entry), or not read
            return Stop("levels_door_raised", name=name).reason, None
        inside = next((x for x in sides if x != OUTSIDE), None)
        room = rooms.get(inside)
        try:
            z = reader.length(room.get("floor_elevation"), "its floor's elevation") if room else None
        except InteriorStop:
            z = None
        if z is None or abs(z - low) > SAME:             # from a raised or sunken room, or not known
            return Stop("levels_door_room_raised", name=name).reason, None
        out.append(name)
    for p in description.get("passages") or []:
        if isinstance(p, dict) and isinstance(p.get("rooms"), list) and OUTSIDE in p["rooms"]:
            return Stop("levels_passage_outside").reason, None
    if not out:
        return Stop("levels_no_door_outside").reason, None
    return None, out


def _ground_ends(ground, description, reader) -> tuple:
    """((the lowest, the highest finished ground stated, in inches) or (), None), or ((), why) where it can't be read:
    the flat ground, the spot grades, and the ground stated at an opening or an area well's floor."""
    ground = ground if isinstance(ground, dict) else {}
    zs = []
    if "flat" in ground and not _number(ground.get("flat")):
        return (), Stop("no_ground").reason
    if _number(ground.get("flat")):
        zs.append(ground["flat"] * FT)
    elif "spots" in ground:
        spots = ground.get("spots") or []
        if not isinstance(spots, (list, tuple)) or not all(isinstance(p, (list, tuple)) and len(p) == 3 and all(_number(v) for v in p) for p in spots):
            return (), Stop("ground_spots_not_read").reason
        zs += [p[2] * FT for p in spots]
    stated = _stated_ground(description, reader)
    if stated is None:
        return (), Stop("ground_openings_not_read").reason
    zs += stated
    return ((min(zs), max(zs)) if zs else ()), None


def _stair_ends(description, reader) -> tuple:
    """(every flight's foot, every flight's top nosing, in inches) of the description's stairs, or ([], [], why) where
    they aren't read: the list left out or not a list (the format's "not read", never none), or a flight whose foot or
    nosings can't be read. An empty list is none."""
    stairs = description.get("stairs")
    if not isinstance(stairs, list):
        return [], [], Stop("levels_stairs_not_read").reason
    feet, tops = [], []
    for n, st in enumerate(stairs, 1):
        try:
            foot = reader.length(st.get("bottom_elevation"), "the flight's foot")
            zs = [reader.length(e[2], "a nosing") for nosing in st.get("nosings") or [] for e in nosing]
            if not zs:
                raise KeyError
            feet.append(min([foot] + zs))                # a nosing below its foot reaches down that far too
            tops.append(max(zs))
        except (InteriorStop, TypeError, IndexError, AttributeError, KeyError):
            return [], [], Stop("levels_stair_not_read", n=n).reason
    return feet, tops, None


def _every_level(description, reader, stories, floors) -> tuple:
    """Every level of the model (`all_levels`), read: ({id: elevation in inches}, {id: name}, {ids the architect
    states are no story}), or why not: the list not given (a level with nothing drawn on it may be a story), a level
    not read, a story's level not in it, a not-a-story mark not read or disagreeing with rooms (or an enclosed space
    with no room) on its level, or the stories' levels and the list giving one level two heights. `floors`: _floors'."""
    every = description.get("all_levels")               # every level of the model, one with nothing on it too
    if not isinstance(every, list):
        return None, Stop("place_levels_not_all").reason
    elevation, names, not_stories = {}, {}, set()
    for item in every:
        try:
            if not isinstance(item.get("id"), str) or item["id"] in elevation:
                raise KeyError
            elevation[item["id"]] = reader.length(item.get("elevation"), "its elevation")
            names[item["id"]] = item["name"] if isinstance(item.get("name"), str) else item["id"]
        except (InteriorStop, KeyError, TypeError, AttributeError):
            name = item.get("name") if isinstance(item, dict) and isinstance(item.get("name"), str) else "?"
            return None, Stop("place_level_not_read", name=name).reason
        said = item.get(NOT_A_STORY)                     # the architect's "not a story" (a datum, a roof level)
        if said is not None and said is not False:       # (left out, None or false: not said, tried both ways)
            if said is not True:
                return None, Stop("place_not_a_story_not_read", name=names[item["id"]], got=repr(said)).reason
            not_stories.add(item["id"])
    if any(lid not in elevation for lid in stories):
        return None, Stop("place_levels_not_all").reason
    for lid in sorted(not_stories):                      # said not a story, yet rooms or a space with no room on it
        if lid in floors or any(isinstance(u, dict) and u.get("level") == lid
                                for u in description.get("unknown_spaces") or []):
            return None, Stop("place_not_a_story_has_rooms", name=names[lid]).reason
    for item in description.get("levels") if isinstance(description.get("levels"), list) else []:
        lid = item.get("id") if isinstance(item, dict) else None
        if isinstance(lid, str) and lid in elevation:    # the stories' levels and every level must agree on a height
            try:
                z = reader.length(item.get("elevation"), "its elevation")
            except (InteriorStop, TypeError, AttributeError):
                return None, Stop("place_level_not_read", name=names[lid]).reason
            if abs(z - elevation[lid]) > SAME:
                return None, Stop("place_levels_disagree", name=names[lid]).reason
    return (elevation, names, not_stories), None


def _maybe_mezzanine(story, below) -> bool:
    """Whether a level with rooms may be a mezzanine of the story below (BCNYS 505.2: "considered a portion of the
    story below"; 505.2.1: at most 1/3, or 2/3 in some buildings, of the room or space it is in): its rooms' floor
    area at most 2/3 of the story below's (its outline, the larger reading), or either not known (a room not read, no
    outline). Its own outline is no guide: a mezzanine stands within the story's exterior walls."""
    rooms = list(story.rooms.values())
    if not rooms or any(r is None for r in rooms) or below.outer is None:
        return True
    return unary_union([r.outline for r in rooms]).area <= below.outer.area * 2 / 3 + 1


def _readings(stack, plane):
    """(index, facts or UNPLACED) for each story of `stack` [((lowest, highest floor), id)] in every reading the
    ground allows: below the top, the lowest b stories basements; the top story either way its own floor allows."""
    hi, low_point = plane["high"], plane["point"]
    n = len(stack)
    above = []
    for i, ((f_lo, f_hi), _) in enumerate(stack):
        nxt = stack[i + 1][0] if i + 1 < n else None
        above.append(_certainly_above(f_lo, nxt, hi, low_point))
    under = n - 1                                        # the stories below the top: monotone upward
    b_least = 0                                          # a basement is never proven (review rounds 3 to 6)
    b_most = next((i for i in range(under) if above[i]), under)
    tops = [True] if above[-1] else [True, False]
    for b in range(b_least, max(b_least, b_most) + 1):
        for top in tops:
            vec = [i >= b for i in range(under)] + [top]
            for i, facts in enumerate(_facts_of(vec)):
                yield i, facts


def _facts_of(vec: list) -> list:
    """Each story's facts from which stories are above grade plane (True), bottom first; UNPLACED for a story under
    the grade plane above one that is above it."""
    out = []
    for i, up in enumerate(vec):
        if up:
            k = sum(vec[:i + 1])
            nth = {1: "first", 2: "second", 3: "third"}.get(k, f"{k}th")
            out.append({FIRST: k == 1, SECOND: k == 2, FOURTH: k >= 4, "said": f"the {nth} story above grade plane"})
        elif any(vec[:i]):
            out.append(UNPLACED)
        else:
            first_up = next((k for k in range(i, len(vec)) if vec[k]), len(vec))
            k = first_up - i
            nth = {1: "first", 2: "second", 3: "third"}.get(k, f"{k}th")
            out.append({FIRST: k == 1, SECOND: False, FOURTH: False, "said": f"the {nth} story below grade plane"})
    return out


def _certainly_above(f_lo, nxt, g_hi, ground_low) -> bool:
    """Above grade plane at every grade plane the ground allows (each "more than" with SAME to spare)."""
    if f_lo > g_hi + SAME:                                   # its floor entirely above grade plane
        return True
    if nxt is None:                                          # the floor next above: none drawn (a roof isn't one)
        return False
    if nxt[0] > g_hi + 6 * FT + SAME:                        # item 1
        return True
    return ground_low is not None and nxt[0] > ground_low + 12 * FT + SAME      # item 2: a known point of ground


def _stated_ground(description, reader) -> list | None:
    """Every finished ground level the description states at an opening (`ground_outside`: one value or a list) and
    every area well's floor, in inches; None where one is given but can't be read."""
    out = []
    openings = (description or {}).get("openings") if isinstance(description, dict) else None
    if openings is not None and not isinstance(openings, list):
        return None                                      # openings that aren't a list: their ground isn't read
    for o in openings or []:
        if not isinstance(o, dict):
            return None                                  # an opening that isn't one: its ground isn't read
        given = o.get("ground_outside")
        well = o.get("area_well")
        try:
            for v in (given if isinstance(given, list) else [] if given is None else [given]):
                out.append(reader.length(v, "the ground outside an opening"))
            if well is not None and not (isinstance(well, dict) and well.get("floor_elevation") is not None):
                return None                              # a well whose floor can't be read: the lowest ground isn't
            if well is not None:
                out.append(reader.length(well["floor_elevation"], "an area well's floor"))
        except InteriorStop:
            return None
    return out


def _floors(description, reader, stories) -> tuple:
    """{level id: (lowest, highest finished floor of its rooms)} for every level with rooms, or why not."""
    floors = {}
    for item in description.get("rooms") or []:
        if not isinstance(item, dict) or item.get("level") not in stories:
            continue
        try:
            z = reader.length(item.get("floor_elevation"), "its floor's elevation")
        except InteriorStop as s:
            name = item.get("name") if isinstance(item.get("name"), str) else "?"
            return None, Stop("place_floor_not_read", name=name, reason=s.reason).reason
        lo, hi = floors.get(item["level"], (z, z))
        floors[item["level"]] = (min(lo, z), max(hi, z))
    if not floors:
        return None, Stop("place_no_rooms").reason
    return floors, None


def _spots_round(ground, stories, floors) -> str | None:
    """None where the spot grades stand all round the building, else why not: every spot read, at least one story with
    rooms and every such story outlined, the stories' outlines one footprint (two buildings, or two wings joined only
    by an open breezeway, are refused), and every wall of every story with its spots (_bare_walls: a spot near each
    end, but where an upper wall stands over a lower story or on its wall's line; the story places' grade plane,
    _plane, holds the same rule). `floors`: each story's (lowest, highest) floor, by level id."""
    spots = [p for p in ground.get("spots") or []
             if isinstance(p, (list, tuple)) and len(p) == 3 and all(_number(v) for v in p)]
    if not spots or len(spots) != len(ground.get("spots") or []):
        return Stop("ground_spots_not_read").reason
    built = {lid: s for lid, s in stories.items() if s.rooms}
    if not built:
        return Stop("ground_no_outline", missing="no story's rooms are read").reason
    if any(s.outer is None for s in built.values()):
        return _no_outline(built)
    outlines = {lid: s.outer.buffer(0) for lid, s in built.items()}
    footprint = unary_union(list(outlines.values()))
    parts = list(getattr(footprint, "geoms", [footprint]))
    if len(parts) != 1:
        return Stop("ground_buildings_apart", count=len(parts)).reason
    at = [Point(x * FT, y * FT) for x, y, _ in spots]          # the outlines in inches, the spots in feet
    low = {lid: (floors.get(lid) or (0.0, 0.0))[0] for lid in outlines}
    bare, _ = _bare_walls(at, outlines, low)
    if not bare:
        return None
    count, walls = _bare_words(bare, built)
    return Stop("levels_ground_bare", count=count, walls=walls).reason


def _no_outline(stories) -> str:
    """The ground's reason where a story's outline isn't read: each such story by name, with why in the host's or
    the reader's own words (Story.outline_why: Revit's outline in separate pieces, two outlines given, a ring that
    touches itself), so the architect knows what to fix (GOD-266)."""
    by_why = {}                                          # the stories with one cause said together, in order
    for lid, s in stories.items():
        if s.outer is None:
            by_why.setdefault(s.outline_why or "no outline is given for it", []).append(s.name or lid)
    def others(names):                                   # "Level 3", "Level 3 and Level 4", "A, B and C"
        return names[0] if len(names) == 1 else f"{', '.join(names[:-1])} and {names[-1]}"
    # each cause said once, for its first story (its words may say "it": never after a plural subject, round 3)
    # each cause a sentence of its own, never joined by "; ": the pane says a reason's repeated "; "-parts once each
    # (ResultText.Once), and a reason split there would read as pieces (live session 17)
    missing = [f"{names[0]}'s outline isn't read: {why}" + (f". The same goes for {others(names[1:])}"
                                                              if len(names) > 1 else "")
               for why, names in by_why.items()]
    return Stop("ground_no_outline", missing=". Also, ".join(missing)).reason


def _bare_walls(at, outlines, low) -> tuple:
    """(the walls that lack the spots they need, each (level id, the wall or the stretch of it the rule holds, its
    ends with no spot, the whole wall's length), the spots that serve some wall): the one rule both readings of spot
    grades hold (the story places' grade plane, _plane, and the building's level facts, _spots_round; GOD-258).
    Every wall of every story (`outlines`, by level id, inches; `_walls`: a curved wall's short pieces in runs) needs
    a spot (`at`, Points in inches) within SPOT_REACH of each of its ends, outside that story and every story below
    it: a spot at an outside corner serves both walls meeting there, and one spot along a long wall leaves its far
    end's ground unknown (GOD-245, GOD-251). An upper story's wall needs none where it stands over a lower story's
    floor area or on its wall's line (a setback, a garage wing, an upper wall flush with the one below): it stands on
    no ground there, and the lower story's wall holds the ground below it (GOD-258). A wall beyond every lower story (a
    cantilever's edge) needs its own, and a lowest story's wall under an upper story's overhang keeps its own (ground
    dug out under a cantilever, a walkout patio, may be lower than at the cantilever's edge: GOD-245 round 2).
    `low`: each story's lowest floor, by level id, which says which stories are below which; None where the floors
    aren't known: then every story is held alone, every wall of it needing its own spots (the stricter reading). An
    outline with no wall at all (every side shorter than WALL_LEAST, run together) counts as one bare wall (its
    wall None); an outline in parts (a MultiPolygon) is held part by part, so no part is ever left out (GOD-266)."""
    bare, used = [], set()
    for lid, outline in outlines.items():
        if low is None:
            under, below = [], [outline]
        else:
            under = [o for other, o in outlines.items() if low[other] < low[lid] - SAME]
            below = [o for other, o in outlines.items() if low[other] <= low[lid] + SAME]
        # a lower story's floor area, its walls' line too: an upper wall over its roof stands on no ground, one on its
        # wall's line has that wall's ground, which that wall holds itself
        roof = unary_union(under).buffer(SAME) if under else None
        # a spot inside this story or one below it is under the building, never the ground beside this wall (GOD-245
        # round 4: a spot under a lower story's floor stood in for an upper story's corner); one under a higher
        # story's overhang is the ground beside a lower wall
        inside = unary_union(below).buffer(-SAME)
        # each part of an outline in parts its own (GOD-266): a part with no wall of WALL_LEAST is one bare wall,
        # never left out because another part has walls
        walls = []                                       # (an empty outline: one part, with no wall: bare)
        for part in [p for p in getattr(outline, "geoms", [outline]) if not p.is_empty] or [outline]:
            got = _walls(part)
            if not got:
                bare.append((lid, None, [], 0.0))
            walls += got
        for wall in walls:
            left = wall.difference(roof) if roof is not None else wall
            for w in [g for g in getattr(left, "geoms", [left]) if not g.is_empty and g.length >= WALL_LEAST]:
                ends = [[i for i, p in enumerate(at) if Point(end).distance(p) <= SPOT_REACH and not inside.contains(p)]
                        for end in (w.coords[0], w.coords[-1])]
                if not all(ends):
                    bare.append((lid, w, [end for end, e in zip((w.coords[0], w.coords[-1]), ends) if not e],
                                 wall.length))
                used.update(i for e in ends for i in e)
    return bare, used


COMPASS = ("east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east")
MOST_NAMED = 4               # bare walls named in a reason; the rest counted


def _toward(dx, dy) -> str:
    """The compass word for a direction in plan: north the model's +y (the plan's top, Revit's project north)."""
    return COMPASS[round(math.degrees(math.atan2(dy, dx)) / 45) % 8]


CURVE_PIECE = 36.0          # in: a wall this short may be one piece of a curve Revit drew in short straight pieces
CURVE_TURN = 30.0           # degrees: pieces meeting at a turn less than this may be one curve; a corner turns more
CURVE_LEAST = 10.0          # degrees: a curve turns at least this much in all (a straight wall drawn wobbling doesn't)


def _bare_words(bare, stories) -> tuple:
    """(how many walls lack their spots, which), as the architect finds them in plan: each straight wall by its
    story, the way it faces (out from that story), its length (and the stretch of it past the story below, where only
    that needs spots) and the ends with no spot within 2 ft; each curved wall (_curves: found on the story's whole
    outline, however many of its pieces have spots) once, with how much of it lacks spots and how often a spot is
    needed along it (GOD-258: the reason says what to add). Up to MOST_NAMED walls, then how many more."""
    said, along = [], {}
    curves = {lid: _curves(stories[lid].outer) for lid in {b[0] for b in bare if b[1] is not None}}
    for lid, wall, ends, whole in bare:
        name = stories[lid].name if stories[lid].name else lid
        if wall is None:
            said.append(f"{name}'s walls (each shorter than 1 ft)")
            continue
        curve = next((k for k, c in enumerate(curves[lid]) if c.buffer(SAME).contains(wall)), None)
        if curve is not None:
            along[(lid, curve)] = along.get((lid, curve), 0.0) + wall.length
            continue
        said.append(f"{name}'s {_facing(wall, stories[lid].outer)} wall ({_length(wall.length, whole)}) at its "
                    f"{' and '.join(sorted({_toward(x - wall.centroid.x, y - wall.centroid.y) for x, y in ends}))} "
                    f"end{'s' if len(ends) == 2 else ''}")
    for (lid, k), length in along.items():
        name = stories[lid].name if stories[lid].name else lid
        said.append(f"{name}'s {_facing(curves[lid][k], stories[lid].outer)} curved wall (one every 3 ft "
                    f"along {max(1, round(length / FT)):g} ft of it from each end and 1 ft out)")
    more = len(said) - MOST_NAMED
    # joined by ", ", never "; ": the pane says a reason's repeated "; "-parts once each (ResultText.Once), and a
    # list split there would read as one-wall reasons (live session 17)
    return len(said), ", ".join(said[:MOST_NAMED]) + (f", and {more} more" if more > 0 else "")


def _turn(a, b, c) -> float:
    """The turn in degrees, either way, from a to b on to c."""
    t = abs(math.degrees(math.atan2(c[1] - b[1], c[0] - b[0]) - math.atan2(b[1] - a[1], b[0] - a[0]))) % 360
    return min(t, 360 - t)


def _curves(outline) -> list:
    """An outline's curved walls, each a line: its runs of walls (_walls) each under CURVE_PIECE, one after another
    on a ring, every joint within and between them turning less than CURVE_TURN, at least 3 segments and turning
    CURVE_LEAST or more in all. Found on the whole outline, so spots along a curve never split it into walls of its
    own, and a jog or a return wall beside it (a corner's turn) ends the curve, never undoes it."""
    whole = outline.buffer(0)
    out = []
    for poly in getattr(whole, "geoms", [whole]):
        walls = _walls(poly)
        for ring in [poly.exterior, *poly.interiors]:
            mine = [w for w in walls if ring.distance(w.interpolate(0.5, normalized=True)) < SAME]
            def gentle(w):
                pts = list(w.coords)
                return w.length < CURVE_PIECE and all(_turn(a, b, c) < CURVE_TURN for a, b, c in zip(pts, pts[1:], pts[2:]))

            def joins(u, w):
                return math.dist(u.coords[-1], w.coords[0]) < SAME and _turn(u.coords[-2], w.coords[0], w.coords[1]) < CURVE_TURN

            chains, chain = [], []
            for w in mine:
                if gentle(w) and chain and joins(chain[-1], w):
                    chain.append(w)
                else:
                    if chain:
                        chains.append(chain)
                    chain = [w] if gentle(w) else []
            if chain:
                chains.append(chain)
            # a chain over the ring's start (a ring with no long side may start mid-curve): its two ends one curve
            if len(chains) > 1 and chains[0][0] is mine[0] and chains[-1][-1] is mine[-1] and joins(mine[-1], mine[0]):
                chains[0] = chains.pop() + chains[0]
            for c in chains:
                line = linemerge(unary_union(c)) if len(c) > 1 else c[0]
                if line.geom_type != "LineString":
                    continue
                pts = list(line.coords)
                turns = [_turn(a, b, c3) for a, b, c3 in zip(pts, pts[1:], pts[2:])]
                if len(pts) >= 4 and sum(turns) >= CURVE_LEAST and not any(o.equals(line) for o in out):
                    out.append(line)
    return out


def _facing(wall, outer) -> str:
    """The way a wall faces, out of its story's outline (a courtyard's wall into the courtyard): square to the piece
    of it at its middle (a closed curve's ends meet), a point 1/8 in either side of that piece's own middle saying
    which side is the building's (never 1 ft, which crosses a narrow notch; never at a joint, which may lie on the
    building's edge both ways)."""
    mid = wall.interpolate(0.5, normalized=True)
    pts = list(wall.coords)
    (ax, ay), (bx, by) = min(zip(pts, pts[1:]), key=lambda ab: LineString(ab).distance(mid))
    cx, cy = (ax + bx) / 2, (ay + by) / 2
    nx, ny = ay - by, bx - ax
    size = math.hypot(nx, ny) or 1.0
    outer = outer.buffer(0)
    if outer.contains(Point(cx + nx / size * 2 * SAME, cy + ny / size * 2 * SAME)):
        nx, ny = -nx, -ny
    court = any(r.distance(mid) < SAME for o in getattr(outer, "geoms", [outer]) for r in o.interiors)
    return f"{_toward(nx, ny)}-facing" + (" courtyard" if court else "")


def _length(piece, whole) -> str:
    """A wall's length as the reason says it, in feet to 0.1 ft: the stretch past the story below where the rule
    holds only that (and the two figures differ as said)."""
    ft = lambda v: f"{round(v / FT, 1):g} ft"
    return ft(piece) if ft(piece) == ft(whole) else f"{ft(piece)} of its {ft(whole)}, past the story below"


def _walls(outline) -> list:
    """An outline's walls (its outer ring and a courtyard's): each straight side WALL_LEAST or longer (sides in line one
    wall: simplify(0)), and each run of shorter sides one after another (a curved wall's pieces, as Revit tessellates
    it) cut into walls of WALL_LEAST or more, so no stretch of wall is left out for being drawn in short pieces. A
    short side alone (a jog under WALL_LEAST) needs no spot of its own, as before. An outline in parts (a
    MultiPolygon: two wings joined only by the floor above, GOD-266) gives every part's walls, none left out."""
    whole = outline.simplify(0)
    out = []
    for ring in [r for part in getattr(whole, "geoms", [whole]) if not part.is_empty
                 for r in [part.exterior, *part.interiors]]:
        pts = list(ring.coords)[:-1]
        # started at a long side, so a run of short ones is never cut where the ring happens to begin (round 3)
        first = next((i for i, (a, b) in enumerate(zip(pts, pts[1:] + pts[:1])) if math.dist(a, b) >= WALL_LEAST), 0)
        pts = pts[first:] + pts[:first]
        run, cut = [], False                            # the run being gathered; whether it has given a wall yet
        for a, b in zip(pts, pts[1:] + pts[:1]):
            if math.dist(a, b) >= WALL_LEAST:
                if len(run) > 1 and cut:                # a run's last short bit: with the run's wall before it
                    out[-1] = LineString([*out[-1].coords, *run[1:]])
                run, cut = [], False
                out.append(LineString([a, b]))
                continue
            run = run or [a]
            run.append(b)
            if LineString(run).length >= WALL_LEAST:
                out.append(LineString(run))
                run, cut = [run[-1]], True
        if len(run) > 1 and cut:
            out[-1] = LineString([*out[-1].coords, *run[1:]])
    return out


def _plane(ground, stories, description=None, reader=None) -> tuple:
    """The grade plane's top end in inches and what else the ground gives: {high, point (a known point of finished
    ground for item 2: the flat ground's elevation, never a spot), reading}, or why not. Finished ground the
    description states at an opening (`ground_outside`) or an area well's floor above the stated ground contradicts it
    (nothing placed); lower ground anywhere never matters, since a basement is never proven."""
    ground = ground or {"none": Stop("no_ground").reason}
    if "none" in ground:
        return None, ground["none"]
    if "flat" in ground:
        z = ground["flat"] * FT
        given = _stated_ground(description, reader)
        if given is None:
            return None, Stop("ground_openings_not_read").reason
        if any(g > z + SAME for g in given):
            return None, Stop("ground_disagrees", flat=f"{ground['flat']:g} ft", high=f"{max(given) / FT:g} ft").reason
        # the grade plane at most the flat ground (an areaway, a well, a walk-out door may be lower: never a basement
        # proven); the flat ground itself a known point of finished ground (item 2)
        return {"high": z, "point": z, "lowest": min([z] + given)}, None     # lower ground stated at an opening too
    spots = [p for p in ground.get("spots") or []
             if isinstance(p, (list, tuple)) and len(p) == 3 and all(_number(v) for v in p)]
    if not spots or len(spots) != len(ground.get("spots") or []):
        return None, Stop("ground_spots_not_read").reason
    if any(s.outer is None for s in stories.values() if s.rooms):
        return None, _no_outline({lid: s for lid, s in stories.items() if s.rooms})
    # the outlines are read in inches (the interior reader), the spots are in feet: both in inches here
    outlines = [s.outer.buffer(0) for s in stories.values() if s.rooms]
    footprint = unary_union(outlines)
    parts = list(getattr(footprint, "geoms", [footprint]))
    if len(parts) != 1:
        return None, Stop("ground_buildings_apart", count=len(parts)).reason
    at = [(Point(x * FT, y * FT), z * FT) for x, y, z in spots]
    # every story's walls (a courtyard's too), each with a spot near each end outside it, but an upper wall's stretches
    # over a lower story or on its wall's line (the one rule _spots_round holds too: _bare_walls, GOD-258)
    built = {lid: s.outer.buffer(0) for lid, s in stories.items() if s.rooms}
    floors = _floors(description, reader, stories)[0] if description is not None and reader is not None else None
    low = {lid: floors[lid][0] for lid in built} if floors and all(lid in floors for lid in built) else None
    bare, used = _bare_walls([p for p, _ in at], built, low)
    if bare or not used:
        count, walls = _bare_words(bare, stories) if bare else (1, "no spot beside any wall")
        return None, Stop("ground_wall_bare", count=count, walls=walls).reason
    # every spot outside the building counts toward the top end: under the reading, ground between a wall's spot and
    # a higher one farther out may rise toward it
    high = max(z for _, z in at)                         # every spot, under the building too: only ever higher
    stated = _stated_ground(description, reader)         # finished ground stated at an opening: above every spot,
    if stated is None:                                   # the spots don't bound the grade plane (nothing placed)
        return None, Stop("ground_openings_not_read").reason
    if any(g > high + SAME for g in stated):
        return None, Stop("ground_disagrees_spots", high=f"{high / FT:g} ft", stated=f"{max(stated) / FT:g} ft").reason
    # item 2's "finished ground level at any point": never a spot (it may stand in an areaway or a window well,
    # whose floor as "ground" is an open question: docs/questions_for_architects.md 4.6), only flat ground
    # the lowest ground beside the building: every spot outside some story's outline (the ground floor's walls under
    # an overhang included); one under every story is under the building, not beside it
    beside = [z for p, z in at if not all(o.buffer(-SAME).contains(p) for o in outlines)] or [z for _, z in at]
    return {"high": high, "point": None, "lowest": min(beside + stated),
            "reading": SPOTS_READING.format(high=f"{high / FT:g} ft")}, None
