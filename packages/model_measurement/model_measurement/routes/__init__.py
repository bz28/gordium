"""Measuring a story's escape routes from an interior description (docs/decisions/2026-11-20_route_measurement.md):
the `story`, `space`, `corridor` and `means_of_egress_door` parts the commercial egress rules read (rule_format/parts.yaml), handed over the
way interior/ hands its parts.

    measure(description) -> {"format", "units", "parts": {"story": [...], "space": [...], "corridor": [...],
                                                         "means_of_egress_door": [...]},
                             "problems": [...], "building": {"measures", "not_measured", "more"}}

`building` is the building's own level facts from every level of the model (story_place.building: the most stories
any story can stand above another, nothing below the level of exit discharge, no intermediate level), which the
Building Code's flags of 1005.6, 1009.2.1 and 1023.8 read as building measures (design_checker/egress.py).

`parts` is what rule_format.parts.rows reads: each part {"id", "name", "within"?, "measures", "not_measured",
"more"}, measures named as parts.yaml names them, in its units (travel in feet, corridor width in inches, the dead
end's least width in feet, areas in square feet). A measure that can't be settled is left out of `measures` and its
reason put in `not_measured` (a rule reading it then needs review): never a default. A measure given as two named
readings (decisions 6 and 8: open questions 3 and 7) is left out too, its readings in `readings`, {measure: [{value,
named: {question: answer}}]}, the shape the checker's readings take (design_checker/check.py readings_of);
rule_format.parts.rows decides such a rule under every combination of them (pass only if all pass, fail only if all
fail, else needs review). `more` holds the
figures behind each measure: the routes drawn, the bounds, the corridors' centre lines; a space taken as part of the
room it serves (decision 1a) names that room (`served_through`: its egress, and so its occupant load, goes through
it, BCNYS 1004.2). `confirm`, {measure: words},
says a measure stands on Gordium's reading (decision 1a, a room that opens only into the room it serves: the story's
travel and common path, and that room's own exit count and common path), for the checker to show beside each row
that reads it; a row that would comply on it needs review until the reading is confirmed (rule_format.parts.rows).
`architect_stated`, {measure: words}, says a figure leaves out rooms the architect marks `not_occupied` (decision 1b:
NFPA's `egress_travel_distance_occupied`, `common_path_of_travel_occupied` and the room-door travel; the IBC's
figures never leave a room out), or a count is the rooms' unit marks (`story_dwelling_units` where the story's rooms
carry Gordium: Unit), shown beside each row that reads it, never holding a pass: the architect's statement.
`rests_on`, {measure: words}, says a figure stands on Gordium's reading and on another requirement being met (the
dwelling units on a story grouped from the drawing, dwelling_units.py: 1016.2.1, a flag in the same answer), shown
beside each row that reads it, never holding a pass.

The pieces (decision 11): floor.py reads each story's floor, zones and rings (decisions 1, 1a, 10); paths.py draws
decision 2's routes; remote.py gives decision 3's travel figure; common_path.py decision 5's; dead_ends.py decision
6's dead ends and corridor widths; straight.py decision 7's remoteness and diagonal; areas.py decision 8's areas;
story_place.py each story's place against the grade plane; outdoor.py the rooms that are outdoors (a porch,
balcony, deck or terrace drawn as a room: read as the outside, never as indoor floor area or a room of the routes);
spaces.py the rooms grouped into spaces (rooms exiting
outside, here); dwelling_units.py the dwelling units on a story (docs/decisions/2026-11-25_story_facts_from_the_model.md).
Here: the story's exit count (distinct `exit_id`s); each space's exit access doors (a door from which a permitted
route reaches an exit without coming back into the room, never one into a closet or toilet: such a door reaches
none) and passages, counted once each; the travel from those doors (`egress_travel_from_room_door`) and within a
sleeping room to them (`egress_travel_in_sleeping_room`, 0 with no sleeping room). A space is every room on the
story not marked `corridor`; a corridor is a room marked so; a room with no `use`, or an enclosed space with no room
drawn in it, may be either (a corridor part marked `maybe`). The architect's own figures (occupant loads, the
corridor's rating and smoke partitions) are marks the description doesn't carry yet: not measured.
"""

import copy
import itertools
import math

from shapely.geometry import LineString, Point
from shapely.errors import ShapelyError
from shapely.ops import unary_union

from model_measurement.interior.openings import IS_DOOR
from model_measurement.interior.read import Reader, name_of, tidy
from model_measurement.interior.rooms import floor_elevation, least_ceiling
from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes import areas, dead_ends, dwelling_units, intervening, spaces, story_place, straight
from model_measurement.routes.common_path import UNREACHED, _TravelOnly, at_point, corridors_of, story_figure
from model_measurement import fire_rating
from model_measurement.routes import discharge_level, outdoor, room_use, stair_rooms, work_area
from model_measurement.routes.doors import door_parts, enclosure_sides
from model_measurement.routes.floor import CLEARANCE, OUTSIDE, READING, SAME, SERVING_USES, USES, function_of, read, \
    region, solid, without_left_out
from model_measurement.routes.paths import FOOT, StoryRoutes, _Leg
from model_measurement.routes.remote import farthest, plan_routes
from model_measurement.routes.serves import room_passed, Serves, door_serves
from model_measurement.routes.stops import Stop, plan_piece_words
from rule_format.parts import UNREAD

MEASURED_FORMAT = "gordium.routes_measured/1"
KINDS = ("story", "space", "corridor", "means_of_egress_door")
SF = FOOT * FOOT
# decision 1b: NFPA 101 measures travel and common path from points "subject to occupancy" (7.6.1(1), A.3.3.47), the
# 2009 IBC from every point within the story (1016.1): each book's figure under its own measure's name
OCCUPIED = {"egress_travel_distance": "egress_travel_distance_occupied",
            "common_path_of_travel": "common_path_of_travel_occupied"}
READ_THROUGH = ("egress_travel_distance", "egress_travel_from_room_door", "common_path_of_travel", *OCCUPIED.values())
ROUTE_MEASURES = ("story_exit_count", "egress_travel_distance", "egress_travel_from_room_door",
                  "egress_travel_in_sleeping_room", "common_path_of_travel", "exit_remoteness_ratio",
                  *OCCUPIED.values())
LEFT_OUT_WORDS = "measured leaving out {n} space{s} marked not occupied by the architect: {names}"
STATED = {"story_occupant_load": "the story's design occupant load", "space_occupant_load": "the space's occupant load",
          "corridor_occupant_load": "the occupant load the corridor serves",
          "corridor_fire_rating_hours": "the corridor walls' fire-resistance rating",
          "corridor_walls_smoke_partitions": "whether the corridor's walls are smoke partitions"}
QUESTIONS = {areas.STORY_AREA_QUESTION: "3", areas.ACCESSORY_AREA_QUESTION: "3", dead_ends.QUESTION: "7",
             dead_ends.GAPS_QUESTION: "13"}
# a corridor's facts the architect states on the corridor's room (docs/interior/interior_description_format.md): the
# model can't show them for certain (a wall type's rating is the architect's statement of its assembly), so each is
# read from its own key, never guessed: {measure: (the room's key, its kind, the host mark that states it)}. A reason
# names the mark (Gordium: <its name>), never the key (an architect reads it: test_plain_words)
CORRIDOR_STATED = {"corridor_fire_rating_hours": ("fire_rating_hours", "hours", "Corridor rating minutes"),
                   "corridor_walls_smoke_partitions": ("walls_smoke_partitions", "yes_no", "Smoke partition walls")}


def _listed(description, key) -> list:
    """A description's list under `key`, or none where it isn't a list (what isn't read is the floor reading's to
    say: never a crash)."""
    got = description.get(key) if isinstance(description, dict) else None
    return got if isinstance(got, list) else []


def measure(description, clearance: float = CLEARANCE, ground: dict | None = None, stated_stories=None,
            facts: dict | None = None) -> dict:
    """`ground`: the ground the architect stated, story_place.ground_of's (None: none stated), for where each story
    sits against the grade plane (story_place.py). `stated_stories`: the most stories the check gives the building
    (a count, or (count, whose words with {n}): design_checker.egress._routes_stories), against which "no stairs"
    isn't taken (_stair_points). `facts`: the building's stated facts (design_checker's code_scope.building_measures:
    its sprinkler systems, the level of exit discharge separated from below...), read where a stair discharges through
    the level of exit discharge (discharge_level.py, BCNYS 1028.2 exceptions 1 and 2); None: none."""
    out = {"format": MEASURED_FORMAT, "units": {"travel": "ft", "corridor_width": "in", "ceiling_height": "in",
                                              "area": "sf"},
           "parts": {k: None for k in KINDS}, "problems": []}
    whole = description                 # the stairs and levels are read from it whole (a deck's stair is a stair)
    description, beyond = outdoor.indoors(whole)        # a porch, balcony, deck or terrace room: the outside
    from model_measurement.interior import enclosed
    floor = read(description, apart=enclosed.alone(whole))   # read on the whole: a porch's id too (review round 4)
    spared = stated_roomless(whole)       # a level stated to hold no room: as stated (a deck alone spares none: a
    for lv, story in floor.stories.items():  # balcony's level may be an upper floor drawn only outside, review round 4)
        if lv in spared:
            story.stops = [w for w in story.stops if w != Stop("story_no_rooms", name=story.name).reason]
            story.roomless_stated = True
    out["problems"] = list(floor.stops)
    # a stated use its function really contradicts (Other beside Commercial kitchen): the stated use is read, the
    # disagreement said, a person's check (room_use.py), never settled in silence
    out["problems"] += [w for w in (room_use.differ(r) for r in _listed(description, "rooms")) if w]
    for levels, why in beyond:                          # what can't be told about one: its story needs review
        if levels is None:                              # a door wholly outdoors: said, and read by no door rule
            out["problems"].append(why)
            continue
        here = [floor.stories[lv] for lv in levels if isinstance(lv, str) and lv in floor.stories][:1]
        for story in here or floor.stories.values():    # on no story read: every story, as the floor's own stops
            story.stops.append(why)
    if not floor.stories:
        out["building"] = story_place.building(description, None, {}, ground, floor.stops)
        if isinstance(description, dict):               # no story read: the rooms aren't, their kinds never "none"
            out["parts"].update(space=[], corridor=[])
            unread_parts(description, floor, out["parts"], whole)
        return out
    # the building's own level facts (the most stories it can have, nothing below its level of exit discharge), read
    # with the outdoor rooms as the outside (a door onto an upper porch or balcony is a door out on an upper story:
    # nothing measured, as story_place.building says), the stairs from the whole description (outdoor.py), and not
    # where a room that may be outdoors can't be told (its door may be one out: never measured on a guess)
    stairs = _stair_points(whole, stated_stories, ground)
    out["building"] = story_place.building(description, Reader(description["units"]), floor.stories, ground,
                                           list(floor.stops) + [why for levels, why in beyond if levels is not None],
                                           _stories_of(description, stated_stories),
                                           ways_unread=any(s is ANYWHERE for s in stairs))
    placed = story_place.places(description, Reader(description["units"]),
                                {lid: s.name for lid, s in floor.stories.items()}, floor.stories, ground,
                                floor.stops)
    items = {r["id"]: r for r in _listed(description, "rooms") if isinstance(r, dict) and isinstance(r.get("id"), str)}
    unknown = [u for u in _listed(description, "unknown_spaces") if isinstance(u, dict)]
    named = {x["id"]: name_of(x) for key in ("rooms", "unknown_spaces", "doors") for x in _listed(description, key)
             if isinstance(x, dict) and isinstance(x.get("id"), str)}      # what a part left out is called
    from model_measurement.interior import enclosed
    apart = enclosed.alone(whole)                      # the areas never said together (review rounds 2 to 4)
    parts = {k: [] for k in KINDS}
    toward, via = {}, set()                         # door id -> the side egress travel goes into, or why not known;
                                                    # the doors whose side is read from a door to outside
    # (a stair's door out derived only from a door the model sends as leading outside, never one onto a room read as
    # outdoors: merge train 2, a skeptic on #357 with #340)
    discharging = _discharging(floor.stories, description, ground, _sent_outside(whole), facts,
                               *(_units_shown(floor.stories, items, stairs, description) if _groups_short(facts)
                                 else (0, False)))
    serves = {}                                     # door id -> whose egress passes through it (serves.py), or why not
    holding = stair_rooms.rooms_holding_stairs(description)   # the rooms a flight stands in (None: not known)
    elevations = _level_elevations(description)
    marked = {lv for lv, st in floor.stories.items()           # the stories with a marked exit door to outside
              if any(d.exit_kind == "exterior_at_discharge" and OUTSIDE in d.sides for d in st.doors.values())}
    if description.get("stairs") == [] and len(_levels_listed(description)) > 1:
        holding = None                                # "no stairs" where there may be another story isn't taken
    if holding is not None and _flight_lands_unroomed(description):
        holding = None                                # where it arrives isn't known: it may stand anywhere there
    arrivals = _arrivals(whole, stairs, floor.stories, stated_stories, floor, ground)
    flights = stair_rooms.flights_by_room(description)   # GOD-19: which flights stand in each room
    for level, story in floor.stories.items():
        uses = {rid: (items.get(rid) or {}).get("use") for rid in story.rooms}
        here = [u for u in unknown if u.get("level") == level]
        access = _story_parts(story, uses, items, here, parts, clearance, description.get("building"), stairs,
                              _links_listed(description), discharging, Reader(description["units"]), apart, named)
        toward.update(_egress_sides(story, access, getattr(discharging, "derived_doors", frozenset()), via,
                                    _untraced(story, discharging)))
        anywhere = any(not st.get("points") for st in stairs)
        reached = holding is None or anywhere or bool(set(story.rooms) & holding)
        got = door_serves(story, access, holding, anywhere, _is_exit, here,
                          _may_discharge(story, _marked_below(level, marked, elevations), reached))
        above, below, ways, beside = arrivals[str(level)]
        for v in got.values():                           # whose occupants may come: the levels, and by what
            if isinstance(v, Serves) and v.other_levels:
                v.above, v.below, v.unplaced, v.beside = list(above), list(below), list(ways), list(beside)
                # one stairway only: one room they arrive in, every way placed, its flights one above another
                v.one_way = not ways and holding is not None and flights is not None and \
                    len(v.other_levels) == 1 and stair_rooms.one_stairway(flights.get(v.other_levels[0]))
        serves.update(got)
        _passed_through(parts, level, story, room_passed(
            story, access, holding, anywhere, _is_exit, here,
            _may_discharge(story, _marked_below(level, marked, elevations), reached)))
    for sp in parts["story"]:                            # where each story sits against the grade plane
        got = placed[sp["id"]]
        sp["measures"].update(got["measures"])
        sp["not_measured"].update(got["not_measured"])
        sp["more"].update(got["more"])
    nowhere = _on_no_story(items, unknown, floor.stories)
    if nowhere:                                          # any story's area may be short by them (GOD-173 round 5)
        for sp in parts["story"]:
            sp["more"][ROOMS_ON_NO_STORY] = nowhere   # nor whether it overlaps a room here (occupant_load, GOD-194)
    parts["means_of_egress_door"] = door_parts(description, floor, toward, serves)   # every door (section group 6a)
    _say_derived_swings(parts["means_of_egress_door"], floor, discharging)
    _via_outside(parts["means_of_egress_door"], via)
    exit_rooms = {d.get("exit_id") for d in _listed(description, "doors") if isinstance(d, dict)
                  and d.get("exit_kind") in ENTERED_EXITS and isinstance(d.get("exit_id"), str)}
    not_occupied = {r.get("id") for r in _listed(description, "rooms") if isinstance(r, dict)
                    and r.get("not_occupied") is True}
    holding = stair_rooms.rooms_holding_stairs(whole)
    if whole.get("stairs") == [] and len(_levels_listed(whole)) > 1:
        # "no stairs" where the building may have another story isn't taken here either (as _stair_points refuses it):
        # a stair room drawn before its flights may hold one (the second skeptics' check of PR D)
        holding = None
    enclosure_sides(parts["means_of_egress_door"], parts["space"], parts["corridor"], exit_rooms,   # Table 716.1(2)
                    holding, not_occupied)
    # a room a flight stands in, though no door marked an exit enters it on this story (the stair's discharge story, a
    # story it passes): its enclosure is 1023.2's all the same, so the walls rule asks it too, never "no exit" there
    # (the skeptics' check of PR D)
    for p in parts["space"]:
        if "maybe" in p:
            continue
        if holding is None:
            p["not_measured"]["space_holds_stairs"] = Stop("stairs_not_placed", name=p["name"]).reason
        else:
            p["measures"]["space_holds_stairs"] = p["id"] in holding
            if p["id"] in holding and p["measures"].get("space_is_exit") is not True:
                p["not_measured"]["space_enclosure_rating_hours"] = Stop("enclosure_unmarked_stair",
                                                                         name=p["name"]).reason
                p["not_measured"]["space_enclosure_rating_most_hours"] = p["not_measured"]["space_enclosure_rating_hours"]
    _exit_stair_below(parts["space"], floor, holding, elevations)   # GOD-19: an exit stair's room where it discharges
    # an exit passageway marked corridor: read as a corridor, its walls never as an exit's enclosure (1024.3), so it is
    # a space that may be one too, each of its rows a person's check, never "no exit space" (review round 4 of PR D)
    seen = set()
    for c in list(parts["corridor"]):
        if c["id"] in exit_rooms and c["id"] not in seen:
            seen.add(c["id"])
            p = _part(f"{c['id']} (as an exit passageway)", c["name"], c.get("within"))
            p["maybe"] = Stop("exit_passageway_marked_corridor", name=c["name"]).reason
            p["measures"]["space_is_exit"] = True
            parts["space"].append(p)
        elif c["id"] not in seen and holding is not None and c["id"] in holding:
            # a room marked corridor that a flight stands in (a stair hall, a stair open to a corridor on a story it
            # passes): its stair's enclosure is 1023.2's, so it is a space that may be one too, each of its rows a
            # person's check (the second skeptics' check of PR D). Where the flights aren't placed, every space's
            # walls row already needs review (space_holds_stairs not known)
            seen.add(c["id"])
            p = _part(f"{c['id']} (as a stair's enclosure)", c["name"], c.get("within"))
            p["maybe"] = Stop("stair_in_corridor", name=c["name"]).reason
            p["measures"]["space_holds_stairs"] = True
            parts["space"].append(p)
    if floor.stops:                                      # a part that can't be placed on a story: none is "none"
        for u in unknown:
            if not isinstance(u.get("level"), str) or u.get("level") not in floor.stories:
                _maybe_parts(u, None, parts)
    unread_parts(description, floor, parts, whole)       # rooms not read: never "no spaces", never "no corridors"
    # the work area of work on an existing building (EBCNYS), read from every room marked: a porch marked in it is in
    # it, its door too (review round 2: read without the outdoor rooms, a porch's door read as no door of it)
    work_area.annotate(parts, whole)
    _withhold_ceilings(parts, floor, description)
    _not_measured_yet(parts)
    _confirm_level_changes(parts, floor, out)
    _common_path_ceilings(parts)                         # last: what every step above left measured (GOD-152)
    out["parts"] = parts
    return out


EXIT_STAIR_BELOW = "exit_stair_below"                     # a space's `more`: the exit stair room it continues


def _exit_stair_below(spaces, floor, holding, elevations, tol=1.0) -> None:
    """GOD-19: a room a flight stands in that isn't itself an exit on its own story, yet lies wholly within (1 in) the
    floor of a room read as an exit on a story above (`elevations`: each level's, in inches) that a flight stands in too: the same exit stair's enclosure, on
    the story it discharges through (an exit only on the stories above, since it opens back into this one: 1028.2's
    exception 1). BCNYS 1023.1: "An interior exit stairway or ramp shall not be used for any purpose other than as a
    means of egress and a circulation path", so it holds no occupant load of its own (its occupants are the stair's,
    other stories', counted on the doors after it). Said on the space's `more` (EXIT_STAIR_BELOW: the exit room's
    name), read by design_checker/occupant_load.py only where the room states no function. A room larger than the
    enclosure above (a lobby a stair opens into) is never one. Plain code."""
    if holding is None:
        return
    rooms = {}
    for lv, story in floor.stories.items():
        for rid, room in story.rooms.items():
            if room is not None:
                rooms[(lv, rid)] = room
    exits = [(lv, rid) for p in spaces for lv, rid in [(p.get("within"), p["id"])]
             if p["measures"].get("space_is_exit") is True and rid in holding and (lv, rid) in rooms]
    for p in spaces:
        key = (p.get("within"), p["id"])
        if p["id"] not in holding or p["measures"].get("space_is_exit") is not False or key not in rooms:
            continue
        mine = rooms[key].outline
        here = elevations.get(key[0])
        for lv, rid in exits:
            # only the enclosure under an exit stair's room above (where it discharges, review round 1, finding 6)
            if lv != key[0] and here is not None and elevations.get(lv) is not None and elevations[lv] > here and \
                    rooms[(lv, rid)].outline.buffer(tol).contains(mine):
                p.setdefault("more", {})[EXIT_STAIR_BELOW] = rooms[(lv, rid)].name
                break


ANYWHERE = {"points": []}                                # a way to another story that may be in any room
OTHER_WAYS = (("ramps", "ramp"), ("alternating_tread_devices", "alternating_tread_device"),
              ("ships_ladders", "ships_ladder"))


def _stories_of(description, stated_stories):
    """The larger of the stories the check gives the building (egress._routes_stories' count or (count, words)) and
    the description's own building block's stories above grade plane (a whole number or a finite one), as (count,
    words), or None where neither is given."""
    block = description.get("building") if isinstance(description, dict) else None
    n = block.get("stories_above_grade_plane") if isinstance(block, dict) else None
    own = (n, "the architect states {n} stories above grade plane") \
        if type(n) is int or type(n) is float and math.isfinite(n) else None
    given = stated_stories if isinstance(stated_stories, tuple) and len(stated_stories) == 2 else \
        (stated_stories, "the check gives the building {n} stories") if stated_stories is not None else None
    if own is None or given is None:
        return given or own
    return given if given[0] >= own[0] else own          # the larger: either may be the building's


def _levels_listed(description) -> list:
    """Every level the description lists (`levels` and `all_levels`), by id, but those the architect marks not a
    story (`all_levels[].not_a_story` true) with no rooms on them (a mark the rooms contradict doesn't count): each
    may be a story of its own. A level whose id can't be read is one more (it may be another floor, as #279 reads
    it)."""
    out, marked, unread = set(), set(), 0
    rooms = description.get("rooms") if isinstance(description, dict) else None
    occupied = {r.get("level") for r in rooms if isinstance(r, dict)} if isinstance(rooms, list) else set()
    for key in ("levels", "all_levels"):
        given = description.get(key) if isinstance(description, dict) else None
        for item in given if isinstance(given, list) else []:
            lid = item.get("id") if isinstance(item, dict) else None
            if isinstance(lid, str) and lid.strip() or type(lid) is int:
                out.add(lid)
                if key == "all_levels" and item.get("not_a_story") is True and lid not in occupied:
                    marked.add(lid)
            else:
                unread += 1
    return sorted(map(str, out - marked)) + ["(a level whose id can't be read)"] * unread


def _above_the_ground(description, reader, ground) -> bool:
    """Whether the floors drawn stand a story's height (story_place's 6 ft, under which a story with no level of its
    own may stand) away from the ground the architect stated (`ground`: story_place.ground_of's, feet): the lowest
    floor more than that above the lowest ground (an upper floor drawn alone), or the highest floor more than that
    below the highest ground (a basement drawn alone), each reached by a stair the model doesn't show. Each room's
    floor is its `floor_elevation`, else its level's elevation (as #279 reads it); no ground stated, or no floor: not
    shown."""
    if not isinstance(ground, dict):
        return False
    lows = [ground["flat"]] if "flat" in ground else [p[2] for p in ground.get("spots") or []]
    if not lows:
        return False
    heights = {lv["id"]: lv.get("elevation") for key in ("levels", "all_levels")
               for lv in (description.get(key) if isinstance(description.get(key), list) else [])
               if isinstance(lv, dict) and isinstance(lv.get("id"), (str, int))}
    rooms = [r for r in description.get("rooms") if isinstance(r, dict)] \
        if isinstance(description.get("rooms"), list) else []
    floors = [reader.length(r["floor_elevation"] if "floor_elevation" in r else heights[r["level"]], "a room's floor")
              for r in rooms]
    gap = 6 * story_place.FT + story_place.SAME
    return bool(floors) and (min(floors) > min(lows) * story_place.FT + gap or
                             max(floors) < max(lows) * story_place.FT - gap)


def no_stairs_refused(description, stated_stories=None, ground=None) -> str | None:
    """Why the routes don't take "no stairs" (an empty `stairs`), in words, or None where they do: "no stairs" where
    the building may have more than one story isn't taken (#279's refusal, for the routes too): two or more levels
    listed (_levels_listed: any not marked not a story may be one, with nothing drawn on it), a building block's story
    count that isn't a number, the floors drawn a story's height from the ground stated (_above_the_ground), or what
    interior._stairs_against_floors refuses it beside (with _stories_of's count). One function, read by the routes
    (_stair_points) and by Setup's "what the model shows" (design_checker.egress.no_stairs_refused), so the two never
    drift (#603)."""
    from model_measurement.interior import _stairs_against_floors
    block = description.get("building") if isinstance(description, dict) else None
    given = block.get("stories_above_grade_plane") if isinstance(block, dict) else None
    try:
        reader = Reader(description["units"])
        listed = _levels_listed(description)
        if len(listed) > 1:
            shown = ", ".join(listed[:3]) + (f" and {len(listed) - 3} more" if len(listed) > 3 else "")
            return (f"the model says there are no stairs, yet it lists {len(listed)} levels ({shown}), each of which "
                    "may be a story, so 'no stairs' isn't taken")
        if given is not None and not (type(given) is int or type(given) is float and math.isfinite(given)):
            return "the model says there are no stairs, yet its story count can't be read, so 'no stairs' isn't taken"
        if _above_the_ground(description, reader, ground):
            return ("the model says there are no stairs, yet its floors stand a story's height from the ground stated, "
                    "so 'no stairs' isn't taken")
        return _stairs_against_floors(description, reader, _stories_of(description, stated_stories))
    except (InteriorStop, TypeError, AttributeError, KeyError, ValueError, OverflowError, IndexError):
        return "the model says there are no stairs, but its floors can't be read against it, so 'no stairs' isn't taken"


def _stair_points(description, stated_stories=None, ground=None) -> list:
    """Every way to another story the description gives or doesn't rule out, each {"points": plan points of its
    nosings' ends in inches}, or ANYWHERE: the stairs (`stairs`, house egress) read entry by entry, one that can't be
    read anywhere; no `stairs` list at all (not read, the format's silence) one anywhere, and so an empty list ("no
    stairs") wherever the building may have more than one story: two or more levels listed (any not marked not a
    story may be one, with nothing drawn on it), the floors drawn a story's height above or below the ground stated
    (`ground`: _above_the_ground), a stated story count that isn't a number, or what
    interior._stairs_against_floors refuses it beside (rooms on
    two floors, an upper floor alone, two or more stories the check gives: `stated_stories`, else the description's
    own `building.stories_above_grade_plane`; #279); a ramp, alternating tread device or ship's ladder anywhere unless
    the description gives its list empty or says it has none (`has_none` with a source), since none is said, never
    inferred."""
    reader = Reader(description["units"])
    out = []
    stairs = description.get("stairs")
    if not isinstance(stairs, list):
        out.append(ANYWHERE)
        stairs = []
    elif not stairs and no_stairs_refused(description, stated_stories, ground):     # a stair undrawn: anywhere
        out.append(ANYWHERE)
    for st in stairs:
        try:
            nosings = st.get("nosings") or []
            if any(not isinstance(n, list) or len(n) != 2 for n in nosings):
                raise TypeError                          # a nosing that isn't two ends: may be anywhere
            pts = [(reader.length(e[0], "a nosing"), reader.length(e[1], "a nosing")) for n in nosings for e in n]
        except (InteriorStop, TypeError, IndexError, AttributeError, KeyError):    # unreadable: may be anywhere
            pts = []
        out.append({"points": pts})
    out += [ANYWHERE for _ in _ways_not_ruled_out(description)]
    return out


def _ways_not_ruled_out(description) -> list:
    """The kinds of OTHER_WAYS (ramp, alternating tread device, ship's ladder) the description doesn't rule out: its
    list given empty, or a `has_none` claim the format takes (none is said, never inferred): each may stand anywhere."""
    from model_measurement.interior.has_none import read as has_none
    try:                                                 # the format's own reading of the claims (refused: not said)
        claims, _ = has_none(description)
    except (TypeError, AttributeError, KeyError, ValueError):   # malformed beside them: nothing said
        claims = {}
    said = {kind for kind, c in claims.items() if c["reading"] is False}
    return [kind for key, kind in OTHER_WAYS
            if not (description.get(key) == [] or (description.get(key) is None and kind in said))]


CLOSE_LEVELS = 90.0                 # in: 7 ft 6 in, levels nearer than this may be one story (occupant_load.CLOSE_FT)
UNLISTED_LEVEL = "(a level the stairs reach or the stated story count shows that isn't listed)"
# GOD-135 (round 2 of #643's review): the one story with a door to outside isn't shown above grade plane, so the stated
# count can't be met from it: the words say what settles it, never that a level is missing
WAY_IN_UNPROVEN = ("(a story the stated story count shows above the one with the only door to outside, which may be a "
                   "basement: stating the finished ground flat, with its elevation, or that the house has no "
                   "basements, settles it)")   # (never spot grades: Gordium's reading of them is no proof, round 1)
WAY_IN_BELOW = ("(a story the stated story count shows above the one with the only door to outside, which the stated "
                "ground doesn't show above grade plane: it may be a basement, so the stories above it alone are "
                "counted; where it is a basement, a story above it is missing from the model; where it isn't, saying "
                "the house has no basements, or the finished ground that shows it above grade plane, settles it)")
# flat ground stated, but the finished ground stated at an opening (or an area well's floor) stands above it or can't
# be read (story_place._plane's ground_disagrees, ground_openings_not_read): stating flat ground again settles nothing
# (#643's orchestrator review round 2)
WAY_IN_GROUND_REFUSED = ("(a story the stated story count shows above the one with the only door to outside, which "
                         "may be a basement: the flat ground stated can't be used, since the finished ground stated "
                         "outside an opening, or an area well's floor, stands above it or can't be read; making the "
                         "openings' ground agree with the flat ground and readable, or saying the house has no "
                         "basements, settles it)")
STORIES_SHORT = ("(a story the stated story count shows: the levels drawn make fewer stories, a level with no rooms "
                 "(a roof) or with only a stair's, an exit's or a penthouse's rooms (a stairway, a lobby or corridor, a "
                 "mechanical room: BCNYS 1511.2) counted as none and levels under 7 ft 6 in apart (a split level) as "
                 "few stories as they can be, so a story may be missing from the model, or the stated stories above "
                 "grade plane may be too many; where neither, the door's load is worked out by hand)")   # (GOD-183)
# the topmost level with rooms not shown more than a penthouse or an attic holds (BCNYS 1511.2: part of the story
# below; 202 ATTIC: no story), where only counting it meets the stated count (#644's orchestrator review rounds 1, 2)
STORIES_PENTHOUSE = ("(a story the stated story count shows: the topmost level drawn may be a penthouse, part of the "
                     "story below (BCNYS 1511.2), or an attic above the top story (202 ATTIC), since no room on it is "
                     "shown to be more than they hold (a stairway, a lobby or corridor, a mechanical room: 1511.2.2; "
                     "storage or a closet under the roof: an attic, 202 ATTIC, Gordium's reading); marking one of its "
                     "rooms' Gordium: Use (a kitchen, a toilet, Other for a plain room) or a sleeping room settles it, "
                     "else a story may be missing from the model)")
# a level whose room floor isn't read (_floor_spans leaves it out): it may be a split level of another, so the stated
# count is met only by counting it its own story (#644's orchestrator review round 1)
STORIES_FLOOR_UNREAD = ("(a story the stated story count shows: a room's floor on a level isn't read, so whether that "
                        "level is a story of its own or a split level of another isn't known; reading the room's floor "
                        "settles it, else a story may be missing from the model)")
# the room uses (Gordium: Use, floor.USES) a penthouse may have (BCNYS 1511.2.2, p.435: "Penthouses shall not be used
# for purposes other than the shelter of mechanical or electrical equipment, tanks, elevators and related machinery,
# stairways or vertical shaft openings in the roof assembly, including ancillary spaces used to access elevators and
# stairways"): a way to its stair or elevator (Corridor, Lobby) and a mechanical room (Workroom: room_use.MECHANICAL_USE)
PENTHOUSE_USES = ("corridor", "lobby", room_use.MECHANICAL_USE)
# the uses an attic may hold (BCNYS 202 ATTIC, p.34: "The space between the ceiling framing of the top story and the
# underside of the roof": no story; RCNYS R316.3 counts only a habitable attic): storage under the roof (Accessory
# storage, Closet), so neither shows the topmost level a story (#644's orchestrator review round 2)
ATTIC_USES = ("accessory_storage", "closet")
# the uses that show the topmost level a story, a room of one (not a stair's or an exit's) more than a penthouse or an
# attic holds: neither a penthouse's (1511.2.2) nor an attic's (202 ATTIC)
TOP_STORY_USES = tuple(u for u in USES if u not in PENTHOUSE_USES + ATTIC_USES)
TOUCH_LEVEL = 12.0                  # in: a flight's top or foot within a foot of a level's floor arrives at that level
# each way that may stand anywhere, as a reason says it: the mark that rules it out where one does (Revit's ticks,
# apps/revit_addin Marks.cs NoneTick; a stair not placed: its flights drawn, or the stairs ticked none)
WAY_WORDS = {"stair": "a stair not placed (its flights aren't all given or one can't be read; where every stair is "
                      "drawn, Gordium: These are all the stairs says so)",
             # each tick named as Revit shows it, in quotes: a name, never "house" said of the building (GOD-164)
             # listed only where the tick doesn't rule it out: not Yes, or Yes but not used (held back by the add-in or
             # refused; the pane says why beside the tick). Review round 1: "unless ... is ticked" was untrue then.
             "ramp": 'a ramp ("Gordium: This house has no ramps" isn\'t Yes, or wasn\'t used)',
             "alternating_tread_device": 'an alternating tread device ("Gordium: This house has no alternating tread '
                                         'devices" isn\'t Yes, or wasn\'t used)',
             "ships_ladder": 'a ship\'s ladder ("Gordium: This house has no ship ladders" isn\'t Yes, or wasn\'t used)'}
# one drawn whose place the routes don't read yet (its list given): no tick says there is none
WAY_DRAWN = {"ramp": "a ramp drawn (where it stands isn't read yet)",
             "alternating_tread_device": "an alternating tread device drawn (where it stands isn't read yet)",
             "ships_ladder": "a ship's ladder drawn (where it stands isn't read yet)"}


def _arrivals(description, stairs, stories=(), stated_stories=None, floor=None, ground=None) -> dict:
    """{level id: (the levels above it, the levels below it, the ways that may stand anywhere, the levels beside it:
    near enough to be one story with it)}: whose occupants may
    come to each level by a way between stories (BCNYS 1004.2.3, 1005.6), for the doors after where they arrive
    (serves.py). The levels the placed flights reach: from a foot of a flight to its top nosing, within a foot
    (TOUCH_LEVEL); every level listed (_levels_listed, a level with no rooms among them) wherever a stair, ramp,
    alternating tread device or ship's ladder may stand anywhere (_stair_points' ANYWHERE), or a flight's heights or a
    level's elevation can't be read. A level whose elevation isn't read is said both above and below (a bound, never a
    guess). `stories`: the levels read as stories, each one too, listed or not. Plain code."""
    listed = list(dict.fromkeys(_levels_listed(description) + [str(k) for k in stories]))
    read = {str(k) for k in stories}
    elev = {**_level_elevations({**description, "levels": _listed(description, "all_levels")}),
            **_level_elevations(description)}             # a level listed in all_levels alone (a roof) too
    spans = _floor_spans(description, elev)
    others = _ways_not_ruled_out(description)
    stair = sum(s is ANYWHERE for s in stairs) > len(others) or \
        any(s is not ANYWHERE and not s.get("points") for s in stairs)    # no stairs list, or a flight not read
    ways = [WAY_WORDS["stair"]] if stair else []
    for key, kind in OTHER_WAYS:                         # one drawn yet not placed by the routes: no tick to ask
        if kind in others:
            ways.append(WAY_DRAWN[kind] if description.get(key) else WAY_WORDS[kind])
    reach = None if ways else _flights_reach(description)
    unlisted = []                                        # a level the flights or the stated count show, not listed
    known = [elev[x] for x in listed if elev.get(x) is not None]
    if reach is not None and known and (reach[1] > max(known) + TOUCH_LEVEL or reach[0] < min(known) - TOUCH_LEVEL):
        unlisted.append(UNLISTED_LEVEL)
    try:
        stated = _stories_of(description, stated_stories)
    except (TypeError, AttributeError):
        stated = None
    # the stories stated above grade plane against the levels listed at or above the way in (the lowest door to
    # outside: a basement below it is no story above grade plane), never every level listed (review round 2)
    entrance = _entrance_elevation(floor, elev, spans, ground, description)
    unproven = entrance if isinstance(entrance, Unproven) else None   # one door-out story, not shown above grade
    entrance = None if unproven is not None else entrance            # plane
    way_in = entrance if unproven is None else unproven  # the door-out story's elevation, trusted or not
    # the levels listed at or above it, every one (a roof too): fewer than the count, a level is missing
    drawn = [x for x in listed if way_in is not None and elev.get(x) is not None and elev[x] >= way_in - TOUCH_LEVEL]
    n = stated[0] if stated is not None else None
    if isinstance(n, (list, tuple)) and n:                   # a count sent as [n, words] (a list, not a tuple)
        n = n[0]
    if stated is not None and not (isinstance(n, (int, float)) and not isinstance(n, bool)):
        n = math.inf                                         # a count not read: never taken as met
    # stories, never levels (GOD-183): what the levels drawn make at most (_stories_made: a roof, a stair's, an exit's
    # or a penthouse's level none, the topmost only once shown more than a penthouse, split levels as many stories as
    # they can be); each "maybe" only in the words of what settles it, the first that would meet the count
    made = _stories_made(drawn, floor, description, spans, elev)      # the door-out story counted (trusted or not)
    sure = made.sure
    if unproven is not None:                             # a basement or the first story above grade plane: the stories
        # above it are stories above grade plane either way, so the count is met by them alone (round 4: a real
        # walk-out basement with every story above it drawn clears, never only by a "no basements" that isn't true);
        # none of them a split level of the door-out story's own (under CLOSE_LEVELS above its highest floor)
        sure = _stories_made(drawn, floor, description, spans, elev, _way_in_top(drawn, unproven, elev, spans)).sure
    if n is not None and n > sure and UNLISTED_LEVEL not in unlisted:
        if unproven is not None and n <= made.sure:      # met only if the door-out story is above grade plane (round 3)
            unlisted.append(WAY_IN_GROUND_REFUSED if unproven.refused else
                            WAY_IN_BELOW if unproven.ground_read else WAY_IN_UNPROVEN)
        else:
            unlisted.append(STORIES_FLOOR_UNREAD if n <= made.unread else STORIES_PENTHOUSE if n <= made.top else
                            STORIES_SHORT if n <= len(drawn) else UNLISTED_LEVEL)
    out = {}
    for lv in listed:
        here = elev.get(lv)
        above, below = [], []
        for other in listed:
            if other == lv:
                continue
            e = elev.get(other)
            if reach is not None and e is not None and other not in read and \
                    not (reach[0] - TOUCH_LEVEL <= e <= reach[1] + TOUCH_LEVEL):
                continue          # a level with no rooms read that no flight reaches (a roof): no occupant comes from it
            if here is None or e is None or e >= here:   # (one at the same height: either side, review round 1)
                above.append(other)
            if here is None or e is None or e <= here:
                below.append(other)
        # a level near enough to this one to be one story with it (a split level beside it, review of #520): its
        # people are this story's, always added, never set against the stories above or below
        mine = next((g for g in _close([lv] + list(dict.fromkeys(above + below)), spans) if lv in g), [lv])
        beside = [x for x in mine if x != lv]
        out[lv] = (_close([x for x in above if x not in beside] + unlisted, spans),
                   _close([x for x in below if x not in beside] + unlisted, spans), ways, beside)
    return out


def _close(levels, spans) -> list:
    """The levels as groups whose occupants count as one story's: a level whose lowest floor is within CLOSE_LEVELS of
    the highest floor of the one below it (split levels, read from the rooms' floors as design_checker.occupant_load's
    greatest story load reads them, CLOSE_FT) may be one story with it, whose load is theirs added. A level whose floors
    aren't known (no elevation, or a room's floor not read) may be any other's split level: every level is then one
    group, all added (review round 2)."""
    if any(x not in spans for x in levels):
        return [list(levels)] if levels else []
    groups, top = [], None                               # top: the highest floor of the group being built
    for x in sorted(levels, key=lambda x: spans[x]):
        if top is not None and spans[x][0] - top < CLOSE_LEVELS:
            groups[-1].append(x)
            top = max(top, spans[x][1])
        else:
            groups.append([x])
            top = spans[x][1]
    return groups


class _Made(tuple):
    """_stories_made's: the most stories the levels make (`sure`), and the most were each "maybe" granted in turn:
    `unread` (every level whose room floor isn't read its own story too), `top` (and the topmost level counted though
    not shown more than a penthouse or an attic holds)."""
    sure = property(lambda self: self[0])
    unread = property(lambda self: self[1])
    top = property(lambda self: self[2])


def _stories_made(levels, floor, description, spans, elev, below=None) -> "_Made":
    """The most stories above grade plane `levels` (the levels listed at or above the way in) may make, never more
    (GOD-183, #644's orchestrator review round 1). A story is "that portion of a building included between the upper
    surface of a floor and the upper surface of the floor or roof next above" (BCNYS 202 STORY), so
    - a level with no rooms read (a roof, a level drawn bare) makes none;
    - nor one whose every room is a stair's (stair_rooms.rooms_holding_stairs), an exit's (_is_exit: an exit stair's
      enclosure) or of a use only a penthouse may have (PENTHOUSE_USES): a stair or mechanical penthouse is "a portion
      of the story directly below the roof deck on which such penthouses are located" (1511.2);
    - nor the topmost level, where another stands below it, until a room on it is shown more than a penthouse or an
      attic holds (_more_than_penthouse): what stands highest may be the roof's penthouse or an attic (202 ATTIC), and
      counting one meets a stated count with a story missing (`top`);
    - levels under 7 ft 6 in apart (CLOSE_LEVELS: a split level) make at most as many stories as can be picked from
      them, each one's lowest floor CLOSE_LEVELS or more above the highest floor of the one before (_most_stories):
      levels at 0, 5 and 10 ft make two (0 and 10), never one, so a correct split-level house meets its count;
    - a level whose room floor isn't read (not in `spans`) may be any other's split level: none (`unread`: one).
    A mezzanine (505.2: "shall not contribute to ... number of stories") is counted as the level it is drawn: no door's
    load is worked out unless the building states it has no mezzanine (occupant_load DOOR_MEZZANINE), so none can
    meet the count unseen. `below`: the highest floor (in) of a story set aside beneath them (an unproven way in,
    GOD-135): none under CLOSE_LEVELS above it is counted (math.inf where that floor isn't read: none is). Plain code."""
    stories = floor.stories if floor is not None else {}
    items = {r["id"]: r for r in _listed(description, "rooms") if isinstance(r, dict) and isinstance(r.get("id"), str)}
    holding = stair_rooms.rooms_holding_stairs(description)
    kept = [x for x in levels if stories.get(x) is not None and stories[x].rooms
            and not _penthouse_only(stories[x], items, holding)]
    heights = sorted({elev[x] for x in kept if elev.get(x) is not None})
    high = heights[-1] if len(heights) > 1 else None     # (a penthouse stands on a story's roof: one level, none)
    unproven = [x for x in kept if high is not None and elev.get(x) == high
                and not _more_than_penthouse(stories[x], items, holding)]
    sure = [x for x in kept if x not in unproven]

    def most(xs, unread):
        return _most_stories([x for x in xs if x in spans], spans, below) + \
            (len([x for x in xs if x not in spans]) if unread else 0)
    return _Made((most(sure, False), most(sure, True), most(kept, True)))


def _most_stories(levels, spans, below=None) -> int:
    """The most stories the levels may make: as many as can be picked, each one's lowest floor CLOSE_LEVELS or more
    above the highest floor of the one picked before (or of `below`), picked lowest top first (the greatest number:
    each pick leaves the most room above it). Every level in `spans`."""
    count, top = 0, below
    for x in sorted(levels, key=lambda x: (spans[x][1], spans[x][0])):
        if top is None or spans[x][0] - top >= CLOSE_LEVELS:
            count, top = count + 1, spans[x][1]
    return count


def _not_a_room_of_its_own(story, rid, holding) -> bool:
    """Whether the room may be a stair's (it holds a flight, or where the flights' rooms aren't known, None) or is an
    exit's (an exit stair's enclosure, _is_exit; one not known taken as one)."""
    try:
        exit_room = _is_exit(story, rid)
    except Stop:
        exit_room = True
    return exit_room or (holding is not None and rid in holding)


def _penthouse_only(story, items, holding) -> bool:
    """Whether every room on the level is a stair's, an exit's or of a use only a penthouse may have (PENTHOUSE_USES,
    stated): the level may be a stair or mechanical penthouse, part of the story below (BCNYS 1511.2)."""
    return all(_not_a_room_of_its_own(story, rid, holding)
               or (r is not None and r.use in PENTHOUSE_USES) for rid, r in story.rooms.items())


def _more_than_penthouse(story, items, holding) -> bool:
    """Whether a room on the topmost level is shown more than a penthouse or an attic holds (BCNYS 202 PENTHOUSE: "An
    enclosed, unoccupiable rooftop structure used for sheltering mechanical and electrical equipment, tanks, elevators
    and related machinery, stairways, and vertical shaft openings"; 1511.2.2): a room neither a stair's nor an exit's, not stated unoccupied,
    whose use stated, or read from its function (room_use.read_use; never the one row a mechanical room shares,
    room_use.MECHANICAL), is one neither may have (TOP_STORY_USES: never storage or a closet, an attic's, 202 ATTIC),
    or one stated a sleeping room. Other (a plain room) shows it only where the stairs' rooms are known (a stair's
    room may be marked Other)."""
    for rid, r in story.rooms.items():
        item = items.get(rid) or {}
        if r is None or r.not_occupied or _not_a_room_of_its_own(story, rid, holding):
            continue
        if item.get("sleeping") is True:
            return True
        fn = function_of(item)                           # (a function not a word reads none)
        use = r.use if r.use is not None else \
            (room_use.read_use(item) if isinstance(fn, str) and fn != room_use.MECHANICAL else None)
        if use in TOP_STORY_USES and (use != room_use.OTHER or holding is not None):
            return True
    return False


HIDDEN_STORY = 14 * FOOT   # in: two stories of 7 ft (the least ceiling height either code allows a habitable space, RCNYS R305.1) fit in this between a
                           # floor and the next drawn above: one not listed may be between, so the next drawn is never
                           # taken as the floor next above (round 2 of #643's review)
class Unproven(float):
    """_entrance_elevation's: one door-out story at this elevation (in), not shown above grade plane (GOD-135);
    `ground_read`: whether the ground was read (it then doesn't show the story above grade plane); `refused`: flat
    ground stated that the openings' stated ground refuses (story_place._plane: none from it)."""
    ground_read = False
    refused = False


def _unproven(here, ground_read=False, refused=False) -> "Unproven":
    got = Unproven(here)
    got.ground_read = ground_read
    got.refused = refused
    return got     # _entrance_elevation's: one door-out story, not shown above grade plane (GOD-135)


def _way_in_top(levels, here, elev, spans):
    """The highest floor (in) of the door-out story at `here` (its levels within a foot of it, TOUCH_LEVEL), or
    math.inf where a room's floor on one isn't read (no story above it is then surely one of its own)."""
    tops = [spans.get(x) for x in levels if abs(elev[x] - here) <= TOUCH_LEVEL]
    return math.inf if not tops or any(t is None for t in tops) else max(t[1] for t in tops)


def _entrance_elevation(floor, elev, spans=None, ground=None, description=None):
    """The way in's elevation (in inches): the one story with a door to outside; None where none has one or more than
    one has (a walk-out basement may be one of them, review round 3): then no level is counted as a story above grade
    plane against the stated count, so the count is never met by a level that may be a basement.

    One story with a door to outside is the way in only where it can't be a basement (GOD-135, the known limit of
    GOD-19): a walk-out basement may hold the only door out, the front door upstairs opening onto a porch drawn as a
    room, and counting the basement as a story above grade plane would meet a stated count with a story missing (its
    people never brought down). So it is taken only where
    - the architect states the house has no basements (`has_none`, as has_none.read takes the claim beside the
      description: no floor more than 4 ft below the way in, no space of unknown use; never one given as a reading
      to confirm, round 1), or
    - the ground stated shows it above grade plane at every grade plane it allows, as the story places read it
      (story_place._plane and _certainly_above; BCNYS 202 STORY ABOVE GRADE PLANE: "Any story having its finished
      floor surface entirely above grade plane, or in which the finished surface of the floor next above is: 1. More
      than 6 feet (1829 mm) above grade plane; 2. More than 12 feet (3658 mm) above the finished ground level at any
      point"): the grade plane's top from flat ground, refused where finished ground stated at an opening stands
      above the flat ground (round 1 of the review); the story's lowest room floor, and the floor next above: the
      lowest room floor of the levels above with rooms read (never a level's own elevation: a sunken room, round 1).
      The nearest level above (all_levels' too), where it has no rooms read, may be a roof: no floor next above, so
      only a floor entirely above grade plane shows it (round 1 of #643's orchestrator review); one 14 ft or more above
      may have a story not listed between, so none either: round 2. Finished spot grades never (the grade plane's top
      from them is Gordium's reading of the ground between them, never a proof unseen: round 4); existing or assumed
      ground, no ground: never (a walk-out stands on a slope).
    Else Unproven(here) (counted as for two, said in its own words: WAY_IN_UNPROVEN where no ground is stated (none,
    existing or assumed), WAY_IN_GROUND_REFUSED where flat ground is stated but an opening's stated ground refuses
    it, WAY_IN_BELOW where the ground stated, spot grades too, doesn't show it: round 2)."""
    got = {lv: elev[lv] for lv, st in (floor.stories.items() if floor is not None else []) if elev.get(lv) is not None
           and any(OUTSIDE in d.sides for d in st.doors.values())}
    if len(set(got.values())) != 1:
        return None
    here = next(iter(got.values()))
    if _no_basements(description):
        return here
    try:                                                 # the grade plane's top end as the story places read it
        plane, _ = story_place._plane(ground, floor.stories, description, Reader(description["units"]))
    except (TypeError, KeyError, ValueError, AttributeError):
        plane = None                                     # (finished ground at an opening above flat ground: none)
    if not isinstance(plane, dict) or plane.get("high") is None:
        stated = ground if isinstance(ground, dict) and "none" not in ground else {}
        if "flat" in stated:                             # flat ground the openings' stated ground refuses
            return _unproven(here, True, refused=True)   # (round 2 of #643's orchestrator review)
        return _unproven(here, "spots" in stated)        # spot grades stated, not read: never to state the ground
    if plane.get("reading"):                             # spot grades read by Gordium's own reading of the ground
        return _unproven(here, True)                     # between them: never a proof unseen (round 4); the ground
                                                         # was read, so said as ground that doesn't show it
    lows = [(spans or {}).get(lv) for lv in got]
    if any(x is None for x in lows):
        return _unproven(here, True)                                      # a floor not read on it: may be below the ground
    low = min(x[0] for x in lows)
    roomed = {str(lv) for lv, st in floor.stories.items() if st.rooms}   # (a Story is made for every level listed)
    above = sorted((e, lv) for lv, e in elev.items() if e is not None and e > here + TOUCH_LEVEL)
    nxt = None                                           # the floor next above: the lowest room floor of every level
    if above and above[0][1] in roomed:                  # above with rooms read (a room set lower than its level's:
        # round 3); the nearest with none (a roof, listed in levels or all_levels alone, or a story drawn bare) is
        # no floor next above (story_place: a roof isn't one; #643's orchestrator review round 1), and a level
        # with none farther up is no floor either: its span is only its own elevation
        got_above = [(spans or {}).get(lv) for _, lv in above if lv in roomed]
        if any(x is None for x in got_above):            # a room's floor not read on one: no floor proven
            return _unproven(here, True)
        nxt = min(got_above)
        if nxt[0] - low >= HIDDEN_STORY:                 # a story not listed may stand between (round 2): its floor
            nxt = None                                   # is the floor next above, unread, so only its own floor
    return here if story_place._certainly_above(low, nxt, plane["high"], plane.get("point")) else _unproven(here, True)


def _no_basements(description) -> bool:
    """Whether the architect states the house has no basements, as has_none.read takes the claim."""
    if not isinstance(description, dict):
        return False
    from model_measurement.interior.has_none import read as has_none
    try:
        claims, _ = has_none(description)
    except (TypeError, AttributeError, ValueError):
        return False
    got = claims.get("basement")
    return isinstance(got, dict) and got.get("reading") is False   # a reading to confirm: never settled (round 1)


def _net_floor_area(sp, story, told, unknown, said, exits, unsure) -> None:
    """202 FLOOR AREA, NET (GOD-129), for 508.2.3: two bounds (areas.net_floor_area), square feet, said in words as a
    door's occupant load is (never an open question for the architects: none at the least, every area that may be
    occupied at the most). A room whose being an exit can't be told (`unsure`) is kept in the most."""
    got = _try(sp, "story_net_floor_area",
               lambda: areas.net_floor_area(story, told, unknown, exits, unsure))
    if got is None:
        return
    low, high = (x.value / SF for x in got)
    if abs(high - low) < 1e-9:
        sp["measures"]["story_net_floor_area"] = low
        sp["not_measured"].pop("story_net_floor_area", None)
    else:
        sp.setdefault("readings", {})["story_net_floor_area"] = [{"value": x.value / SF, "named": {x.question: x.answer}}
                                                                for x in got]
        sp["not_measured"]["story_net_floor_area"] = Stop("net_area_bounds", high=f"{high:,.1f}").reason
    if said:
        sp.setdefault("confirm", {})["story_net_floor_area"] = said


def _passed_through(parts, level, story, got: dict) -> None:
    """Each space's `more["passed_by"]` (GOD-130): whose egress on its own story passes through it
    (serves.room_passed), {"may": room ids, "must": room ids, "outside": room ids}, which
    design_checker/occupant_load.py adds the rooms' loads of into the space's own (1004.2), or `more["passed_by_why"]`,
    why it isn't known. Another story's occupants are never added to a room's own load (2025 BCNYS 1004.2.3: "Other
    than for the egress components designed for convergence in accordance with Section 1005.6, the occupant load from
    separate stories shall not be added"; 1005.6 sizes the converging egress components' capacity, never a room's own
    occupant load: the orchestrator, 2026-12-21, withdrawing review round 3's strict reading). Where who passes isn't
    known, on a story whose rooms, doors and passages were all read (round 5: else an unread way may be the one others
    use), a room with one door or passage read at most is passed through by no one; one with more may be (round 4)."""
    for p in parts.get("space") or []:
        if str(p.get("within")) != str(level) or p["id"] not in got:
            continue
        v = got[p["id"]]
        if isinstance(v, Stop):
            ways = sum(p["id"] in d.sides for d in story.doors.values()) + \
                sum(p["id"] in (a, b) for a, b, _ in story.passages)
            read = v.key not in ("story_not_measured", "door_load_rooms_unread", "door_load_unknown_space") \
                and not story.stops
            if read and ways <= 1:            # one way in and out: nobody's walk passes through it
                p["more"]["passed_by"] = {"may": [], "must": [], "outside": []}
            else:
                p["more"]["passed_by_why"] = v.reason
            continue
        p["more"]["passed_by"] = {"may": list(v.may), "must": list(v.must), "outside": list(v.outside)}


def _floor_spans(description, elev) -> dict:
    """{level id: (its lowest floor, its highest) in inches}: its rooms' floors (`floor_elevation`), else the level's
    elevation; a level with a room whose floor can't be read, or no elevation at all, is left out (unknown)."""
    reader = Reader(description["units"])
    got, bad = {}, set()
    for r in _listed(description, "rooms"):
        lv = r.get("level") if isinstance(r, dict) else None
        if not isinstance(lv, str):
            continue
        try:
            z = reader.length(r["floor_elevation"], "a room's floor") if r.get("floor_elevation") is not None \
                else elev.get(lv)
        except Exception:
            z = None
        if z is None:
            bad.add(lv)
            continue
        lo, hi = got.get(lv, (z, z))
        got[lv] = (min(lo, z), max(hi, z))
    for lv, e in elev.items():                           # the level's own elevation too, as story_place's
        lo, hi = got.get(lv, (e, e))                     # level_floors_ft reads it (review round 3)
        got[lv] = (min(lo, e), max(hi, e))
    return {lv: v for lv, v in got.items() if lv not in bad}


def _flights_reach(description):
    """(the lowest, the highest) elevation in inches the flights given reach (their feet and nosings), or None where
    a flight's heights can't be read: then every level may send occupants."""
    try:
        reader = Reader(description["units"])
        lows, highs = [], []
        for st in description.get("stairs") or []:
            zs = [reader.length(e[2], "a nosing's height") for n in st.get("nosings") or [] for e in n]
            if st.get("bottom_elevation") is not None:
                zs.append(reader.length(st["bottom_elevation"], "a flight's foot"))
            if not zs:
                return None
            lows.append(min(zs))
            highs.append(max(zs))
    except Exception:                                    # a height not read: no level is ruled out
        return None
    return (min(lows), max(highs)) if lows else (math.inf, -math.inf)


# --- one story -------------------------------------------------------------------------------------------------------

def _part(pid, name, within=None) -> dict:
    p = {"id": pid, "name": name}
    if within is not None:
        p["within"] = within
    p.update(measures={}, not_measured={}, more={})
    return p


def _readings(part, name, readings, words) -> None:
    """A measure given as two named readings (square inches -> square feet, or inches -> feet, by `scale`)."""
    part["readings"] = part.get("readings", {})
    part["readings"][name] = [{"value": v, "named": {q: a}} for v, q, a in readings]
    question = QUESTIONS[readings[0][1]]
    part["not_measured"][name] = Stop("readings", question=question, words=words).reason


def _story_parts(story, uses, items, unknown, parts, r, building, stairs, listed=(), discharging=None, reader=None,
                 apart=frozenset(), named=None):
    """The story's parts; returns its rooms' exit access ({room id: {door id: ...}} or a Stop), None where its routes
    aren't measured."""
    sp = _part(story.level, story.name)
    parts["story"].append(sp)
    first_space = len(parts.get("space") or [])
    first_corridor = len(parts.get("corridor") or [])
    routes = None
    whole = story                                            # the story as read (its stops), for what isn't routes
    held = solid(story) if story.stops else None             # its parts left out taken as solid (floor.solid)
    if story.stops:
        why = Stop("story_not_measured", reasons="; ".join(story.stops)).reason
        for m in ROUTE_MEASURES:
            sp["not_measured"][m] = why
        if held is None:
            _without_left_out(sp, story, r, named or {})
        else:
            story = held.story                               # the routes are measured on the solid story
            whole.solid = held                               # (said with the level readings: _confirm_level_changes)
    access, figures = {}, {}
    if not story.stops:
        routes = StoryRoutes(story, r)
        access = _exit_access(story, routes, uses)
        figures = _story_routes(sp, story, routes, uses, items, access, _untraced(story, discharging), discharging,
                                own_only=held is not None)
        if story.served_by:                                  # Gordium's reading reaches these figures: said so
            words = READING.format(rooms="; ".join(
                f"{story.rooms[k].name} through {story.rooms[h].name}" for k, h in sorted(story.served_by.items())))
            sp["confirm"] = {m: words for m in READ_THROUGH}
    _story_areas(sp, whole, uses, [name_of(u) for u in unknown], items, building=building, reader=reader,
                 spaces=unknown)
    try:
        said = {}
        sp["measures"][OUTSIDE_FACT] = rooms_exit_outside(whole, items, building, stairs, listed, said)
        if said.get("reading"):                          # a "no" on Gordium's reading of item 2: said beside the
            sp.setdefault("rests_on", {})[OUTSIDE_FACT] = said["reading"]   # rows it moves (rests_on, as
            # work_area.SHARED_HALLS: a "no" only ever lets a fail stand, never makes a pass, so a pass beside it
            # mustn't become needs review as a `confirm` reading would make it: review round 3 of the #609 fixes)
    except Stop as s:
        sp["not_measured"][OUTSIDE_FACT] = s.reason
    try:
        sp["measures"][UNITS_FACT] = dwelling_units.units_on(
            whole, items, _is_exit, lambda group: any(_stair_in(st, group, whole) for st in stairs),
            lambda: links_read_here(whole, listed, "units"))
        if dwelling_units.marked(whole, items):          # the architect's unit marks: their statement, beside the count
            sp.setdefault("architect_stated", {})[UNITS_FACT] = dwelling_units.MARKED
        else:                                            # Gordium's grouping: its reading and 1016.2.1 (0 too)
            sp.setdefault("rests_on", {})[UNITS_FACT] = dwelling_units.RESTS_ON
    except Stop as s:
        sp["not_measured"][UNITS_FACT] = s.reason
        if s.key == "units_use_read":                    # the rooms whose Gordium: Use its card asks (panel_data)
            sp["more"][UNITS_FACT] = {work_area.UNMARKED: sorted(
                rid for rid in whole.rooms if uses.get(rid) is None and room_use.read_use(items.get(rid)))}
    for m in ("story_occupant_load",):
        sp["not_measured"][m] = Stop("stated_not_given", what=STATED[m]).reason
    # the rooms of a dwelling unit drawn as several rooms, by the architect's unit marks on a story read whole (GOD-93:
    # 1016.2's "a unit drawn as one room" never holds for them); only where the marks counted the story's units
    unit_rooms = dwelling_units.drawn_apart(whole, items) if UNITS_FACT in sp["measures"] else frozenset()
    # the common path read them already (a dead end is one path): worked once, from the same rooms' uses, where every
    # stair on the story is traced; where one isn't (#355), worked again so its door ends no dead end (the common path,
    # which read them without that, is then withheld: UNTRACED_WITHHELD)
    untraced_here = _untraced(story, discharging)
    found = (corridors_of(routes) if routes is not None and not untraced_here
             else dead_ends.corridors(story, uses, routes, untraced_here))
    if held is not None:                                 # a corridor's dead ends where a route may cross a part left
        found = _solid_corridors(found, held, whole, uses, untraced_here)   # out: as before (none measured)
    for rid, room in sorted(story.rooms.items()):
        use, item = uses.get(rid), items.get(rid) or {}
        name = room.name if room is not None else name_of(item)
        if use == "corridor":
            parts["corridor"] += _corridor_parts(rid, name, story, found.get(rid), room, item, reader)
            continue
        parts["space"].append(_space_part(rid, name, story, routes, room, access.get(rid), figures,
                                          sp["not_measured"].get("common_path_of_travel"), uses, items, reader,
                                          drawn_apart=unit_rooms))
        _enclosure_rating(parts["space"][-1], item)
        if routes is not None and rid in story.served_by:
            words = READING.format(rooms=f"{name} through {story.rooms[story.served_by[rid]].name}")
            parts["space"][-1]["confirm"] = {m: words for m in ("space_exit_count", "space_common_path",
                                                                  SPACE_RATIO)}
            parts["space"][-1]["more"]["served_through"] = story.served_by[rid]   # its egress is through that room
            # (1004.2: its occupant load adds to that room's; design_checker/occupant_load.py)
        if routes is not None and room is not None:     # the separate exits it reaches: 1031.2 item 1's reach for a
            reached = _exits_reached(story, routes, room, access.get(rid), figures.get(rid), building,   # sleeping
                                     discharging)       # room, and every room's for EBCNYS 804.5.1.1 (work_area.py)
            if item.get("sleeping") is True:
                parts["space"][-1]["more"][EXITS_REACHED] = reached
            parts["space"][-1]["more"][work_area.SEPARATE] = _separate(story, reached, discharging)
        if use is None:                                   # it may be a corridor: never "no corridors" on its say
            cp = _part(f"{rid} (as a corridor)", name, story.level)
            # a use read from its function (room_use.py) never rules a corridor out (a gross factor takes in the
            # halls): still a corridor maybe, its reason naming the reading and the mark that settles it
            cp["maybe"] = (Stop("corridor_use_read", name=name, reading=room_use.reading(item)).reason
                           if room_use.read_use(item) else Stop("area_no_use", name=name).reason)
            if room_use.read_use(item):                   # the room whose Gordium: Use its card asks (panel_data)
                cp["more"][work_area.UNMARKED] = [rid]
            parts["corridor"].append(cp)
    from model_measurement.interior import enclosed
    # an id a room or another area shares anywhere in the building (enclosed.alone, as the floor's stops and the house
    # measuring read it: review round 3), or none: on its own, so its duplicate id still holds its rows at review
    alone = lambda u: not isinstance(u.get("id"), str) or u["id"] in apart or u["id"] in items
    on_own = [u for u in unknown if alone(u)]
    unknown = [u for u in unknown if not alone(u)]
    for u in on_own:
        _maybe_parts(u, story.level, parts)
    if len(unknown) >= enclosed.TOGETHER:                # one part for the story's areas (the enclosed-areas PR)
        for kind, suffix in (("space", ""), ("corridor", AS_CORRIDOR)):
            p = _part(enclosed.part_id(story.level) + suffix, f"{len(unknown)} enclosed areas with no Room on {story.name}",
                      story.level)
            p["maybe"] = Stop("maybe_kind_story", n=len(unknown), name=story.name, sizes=enclosed.sizes(unknown),
                              kind=kind).reason
            p["more"]["enclosed_areas"] = [u.get("id") for u in unknown]
            p["more"]["enclosed_area_names"] = [name_of(u) for u in unknown]   # each with its place, for the pane
            parts[kind].append(p)
    else:
        for u in unknown:
            _maybe_parts(u, story.level, parts)
    if _exits_merge_below(story, routes, discharging):
        why = Stop("exits_merge_below").reason           # round 4 (a skeptic): the common path's pairs of exits read
        for part in [sp] + (parts.get("space") or [])[first_space:]:   # merged stairs as two (14.7 ft where, one
            for m in ("common_path_of_travel", OCCUPIED["common_path_of_travel"], "space_common_path"):   # exit, 140 is it)
                if m in part["measures"]:
                    del part["measures"][m]
                    part["not_measured"][m] = why
        for part in (parts.get("space") or [])[first_space:]:   # #633's round 3: a space's own pair of doorways
            count = part["measures"].get("space_exit_count")      # read merged stairs as two exits too (0.955
            if isinstance(count, int) and count < 2:       # where one exit); a room with fewer than two keeps its 0
                continue
            if SPACE_RATIO in part["measures"] or SPACE_RATIO in (part.get("readings") or {}):
                part["measures"].pop(SPACE_RATIO, None)
                (part.get("readings") or {}).pop(SPACE_RATIO, None)
                part["more"].pop(SPACE_RATIO, None)
                part["not_measured"][SPACE_RATIO] = why
            if part.get("readings") == {}:
                del part["readings"]
    plan = sorted({story.rooms[e].name for (lv, e) in getattr(discharging, "unproven", ()) if lv == story.level
                   and story.rooms.get(e) is not None and routes is not None and e in routes.exits})
    if plan:                                             # traced by plan alone, said (no flight drawn between)
        said = PLAN_ONLY.format(names=", ".join(plan))
        for part in [sp] + (parts.get("space") or [])[first_space:] + (parts.get("corridor") or [])[first_corridor:]:
            for m in (*UNTRACED_WITHHELD, "corridor_dead_end_length", "corridor_dead_end_least_width"):   # (round 3:
                if m in part["measures"] or m in (part.get("readings") or {}):                    # the dead ends)
                    _say_rests(part, m, said)
    untraced = _untraced(story, discharging) if routes is not None else set()
    whys = getattr(discharging, "whys", None) or {}
    leans = {r: w for r, w in (getattr(discharging, "readings", None) or {}).items()
             if routes is not None and any(r in (discharging.get((story.level, x)) or ()) for x in routes.exits)}
    if leans and not untraced:                           # a stair counted through the level of exit discharge: every
        said = "; ".join(sorted(leans.values()))         # figure routing to it stands on that reading (skeptic A: the
        for part in [sp] + (parts.get("space") or [])[first_space:] + (parts.get("corridor") or [])[first_corridor:]:
            for m in (*UNTRACED_WITHHELD, "corridor_dead_end_length", "corridor_dead_end_least_width",   # rooms'
                      "corridor_dead_end_through_door"):   # (#368 round 2: the door figure too)
                if m in part["measures"] or m in (part.get("readings") or {}):   # common paths, the dead ends too)
                    _say_rests(part, m, said)
    if untraced:                                         # the coordinator's decision: on a story with a stair not
        why = Stop("exits_not_traced", names=_room_names(story, untraced)).reason   # traced to its door out, no
        here = [w for (lv, e), w in (getattr(discharging, "through", None) or {}).items()
                if lv == story.level and e in untraced]
        if story.level == getattr(discharging, "lowest", None):   # (fix/1028-credit-on round 2: on the level itself
            here += [discharge_level.NOT_HERE.format(stair=story.rooms[e].name) for e in sorted(whys)   # a stair not
                     if e in untraced and story.rooms.get(e) is not None]   # credited is no exit either way: never a
            said = here                                  # fact asked of the level's own rows)
        else:                                            # (round 3, R3-7: only the stairs whose stacks reach it)
            reach = getattr(discharging, "reach", None)
            said = here + [whys[e] for e in sorted(whys)
                           if not isinstance(reach, dict) or e in reach.get(story.level, ())]
        if said:                                         # (1028.2: what the level of exit discharge's credit lacks)
            why += " (" + "; ".join(said) + ")"
        for part in [sp] + (parts.get("space") or [])[first_space:]:               # figure that routes to it
            for m in UNTRACED_WITHHELD:
                base = Stop("exits_not_traced", names=_room_names(story, untraced)).reason
                if m in part["measures"] or m in (part.get("readings") or {}) or part["not_measured"].get(m) == base:
                    part["measures"].pop(m, None)            # (a figure given as two readings too: the space's
                    (part.get("readings") or {}).pop(m, None)   # ratio, round 3 of GOD-136's review)
                    part["not_measured"][m] = why
            if part.get("readings") == {}:
                del part["readings"]
    derived = getattr(discharging, "derived", frozenset())   # the coordinator (after merge train 2): every figure
    if routes is not None and derived and not untraced:     # routing to a stair whose door out was derived from the
        names = sorted({getattr(discharging, "derived_names", {}).get(r, r[1])   # model, not marked, says so (the
                        for e in routes.exits for r in (discharging or {}).get((story.level, e), set()) & derived})
                        # stair rooms holding the doors: a skeptic, the upper stories named their own rooms) as
        if names:                                            # 804.5.1.1's does (work_area.DERIVED_DOORS)
            said = work_area.DERIVED_DOORS.format(
                names=(", ".join(names[:-1]) + " and " + names[-1] + " are") if len(names) > 1 else f"{names[0]} is",
                its="their doors out" if len(names) > 1 else "its door out", each="each" if len(names) > 1 else "it",
                ground=getattr(discharging, "ground", "") or work_area.GROUND_STATED)
            for part in [sp] + (parts.get("space") or [])[first_space:] +                     (parts.get("corridor") or [])[first_corridor:]:
                for m in (*UNTRACED_WITHHELD, "corridor_dead_end_length", "corridor_dead_end_least_width"):
                    if m in part["measures"] or m in (part.get("readings") or {}):
                        _say_rests(part, m, said)
    if story.exit_alias and routes is not None:          # joined exit rooms: one exit, which the common path's and
        names = ", ".join(sorted(story.rooms[e].name if story.rooms.get(e) is not None else e   # the dead ends'
                                 for e in story.exit_alias))                                    # pairs of exits
        why = Stop("exits_joined", names=names).reason                                          # don't read yet
        for part in [sp] + (parts.get("space") or [])[first_space:] + (parts.get("corridor") or [])[first_corridor:]:
            for m in ("common_path_of_travel", OCCUPIED["common_path_of_travel"], "space_common_path",        # (skeptics: 33 ft
                      "corridor_dead_end_length", "corridor_dead_end_least_width"):           # read where 48.5;
                if m in part["measures"] or m in (part.get("readings") or {}):                 # a 19.5 ft dead end
                    part["measures"].pop(m, None)                                               # where one exit;
                    (part.get("readings") or {}).pop(m, None)                                   # round 3: its two
                    part["not_measured"][m] = why                                               # readings too)
        for part in [sp] + (parts.get("space") or [])[first_space:] + (parts.get("corridor") or [])[first_corridor:]:
            if part.get("readings") == {}:
                del part["readings"]
    if _exits_merge_below(story, routes, discharging):
        why = Stop("exits_merge_below").reason   # (after #360's, so exit rooms joined on the story keep its words)
        for part in (parts.get("corridor") or [])[first_corridor:]:   # merge train 3 (skeptic B): the dead ends' pairs
            for m in ("corridor_dead_end_length", "corridor_dead_end_least_width"):   # of exits read them as two too
                if m in part["measures"] or m in (part.get("readings") or {}):        # (0 ft and 19.5 ft read where
                    part["measures"].pop(m, None)                                     # one exit), as #360 withholds
                    (part.get("readings") or {}).pop(m, None)                         # them for exits joined on the
                    part["not_measured"][m] = why                                     # story: with their readings
            if part.get("readings") == {}:
                del part["readings"]
    k = _slope_factor(whole)
    if k > 1:                                            # a floor sloped up to 1:20: never a figure shorter than it is
        _lengthen([sp] + (parts.get("space") or [])[first_space:] + (parts.get("corridor") or [])[first_corridor:], k)
    if held is not None:                                 # what the solid story can't give (floor.solid): withheld
        _solid_withheld(sp, (parts.get("space") or [])[first_space:], held, whole, named or {})
        return None                                      # its doors' sides and loads: as before (not known)
    return access if routes is not None else None


SLOPED = ("egress_travel_distance", "egress_travel_from_room_door", "egress_travel_in_sleeping_room",
          "common_path_of_travel", *OCCUPIED.values(), "space_common_path", "corridor_dead_end_length")
SLOPE_WORDS = ("lengthened by {pct} for a floor on the story sloped {slope} (the routes are measured in plan; a sloped "
               "floor's path is longer, so never a figure shorter than it is)")


def _slope_factor(story) -> float:
    """How much longer a path may be than its plan on the story's floors: √(1 + s²) for the steepest floor slope read
    (at most 1:20, so at most 1.00125); 1 where every floor is level."""
    s = max((r.slope for r in story.rooms.values() if r is not None), default=0.0)
    return math.sqrt(1 + s * s)


def _lengthen(parts, k) -> None:
    """Every length figure of these parts (SLOPED, and their readings) times k, said beside each."""
    words = SLOPE_WORDS.format(pct=f"{(k - 1) * 100:.3f}%", slope=f"1:{1 / math.sqrt(k * k - 1):.1f}")
    for p in parts:
        for m in SLOPED:
            if isinstance(p["measures"].get(m), (int, float)):
                p["measures"][m] *= k
                p["more"].setdefault("lengthened_for_slope", {})[m] = words
            shown = p["more"].get(m)                     # the figures shown beside it too (review round 1 of #418)
            if isinstance(shown, dict):
                for f in ("figure", "greatest_sample"):
                    if isinstance(shown.get(f), (int, float)):
                        shown[f] *= k
                        p["more"].setdefault("lengthened_for_slope", {})[m] = words
                proved = shown.get(PROVED)                # what is proved of a sampled common path: a travel figure,
                if isinstance(proved, dict) and isinstance(proved.get("at_most"), (int, float)):   # lengthened too
                    proved["at_most"] *= k                # (review round 1 of #606: left flat, a pass under it)
            for r in (p.get("readings") or {}).get(m) or []:
                if isinstance(r.get("value"), (int, float)):
                    r["value"] *= k
                    p["more"].setdefault("lengthened_for_slope", {})[m] = words


LEFT_OUT = "routes_without_left_out"      # the story's `more`: its rooms read, traced without the parts left out
LEFT_OUT_LABEL = ("the rooms read, traced among themselves without the rooms, spaces and doors left out (each never "
                  "walked through): no verdict, and no bound either way (a way through a part left out may be shorter; "
                  "a door left out takes its jambs' 12-in clearance with it, so a route may also run closer than the "
                  "building allows); the story's figures, over rooms left out, aren't known")
LEFT_OUT_UNREACHED = (*UNREACHED, "no_exit_access")   # a room with no route among the rooms read: never "no route"


def _without_left_out(sp, story, r, named) -> None:
    """Where the story's only stops are parts of it left out (floor.without_left_out: a room not read, a room whose
    floor has no slab under it somewhere, an enclosed space with no room, a door not read), its rooms read traced
    among themselves, never through those parts: what is found goes in the story's `more` (each room's travel and the
    exit it reaches, the greatest over the rooms traced beside each part left out), labelled no verdict. Every figure
    of the story and of its rooms stays not measured: a room left out may hold the most remote point, a way through
    one may be shorter, and a door left out takes its jambs' rings with it (review round 1: a route then ran closer to
    the jamb than the building allows, 52.7 ft where the room's own is 53.8), so none is a bound on the room's own."""
    part = without_left_out(story)
    if part is None:
        return
    out = {"label": LEFT_OUT_LABEL,
           "left_out": {pid: {"name": named.get(pid, pid), "why": why} for pid, why in sorted(story.left_out.items())}}
    sp["more"][LEFT_OUT] = out
    if part.stops:
        out["not_traced"] = Stop("story_not_measured", reasons="; ".join(part.stops)).reason
        return
    try:
        routes = StoryRoutes(part, r)
    except Stop as s:
        out["not_traced"] = s.reason
        return
    gone = ", ".join(sorted({named.get(pid, pid) for pid in story.left_out}))

    def why_not(rid, got):                       # a room cut off among the rooms read: never "no route" (round 1:
        if isinstance(got, Stop) and got.key in LEFT_OUT_UNREACHED:   # its way out may be through what was left out)
            return Stop("way_through_left_out", name=part.rooms[rid].name, reason=got.reason, names=gone)
        return got

    def exit_name(e):
        return part.doors[e].name if e in part.doors else part.rooms[e].name if e in part.rooms else e
    out["exits"] = sorted(exit_name(e) for e in routes.exits)
    travel, rooms = {}, {}
    for rid in sorted(part.rooms):
        travel[rid] = t = why_not(rid, _attempt(lambda rid=rid: farthest(_TravelOnly(routes, {rid}))))
        rooms[rid] = {"name": part.rooms[rid].name, "travel": t.reason if isinstance(t, Stop) else _feet(t.figure)}
        if not isinstance(t, Stop) and not isinstance(got := _attempt(lambda t=t: routes.route(t.at)), Stop):
            rooms[rid]["exit_reached"] = exit_name(got.exit_id)
    out["rooms"] = rooms
    # beside each room and space left out (never a door: no one starts in one), the greatest over the rooms traced
    names = {**{rid: part.rooms[rid].name for rid in part.rooms},
             **{pid: named.get(pid, pid) for pid in story.left_out if pid not in story.doors.keys() | story.left_out_doors}}
    left = {pid: Stop("room_left_out", name=names[pid], reason=why) for pid, why in story.left_out.items()
            if pid in names and pid not in part.rooms}
    sp["more"]["egress_travel_distance"] = _over_rooms_measured(story, {**travel, **left}, names)
    sp["more"]["egress_travel_distance"]["label"] += "; " + LEFT_OUT_LABEL
    k = _slope_factor(story)                             # a sloped floor: never a figure shorter than it is (the
    if k > 1:                                            # greatest beside the rooms left out: _lengthen, once)
        for r in rooms.values():
            if isinstance(r["travel"], float):
                r["travel"] *= k
        out["lengthened_for_slope"] = SLOPE_WORDS.format(pct=f"{(k - 1) * 100:.3f}%", slope=f"1:{1 / math.sqrt(k * k - 1):.1f}")


# --- a story measured with its parts left out taken as solid (floor.solid) ---------------------------------------------

SOLID = "routes_solid"                    # the story's `more`: how its routes were measured round the parts left out
SOLID_LABEL = "the rooms read are measured round the parts not read, never through them, their doors kept closed. {how}"
SOLID_EXACT = ("No route can pass through any part not read (each is marked a room no route passes through), so each "
               "room's figures are exact: a pass or a fail. Not given: the exits and paths of a closet, storeroom or "
               "toilet with a door onto one, of a room reached only through such a closet, and of a room with a door "
               "or opening that reaches no exit among the rooms read; and the story's own figures. Each room's "
               "occupant load is its own only.")
SOLID_CEILING = ("A route may pass through a part not read, so a room's common path is given only as the most it can be "
                 "(a pass on an at-most limit holds; a fail needs review), and its exits only where every door of it "
                 "reaches one. Not given: the story's own figures. Each room's occupant load is its own only.")
SPACE_RATIO = "space_exit_remoteness_ratio"   # 1007.1.1 for a space's own exit access doorways (_space_ratio)
SPACE_ROUTED = ("space_exit_count", "space_common_path", SPACE_RATIO, *intervening.MEASURES)   # a space's figures from
SPACE_ROUTED_MORE = ("exit_access", "space_common_path", "exits_reached", work_area.SEPARATE, "served_through",   # the
                     SPACE_RATIO)                                                                                 # routes


def _solid_words(held, named, ids) -> dict:
    names = sorted({named.get(k, k) for k in ids})
    one = len(names) == 1
    return {"names": ", ".join(names), "it": "it" if one else "them", "its": "its" if one else "their",
            "isnt": "isn't" if one else "aren't", "has": "has" if one else "have",
            "which": "which isn't" if one else "which aren't",
            "why": "; ".join(dict.fromkeys(held.gone[k] for k in sorted(ids)))}


def _solid_corridors(found, held, whole, uses, untraced) -> dict:
    """The corridors' widths and dead ends on the solid story (floor.solid): as measured where no route crosses a part
    left out and none beside a corridor has another door (the dead ends' second reading, a door into a room with
    another way out, would read it); else as without routes (each needs review)."""
    def doors_of(g):
        return [d for d in {**whole.doors, **whole.closed}.values() if g in d.sides]
    if held.exact and not any(len(doors_of(g)) > 1 for g in held.gone
                              if any(uses.get(r) == "corridor" for d in doors_of(g) for r in d.sides)):
        return found
    return dead_ends.corridors(whole, uses, None, untraced)


def _solid_withheld(sp, spaces_here, held, whole, named) -> None:
    """What the solid story (floor.solid) can't give, withheld, each reason naming the parts left out:

    - the story's own route figures (travel, common path, exit count, room-door travel, remoteness, travel in a
      sleeping room): its farthest point, or an exit, may lie in a part left out (never worked out: _story_routes'
      own_only);
    - where every part left out is stated end-only (`exact`): a closet, storeroom or toilet with a door onto one (its
      way out may be through it, decision 1a), a room whose every opening is a door into a part left out or such a
      closet (`behind`: a closet off it), and a room with a door or opening that reaches no exit among the rooms
      read (its way out may be through the part, never a count of 0, a fail: review round 1 of #498; a room with no
      door or opening at all keeps its true 0, as on a story read whole: round 2), every route figure; the other
      rooms' figures stand, exact (the rooms a room with a door onto one passes through: not known, as
      intervening.passed says, its reason naming the part);
    - each figure the routes refused: on a room whose way out may run through a part left out (beside one, behind
      one, or reaching no exit with a door or opening), its way out may run through it; on any other, the routes'
      own reason after "measured on the rooms read only" (solid_read_only), always true of what was measured
      (review round 5 of #498: picking which reasons are about the part swung two rounds);
    - and the occupant load of every room on the story: its own only, never the space's (ROUTES_NOT_MEASURED, which
      design_checker.occupant_load reads), as on a story not measured. A part left out has no routes, so whose
      egress passes through which room (1004.2: a room others egress through carries their load) isn't known on the
      whole story: an area with no Room may be anything, and a closet served through a room beside one may itself
      serve a chain (review round 1 of #498, a kitchen's load 5.0 given where the true one is 5.4). Only the rooms
      beside a part would lose the point of nothing; the loads are left as they were before the solid reading;
    - else (a route may cross one): every route figure but the common path, which becomes a ceiling (`bounds`: the
      most it can be, rule_format.parts.under_bounds: a pass only where every value up to it passes), and the exit
      count where every door and opening of the room reaches an exit among the rooms read (more floor only adds
      routes, never takes one away, so each still does) and none is onto a part left out."""
    how = SOLID_EXACT if held.exact else SOLID_CEILING
    sp["more"][SOLID] = {"label": SOLID_LABEL.format(how=how), "exact": held.exact,
                         "left_out": {k: {"name": named.get(k, k), "why": why} for k, why in sorted(held.gone.items())}}
    from model_measurement.interior.enclosed import TOGETHER
    areas = [k for k in held.gone if k not in whole.rooms]   # enclosed areas with no Room: said together, once,
    words = _solid_words(held, named, held.gone)              # never one each (the story's own stop says which)
    if len(areas) >= TOGETHER:
        rooms = sorted({named.get(k, k) for k in held.gone if k in whole.rooms})
        words["names"] = ", ".join(rooms + [f"the {len(areas)} enclosed areas with no Room"])
        words.update(it="them", its="their")
    story_why = Stop("solid_story", **{**words, "why": "; ".join(dict.fromkeys(whole.stops))}).reason
    for m in ROUTE_MEASURES:                             # (none worked out: _story_routes' own_only)
        sp["measures"].pop(m, None)
        sp["not_measured"][m] = story_why
    world = held.story
    for p in spaces_here:
        rid = p["id"]
        room = world.rooms.get(rid)
        if room is None or "maybe" in p:
            continue
        # its occupant load: its own only, never the space's (design_checker.occupant_load), as before: a part left
        # out may send its occupants' egress through it (a closet served through it, an area with no Room)
        p["more"][ROUTES_NOT_MEASURED] = Stop("solid_load", **_solid_words(held, named, held.gone)).reason
        near = [g for g in held.gone if any(rid in d.sides and g in d.sides
                                            for d in {**whole.doors, **whole.closed}.values())]
        common, count = p["measures"].get("space_common_path"), p["measures"].get("space_exit_count")
        shown = p["more"].get("space_common_path") if isinstance(p["more"].get("space_common_path"), dict) else {}
        proved = shown.get(PROVED)                                # its sampled figure's proof, if any (GOD-152), and
        least = shown.get("greatest_sample")                      # a real point's figure, never over the bound
        ways = sum(1 for d in world.doors.values() if rid in d.face) + sum(1 for a, b, _ in world.passages
                                                                         if rid in (a, b))
        # its way out may be through a part left out: never 0 (a room with no door at all keeps its true 0, as on a
        # story read whole: review round 2 of #498)
        behind = rid in held.behind or count == 0 and ways > 0
        # each figure the routes refused (live eval and review rounds 4-5 of #498): on a room whose way out may run
        # through a part left out (beside one, behind one, or reaching no exit with a way out), said so; on any other,
        # the routes' own reason, after "measured on the rooms read only", which is always true of what was measured
        refused = [m for m in SPACE_ROUTED if m not in p["measures"] and m not in (p.get("readings") or {})
                   and isinstance(p["not_measured"].get(m), str)]
        if near:
            why = Stop("solid_beside", name=room.name, **_solid_words(held, named, near)).reason
        elif behind:
            why = Stop("solid_behind", name=room.name, **_solid_words(held, named, held.gone)).reason
        else:
            why = Stop("solid_ceiling", **_solid_words(held, named, held.gone)).reason
        for m in refused:
            said = (why if near or behind
                    else Stop("solid_read_only", reason=p["not_measured"][m],
                              **_solid_words(held, named, held.gone)).reason)
            p["not_measured"][m] = said
        if held.exact and not near and not behind:
            continue                                     # (no way out of it runs through a part left out)
        if held.exact and room.use not in SERVING_USES and not behind:
            # no route crosses a part left out, so a room's way out runs through one only as the room it serves
            # (decision 1a: a closet, storeroom or toilet); any other room's exits and common path are its own. The
            # rooms it passes through: never through a door onto a part left out (intervening.passed), said so
            for m in intervening.MEASURES:
                if m in p["not_measured"]:
                    p["not_measured"][m] = why
            continue
        for m in SPACE_ROUTED:
            if m in p["measures"] or m in (p.get("readings") or {}):
                p["measures"].pop(m, None)
                (p.get("readings") or {}).pop(m, None)
                p["not_measured"][m] = why
        for m in SPACE_ROUTED_MORE:
            p["more"].pop(m, None)
        if p.get("readings") == {}:
            del p["readings"]
        if held.exact:
            continue
        if not near and isinstance(count, int) and count == ways:
            p["measures"]["space_exit_count"] = count        # every way out of it reaches an exit already
            p["not_measured"].pop("space_exit_count", None)
        stated = any("space_common_path" in (p.get(k) or {}) for k in ("confirm", "rests_on", "architect_stated"))
        # a ceiling reads no `confirm`: never beside a reading said on this story, a left-out room's included (the
        # readings are said from the whole story, never the solid one; round 2 of RT-28's review)
        if isinstance(proved, dict):                     # two exits or more: the sampled figure proves nothing, its
            if isinstance(common, (int, float)) and isinstance(proved.get("at_most"), float) and not (
                    isinstance(least, (int, float)) and proved["at_most"] < least):   # its travel figure does
                why = why + "; " + Stop("common_path_at_most_travel", sampled=f"{common:.2f}",
                                        most=f"{proved['at_most']:.2f}", whose=SPACE_TRAVEL).reason
                common = proved["at_most"]
            else:
                common = None
        if (isinstance(common, (int, float)) and math.isfinite(common) and not stated and not _level_readings(whole)
                and not _high_top_readings(whole)):
            p.setdefault("bounds", {})["space_common_path"] = {"at_most": float(common), "why": why}


LEVEL_READING = ("Gordium's reading, to confirm: a change in level of 1/4 in or less is walked as the same floor "
                 "(ICC A117.1 303.2 lets it be vertical; BCNYS 1003.5): {where}")
LEVEL_READINGS = "level_change_readings"   # the building's `more`: each room's change in level walked, by name
# RT-28: a solid standing in a room with a flat top higher than 4 ft, 24 in or more across, is walked round (a loft drawn
# as a generic-model box, reached by a stair): its top is never floor, so the story's most remote point may lie on it
# unmeasured (BCNYS 1017.3, 1006.2.1). Gordium's reading, said beside every figure on the story like the level change's
HIGH_TOP_READING = ("Gordium's reading, to confirm: a thing standing in the room with a flat top higher than 4 ft is "
                    "walked round, its top never measured as floor a person may stand on (a loft or a storage deck on "
                    "it would hold the story's most remote point; BCNYS 1017.3, 1006.2.1): {where}")


# a story's figures a change in level of 1/4 in or less walked never changes: the floor area (its outline's) and what
# the architect states (ratings, smoke partitions), each read whatever is walked
LEVEL_UNTOUCHED = ("space_floor_area", "space_holds_stairs", "space_is_exit", "space_enclosure_rating_hours",
                   "space_enclosure_rating_most_hours", *CORRIDOR_STATED, "moe_door_fire_rating_hours",
                   "moe_door_wall_rating_hours")


def _confirm_level_changes(parts, floor, out) -> None:
    """Where a story's routes walk a change in level of 1/4 in or less as one floor (a room's `level_change_reading`),
    every figure measured on that story (the story's own, each space's, corridor's and door's on it; LEVEL_UNTOUCHED
    aside) stands on that reading: said beside it, to confirm (a pass on it needs review until it is confirmed:
    rule_format.parts). Worked last, so a figure added after the routes (the work area's exits reached, EBCNYS
    804.5.1.1) is held too (the cold reviewer of the quarter-inch PR). The building's `more` lists where, for BCNYS
    1003.5's flag; only stories whose routes are traced (elsewhere nothing is walked)."""
    said, where = {}, []
    for lv, st in sorted(floor.stories.items()):
        if st.stops and getattr(st, "solid", None) is None:   # (floor.solid: measured too)
            continue
        levels, tops = _level_readings(st), _high_top_readings(st)
        words = ([LEVEL_READING.format(where="; ".join(levels))] if levels else []) + (
            [HIGH_TOP_READING.format(where="; ".join(tops))] if tops else [])
        if words:
            said[lv] = "; ".join(words)
            where += levels                              # (BCNYS 1003.5's flag: the level changes alone)
    if not said:
        return
    more = out["building"].setdefault("more", {})
    more[LEVEL_SAID] = said
    if where:
        more[LEVEL_READINGS] = where
    confirm_level_changes(parts, out["building"])


LEVEL_SAID = "level_change_said"          # the building's `more`: {story level: the reading's words}


def confirm_level_changes(parts, building) -> None:
    """The level-change reading (`building`'s more LEVEL_SAID: {level: words}) said, to confirm, on every figure of
    every part on those stories (LEVEL_UNTOUCHED aside). measure() works it last; the checker works it again after it
    adds the figures it works from the routes (design_checker/egress.py: the doors' occupant loads, from whose egress
    passes through them, round 2 of the quarter-inch PR). Saying it twice adds nothing (_say_confirm)."""
    said = ((building or {}).get("more") or {}).get(LEVEL_SAID) if isinstance(building, dict) else None
    if not said:
        return
    for kind in KINDS:
        for part in parts.get(kind) or []:
            words = said.get(part["id"] if kind == "story" else part.get("within"))
            if words is None:
                continue
            for m in sorted({*part["measures"], *(part.get("readings") or {})}):
                if m not in LEVEL_UNTOUCHED:
                    _say_confirm(part, m, words)


def _high_top_readings(story) -> list:
    """Each room of the story with a thing standing in it whose flat top higher than 4 ft is walked round (RT-28), in the
    reader's words: ["Room (1): words"]."""
    return [f"{r.name}: {r.high_top_reading}" for _, r in sorted(story.rooms.items())
            if r is not None and getattr(r, "high_top_reading", None)]


def _level_readings(story) -> list:
    """Each room of the story whose floor has a change in level of 1/4 in or less walked as one floor, in the reader's
    words: ["Room (1): words"]."""
    return [f"{r.name}: {r.level_reading}" for _, r in sorted(story.rooms.items())
            if r is not None and r.level_reading]


def _say_confirm(part, m, said) -> None:
    """Say a reading figure `m` stands on, to confirm, beside any already said for it (rule_format.parts.rows: a pass on
    it needs review until confirmed)."""
    got = part.setdefault("confirm", {})
    old = got.get(m)
    got[m] = said if not old else old if said in old else f"{old}; {said}"


def _say_rests(part, m, said) -> None:
    """Say a reading figure `m` rests on beside any already said for it, never in place of one (merge train 4: a story
    traced by plan alone (#370), through a stair credited at the level of exit discharge (#368) and to a door out
    derived from the model (#367) rests on each; the first one said hid the others, and on the four-unit Level 2 the
    plan-alone line hid that its stairs' doors out were derived)."""
    got = part.setdefault("rests_on", {})
    old = got.get(m)
    got[m] = said if not old else old if said in old else f"{old}; {said}"


PLAN_ONLY = ("Gordium's reading, to confirm: {names} taken to run on between the stories by their rooms stacked in "
             "plan, no flight of theirs drawn between them")
UNTRACED_WITHHELD = ("story_exit_count", "egress_travel_distance", "egress_travel_from_room_door",
                     "egress_travel_in_sleeping_room", "common_path_of_travel", "exit_remoteness_ratio",
                     *OCCUPIED.values(), "space_common_path",   # every figure that routes to an exit (an untraced
                     "space_exit_count", SPACE_RATIO, *intervening.MEASURES)  # stair: 130 ft read where 271 is real, a pass; merge
# train 2: a space's own exit count counted a door reaching only an untraced stair, so EBCNYS 804.6.1.1 could pass on
# two; and the rooms its routes pass (1016.2) end at the stair too, the way on beyond it not read)


def _via_outside(doors, via) -> None:
    """Each door's `moe_door_egress_by_outside_door`: whether the way egress runs through it is read from a door to the
    outside being only a way out (a door out, marked or derived from the model, and a stair's entry door read from its
    door out), so a patio's or yard's occupants coming in through that door would reverse it (1004.7; the coordinator,
    #369: never a pass while occupied outdoor areas aren't ruled out). Measured on every door (a skeptic: left
    unmeasured, it sent doors whose way rests on no outside door to review)."""
    for p in doors if isinstance(doors, list) else []:
        if isinstance(p, dict) and isinstance(p.get("measures"), dict):
            p["measures"]["moe_door_egress_by_outside_door"] = p.get("id") in via
            (p.get("not_measured") or {}).pop("moe_door_egress_by_outside_door", None)


def _say_derived_swings(doors, floor, discharging) -> None:
    """A swing read from a stair's door out derived from the model (its egress side outside, and the stair's entry
    doors' into it) says so, as every figure resting on one does (work_area.DERIVED_DOORS)."""
    derived = getattr(discharging, "derived_doors", frozenset())
    if not derived or not isinstance(doors, list):
        return
    every = {d.id: d for st in floor.stories.values() for d in st.doors.values()}
    stair_rooms = {s for i in derived if i in every for s in every[i].sides if s != OUTSIDE}
    names = {i: [] for i in every}
    for i, d in every.items():
        if i in derived:
            names[i] = [next((st.rooms[s].name for st in floor.stories.values() for s in d.sides
                              if s != OUTSIDE and st.rooms.get(s) is not None), d.name)]
        elif d.exit_kind in ("exit_enclosure", "exit_passageway") and d.exit_id in stair_rooms:
            names[i] = [next((st.rooms[d.exit_id].name for st in floor.stories.values()
                              if st.rooms.get(d.exit_id) is not None), d.exit_id)]
    ground = getattr(discharging, "ground", "") or work_area.GROUND_STATED
    for p in doors:
        got = names.get(p.get("id")) if isinstance(p, dict) else None
        if got and "moe_door_swings_with_egress" in (p.get("measures") or {}):
            p.setdefault("rests_on", {})["moe_door_swings_with_egress"] = work_area.DERIVED_DOORS.format(
                names=f"{got[0]} is", its="its door out", each="it", ground=ground)


def _egress_sides(story, access, derived_doors=frozenset(), via=None, untraced=frozenset()) -> dict:
    """{door id: the side (a room id, or "outside") egress travel goes into through it, or the Stop why that isn't
    known} for each door the story's routes read (section group 6b, 1010.1.2.1: "swing in the direction of egress
    travel"). Known only where the door can carry egress one way alone (review round 1 of section group 6b):

    - A door into an exit enclosure or passageway (the room it enters): into the exit, only where that room has its own
      door to outside on this story marked an exterior exit door at discharge (an unmarked one may be a way in: review
      round 7), or the story has no door to outside at all, so the door can't be the exit's discharge (1028.1's
      discharge through a lobby or corridor runs out of the stair through it). A horizontal exit:
      not known (the routes count it an exit for the rooms on both its sides; it is often used both ways, 1026). An
      exterior exit door at the level of exit discharge: outside; any other exit door with outside on one side (a
      stair's door onto an occupiable roof, whose occupants egress into the stair: 1004.7): not known.
    - Any other door to outside (not marked an exit): not known. Only a door marked an exterior exit door at the level
      of exit discharge surely leads out (exits are marked, never guessed); an unmarked one may be a patio's, an
      exterior walkway's or a balcony's way in, on any story, the building's lowest included where the model holds only
      some of its stories (review rounds 4 to 6).
    - Any other: away from the one room whose exit access it is (a door from which a route reaches an exit without
      coming back into the room), only where that room is stated end-only (sleeping, an end-only use, lockable, or
      pass_through stated false: `end_only_stated`), so no one else's route runs back through the door into it (a
      corridor's occupants crossing a lobby to its own front door); a room whose crossing isn't stated may be crossed
      (review rounds 1 and 2).

    Else not known; a story whose routes aren't measured: every door not known."""
    out = {}
    outside_doors = {d.id for d in story.doors.values() if OUTSIDE in d.sides}
    unclear = lambda d: Stop("egress_side_unclear", name=d.name)
    for d in story.doors.values():
        if access is None:
            out[d.id] = Stop("story_not_measured", reasons="; ".join(story.stops))
            continue
        if d.exit_kind:
            if OUTSIDE in d.sides:                   # only an exterior exit door at discharge surely leads out (round 3:
                via.add(d.id) if via is not None else None
                out[d.id] = OUTSIDE if d.exit_kind == "exterior_at_discharge" else unclear(d)   # a roof's door
            elif d.exit_kind in ("exit_enclosure", "exit_passageway") and d.exit_id in d.sides:
                own_outside = any(d.exit_id in story.doors[o].sides and (story.doors[o].exit_kind == "exterior_at_discharge"
                                  or o in derived_doors) for o in outside_doors)   # round 7: an unmarked one may be a
                                                                # way in; a door out derived from the model is its own
                out[d.id] = d.exit_id if (own_outside or not outside_doors) and d.exit_id not in untraced                     else unclear(d)                  # (#364: a stair not traced to its door out may bring people down
                if own_outside and outside_doors and d.exit_id not in untraced:   # through it; #369: its way read from
                    via.add(d.id) if via is not None else None   # the stair's door out, a patio's occupants may come in)
            else:
                out[d.id] = unclear(d)
            continue
        if OUTSIDE in d.sides:                       # round 4: only an exit's own way out (a balcony's door back in)
            out[d.id] = OUTSIDE if d.id in derived_doors else unclear(d)   # (a stair's door out derived from the
            via.add(d.id) if via is not None else None
            continue                                 # model: its discharge, outside)
        rooms = [s for s in d.sides if s != OUTSIDE]
        if any(isinstance(access.get(s), Stop) for s in rooms):
            out[d.id] = unclear(d)
            continue
        from_ = [s for s in rooms if d.id in (access.get(s) or {})]
        room = story.rooms.get(from_[0]) if len(from_) == 1 else None
        out[d.id] = next(s for s in rooms if s != from_[0]) if room is not None and room.end_only_stated else unclear(d)
    return out


UNREAD_MODEL = "rooms not read"                  # the unread parts' ids (unique across every kind, as every part's)
AS_CORRIDOR = " (as a corridor)"


def _host_words(description) -> str | None:
    """Why the host left `rooms` out, in its own words (`rooms_not_read`: "No rooms are drawn", "the Rooms are in phase
    Existing; Gordium checks the last phase, New Construction"), joined; None where it gives none."""
    got = description.get("rooms_not_read") if isinstance(description, dict) else None
    words = [" ".join(w.split()) for w in got if isinstance(w, str) and w.strip()] if isinstance(got, list) else []
    # inside a sentence: "No rooms are drawn" reads "no rooms are drawn" (a capital that starts a name is kept)
    words = [w[0].lower() + w[1:] if len(w) > 1 and w[1].islower() else w for w in words]
    return "; ".join(dict.fromkeys(words)) or None


def _unread(pid, name, within, why, kinds, parts) -> None:
    for kind in kinds:
        p = _part(pid + ("" if kind == "space" else AS_CORRIDOR), name, within)
        p[UNREAD] = why
        parts[kind].append(p)


def stated_roomless(description) -> set:
    """The levels the architect states hold no room: marked no story (`all_levels[].not_a_story` true: a roof, a
    datum) or no rooms on the level (`all_levels[].no_rooms` true, Gordium: No rooms on this level: a garage level, a
    roof). A level so marked with nothing drawn on it holds no room nobody drew (the architect's statement), so it adds
    no unread part and its story isn't "no room drawn"."""
    given = description.get("all_levels") if isinstance(description, dict) else None
    return {_level_key(lv.get("id")) for lv in given if isinstance(lv, dict) and _level_key(lv.get("id")) is not None
            and (lv.get("not_a_story") is True or lv.get("no_rooms") is True)} if isinstance(given, list) else set()


def _level_key(value):
    """A level's id as the description may give it: text with something in it, or a whole number (never a yes/no)."""
    return value if isinstance(value, str) and value.strip() or type(value) is int else None


def unread_parts(description, floor, parts, whole=None) -> None:
    """The rooms the model has, or may have, that the routes didn't read, as `unread` space and corridor parts
    (rule_format.parts: every rule over spaces or corridors needs review in their words, whatever its applies_when, and
    neither kind is ever "none" for want of them; the no-rooms fix, 2026-12-01). `whole`: the description with its
    outdoor rooms (a porch, deck, balcony or terrace: outdoor.indoors), for its levels' ticks; a level holding only an
    outdoor room is a level with no indoor room drawn (an upper balcony's level may be a floor drawn only outside: review
    round 4), so it keeps its placeholder until the architect ticks it.

    - no room read at all: `rooms` left out, not a list of entries, an entry with no id, an empty list (nothing drawn
      yet), or no room placed on any story because the reading stopped first (no levels, an id given twice, units
      Gordium doesn't read): one of each for the model, in the host's words for why (`rooms_not_read`) where it left
      `rooms` out, else the floor reading's;
    - else, a room on no story read (its level not one of `levels`): one per room, a space unless it is marked a
      corridor, a corridor too unless its `use` is another word; and a story with no indoor room drawn on it (a deck
      alone is none) and no enclosed space with no room (those are `maybe` parts already), not stated to hold none (`stated_roomless`):
      one of each for the story.

    Only an unread part is added: a story's rooms read are its spaces and corridors, as before."""
    rooms = description.get("rooms")
    readable = isinstance(rooms, list) and all(isinstance(r, dict) and isinstance(r.get("id"), str) and r["id"].strip()
                                               for r in rooms)
    placed = {rid for story in floor.stories.values() for rid in story.rooms}
    if not readable or not rooms or (not placed and floor.stops):
        whole_ = whole if isinstance(whole, dict) else description
        if rooms is None:
            why = _host_words(description) or "the model sends none"
        elif rooms == []:                               # a deck alone is drawn: no indoor room (review round 3)
            why = "no indoor room is drawn" if _listed(whole_, "rooms") else "no room is drawn yet"
        else:
            why = "; ".join(floor.stops) or "the model's rooms can't be read"
        _unread(UNREAD_MODEL, "Rooms", None, Stop("unread_model", reason=why).reason, ("space", "corridor"), parts)
        return
    seen = set()
    for r in rooms:
        rid = r["id"]
        if rid in placed or rid in seen:
            continue
        seen.add(rid)
        use = r.get("use")
        kinds = ("corridor",) if use == "corridor" else ("space",) if isinstance(use, str) and use in USES else \
            ("space", "corridor")
        lv = r.get("level")
        said = Stop("no_level", what="room", name=name_of(r)).reason if lv is None else \
            Stop("level_unknown", what="room", name=name_of(r), level=lv).reason \
            if not isinstance(lv, str) or lv not in floor.stories else "; ".join(floor.stops) or "it isn't read"
        why = Stop("unread_off_plan", name=name_of(r)).reason if r.get("on_plan") is False else \
            Stop("unread_room", name=name_of(r), reason=said).reason
        _unread(rid, name_of(r), None, why, kinds, parts)
    whole = whole if isinstance(whole, dict) else description
    unknown = {u.get("level") for u in _listed(description, "unknown_spaces")     # (a level that isn't text: none
               if isinstance(u, dict) and isinstance(u.get("level"), str)}         # of the stories', never a crash)
    for level, story in floor.stories.items():
        if not story.rooms and level not in unknown | stated_roomless(whole):
            _unread(f"{level} (no rooms)", story.name, level, Stop("unread_story", name=story.name).reason,
                    ("space", "corridor"), parts)


def _maybe_parts(u, level, parts) -> None:
    name = name_of(u)
    for kind, suffix in (("space", ""), ("corridor", " (as a corridor)")):
        p = _part(f"{u.get('id')}{suffix}", name, level)
        p["maybe"] = Stop("maybe_kind", name=name, kind=kind).reason
        p["more"]["enclosed_areas"] = [u.get("id")]      # (one card for every such area: design_checker.panel_data)
        parts[kind].append(p)


def _feet(x) -> float:
    return float(x) / FOOT


def _xy(p) -> list:
    return [round(_feet(p[0]), 4), round(_feet(p[1]), 4)]


def _drawn(route) -> list:
    """A route's pieces in feet, to draw it."""
    out = []
    for q in route.pieces:
        if q[0] == "line":
            out.append({"line": [_xy(q[1]), _xy(q[2])]})
        else:
            out.append({"arc": {"centre": _xy(q[1]), "radius": round(_feet(q[2]), 4),
                                "start_deg": round(math.degrees(q[3]), 4), "sweep_deg": round(math.degrees(q[4]), 4)}})
    return out


def _figure(remote) -> dict:
    return {"figure": _feet(remote.figure), "greatest_sample": _feet(remote.greatest), "at": _xy(remote.at),
            "from": remote.part, "clear_floor_bound": _feet(remote.floor_bound),
            "next_to_rings_bound": None if remote.near_rings_bound is None else _feet(remote.near_rings_bound),
            "clusters": [{"rings": [_xy(c) for c in k.rings], "edge_greatest": _feet(k.edge_greatest),
                          "margin": _feet(k.margin), "how": k.how, "bound": _feet(k.bound)} for k in remote.clusters],
            "samples": remote.samples}


def _try(part, name, work):
    try:
        return work()
    except Stop as s:
        part["not_measured"][name] = s.reason
        return None


def _area_exits(story) -> list:
    """[(rooms, {exit}, [unsure room names], {exit id as entered})]: for each area of the story
    (floor.Story.exit_areas), the exits its rooms' doors and openings lead into (an opening into an exit room too, a
    skeptic), joined exit rooms as one; and the same exits by their own ids (merge train 3: for _distinct_exits, which
    joins them again with the stairs merging below, each exit room's own trace read)."""
    entered = {d.exit_id for d in story.doors.values() if d.exit_kind in ENTERED_EXITS and d.exit_id in d.sides}
    out = []
    listed = getattr(story, "exit_areas", None) or []
    shared = {r for i, (_, ends) in enumerate(listed) for r in ends
              if any(r in other for j, (_, other) in enumerate(listed) if j != i)}   # (round 4: a lobby joining two
    for rooms, ends in listed:                                                   # halves, its crossing not stated)
        raw = {d.exit_id for d in story.exits() if set(d.sides) & rooms}
        raw |= {x for a, b, _ in story.passages for x in (a, b) if x in entered and {a, b} & rooms}
        got = {story.exit_alias.get(x, x) for x in raw}
        unsure = sorted(story.rooms[r].name for r in ends if not story.rooms[r].end_only_stated
                        and (r in shared or any(d.exit_kind for d in story.doors.values() if r in d.sides)))
        out.append((rooms, got, unsure, raw))
    return out


def _story_routes(sp, story, routes, uses, items, access, untraced=frozenset(), discharging=None, own_only=False) -> dict:
    """The story's route figures, and each space's own common path (returned); `own_only` (a story measured round its
    parts left out, floor.solid: its own figures are withheld) the spaces' alone."""
    if own_only:
        return {rid: _attempt(lambda rid=rid: story_figure(routes, rooms={rid}))
                for rid in sorted(k for k, v in story.rooms.items() if v is not None and uses.get(k) != "corridor")}
    m, more = sp["measures"], sp["more"]
    areas = _area_exits(story)                    # each area's own exits (1006.3.3: "all spaces ... shall have
    apart = len({frozenset(x) for _, x, _, _ in areas}) > 1   # access"): where areas reach different numbers (an
    unsure = sorted({n for _, _, u, _ in areas for n in u})   # office behind a stair, a room with no way in), whether
    counts = [_distinct_exits(story.level, raw, discharging, story.exit_alias) for _, _, _, raw in areas]   # each
    if untraced:                                 # a stair not traced to its door out may not be an exit at all
        sp["not_measured"]["story_exit_count"] = Stop("exits_not_traced", names=_room_names(story, untraced)).reason
    elif unsure:                                  # reaches enough is per space (1006.2.1 may allow one exit): a
        sp["not_measured"]["story_exit_count"] = Stop("exits_end_room_unknown", rooms=", ".join(unsure)).reason
    elif len(set(counts)) > 1:                    # person's check, never the story's count; a room beside an area
        k = min(range(len(areas)), key=lambda i: (counts[i], sorted(areas[i][0])))   # holding an exit, whether routes
        sp["not_measured"]["story_exit_count"] = Stop(   # may cross it not stated: not known (a skeptic: a lobby with
            "exits_by_area_count", rooms=", ".join(sorted(story.rooms[r].name for r in areas[k][0])),   # the front
            n=counts[k]).reason                   # door, its pass-through left out, read 1)
    else:                                         # merging below (#357) or joined on the story (#360): one exit
        m["story_exit_count"] = counts[0] if areas else _distinct_exits(story.level, routes.exits, discharging,
                                                                        story.exit_alias)
    travel = _try(sp, "egress_travel_distance", lambda: farthest(routes))
    if travel is not None:
        m["egress_travel_distance"] = _feet(travel.figure)
        more["egress_travel_distance"] = _figure(travel)
        more["egress_travel_distance"]["route"] = _drawn(routes.route(travel.at))
    else:
        more["egress_travel_distance"] = _over_rooms_measured(story, {
            rid: _attempt(lambda rid=rid: farthest(_TravelOnly(routes, {rid})))
            for rid in sorted(k for k, v in story.rooms.items() if v is not None)})
    figures = {}                                  # each space's own common path, or why not (its values kept)
    for rid in sorted(k for k, v in story.rooms.items() if v is not None and uses.get(k) != "corridor"):
        try:
            figures[rid] = story_figure(routes, rooms={rid})
        except Stop as s:
            figures[rid] = s
    _common(sp, story, routes, uses, figures, "common_path_of_travel", None)
    left_out = sorted(k for k, v in story.rooms.items() if v is not None and v.not_occupied)
    _occupied(sp, story, routes, uses, figures, left_out)
    got = _try(sp, "exit_remoteness_ratio", lambda: straight.ratio(story)) if not apart else None
    if apart:                                     # areas reaching different exits: the story's pairs of exits
        sp["not_measured"]["exit_remoteness_ratio"] = Stop("exits_by_area").reason   # aren't each area's
    if got is not None and _exits_merge_below(story, routes, discharging):
        sp["not_measured"]["exit_remoteness_ratio"] = Stop("exits_merge_below").reason   # round 2: the farthest pair
        got = None                                                                         # may be one exit
    if got is not None:
        far, across, ratio = got
        m["exit_remoteness_ratio"] = float(ratio)
        more["exit_remoteness_ratio"] = {"nearest_edges": _feet(far.length), "door_centres": _feet(far.centres),
                                         "exits": list(far.exits), "doors": list(far.doors),
                                         "diagonal": _feet(across.length), "diagonal_ends": [_xy(p) for p in
                                                                                             across.corners]}
    worst, why, stopped = None, None, {}
    for rid, doors in access.items():
        if rid in left_out:                       # decision 1b: a room nobody occupies is no start (NFPA 7.6.1(1))
            continue
        if isinstance(doors, Stop) or not doors:
            stop = doors if isinstance(doors, Stop) else Stop("no_exit_access", name=story.rooms[rid].name)
            why = why or stop.reason
            stopped[rid] = {"name": story.rooms[rid].name, "why": stop.reason, "stop": stop.key}
            continue
        for did, d in doors.items():
            if d is not None and (worst is None or d > worst[0]):
                worst = (d, rid, did)
    if why or worst is None:
        sp["not_measured"]["egress_travel_from_room_door"] = why or Stop("no_room_doors").reason
        if stopped:                               # every room it stops at, by id, each with its stop's key: the panel's
            sp["more"]["egress_travel_from_room_door"] = {"room_ids_not_measured": stopped}   # (never a figure)
    else:
        m["egress_travel_from_room_door"] = _feet(worst[0])
        more["egress_travel_from_room_door"] = {"room": worst[1], "door": worst[2]}
    sleeping = [rid for rid, room in story.rooms.items() if room is not None and (items.get(rid) or {}).get("sleeping")]
    if not sleeping:
        m["egress_travel_in_sleeping_room"] = 0.0
        return figures
    worst = 0.0
    for rid in sorted(sleeping):
        doors = access.get(rid)
        if isinstance(doors, Stop):
            sp["not_measured"]["egress_travel_in_sleeping_room"] = doors.reason
            return figures
        got = _try(sp, "egress_travel_in_sleeping_room", lambda: _in_room(story, routes, rid, doors or {}))
        if got is None:
            return figures
        worst = max(worst, got)
    m["egress_travel_in_sleeping_room"] = _feet(worst)
    return figures


def _common(sp, story, routes, uses, figures, name, rooms) -> None:
    """The story's common path (decision 5) over `rooms` (None: every room), under `name`, or why not: a room among
    them whose own figure stopped stops it (its reason; the greatest over the rooms measured in `more`)."""
    m, more = sp["measures"], sp["more"]
    within = (lambda k: True) if rooms is None else (lambda k: k in rooms)
    stopped = [f for k, f in figures.items() if isinstance(f, Stop) and within(k)]
    common = None if stopped else _try(sp, name, lambda: story_figure(routes, rooms=rooms))
    if stopped:
        sp["not_measured"][name] = stopped[0].reason
        corridors = {rid: _attempt(lambda rid=rid: story_figure(routes, rooms={rid}))
                     for rid in sorted(k for k, v in story.rooms.items()
                                       if v is not None and uses.get(k) == "corridor" and within(k))}
        more[name] = _over_rooms_measured(story, {**{k: f for k, f in figures.items() if within(k)}, **corridors})
    if common is not None:
        m[name] = _feet(common.figure)
        more[name] = _figure(common)
        pair = at_point(routes, common.at)
        more[name].update(exits=list(pair.exits), routes=[_drawn(x) for x in pair.routes])


def _occupied(sp, story, routes, uses, figures, left_out) -> None:
    """Decision 1b: NFPA's travel and common path, from the points of the rooms not marked `not_occupied` only. With
    none marked, the same figures as the IBC's (copied: the same walk); every room marked, not measured (no point to
    start from, never 0); else measured over the others, and `architect_stated` says which rooms were left out, for
    every row reading these figures (or the room-door travel, which leaves out their doors) to show: the architect's
    statement, never hidden."""
    m, more, gone = sp["measures"], sp["more"], sp["not_measured"]
    if not left_out:
        for ibc, nfpa in OCCUPIED.items():
            if ibc in m:
                m[nfpa] = m[ibc]
            if ibc in gone:
                gone[nfpa] = gone[ibc]
            if ibc in more:
                more[nfpa] = copy.deepcopy(more[ibc])
        return
    names = [story.rooms[k].name for k in left_out]
    words = LEFT_OUT_WORDS.format(n=len(names), s="" if len(names) == 1 else "s", names=", ".join(names))
    sp.setdefault("architect_stated", {}).update(        # (the unit marks' words may be there: kept)
        {name: words for name in (*OCCUPIED.values(), "egress_travel_from_room_door")})
    occupied = {k for k, v in story.rooms.items() if v is not None and not v.not_occupied}
    if not occupied:
        for nfpa in OCCUPIED.values():
            gone[nfpa] = Stop("none_occupied").reason
        return
    name = OCCUPIED["egress_travel_distance"]
    travel = _try(sp, name, lambda: farthest(_TravelOnly(routes, occupied)))
    if travel is not None:
        m[name] = _feet(travel.figure)
        more[name] = _figure(travel)
        more[name]["route"] = _drawn(routes.route(travel.at))
    else:
        more[name] = _over_rooms_measured(story, {rid: _attempt(lambda rid=rid: farthest(_TravelOnly(routes, {rid})))
                                                  for rid in sorted(occupied)})
    _common(sp, story, routes, uses, figures, OCCUPIED["common_path_of_travel"], occupied)
    for nfpa in OCCUPIED.values():                # the rooms left out, beside each figure drawn
        more.setdefault(nfpa, {})["left_out"] = names


def _attempt(work):
    try:
        return work()
    except Stop as s:
        return s


def _over_rooms_measured(story, by_room: dict, names: dict | None = None) -> dict:
    """Where the story's figure is a stop because some rooms aren't measured (no route, or another stop such as a
    tie not worked out: each room's own reason is given, never called "no route" unless it is): the greatest over
    the rooms that are,
    labelled as no verdict (the measure stays not measured, so every rule reading it needs review), for an eval to
    set beside a hand-checked sheet. Each room's own figure is decision 3's bound over its points."""
    good = {rid: f for rid, f in by_room.items() if not isinstance(f, Stop)}
    stopped = {rid: f.reason for rid, f in by_room.items() if isinstance(f, Stop)}
    name = (lambda rid: names[rid]) if names is not None else (lambda rid: story.rooms[rid].name)
    listed = ", ".join(name(rid) for rid in sorted(stopped)) or "none"
    out = {"label": f"greatest over the rooms measured; not a verdict, since {listed} isn't measured (each room's "
                    f"reason in rooms_not_measured)",
           "rooms_not_measured": {name(rid): why for rid, why in sorted(stopped.items())},
           # the same rooms by id (two rooms may share a name), each with its stop's key ("no_route", …): what the
           # panel selects and groups by (design_checker.panel_data), never a figure
           "room_ids_not_measured": {rid: {"name": name(rid), "why": by_room[rid].reason,
                                           "stop": by_room[rid].key} for rid in sorted(stopped)}}
    if good:
        rid, best = max(good.items(), key=lambda x: x[1].figure)
        out.update(figure=_feet(best.figure), room=name(rid), room_id=rid, at=_xy(best.at),
                   greatest_sample=_feet(best.greatest), rooms=len(good))
    return out


def _outside_outline(story, items, reader, spaces=()) -> tuple:
    """(the rooms the story's inner outline doesn't hold to within straight.SLACK, the rooms whose shape can't be read
    to tell), each name once, sorted (GOD-172, GOD-173): the rooms the routes read, as straight.outside_inner finds them
    (the diagonal's own check); and each one they don't read by the outline its floor area is measured from (`floor`,
    else `area_outline`: _floor_area), so every room whose area counts against the story's is checked. A room on the
    plan with neither outline readable (a self-crossing floor, none drawn) has no area measured, so its load isn't
    worked out and the area left outside the rooms is never made smaller by it (the occupant loads read the first list
    alone); but it may lie anywhere, so the story's own areas, measured from its outline, aren't known with it (the
    second list, outline_areas in the checker). An enclosed space with no room drawn in it (`spaces`, the story's
    unknown_spaces) is a part of the story too: checked by its outline where one is given, else its shape isn't read
    (GOD-173 review round 2). A room off the plan (`on_plan` false: not enclosed, redundant or unplaced) has no floor of
    its own for the story's area to miss, so it isn't checked."""
    inside = story.inner.buffer(straight.SLACK)
    out, unread = set(straight.outside_inner(story)), set()
    for rid, room in story.rooms.items():
        if room is not None:
            continue
        item = (items or {}).get(rid)
        if not isinstance(item, dict):
            unread.add(rid)
            continue
        if item.get("on_plan") is False:
            continue
        name = name_of(item)
        key = ("floor" if item.get("floor") is not None
               else "area_outline" if item.get("area_outline") is not None else None)
        if key is None or reader is None:
            unread.add(name)
            continue
        try:
            shape = reader.outline(item[key], "the room's area outline")
        except InteriorStop:
            unread.add(name)
            continue
        if not inside.covers(shape):
            out.add(name)
    for space in spaces:
        name = name_of(space)
        if space.get("outline") is None or reader is None:
            unread.add(name)
            continue
        try:
            shape = reader.outline(space["outline"], "the enclosed space's outline")
        except InteriorStop:
            unread.add(name)
            continue
        if not inside.covers(shape):
            out.add(name)
    return sorted(out), sorted(unread - out)


SLIVER_NOISE = 1e-6   # sq ft (0.000144 sq in): an outline drawn on the inner outline differs from it by float error alone


def _beyond_outline(story, items, reader) -> dict:
    """{room id: the sq ft of its area's outline past the story's inner outline}, for each room on the story the
    outline holds to within straight.SLACK yet not exactly (GOD-174): a room's area (`space_floor_area`, _floor_area) is
    its whole outline, from `floor` else `area_outline`, so a room drawn up to SLACK past the exterior walls' inside
    faces (rounding, a finish face) has that sliver in its area though the story's gross floor area (the inner
    outline's) doesn't take it in. The area the occupant loads leave outside every room (the story's gross floor area
    less its rooms' areas) then reads short by it, so it is added back there (occupant_load: up to about 2.4 people at
    7 sq ft along 400 ft of wall, never fewer counted). Only rooms with an area of their own are given (on the plan,
    an outline read); a room named outside the outline (_outside_outline) leaves the story no share at all, so none is
    worked out then. Rooms with no sliver are left out."""
    out = {}
    for rid in story.rooms:
        item = (items or {}).get(rid)
        if not isinstance(item, dict) or item.get("on_plan") is False or reader is None:
            continue
        key = ("floor" if item.get("floor") is not None
               else "area_outline" if item.get("area_outline") is not None else None)
        if key is None:
            continue
        try:
            shape = reader.outline(item[key], "the room's area outline")
        except InteriorStop:
            continue
        past = shape.difference(story.inner).area / SF
        if past > SLIVER_NOISE:                 # a room drawn to the outline leaves float noise, never a sliver
            out[rid] = past
    return out


EDGE_NOISE = 1e-5     # in: an exported coordinate's float error (Revit's feet to 15 digits, far under 1e-5 in)


def _overlapping(story, items, reader) -> dict | str:
    """{room id: the sq ft of its area's outline that another room's outline on the story also takes in}, for each room
    whose outline overlaps another's by more than float noise (GOD-194): each room's area (`space_floor_area`,
    _floor_area) is its whole outline, from `floor` else `area_outline`, so floor two rooms both take in is counted in
    each, and the area the occupant loads leave outside every room (the story's gross floor area less its rooms'
    areas) reads short by it, while whose floor it is (at whose factor) can't be told. Read from the same outlines as
    the areas, every room on the plan with one (the routes' own check, floor._zones, reads only the rooms they route
    through, and only past 1/16 in along a room's edge); float error along a shared edge (EDGE_NOISE) isn't an
    overlap. Rooms overlapping none are left out. OVERLAP_UNREAD where a room on the plan has no outline read (none
    drawn, a curved or self-crossing one) beside another room: whether it overlaps one can't be told (review round 4:
    a corridor of no load drawn over a net room, unread, left the story counted under a reading of it)."""
    if reader is None:
        return {}
    shapes, unread = {}, False
    for rid in story.rooms:
        item = (items or {}).get(rid)
        if isinstance(item, dict) and item.get("on_plan") is False:
            continue                            # off the plan: no floor of its own
        key = (None if not isinstance(item, dict) else "floor" if item.get("floor") is not None
               else "area_outline" if item.get("area_outline") is not None else None)
        if key is None:
            unread = True
            continue
        try:
            shapes[rid] = reader.outline(item[key], "the room's area outline")
        except InteriorStop:
            unread = True
    if unread and shapes:
        return OVERLAP_UNREAD
    out, ids = {}, sorted(shapes)
    for i, a in enumerate(ids):
        for b in ids[i + 1:]:
            both = shapes[a].intersection(shapes[b]).area / SF
            # rooms drawn meeting on a shared line differ by float error alone: an exported coordinate's along the
            # shorter room's edge (review round 1), never a room's worth of floor
            if both > max(SLIVER_NOISE, EDGE_NOISE * min(shapes[a].length, shapes[b].length) / SF):
                out[a] = out.get(a, 0.0) + both
                out[b] = out.get(b, 0.0) + both
    return out


def _on_no_story(items: dict, unknown: list, stories: dict) -> list:
    """The rooms and enclosed spaces with no room drawn in them that no story holds, by name, sorted (GOD-173 review
    round 5): a room on the plan whose level is missing or isn't one of the stories (no_level, level_unknown), an
    enclosed space with no such level. Each is a part of the building whose floor no story's outline is checked
    against, so it may lie outside one: every story's area, measured from its outline, may then be too small. A room
    off the plan (`on_plan` false) has no floor of its own to count (_outside_outline). A room on a story's level that
    the floor reading didn't place (it stopped first: an id given twice) is left to that reading's own reason, never
    said to have no level (round 6)."""
    held = {rid for story in stories.values() for rid in story.rooms}
    rooms = {name_of(r) for rid, r in items.items() if rid not in held and r.get("on_plan") is not False
             and (not isinstance(r.get("level"), str) or r.get("level") not in stories)}
    spaces = {name_of(u) for u in unknown if not isinstance(u.get("level"), str) or u.get("level") not in stories}
    return sorted(rooms | spaces)


def _story_areas(sp, story, uses, unknown, items=None, building=None, reader=None, spaces=()) -> None:
    if story.inner is not None:                 # 202 FLOOR AREA, GROSS: within the inside perimeter of the exterior
        sp["measures"]["story_gross_floor_area"] = story.inner.area / SF   # walls (the outlines have no courts in them)
        try:                                    # a room outside that outline isn't in its area (GOD-172)
            out, unread = _outside_outline(story, items, reader, spaces)
        except (ValueError, ShapelyError):
            out, unread = OUTSIDE_UNREAD, []
        if out:
            sp["more"][ROOMS_OUTSIDE] = out
        if unread:                              # nor is it known to hold a room whose shape isn't read (GOD-173)
            sp["more"][ROOMS_SHAPE_UNREAD] = unread
        if not out:                             # the slivers past the outline of the rooms it holds (GOD-174)
            try:
                beyond = _beyond_outline(story, items, reader)
            except (ValueError, ShapelyError):
                beyond = None
            if beyond is None:
                sp["more"][ROOMS_OUTSIDE] = OUTSIDE_UNREAD
            elif beyond:
                sp["more"][ROOMS_BEYOND] = beyond
    else:
        sp["not_measured"]["story_gross_floor_area"] = Stop(
            "outline_needed", reason=story.outline_stop or "no outline is given for it").reason
    try:                                        # floor two rooms both take in (GOD-194), outline or none (review
        lap = _overlapping(story, items, reader)   # round 1: a story's count of net rooms needs no outline)
    except (ValueError, ShapelyError):
        lap = OVERLAP_UNREAD
    if lap:
        sp["more"][ROOMS_OVERLAP] = lap
    got = _try(sp, "story_building_area", lambda: areas.building_area(story))
    if got is not None:
        _readings(sp, "story_building_area", [(x.value / SF, x.question, x.answer) for x in got],
                  "; ".join(f"{x.value / SF:.1f} sf {_words(x.answer, 'the exterior walls')}" for x in got))
    # a room with no use marked whose function settles one (room_use.py) counts in the areas by that reading, and
    # every row reading an area it reaches shows the reading beside it and never passes on it (`confirm`: a pass
    # waits on the reading, a fail stands with the reading said). Never kinder than no use (needs review): the areas
    # are read only by limits on them (BCNYS 508.2.3, the storage area at most 10% of the story; Maine's day care
    # load at least the area / 35), so the reading can only hold a pass or show a fail (the coordinator's check of
    # every reader of a room's use, 2026-12-02)
    items = items or {}
    read = {rid: room_use.read_use(items.get(rid)) for rid in story.rooms if uses.get(rid) is None}
    read = {rid: u for rid, u in read.items() if u}
    told = {**uses, **read}
    said = room_use.readings([items[rid] for rid in sorted(read)]) if read else None
    exits, unsure = set(), set()                # the rooms that are themselves exits, and those that may be
    for rid in story.rooms:
        try:
            if _is_exit(story, rid):
                exits.add(rid)
        except Stop:
            unsure.add(rid)
    groups = (building or {}).get("occupancy_groups") if isinstance(building, dict) else None
    # Gordium: Covered areas without walls (a carport, open parking under the floor above): outside the outline
    unwalled = building.get("unwalled_covered_areas") if isinstance(building, dict) else None

    on_mark = []                                # the rooms the storage area takes as none on Not occupied alone

    def accessory():                            # GOD-129: only where no room may be an accessory occupancy but storage
        on_mark.extend(areas.only_storage_accessory(story, told, unknown, exits, unsure, groups, unwalled, read))
        return areas.accessory_area(story, told, unknown)
    got = _try(sp, "story_accessory_area", accessory)
    # a room read Accessory storage from Accessory storage or mechanical equipment room may be a mechanical room,
    # no storage (the cold review's finding 4, 2026-12-02: Europa's Furnace (30)): counted, the storage area could fail
    # on a reading; left out, it could pass on one. Neither: the storage area waits on its Gordium: Use
    machine = sorted(rid for rid in read if room_use.function_of(items.get(rid)) == room_use.MECHANICAL)
    if got is not None and machine:
        got = None
        first = items[machine[0]]
        sp["not_measured"]["story_accessory_area"] = Stop("area_use_read_mechanical", name=name_of(first),
                                                          reading=room_use.reading(first)).reason
        sp["more"]["story_accessory_area"] = {work_area.UNMARKED: machine}
    if got is not None:
        _readings(sp, "story_accessory_area", [(x.value / SF, x.question, x.answer) for x in got],
                  "; ".join(f"{x.value / SF:.1f} sf {_words(x.answer, 'their walls')}" for x in got))
        if said:
            sp.setdefault("confirm", {})["story_accessory_area"] = said
    _net_floor_area(sp, story, told, unknown, said, exits, unsure)
    # the rooms the architect marks not occupied that the two areas take as no occupancy (the storage area as no
    # accessory occupancy, the net area's most as no occupied area): said beside every row reading them, as decision
    # 1b's NFPA figures are (#596's review round 1: a 508.2.3 pass resting on the mark, never hidden)
    left = areas.net_left_on_mark(story, told, exits, unsure)     # the very rooms the most leaves out on the mark
    # each figure names only the rooms its own value rests on the mark for (#596's review round 5: a mechanical room
    # stated Workroom is no storage whatever the mark, so the storage area doesn't rest on it)
    for name, rooms in (("story_accessory_area", sorted(on_mark)), ("story_net_floor_area", left)):
        if rooms and (name in sp["measures"] or name in (sp.get("readings") or {})):
            names = [story.rooms[k].name for k in rooms]
            sp.setdefault("architect_stated", {})[name] = LEFT_OUT_WORDS.format(
                n=len(names), s="" if len(names) == 1 else "s", names=", ".join(names))
    got = _try(sp, "story_day_care_net_area", lambda: areas.day_care_net_area(story, told, unknown))
    if got is not None:
        sp["measures"]["story_day_care_net_area"] = got / SF
        sp["more"]["computed_day_care_occupant_load"] = got / SF / areas.DAY_CARE_FACTOR
        if said:
            sp.setdefault("confirm", {})["story_day_care_net_area"] = said


def _words(answer, walls) -> str:
    return f"inside {walls}" if answer == "inside" else f"to the outer faces of {walls}"


# --- spaces and their exit access doors (decision 11) ------------------------------------------------------------------

def _exit_access(story, routes, uses) -> dict:
    """{room id: {door id or passage: travel (in) from it to the nearest exit, None for a passage} or the Stop why
    not} for every room read that isn't marked `corridor`: its doors and passages from which a permitted route
    reaches an exit without coming back into it."""
    out = {}
    chain = routes._chain(frozenset(routes.exits))[0]
    for rid, room in sorted(story.rooms.items()):
        if room is None or uses.get(rid) == "corridor":
            continue
        try:
            out[rid] = _room_access(story, routes, room, chain)
        except Stop as s:
            out[rid] = s
    return out


def _room_access(story, routes, room, chain) -> dict:
    zone = story.zone_of.get(room.id)
    if zone is not None and len(zone.rooms) > 1:
        raise Stop("exit_access_unclear", name=room.name)
    if zone is not None:                                     # its own zone left out: never back through it
        from dataclasses import replace
        keep = [z for z in story.zones if z is not zone]
        sub = StoryRoutes(replace(story, zones=keep, zone_of={k: z for k, z in story.zone_of.items() if z in keep}),
                          routes.r)
        sub._engines = routes._engines                       # the zones' graphs, built once
        chain = sub._chain(frozenset(sub.exits))[0]
    got = {}
    plan = any(x is not None and x.plan_pieces for x in story.rooms.values())
    for d in story.doors.values():
        if room.id not in d.face:
            continue
        if d.exit_kind:
            got[d.id] = 0.0
        elif math.isfinite(chain.get(d.id, math.inf)):
            got[d.id] = chain[d.id]
        elif room.id in story.served_by:                     # on through the room it serves (decision 1a)
            onward = routes.tied_onward(room, d.id, frozenset(routes.exits), _xy(d.centre), frozenset())
            if onward is not None:
                got[d.id] = onward.length
        if d.id not in got and plan:                         # a door only a piece drawn in plan alone may shut (a rug:
            raise Stop("plan_piece_unbounded",           # its skeptic): never left out of the greatest
                       **plan_piece_words(story.rooms.values()))
    if zone is None:                                         # an end-only room: its passages into the floor beyond
        for n, (a, b, seg) in enumerate(story.passages):
            if room.id not in (a, b):
                continue
            beyond = story.zone_of.get(b if a == room.id else a)
            if beyond is None:
                continue
            mid = seg.interpolate(0.5, normalized=True)
            engine = routes._engine(beyond)
            p = (mid.x, mid.y)
            if routes.r > 0 and engine.inside(p):
                raise Stop("passage_in_ring", name=room.name)
            engine.prepare([story.doors[d].centre for d in beyond.doors])
            if any(math.isfinite(engine.dist(p, story.doors[d].centre) + chain.get(d, math.inf)) for d in beyond.doors):
                got[f"passage #{n + 1}"] = None
    return got


def _in_room(story, routes, rid, doors) -> float:
    """The greatest route within a sleeping room to the nearest of its exit access doors (decision 3's bound)."""
    return farthest(_within(story, routes, rid, doors)).figure


def _within(story, routes, rid, doors):
    """What farthest() reads for a sleeping room's own figure (_in_room); with a piece drawn in plan alone taken as
    floor, the same over that world (`plan_world`, remote.py)."""
    centres = [story.doors[d].centre for d in doors if d in story.doors]
    if not centres:
        raise Stop("no_exit_access", name=story.rooms[rid].name)
    own = region(story, [rid])
    leg = _Leg(own.floor, own.rings if routes.r > 0 else [], own.corners, routes.r)
    leg.prepare(centres)

    class _Within:
        r = routes.r

        class story:                                         # noqa: N801 (what farthest reads)
            rooms = {rid: routes.story.rooms[rid]}

        @staticmethod
        def rings_for(room):
            return own.rings

        @staticmethod
        def travel(p, exit_ids=None):
            if routes.r > 0 and leg.inside(p):
                raise Stop("inside_ring", x=round(p[0] / FOOT, 3), y=round(p[1] / FOOT, 3))
            best = min(leg.dist(p, c) for c in centres)
            if not math.isfinite(best):
                raise Stop("no_route", x=round(p[0] / FOOT, 3), y=round(p[1] / FOOT, 3), exits="its exit access doors")
            return best

        @staticmethod
        def plan_world(room_id, pieces):
            if room_id != rid or not isinstance(routes, StoryRoutes):
                raise Stop("plan_piece_unbounded", **plan_piece_words([routes.story.rooms.get(room_id)],
                                                                      {id(p) for p in pieces}))
            world = plan_routes(routes, room_id, pieces)
            return _within(world.story, world, rid, doors)

    return _Within


EXITS_REACHED = "exits_reached"


SHAFT = 0.5                  # an exit room overlapping one on the next story by this share of the smaller: one shaft


AT_GRADE = 0.5              # in: a floor at most this above the ground is at it (round 4: the project's own reading,
                             # docs/interior): BCNYS 1010.1.4 exception 4, "Variations in elevation due to differences in
                             # finish materials, but not more than 1/2 inch". Gordium's at-grade reading (a door to the
                             # outside, not a step or a drop), never the landing's slope: 1010.1.4's own row (a flag)
                             # leaves that to review (GOD-249, the #724 skeptics). A step more needs what the model
                             # doesn't show.
LANDING_IN = {False: 44, True: 36}   # in: the landing read (BCNYS 1010.1.5: 44 in; its exception, 36 in, for Groups R-3
                             # and U and within individual units of Group R-2: GOD-249), by _short_landing
SHORT_LANDING_GROUPS = frozenset({"R-3", "U"})   # the groups where 36 in is enough; R-2's units are left at 44 in
                             # (the stair a door out is derived for serves more than one unit: never "within" one)


def _short_landing(facts, units_shown: int = 0, units_unsure: bool = False) -> bool:
    """Whether a door's landing is read to 36 in (`landing_low_36`): only where the building's stated occupancy groups
    (`facts["occupancy_groups"]`, design_checker.egress._route_facts) are a non-empty list and every one is R-3 or U,
    and no _long_landing guard holds. A mixed building (R-3 with an R-2, a B or an A part), groups not stated, an
    empty list, or a group not a known name: 44 in, the safe side, as more ground read can only refuse more doors. The
    building's groups are all the groups any landing in it may serve, so every one R-3 or U holds for each door. BCNYS
    1010.1.5 exception: "Landing length in the direction of travel in Groups R-3 and U and within individual units of
    Group R-2 need not exceed 36 inches"."""
    return _groups_short(facts) and _long_landing(facts, units_shown, units_unsure) is None


def _groups_short(facts) -> bool:
    """The stated groups alone allowing 36 in: a non-empty list, every one R-3 or U (_short_landing)."""
    groups = facts.get("occupancy_groups") if isinstance(facts, dict) else None
    return (isinstance(groups, list) and bool(groups)
            and all(isinstance(g, str) and g in SHORT_LANDING_GROUPS for g in groups))


def _long_landing(facts, units_shown: int = 0, units_unsure: bool = False) -> str | None:
    """Why the 44 in landing is read though the groups stated are all R-3 or U (GOD-249, the coordinator: two false
    passes a skeptic found), or None: the model shows 3 or more dwelling units (`units_shown`, a lower bound:
    _units_shown), so the building is Group R-2, not R-3 (BCNYS 310.3, "more than two dwelling units"; 310.4, R-3
    "Buildings that do not contain more than two dwelling units"); or accessory occupancies are stated (508.2.1: each
    "individually classified", and the list may not name its group). A count not known keeps the groups stated."""
    if isinstance(facts, dict) and facts.get("accessory_occupancies") is True:
        return work_area.LONG_ACCESSORY
    if not isinstance(facts, dict) or facts.get("r3_decided") is not True:   # code_scope.decide's own answer
        why = facts.get("decided_why") if isinstance(facts, dict) else None  # (the coordinator: one source of truth)
        return work_area.LONG_DECIDED.format(why=why if isinstance(why, str) and why else "no answer")
    if units_unsure:                                     # a unit mark's name on several stories (_units_shown)
        return work_area.LONG_MARKS
    if units_shown >= 3:
        groups = sorted(set(facts.get("occupancy_groups") or [])) if isinstance(facts, dict) else []
        groups = groups or ["R-3"]
        named = ("Groups " if len(groups) > 1 else "Group ") + " and ".join(groups) + (" are" if len(groups) > 1 else " is")
        return work_area.LONG_UNITS.format(n=units_shown, groups=named)
    return None


def _units_shown(stories: dict, items: dict, stairs, description) -> tuple[int, bool]:
    """(the dwelling units the model shows at least, whether its unit marks leave the count unsure):
    dwelling_units.units_on summed over the stories, a story whose count isn't known left out (a lower bound: a
    count too low only keeps the groups stated). A unit mark's name on two or more stories is unsure (the
    coordinator, round 3: one unit over several floors, or one unit a floor named alike, a triplex's "Unit A" on each
    of 3; simple and safe: the 44 in landing, _long_landing, never a count that may be too low); names on one story
    count apart, as units_on does."""
    listed = _links_listed(description)
    n, seen, unsure = 0, set(), False
    for story in stories.values():
        try:
            n += dwelling_units.units_on(story, items, _is_exit,
                                         lambda group, st=story: any(_stair_in(x, group, st) for x in stairs or []),
                                         lambda st=story: links_read_here(st, listed, "units"))
        except Stop:
            continue
        if dwelling_units.marked(story, items):
            here = {" ".join(str((items.get(r) or {}).get(dwelling_units.UNIT)).split())   # as _marked reads it
                    for r in story.rooms if dwelling_units._given((items.get(r) or {}).get(dwelling_units.UNIT))}
            unsure |= bool(here & seen)
            seen |= here
    return n, unsure


def _past_the_outline(story, d, room) -> bool:
    """Whether a point just past the door's wall (6 in beyond its face) on the side away from `room` lies outside the
    story's outer outline, and one on the room's side inside it: the door truly leads out of the building (round 3: an
    open undercroft inside it, sent as outside, isn't; round 4: nor is one where the outline leaves the room out)."""
    side = d.face.get(room)
    if side not in (1, -1):
        return False
    reach = d.thickness / 2 + 6

    def at(s):
        return Point(d.centre[0] + s * d.normal[0] * reach, d.centre[1] + s * d.normal[1] * reach)
    return not story.outer.contains(at(-side)) and story.outer.contains(at(side))


def _door_grounds(description) -> dict:
    """{door id: ([the finished ground the description gives just outside it, in inches], its bottoms, its landing's
    lowest)}: each opening's
    `ground_outside` (one value or a list: in Revit, GroundReader's, read at each end of the door, its middle and the
    highest and lowest along its width, only from a Toposolid stated or shown to be the finished ground; none sent
    where the reader refuses it). An opening whose ground is given but can't be read, or one listed twice with a ground
    (review round 1: the last one won), is given as None: never at grade.

    Each value is (the grounds, the door's own bottoms): its `sill_elevation` (doors[]) and the lowest its clear
    opening's bottom could be (`clear_bottom_between`, sent beside a door's ground in Revit: the door as placed), each
    where given (review round 3: a door set 4 ft up its wall, its room's floor at the ground, was derived at grade).
    A door with neither, or either unread, is None too.

    And the landing (GOD-246): `landing_low`, the lowest ground over the door's width out to 44 in from its face
    (BCNYS 1010.1.5's landing length), each place raised by the 2 percent an exterior landing may fall that far out
    (1010.1.4), in Revit GroundReader.LandingLow's: a strip at grade and then a drop or a pit within it is no landing at
    grade. Not given, or unread: None (the ground just outside alone never says the door is at grade).

    And out to 36 in (GOD-249): `landing_low_36`, the same reading over 1010.1.5's exception's length, used only where
    _short_landing holds. Each landing is kept as given (a number) or None (not given, or unread); a door with neither
    is None. One given 36 in lower than its 44 in can't be (the 36 in landing lies within the 44 in one): the door is
    None, never at grade."""
    sills = {d["id"]: d.get("sill_elevation") for d in _listed(description, "doors")
             if isinstance(d, dict) and isinstance(d.get("id"), str)}
    out = {}
    for o in _listed(description, "openings"):
        if not isinstance(o, dict) or not isinstance(o.get("id"), str) or o.get("ground_outside") is None:
            continue
        given = o["ground_outside"]
        values = [_inches(description, v) for v in (given if isinstance(given, list) else [given])]
        between = o.get("clear_bottom_between")
        bottoms = [_inches(description, b) for b in
                   ([sills.get(o["id"])] if sills.get(o["id"]) is not None else [])
                   + ([between[0] if isinstance(between, list) and len(between) == 2 else between]
                      if between is not None else [])]
        landing = _inches(description, o.get("landing_low"))
        short = _inches(description, o.get("landing_low_36"))
        out[o["id"]] = (None if o["id"] in out or not values or any(v is None for v in values)
                        or not bottoms or any(b is None for b in bottoms) or (landing is None and short is None)
                        or (landing is not None and short is not None and short < landing - 1e-6)
                        else (values, bottoms, {False: landing, True: short}))
    return out


def _at_door_ground(at_door: dict, door_id: str, floor: float, flat: bool, short: bool = False,
                    landing: bool = True) -> bool:
    """Whether a door's room floor is at the finished ground given just outside it (GOD-243): not below its highest
    (a door down into a well or a sunk court isn't at grade), and not more than AT_GRADE over its lowest (a step, a
    stoop, a ground falling away anywhere along the door's width). A door with none given passes only on the stated
    flat ground (`flat`: tested already, as before); one whose ground isn't read never does. The door's own bottoms
    are held to the same band as its room's floor, and both not more than AT_GRADE over its landing's lowest either
    (GOD-246: a strip at grade and then a drop or a pit within 44 in; 36 in where `short`, _short_landing: GOD-249).
    `landing` False: the landing left out, only to tell a door refused by its landing alone (_landing_refused)."""
    if door_id not in at_door:
        return flat
    if at_door[door_id] is None:
        return False
    g, bottoms, landings = at_door[door_id]
    # 36 in not sent (an older add-in, or a host sending only landing_low; Rhino sends no door ground at all): the 44 in bound, never above it (the 36 in landing lies
    # within the 44 in one), so the safe side
    low = (landings[True] if short and landings[True] is not None else landings[False]) if landing else math.inf
    if low is None:                                  # the length the law asks for isn't read: never at grade
        return False
    # not below the highest ground just outside, nor over its lowest, nor over the landing's (a strip, then a drop)
    return all(max(g) - SAME <= z <= min(*g, low) + AT_GRADE for z in (floor, *bottoms))


def _say_landings(through: dict, whys: dict, lowest) -> None:
    """Each stair's landing reason (GOD-249) added to `through` where it holds no words yet: never over a stair's
    1028.2 words (discharge_level.HERE: one credited through the level after its door out was refused)."""
    for e, w in whys.items():
        through.setdefault((lowest, e), w)


def _landing_refused(at_door: dict, door: str, name: str, floor: float, short: bool,
                     long_why: str | None = None) -> str | None:
    """Why a stair's door out isn't taken to be at grade where its landing alone refuses it (GOD-249): its floor and
    bottoms at the ground just outside, the ground over its landing (read) more than AT_GRADE under them once an
    exterior landing's fall is allowed; else None (refused for another reason, or not at all)."""
    if at_door.get(door) is None:
        return None
    landings = at_door[door][2]
    used = short and landings[True] is not None        # the length read, as _at_door_ground takes it
    if (landings[used] is None or _at_door_ground(at_door, door, floor, False, short)   # unread: no fall to say
            or not _at_door_ground(at_door, door, floor, False, short, landing=False)):
        return None
    said = work_area.LANDING_FALLS.format(door=name, length=LANDING_IN[used])
    return f"{said}. {long_why}" if long_why and not used else said   # why not 36 in, where R-3/U is stated


def _lowest_grade(ground) -> float | None:
    """The stated flat ground's elevation, in inches (story_place.ground_of's), or None: none stated, or spot grades
    (round 2: the lowest spot anywhere isn't the ground at the door; nothing derived from them)."""
    if not isinstance(ground, dict):
        return None
    if isinstance(ground.get("flat"), (int, float)):
        return float(ground["flat"]) * 12
    return None


def _own_doors_out(stories: dict) -> dict:
    """Where the levels can't be ordered (no all_levels, an entry not read): no stair traced story to story, but each
    exit room with its own door marked an exterior exit door at the level of exit discharge on its story still
    discharges by itself (the sleeping rooms' reach reads the trace on every story: a one-story model kept its marked
    stairs)."""
    from model_measurement.routes.floor import OUTSIDE
    out = {}
    for lid, story in stories.items():
        for d in story.doors.values():
            if OUTSIDE in d.sides and d.exit_kind == "exterior_at_discharge":
                for s in d.sides:
                    if s != OUTSIDE and any(x.exit_kind in ENTERED_EXITS and x.exit_id == s and s in x.sides
                                            for x in story.doors.values()):
                        out[(lid, s)] = {(lid, s)}
    return out


def _sent_outside(description) -> set:
    """The ids of the doors the description itself sends as leading outside (a side `outside`), before
    outdoor.indoors reads a door onto a porch, balcony, deck or terrace room as one (merge train 2)."""
    return {d["id"] for d in _listed(description, "doors") if isinstance(d, dict) and isinstance(d.get("id"), str)
            and isinstance(d.get("sides"), list) and OUTSIDE in d["sides"]}


def _discharging(stories: dict, description, ground: dict | None = None, sent_outside: set | None = None,
                 facts: dict | None = None, units_shown: int = 0, units_unsure: bool = False) -> dict:
    """{(level, exit room id): the rooms with a door out it discharges by, {(level, room id)}}: the exit enclosures and
    passageways (a room a door marked one enters, by `exit_id`) that surely lead their occupants out: one with an
    exterior exit door at the level of exit discharge of its own on its story (it discharges by itself, and with the
    exit rooms joined to it there), or an exit enclosure (a stair) overlapping in plan, on the next story drawn below or
    above it, such an exit enclosure (by half the smaller's area or more: one stair shaft; it discharges by that one's),
    or, on the story below, a plain room (`other`, not a sleeping room) with such a door of its own drawn as the same
    shaft (by half the larger's) where a stair run the model gives (its nosings) stands in both between the two levels
    (the stair's room on its discharge story); never a corridor or lobby (it may discharge through it, 1028.1), and so
    on story by story (BCNYS 1006.3.3: the required number of exits "maintained until
    arrival at the exit discharge or a public way"). Stories in the model's order of all its levels: never traced
    across a level drawn with nothing on it (a story not drawn). A stair on a story with no door to outside counted as
    an exit whether or not it reached one (the sleeping rooms' reach, BCNYS 1031.2 item 1: a false-pass risk on main;
    a skeptic: two stairs merging into one passageway with one door out were two, a lobby under a stair its room;
    rounds 2 to 4: a closet, a bedroom, a unit's living room with its front door under a stair stopping above it, or a
    passageway serving its own story, is never the stair's; an exit room with its own door out
    discharges there, never traced on; exit rooms joined on their story discharge as one; the levels from `all_levels`
    and `levels` together, none traced without `all_levels` or with an entry not read)."""
    from model_measurement.routes.floor import OUTSIDE
    every = description.get("all_levels")             # every level of the model (round 3: without it, a level drawn
    if not isinstance(every, list) or not every:       # with nothing on it can't be told from none; as story_place)
        return _own_doors_out(stories)
    listed = every + list(description.get("levels") or [])   # round 3: a level left out of all_levels
    if any(not isinstance(lv, dict) or not isinstance(lv.get("id"), str) for lv in listed):
        return _own_doors_out(stories)                                       # round 4: an entry not read (skipped, two levels looked next
    seen = {}                                          # to each other; an id not text crashed)
    try:
        for lv in listed:
            h = float(lv.get("elevation"))
            if not math.isfinite(h) or seen.get(lv["id"], h) != h:
                return _own_doors_out(stories)                               # not a number, or one level at two heights: nothing traced
            seen[lv["id"]] = h
    except (TypeError, ValueError, OverflowError):
        return _own_doors_out(stories)
    order = sorted(seen, key=seen.get)
    runs = _nosings(description)                       # [[(x, y, z) in], ...]: each stair run's nosings' midpoints
    rooms, stairs, own, doors_out = {}, {}, set(), {}  # level -> {exit room id: outline}, {exit enclosures}; rooms
    flights = _flights(runs)                           # each flight: its runs chained, landing to landing
    drawn = lambda poly: any(poly.contains(Point(x, y)) for run_ in runs for x, y, _ in run_)
    out, canon, derived, walked_into, derived_doors, unproven = {}, {}, set(), {}, set(), set()   # with a door out of
                                                       # their own; {plain room with one: outline};
                                                       # level -> {room: its joined group's room}
    for lid in order:
        story = stories.get(lid)
        rooms[lid], stairs[lid], doors_out[lid], canon[lid] = {}, set(), {}, {}
        if story is None:
            continue
        mine = {d.exit_id for d in story.doors.values() if d.exit_kind in ENTERED_EXITS and d.exit_id in d.sides}
        rooms[lid] = {e: story.rooms[e].outline for e in mine if story.rooms.get(e) is not None}
        stairs[lid] = {d.exit_id for d in story.doors.values() if d.exit_kind == "exit_enclosure"} & set(rooms[lid])
        for d in story.doors.values():
            if OUTSIDE in d.sides and d.exit_kind == "exterior_at_discharge":
                for s in d.sides:
                    if s in rooms[lid]:
                        own.add((lid, s))
                    elif (s != OUTSIDE and story.rooms.get(s) is not None and story.rooms[s].use == "other"
                          and story.rooms[s].end_only_why != "a sleeping room"):
                        doors_out[lid][s] = story.rooms[s].outline
        shapes = {**doors_out[lid], **rooms[lid]}      # round 4: exit rooms joined on this story (a door, a passage,
        group = {e: e for e in shapes}                 # a wall apart) discharge as one, as _apart reads them here;
                                                       # round 5: a stair's plain room below too, on any story
        def top(e, group=group):
            while group[e] != e:
                e = group[e]
            return e
        joined = [tuple(d.sides) for d in story.doors.values() if len(set(d.sides) & set(shapes)) == 2]
        joined += [(x, y) for x, y, _ in story.passages if x in shapes and y in shapes]
        joined += [(x, y) for x, y in itertools.combinations(sorted(shapes), 2)
                   if shapes[x].distance(shapes[y]) <= ADJOINING]
        for x, y in joined:
            if top(x) != top(y):
                group[top(x)] = top(y)
        canon[lid] = {e: top(e) for e in shapes}
        dgroup = {e: e for e in rooms[lid]}            # exit rooms joined by a door or an opening (never only a wall
                                                       # apart: a dead stair beside a live one)
        def dtop(e, dgroup=dgroup):
            while dgroup[e] != e:
                e = dgroup[e]
            return e
        for x, y in [tuple(d.sides) for d in story.doors.values() if len(set(d.sides) & set(rooms[lid])) == 2] +                 [(x, y) for x, y, _ in story.passages if x in rooms[lid] and y in rooms[lid]]:
            if dtop(x) != dtop(y):
                dgroup[dtop(x)] = dtop(y)
        walked_into[lid] = {e: dtop(e) for e in rooms[lid]}
        for e in rooms[lid]:
            if (lid, e) in own:
                out[(lid, e)] = {(lid, canon[lid][e])}
    lowest = order[0] if order else None               # a stair's door out, derived (the coordinator: as few marks
    grade = _lowest_grade(ground)                       # as possible): an unmarked door from its room straight
    floor_at = _inches(description, seen[lowest]) if lowest is not None else None   # outside, only on the lowest
    story = stories.get(lowest) if lowest is not None else None   # level listed, its floor not below the stated
    listed_rooms = description.get("rooms")         # (round 3: rooms not a list crashed)
    floors_of = {r["id"]: r.get("floor_elevation") for r in (listed_rooms if isinstance(listed_rooms, list) else [])
                 if isinstance(r, dict) and isinstance(r.get("id"), str)}
    at_door = _door_grounds(description)               # GOD-243: the finished ground the model gives just outside
    short = _short_landing(facts, units_shown, units_unsure)         # GOD-249: 36 in where the building is R-3 or U alone
    long_why = (_long_landing(facts, units_shown, units_unsure)       # why 44 in though R-3/U is stated (only then: round 3)
                if not short and _groups_short(facts) else None)
    landing_whys = {}                                  # a stair whose door out its landing alone refused: why
    by_door = []                                       # each door (openings[].ground_outside): a stair's door out
    if story is not None and floor_at is not None and (grade is not None or at_door):   # derived from it too
        for e in stairs[lowest]:                         # (a skeptic: a podium's, a balcony's, an areaway's door, a
            if (lowest, e) in own:                       # level not drawn below, runs only upward: none derived; no
                continue                                 # ground stated, none)
            own_floor = floors_of.get(e)                 # the stair room's own floor (round 2: a sunk one; round 3:
            if not isinstance(own_floor, (int, float)) or isinstance(own_floor, bool):   # none given, none derived:
                continue                                 # the reader leaves it out where something is odd)
            at = _inches(description, own_floor)         # at the ground: not below it, nor over a step above
            if at is None or (grade is not None and not grade - SAME <= at <= grade + AT_GRADE):
                continue
            if story.outer is None:                      # round 3: no outline read, the door's far side unknown
                continue
            outs = [d for d in story.doors.values() if set(d.sides) == {e, OUTSIDE} and not d.exit_kind
                    and _past_the_outline(story, d, e)
                    and (sent_outside is None or d.id in sent_outside)   # (merge train 2: never onto a porch room)
                    and _at_door_ground(at_door, d.id, at, grade is not None, short)]
            if not outs:                                 # GOD-249: a door its landing alone refused, said
                fell = [w for d in story.doors.values() if set(d.sides) == {e, OUTSIDE} and not d.exit_kind
                        and _past_the_outline(story, d, e) and (sent_outside is None or d.id in sent_outside)
                        for w in [_landing_refused(at_door, d.id, d.name or d.id, at, short, long_why)] if w]
                if fell:
                    landing_whys[e] = "; ".join(sorted(fell))
            if outs:
                by_door.extend(d.id in at_door for d in outs)   # each door's: by its own ground or not (round 2)
                own.add((lowest, e))
                out[(lowest, e)] = {(lowest, canon[lowest][e])}
                derived.add((lowest, e))
                derived_doors.update(d.id for d in outs)
    readings, whys, dry, candidates = {}, {}, {}, []   # BCNYS 1028.2 exceptions 1 and 2: a stair at the ground with
    if story is not None and floor_at is not None:     # no door out of its own, opening into the level of exit
        candidates = []                                # discharge, credited only where each condition is known
        for e in stairs[lowest]:                       # (discharge_level.py): its room's floor that level's (skeptic
            own_floor = floors_of.get(e)               # B: the ground a step below the front door isn't asked; the
            if (lowest, e) in own or not isinstance(own_floor, (int, float)) or isinstance(own_floor, bool):
                continue                               # level's marked exterior exit doors are its discharge)
            at = _inches(description, own_floor)
            if at is not None and floor_at - SAME <= at <= floor_at + AT_GRADE:
                candidates.append(e)
        inside = list(rooms[lowest].values())
        feet = []                                      # 1.4: each exit access stair's last tread on this level (a
        for run_ in _treads(description):              # run outside every exit room, its lowest nosing just above),
            up = sorted(run_, key=lambda q: q[0][2] + q[1][2])  # by its nosing's two ends and the next's: the
            a, b = up[0]                                        # tread between them (skeptic B: its back edge
            x, y, z = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2)   # nearer the door)
            if floor_at < z <= floor_at + TOP_STEP and not any(o.contains(Point(x, y)) for o in inside):
                tread = [(a[0], a[1]), (b[0], b[1])]
                if len(up) > 1:
                    tread += [(up[1][1][0], up[1][1][1]), (up[1][0][0], up[1][0][1])]
                feet.append(tread)
        outlines = [s.outer for s in stories.values() if s is not None and s.outer is not None]
        diagonal = None                                # the building's greatest overall diagonal, every story's
        if outlines and all(s.outer is not None for s in stories.values() if s is not None):   # outline
            hull = list(unary_union(outlines).convex_hull.exterior.coords)
            diagonal = max(math.dist(p, q) for p, q in itertools.combinations(hull, 2))
        if candidates:
            got = discharge_level.credit(story, candidates, {e for e in stairs[lowest] if (lowest, e) in own},
                                         description, facts, lambda v: _inches(description, v), feet, diagonal,
                                         walked_into.get(lowest),
                                         [s.name for k, s in stories.items() if k != lowest and s is not None and s.stops])
            for e, c in got.items():                   # (round 3, R3-5: every reason kept; a stair's joined to one
                if c.ok:                               # credited at the end is dropped there)
                    own.add((lowest, e))
                    out[(lowest, e)] = {(lowest, canon[lowest][e])}
                    readings[e] = c.reading
                else:
                    whys[e] = c.why
                    if c.drawn:
                        dry[e] = c
    def _trace(out):                                   # (fix/1028-credit-on round 2: run again from the seeds
        """The ways out, story by story, from the seeds in `out` (changed in place)."""   # where a credit
        changed = True
        while changed:                                     # story by story, either way, between stories drawn next to
            changed = False                                # each other
            for i, lid in enumerate(order):
                for j in (i - 1, i + 1):
                    if not 0 <= j < len(order) or order[j] not in stories or lid not in stories:
                        continue
                    for e, shape in rooms[lid].items():
                        if (lid, e) in own or e not in stairs[lid]:   # round 3: one with its own door out discharges
                            continue                       # there; only a stair runs story to story (a passageway runs
                        got = set(out.get((lid, e), ()))   # level), and only into a stair (round 4: a passageway under it
                        low, high = _inches(description, seen[order[min(i, j)]]), _inches(description,
                                                                                          seen[order[max(i, j)]])
                        upper, lower = (shape, None) if j < i else (None, shape)   # the stair's own room on the higher
                        def run(other, upper=upper, lower=lower, low=low, high=high):
                            """Round 5: one step, a grade change or a unit's stair landing beside the stair was its proof;
                            round 6: a stair beyond its wall (4.5 in) was, its nosings' ends within 6 in; round 7: a stair
                            rising from a neighbour's hall, its upper flight over a room under the stair. Now the model's
                            stairs arrive at the higher level inside the stair's own room there, and start (a nosing within
                            24 in of the lower level) inside both: the stair's plan and the room below. Each nosing by its
                            middle, strictly inside."""
                            if low is None or high is None:
                                return False
                            up, down = (upper or other), (lower or other)
                            inside = lambda poly, x, y: poly.contains(Point(x, y))
                            return any(any(high - TOP_STEP <= z <= high + 1 and inside(up, x, y) for x, y, z in points)
                                       and any(low < z <= low + TOP_STEP and inside(up, x, y) and inside(down, x, y)
                                               for x, y, z in points)
                                       for points in flights)       # (a skeptic: one flight, its runs chained, never
                                                                    # the top of one and the foot of another)
                        shaft = [f for f in stairs[order[j]]   # may serve that story alone; a skeptic on #351's guard:
                                 if shape.intersection(rooms[order[j]][f]).area >= SHAFT * min(shape.area,   # two stair
                                                                                             rooms[order[j]][f].area)
                                 and (not (drawn(shape) or drawn(rooms[order[j]][f])) or run(rooms[order[j]][f]))]
                        if any(not (drawn(shape) or drawn(rooms[order[j]][f])) or (order[j], f) in unproven
                               for f in shaft) and (lid, e) not in unproven:   # rooms stacked in
                            unproven.add((lid, e))             # plan, no flight drawn between them, were one shaft:
                            changed = True
                        for f in shaft:                        # where a flight is drawn in either room, one stands in
                                                               # both now; where none is, by plan alone, said (unproven)
                            got |= out.get((order[j], f), set())
                        for f, other in rooms[order[j]].items():   # model gives stands in both, between the two levels:
                            both = shape.intersection(other)       # an exit passageway the stair runs on into
                            if f not in stairs[order[j]] and both.area >= SHAFT * min(shape.area, other.area) and \
                                    run(other):
                                got |= out.get((order[j], f), set())
                        if j == i - 1 and not shaft:       # a plain room with its own door out as the stair's room on the
                            for f, other in doors_out[order[j]].items():     # story below, the same (a unit's room under
                                both = shape.intersection(other)             # a stair stopping above was its room)
                                if both.area >= SHAFT * max(shape.area, other.area) and run(other):
                                    got.add((order[j], canon[order[j]][f]))
                        if got and got != out.get((lid, e)):
                            out[(lid, e)] = got
                            changed = True
            for lid in order:                              # round 5: stairs joined on a story between (a passageway from
                members = {}                               # one to the other) are one: each carries the group's ways out
                for e in rooms[lid]:
                    members.setdefault(canon[lid][e], []).append(e)
                for group_rooms in members.values():
                    ways = set().union(*(out.get((lid, e), set()) for e in group_rooms))
                    for e in group_rooms:
                        if ways and out.get((lid, e)) and out[(lid, e)] != ways:
                            out[(lid, e)] = ways
                            changed = True
                through = {}                               # the coordinator (1006.3: exits joined below are one on every
                for e, g in (walked_into.get(lid, {}) if lid == lowest else {}).items():   # story above; round 3: only
                    # on the lowest level, the stairs' feet, never joined above a dead foot): a stair whose room opens by a door or an
                    through.setdefault(g, []).append(e)    # opening into a traced exit room discharges through it, one
                for group_rooms in through.values():       # exit with it
                    ways = set().union(*(out.get((lid, e), set()) for e in group_rooms))
                    for e in group_rooms:
                        if ways and not ways <= out.get((lid, e), set()):
                            out[(lid, e)] = out.get((lid, e), set()) | ways
                            changed = True
        return out                                     # is withdrawn: nothing it seeded survives)
    seeds = {k: set(v) for k, v in out.items()}       # (the credited stairs' seeds among them)

    def _without(refused):
        """The trace with these credited stairs' seeds left out (fix/1028-credit-on round 2, R2-5: subtracting their
        roots afterwards left what they had seeded through stairs a wall apart)."""
        for e in refused:
            own.discard((lowest, e))
        return _trace({k: set(v) for k, v in seeds.items() if not (k[0] == lowest and k[1] in refused)})

    out = _trace({k: set(v) for k, v in seeds.items()})
    refused = set()
    if readings and story is not None:                 # (round 3, R3-10: a stair the trace already takes to a door
        held = {(lowest, e) for e in readings}         # out with no credit, a walk-out level's stair up to the next
        own.difference_update(held)                    # story's own door out, is no stair through the level)
        plain = _trace({k: set(v) for k, v in seeds.items() if k not in held})
        own.update(held)
        for e in [e for e in readings if (lowest, e) in plain]:
            del readings[e]
            refused.add(e)
        if refused:
            out = _without(refused)
    while readings and story is not None:              # fix/1028-credit-on round 2: withdrawn where Gordium can't
        why_not = _not_simple(story, stories, order, lowest, out, readings, own, canon, rooms, runs, description)
        if not why_not:                                # tell how the credited stair's enclosure ends or how wide it
            break                                      # is: a foot of it elsewhere on the level (R2-1), several
        for e, w in why_not.items():                   # stairways into it (R2-6)
            whys[e] = w
            del readings[e]
            refused.add(e)
        out = _without(refused)
    if any("exception 1)" in w for w in readings.values()) and any("exception 2)" in w for w in readings.values()):
        both = discharge_level.COMBINED.format(stairs=", ".join(sorted(stories[lowest].rooms[e].name for e in readings)))
        for e in list(readings):                       # (round 4, R4-1: exceptions 1 and 2 together, never credited)
            whys[e] = both
            del readings[e]
            refused.add(e)
        out = _without(refused)
    credited = {(lowest, canon[lowest][e]) for e in readings}
    if credited:                                       # skeptic B: 1028.2's half is of the stairs serving each story
        members = {}                                   # each root's stair rooms at the level (round 2: a root may
        for e in stairs[lowest]:                       # be another stair a wall apart)
            members.setdefault((lowest, canon[lowest][e]), set()).add(e)
        shapes = {}                                    # each stair's rooms on every story it is traced through
        for (lid, s), ways in out.items():             # (round 3: a narrower flight above, outside its lowest room)
            if s in rooms.get(lid, {}):
                for r in ways:
                    for e in members.get(r, ()):
                        shapes.setdefault(e, []).append(rooms[lid][s])
        shapes = {e: unary_union(v + [rooms[lowest][e]]) for e, v in shapes.items() if e in rooms[lowest]}
        over = _over_half(stories, order, lowest, out, credited, description, members,   # the stairs with no
                          {e for e in stairs[lowest] if e in readings or (lowest, e) not in own},   # door out their own
                          shapes)
        if over:                                       # made the tall ones half; a scissor pair counted two)
            for e in list(readings):
                whys[e] = over
                del readings[e]
                refused.add(e)
            out = _without(refused)
    if dry and story is not None:                      # (round 3, R3-8)
        trial = dict(readings, **{e: c.reading for e, c in dry.items()})
        held = {(lowest, e) for e in dry}
        own.update(held)
        o2 = _trace({**{k: set(v) for k, v in seeds.items() if not (k[0] == lowest and k[1] in refused)},
                     **{(lowest, e): {(lowest, canon[lowest][e])} for e in dry}})
        later = _not_simple(story, stories, order, lowest, o2, trial, own, canon, rooms, runs, description)
        if not later:
            roots = {(lowest, canon[lowest][e]) for e in trial}
            members2 = {}
            for e in stairs[lowest]:
                members2.setdefault((lowest, canon[lowest][e]), set()).add(e)
            over2 = _over_half(stories, order, lowest, o2, roots, description, members2,
                               {e for e in stairs[lowest] if e in trial or (lowest, e) not in own})
            later = {e: over2 for e in dry} if over2 else {}
        own.difference_update(held)
        for e in dry:
            if later.get(e):
                whys[e] = later[e]
    reach = {}                                         # (round 3, R3-7: the stories each candidate's stack reaches,
    if candidates and story is not None:               # seeded as if credited, so its reason is said only there)
        tags = {e: (lowest, "\0" + e) for e in candidates if (lowest, e) not in own}
        held = {(lowest, e) for e in tags}
        own.update(held)
        o3 = _trace({**{k: set(v) for k, v in seeds.items()}, **{(lowest, e): {t} for e, t in tags.items()}})
        own.difference_update(held)
        for (lid, x), ways in o3.items():
            for e, t in tags.items():
                if t in ways:
                    reach.setdefault(lid, set()).add(e)
    groups = {walked_into.get(lowest, {}).get(e) for e in readings} - {None}   # (R3-5)
    for e in list(whys):
        if e not in readings and walked_into.get(lowest, {}).get(e) in groups:
            del whys[e]
    for e in readings:                                 # on its own level it is no exit: it leads only back into the
        out.pop((lowest, e), None)                     # level (that story's figures aren't worked out with it)
    if readings and lowest in stories and stories[lowest] is not None:   # nor is a stair whose foot opens only into a
        groups = {walked_into.get(lowest, {}).get(e) for e in readings} - {None}   # credited one (a confirming
        for x, g in walked_into.get(lowest, {}).items():                           # skeptic: traced through it, it
            if g in groups and ((lowest, x) not in own or x in readings):         # counted as a second exit there;
                out.pop((lowest, x), None)                 # #374 round 1: kept only discharging by its own door out)
    back = set()                                       # fix/1028-credit-on round 1 (F5) and round 2 (R2-5): nor is any
    if readings:                                       # stair on the level whose way out is through a credited one, from
        base = _without(set(readings))                 # above or a wall apart: on the level, each stair with no door
        for e in readings:                             # out of its own has only the ways it has with no credit at all
            own.add((lowest, e))
        for lid, x in list(out):
            if lid == lowest and (lowest, x) not in own and out[(lid, x)] != base.get((lid, x), set()):
                if base.get((lid, x)):
                    out[(lid, x)] = set(base[(lid, x)])
                else:
                    del out[(lid, x)]
                    back.add(x)
    got = _Traced(out)                                 # (merge train 2: what a figure resting on a derived door out
    got.unproven = frozenset(k for k in unproven if k in out)   # traced by plan alone (no flights drawn)
    got.derived = frozenset((lid, canon[lid][e]) for lid, e in derived)   # says, work_area.STORY_EXITS)
    got.derived_names = {(lid, canon[lid][e]): stories[lid].rooms[canon[lid][e]].name for lid, e in derived
                         if stories.get(lid) is not None and stories[lid].rooms.get(canon[lid][e]) is not None}
    got.derived_doors = frozenset(derived_doors)       # the doors out derived (their swing: outside)
    flat = (ground or {}).get("flat") if isinstance(ground, dict) else None
    flat_words = (f"the ground stated, flat at {flat:g} ft" if isinstance(flat, (int, float)) and not isinstance(flat, bool)
                  else None)
    # one sentence for every stair derived (review round 1: a stair derived on the flat ground alone was said to rest
    # on its door's ground too, where another's did)
    door_words = work_area.door_ground(not all(by_door), LANDING_IN[short]) if any(by_door) else None
    got.ground = (f"{flat_words}, and {door_words}" if flat_words and door_words else door_words
                  or flat_words or work_area.GROUND_STATED)
    got.readings = {(lowest, canon[lowest][e]): w for e, w in readings.items()}
    got.whys = whys
    got.reach = reach
    got.lowest = lowest
    got.through = {(lowest, e): discharge_level.HERE.format(stair=stories[lowest].rooms[e].name)
                   for e in set(readings) | back}
    _say_landings(got.through, landing_whys, lowest)
    return got


def _over_half(stories, order, lowest, out, credited, description, members=None, through_rooms=(),
               shapes=None) -> str:
    """'' where, on every story above the level of exit discharge, the exits through the level (traced to a credited
    stair) are within 1028.2's half of that story's exits, by number (distinct exits: stairs traced to one door-out
    room are one) and by width (each exit by its stair's nosings at the level, the handrail allowance either way:
    discharge_level._share); else why."""
    story = stories[lowest]
    for lid in order:
        if lid == lowest or stories.get(lid) is None:
            continue
        ways = {frozenset(v) for (lv, _), v in out.items() if lv == lid and v}
        if not ways:
            continue
        through = {w for w in ways if w & credited}
        if not through:
            continue
        if 2 * len(through) > len(ways):
            return (f"{len(through)} of the {len(ways)} exits of {stories[lid].name} would discharge through the "
                    "level of exit discharge, over 1028.2's 50 percent of their number")
        members = members or {}
        inches = lambda v: _inches(description, v)    # (round 2, skeptic B: the root room's nosings measured another
        mine = {e for w in through for r in w for e in members.get(r, ()) if e in through_rooms}   # stair's width)
        rest = set()                                  # each other exit by its narrowest stair (the strict side)
        for w in ways - through:
            group = sorted(e for e in ({e for r in w for e in members.get(r, ())} or {e for (lv, e) in w if lv == lowest})
                           if e in story.rooms)       # (a way whose stair isn't read: no width, the strict side)
            widths = [(discharge_level._widths(story, e, description, inches, shapes) or (math.inf,))[0]
                      for e in group]
            if group:
                rest.add(group[widths.index(min(widths))])
        why = discharge_level._share(story, mine, rest, description, inches, counted=False, shapes=shapes)
        if why:
            return f"{stories[lid].name}: {why}"
    return ""


def _not_simple(story, stories, order, lowest, out, readings, own, canon, rooms, runs, description) -> dict:
    """{credited stair: why its credit is withdrawn} (fix/1028-credit-on round 2), where the trace shows what the credit
    can't vouch for:
    - a stair of the level with no door out of its own, opening onto the level, not credited itself, traced to the
      credited one (one room above over both feet, or a wall apart): one enclosure, ending at its door too (R2-1);
    - on a story, more than one stair room traced to the credited one, or one room holding flights side by side (their
      rises overlapping): several stairways through one discharge, whose capacity the share doesn't add up (R2-6)."""
    from model_measurement.routes.floor import OUTSIDE
    roots = {}
    for e in readings:
        roots.setdefault((lowest, canon[lowest][e]), []).append(e)
    found = {}
    for (lid, x), ways in sorted(out.items()):
        hit = sorted(r for r in ways if r in roots)
        if not hit:
            continue
        if lid == lowest and (lowest, x) not in own and x not in readings and \
                discharge_level._openings_to(story, x) - set(rooms.get(lowest, {})):   # (round 3, R3-1: into any
                                                      # room but the level's exit rooms, an exit's named room too)
            for r in hit:
                for e in roots[r]:
                    found.setdefault(e, discharge_level.ABOVE.format(stair=story.rooms[e].name,
                                                                     other=story.rooms[x].name))
    for lid in order:
        if lid == lowest or stories.get(lid) is None:
            continue
        for r, es in roots.items():
            mine = sorted(x for (lv, x), ways in out.items() if lv == lid and r in ways and x in rooms.get(lid, {}))
            why = ""
            if len(mine) > 1:
                why = discharge_level.SEVERAL.format(stair=story.rooms[es[0]].name, story=stories[lid].name, n=len(mine))
            elif mine and _side_by_side(rooms[lid][mine[0]], runs):
                why = discharge_level.SIDE_BY_SIDE.format(stair=story.rooms[es[0]].name, story=stories[lid].name)
            if why:
                for e in es:
                    found.setdefault(e, why)
    for r, es in roots.items():                       # its own room at the level too
        for e in es:
            if e in rooms.get(lowest, {}) and _side_by_side(rooms[lowest][e], runs):
                found.setdefault(e, discharge_level.SIDE_BY_SIDE.format(stair=story.rooms[e].name,
                                                                        story=story.name))
    return found


def _side_by_side(shape, runs) -> bool:
    """Whether two of the stair runs drawn in this room rise over the same heights (a scissor's flights side by side,
    or two stairways in one room), by more than an inch."""
    spans = []
    for run_ in runs:
        inside = [z for x, y, z in run_ if shape.contains(Point(x, y))]
        if len(inside) >= 2:
            spans.append((min(inside), max(inside)))
    return any(min(a[1], b[1]) - max(a[0], b[0]) > 1.0 for a, b in itertools.combinations(spans, 2))


def _treads(description) -> list:
    """[[((x, y, z), (x, y, z)) in], ...]: each stair run's nosings by their two ends (a nosing not read left out)."""
    from model_measurement.interior.read import Reader
    try:
        reader = Reader(description["units"])
    except (KeyError, TypeError, InteriorStop, Stop):
        return []
    out = []
    stairs = description.get("stairs")
    for st in stairs if isinstance(stairs, list) else []:
        nosings = st.get("nosings") if isinstance(st, dict) else None
        got = []
        for nosing in nosings if isinstance(nosings, list) else []:
            try:
                ends = [reader.point(q, 3, "a stair nosing") for q in nosing] if isinstance(nosing, list) else []
            except (InteriorStop, Stop):
                continue
            if len(ends) == 2:
                got.append((tuple(ends[0]), tuple(ends[1])))
        if got:
            out.append(got)
    return out


class _Traced(dict):
    """_discharging's answer, with the door-out rooms of the stairs whose door out was derived from the model (#357),
    not marked, and the ground they were derived at, in words; and what the level of exit discharge's credit said
    (discharge_level.py): `readings` {root: the reading a credit stands on}, `whys` {stair room id: why one isn't
    credited}, `through` {(level, stair room id): why it is no exit on its own level}."""
    derived = frozenset()
    derived_doors = frozenset()
    derived_names: dict = {}                            # each derived root's room name (the stair room with the door)
    unproven = frozenset()                              # (level, stair) traced story to story by plan alone
    ground = ""
    readings: dict = {}
    whys: dict = {}
    through: dict = {}


LANDING = 96.0               # in: one run's top nosing and the next run's foot within this in plan: one flight's runs


def _flights(runs) -> list:
    """[[(x, y, z)]]: the runs chained into flights, a run's top nosing within a riser or two (TOP_STEP) of the next
    one's foot in height and LANDING in plan (a switchback's two runs, each its own `stairs` entry, one flight)."""
    group = list(range(len(runs)))

    def top(i):
        while group[i] != i:
            i = group[i]
        return i
    ends = [(max(r, key=lambda q: q[2]), min(r, key=lambda q: q[2])) for r in runs]
    for i, j in itertools.permutations(range(len(runs)), 2):
        (hi, _), (_, lo) = ends[i], ends[j]
        if 0 <= lo[2] - hi[2] <= TOP_STEP and math.dist(hi[:2], lo[:2]) <= LANDING and top(i) != top(j):
            group[top(i)] = top(j)
    out = {}
    for i, r in enumerate(runs):
        out.setdefault(top(i), []).extend(r)
    return list(out.values())


TOP_STEP = 24.0              # in: a flight's top nosings lie within this of the level it arrives at (risers of 7 to 8 in)


def _inches(description, value):
    """A level's elevation in inches, or None where it isn't read."""
    from model_measurement.interior.read import Reader
    try:
        return Reader(description["units"]).length(value, "a level's elevation")
    except (KeyError, TypeError, InteriorStop, Stop):
        return None


def _nosings(description) -> list:
    """[[(x, y, z) in], ...]: each stair run's nosings (`stairs`, each `nosings`: [[[x, y, z], [x, y, z]], ...]) by their
    middles, run by run (a nosing not read is left out: never a stair guessed)."""
    from model_measurement.interior.read import Reader
    try:
        reader = Reader(description["units"])
    except (KeyError, TypeError, InteriorStop, Stop):
        return []
    out = []
    stairs = description.get("stairs")
    for st in stairs if isinstance(stairs, list) else []:        # round 5: a stairs or nosings not a list crashed
        nosings = st.get("nosings") if isinstance(st, dict) else None
        mids = []
        for nosing in nosings if isinstance(nosings, list) else []:
            try:
                ends = [reader.point(q, 3, "a stair nosing") for q in nosing] if isinstance(nosing, list) else []
            except (InteriorStop, Stop):
                continue
            if len(ends) == 2:
                mids.append(tuple((a + b) / 2 for a, b in zip(*ends)))
        if mids:
            out.append(mids)
    return out


def _room_names(story, ids) -> str:
    """The rooms by their names, as the architect reads them (never Revit's ids), each id where it isn't a room."""
    return ", ".join(sorted(story.rooms[e].name if story.rooms.get(e) is not None else e for e in ids))


def _untraced(story, discharging) -> set:
    """The exits (by exit_id) a door on the story enters, a stair or exit passageway, that aren't traced to an exterior
    exit door at the level of exit discharge (_discharging: its own on this story, or story by story): none surely leads
    out, so none is counted an exit (#345's merge review: the dead ends closed at such a stair's door read 0 ft where
    35.5 is real, and the story's exit count counted it for the two-exit rules: a false pass on main). On every story
    (a skeptic: a balcony door to outside switched the rule off, every stair counted again)."""
    traced = discharging or {}                           # (a skeptic: an exit_id not its room's is never traced)
    return {d.exit_id for d in story.doors.values() if d.exit_kind in ENTERED_EXITS
            and (d.exit_id not in d.sides or (story.level, d.exit_id) not in traced)}


def _exits_merge_below(story, routes, discharging) -> bool:
    """Whether two of the story's exits are one below it (stairs merging before their door out, 1006.3.3: counted
    once, _distinct_exits): every figure that pairs exits (the story's remoteness, the common paths, the dead ends, a
    space's own doorways apart: #633's round 3) is then withheld, one rule for all of them."""
    return routes is not None and _distinct_exits(story.level, routes.exits, discharging) < len(routes.exits)


def _distinct_exits(level, exits, discharging, alias=None) -> int:
    """How many separate exits: those traced to a shared door-out room are one (stairs merging below, 1006.3.3: the
    exits "maintained until arrival at the exit discharge"; a skeptic: the story counted them two); a door straight
    out is its own. Exit rooms the story joins (`alias`, floor._same_exit: a stair into a passageway or another stair,
    or through a vestibule; #360) are one too (merge train 3: both kept, each joining what the other may not)."""
    alias = alias or {}
    roots = {e: (discharging or {}).get((level, e)) or {(level, "door " + e)} for e in exits}
    group = {e: e for e in roots}

    def top(e):
        while group[e] != e:
            e = group[e]
        return e
    for a, b in itertools.combinations(sorted(roots), 2):
        if (roots[a] & roots[b] or alias.get(a, a) == alias.get(b, b)) and top(a) != top(b):
            group[top(a)] = top(b)
    return len({top(e) for e in roots})


def _two_ways_out(level, exits, discharging) -> bool:
    """Whether two of the exits, traced to their doors out (_discharging), discharge by rooms they share none of: two
    stairs merging into one enclosure are one exit (BCNYS 1006.3.3), however many doors out it leads to below (a
    skeptic, round 2: one enclosure with doors out on two stories counted two). Stairs through a common exit room share
    all of its rooms out, so a merge anywhere is caught."""
    roots = [discharging.get((level, e), set()) for e in exits]
    return any(a and b and not (a & b) for i, a in enumerate(roots) for b in roots[i + 1:])


REMOTE = 0.5                 # 1007.1.1's separation without sprinklers throughout: the most it asks (EBCNYS 804.5.1.1)


def _separate(story, reached, discharging=None) -> dict:
    """The separate exits a room reaches for EBCNYS 804.5.1.1 (work_area.STORY_EXITS): {"count": n} only where it
    reaches two (_exits_reached), its story has a door to outside (on a story with none, a stair or passageway counts as
    an exit on the sleeping rooms' reading, but whether it reaches the exit discharge isn't shown here: BCNYS 1006.3.3,
    the required number of exits "maintained until arrival at the exit discharge or a public way"; review of 804.5.1.1:
    a building with no door to outside passed), and its exits are at least half the story's diagonal apart (1007.1.1's
    separation without sprinklers, the most it asks: a third with sprinklers isn't read here; review of 804.5.1.1: exits
    3 ft apart passed as two); else {"why": ...}."""
    if not reached.get("two"):
        return {"why": reached.get("why")}
    halls = {rid for rid, r in story.rooms.items() if r is not None and r.use == "corridor"}
    if any(len(set(d.sides)) == 2 and set(d.sides) <= halls and not d.exit_kind for d in story.doors.values()) or             any(a != b and {a, b} <= halls for a, b, _ in story.passages):
        # a door or an opening between two corridor rooms may lead into a tenant's own corridor, and the building's
        # fact (no corridor within a dwelling unit) says nothing of tenant spaces: BCNYS 1016.2.1, "without passing
        # through adjacent tenant spaces" (a skeptic on 804.5.1.1: an office reached its second exit through another
        # tenant's; round 3: through an opening, no door, the same)
        return {"why": "a door or opening between corridor rooms on the story may lead into another tenant's own "
                       "corridor, so which exits it reaches without passing through an adjacent tenant space isn't "
                       "shown (BCNYS 1016.2.1)"}
    got = {e for doors in (reached.get("doors") or {}).values() for e in doors}
    if not any(OUTSIDE in d.sides for d in story.doors.values()) and (
            discharging is None or not got or any((story.level, e) not in discharging
                                                  or (story.level, e) in getattr(discharging, "unproven", ())
                                                  for e in got)):   # (a skeptic: a trace by plan alone, no flight
                                                                    # drawn between the stories, shows nothing)
        return {"why": "no door on the story leads outside, so whether its stairs or passageways reach the exit discharge "
                       "isn't shown on it (BCNYS 1006.3.3)"}   # (the coordinator, after merge train 2: shown where
                                                              # each exit it reaches is traced to its door out)
    ratio = reached.get("remoteness_ratio")
    if not isinstance(ratio, (int, float)) or ratio < REMOTE:
        return {"why": f"the exits it reaches are {math.floor(ratio * 100) / 100:.2f} of the story's diagonal apart "
                       "(under half), not shown to be separate "
                       "(BCNYS 1007.1.1: half the diagonal, a third with sprinklers throughout)"
                if isinstance(ratio, (int, float)) else "how far apart the exits it reaches are isn't measured"}
    derived = getattr(discharging, "derived", frozenset())   # (merge train 2: a count resting on a stair's door out
    names = getattr(discharging, "derived_names", {})      # (a skeptic on #351's guard: the stair rooms holding the
    on = sorted({names.get(r, r[1])                         # doors, never the upper story's own)
                 for got in (reached.get("doors") or {}).values() for e in got
                 for r in (discharging or {}).get((story.level, e), set()) & derived})
    leans = sorted({w for r, w in (getattr(discharging, "readings", None) or {}).items()   # (1028 round 2: a count
                    for got in (reached.get("doors") or {}).values() for e in got          # resting on a stair through
                    if r in ((discharging or {}).get((story.level, e)) or ())})            # the level says so)
    plan = sorted({story.rooms[e].name for got in (reached.get("doors") or {}).values() for e in got   # (a trace by
                   if (story.level, e) in getattr(discharging, "unproven", ()) and story.rooms.get(e) is not None})
    leans += [PLAN_ONLY.format(names=", ".join(plan))] if plan else []                 # plan alone, said: #370)
    return {"count": reached["separate"], **({"derived": on, "ground": discharging.ground} if on else {}),
            **({"readings": leans} if leans else {})}


def _exits_reached(story, routes, room, access, figure, building=None, discharging=None) -> dict:
    """Whether the sleeping room's occupants have access to two or more separate and distinct exits (BCNYS 1031.2 item
    1: "access to only one exit"; 1006.3: "access to the required number of separate and distinct exits"; 202 COMMON
    PATH OF EGRESS TRAVEL: "to that point where the occupants have separate and distinct access to two exits"), from
    its routes: {"two": True, "doors": {door id: [exit ids]}} where every exit access door of the room reaches two or
    more distinct exits (by `exit_id`, never by door: two doors into one stair are one exit; an exit's door is an end,
    never passed through, so the routes part where they lead to different exits; the stretch they share before is the
    common path, limited on its own, 1006.2.1) walking only the room's own space (the rooms joined to it by doors or
    passages without crossing a corridor, a lobby, an exit or the outside) and the rooms marked corridor, never another
    space (1016.2.1: never through an adjacent dwelling unit), and every point of the room reaches one of those doors
    (its own common path figure measured); else {"two": False, "why": ...}. A corridor is shared only where the
    building states none is within a dwelling unit (`corridors_within_dwelling_units` false, 1020.2 exception 2's
    fact): a unit's own hall marked a corridor, with its own exit door, would otherwise lend its exit to the rooms off
    the public corridor (review round 1); a lobby may be a unit's foyer, so never crossed here. An exit counts only
    where it surely leads this story's occupants out: an exterior exit door at the level of exit discharge, or a door
    into an exit enclosure or passageway whose room has its own such door on this story, or on a story with no door to
    outside (an upper story); a stair entered on the level it discharges through a lobby or corridor (1028.1), or
    whose door out isn't marked, leads back through the same story (review round 1, `_egress_sides`' own test). Not
    worked out: a space with two or more ways out to the halls, exits or outside (two units joined by a door, a
    lock-off, can't be told apart), a passage out of the room, a room routes cross, a room it serves (decision 1a), a
    door of the room that is itself an exit, a door reaching one exit only. And two count only where they are
    separate and distinct as 1007.1.1 places them (`_apart`, merge review): exit rooms joined to or adjoining each
    other are one exit, and the room's `remoteness_ratio` (its exits' distance over the story's diagonal) is given for
    escape_openings.py to hold to the law's 1007.1.1 rule; the diagonal not measured, not two. Never a guess: two exits set aside the escape opening 1031.2 item 1
    asks (for the stories with one exit Tables 1006.3.4(1) and (2) permit)."""
    if isinstance(access, Stop):
        return {"two": False, "why": access.reason}
    if isinstance(figure, Stop) or figure is None:
        return {"two": False, "why": figure.reason if isinstance(figure, Stop) else
                "the room's own common path isn't measured, so whether every point reaches a door out isn't known"}
    if not access:
        return {"two": False, "why": Stop("no_exit_access", name=room.name).reason}
    if story.zone_of.get(room.id) is not None or room.id in story.served_by:
        return {"two": False, "why": f"routes may cross the room {room.name}, or run on through a room it serves, so "
                                     "which exits each of its points reaches isn't worked out"}
    try:
        exits = {rid for rid in story.rooms if _is_exit(story, rid)}
    except Stop as s:
        return {"two": False, "why": s.reason}
    within = (building or {}).get("corridors_within_dwelling_units") if isinstance(building, dict) else None
    halls = {rid for rid, r in story.rooms.items()       # every hall bounds a space (a unit's own foyer too)
             if rid not in exits and r is not None and r.use in ("corridor", "lobby")}
    shared = {rid for rid in halls if story.rooms[rid].use in HALLS} if within is False else set()
    outside_doors = [d for d in story.doors.values() if OUTSIDE in d.sides]

    def leads_out(d):                                    # an exit this story's occupants surely leave by
        if OUTSIDE in d.sides:
            return d.exit_kind == "exterior_at_discharge"
        if d.exit_kind in ENTERED_EXITS and d.exit_id in d.sides:   # traced to its door out, its own (marked or
            return discharging is not None and (story.level, d.exit_id) in discharging   # derived) or story by story
        return False                                     # a horizontal exit, an exterior stair or ramp: not here

    def why_doubt(d):                                    # why an exit reached isn't counted, in its own words
        if d.exit_kind in ENTERED_EXITS and d.exit_id in d.sides and not outside_doors:
            return (f"{d.exit_id}: a stair or passageway on a story with no door to outside, not traced (its rooms "
                    "overlapping story to story) to an exterior exit door at the level of exit discharge")
        if d.exit_kind in ENTERED_EXITS and d.exit_id in d.sides:
            return (f"{d.exit_id}: a stair or passageway with no door out of its own (marked an exterior exit door, or "
                    "straight outside from its room at the stair's foot, read where flat ground is stated and the room's floor is at "
                    "it) nor traced to one story by story (it may "
                    "discharge back through this story, 1028.1)")
        if d.exit_kind == "horizontal_exit":
            return f"{d.exit_id}: a horizontal exit, not counted here"
        if OUTSIDE in d.sides:
            return f"{d.exit_id}: a door to outside not marked an exterior exit door at the level of exit discharge"
        return f"{d.exit_id}: an exit of a kind not counted here ({d.exit_kind})"
    links = [tuple(d.sides) for d in story.doors.values()] + [(a, b) for a, b, _ in story.passages]
    own, todo = set(), [room.id]                         # the room's own space
    while todo:
        r = todo.pop()
        if r in own:
            continue
        own.add(r)
        todo += [y if x == r else x for x, y in links if r in (x, y)
                 and (y if x == r else x) in story.rooms and (y if x == r else x) not in exits | halls]
    out = [(x, y) for x, y in links if (x in own) != (y in own)]
    if len(out) != 1:
        return {"two": False, "why": f"the space of {room.name} has {len(out)} ways out to the corridors, exits or "
                                     "outside: it may be two dwelling units joined by a door, so which exits each "
                                     "reaches without passing through the other isn't worked out"}
    allowed = own | shared
    edges = routes._chain(frozenset(routes.exits))[2]
    reached = {}
    for did in sorted(access):
        door = story.doors.get(did)
        if door is None:
            return {"two": False, "why": f"the room {room.name} opens by a passage ({did}): which exits each point "
                                         "reaches through it isn't worked out"}
        if door.exit_kind:
            return {"two": False, "why": f"the door {door.name} of the room {room.name} is itself an exit"}
        got, doubt, seen, todo = set(), {}, {did}, [did]
        while todo:                                      # door to door through the allowed rooms' floors only
            v = todo.pop()
            for u, zone, _ in edges.get(v, []):
                if u in seen or not set(zone.rooms) <= allowed:
                    continue
                seen.add(u)
                if story.doors[u].exit_kind:             # an exit: an end, never passed through
                    if leads_out(story.doors[u]):
                        got.add(story.doors[u].exit_id)
                    else:
                        doubt[story.doors[u].exit_id] = why_doubt(story.doors[u])
                else:
                    todo.append(u)
        roots = dict(discharging or {})               # (a skeptic: on a story with a door outside too: a balcony
        for e in got:                                  # door switched the merge check off; a door straight out is
            roots.setdefault((story.level, e), {(story.level, "door " + e)})   # its own way out)
        if len(got) >= 2 and not _two_ways_out(story.level, got, roots):
            doubt.update({e: f"{e}: traced to the same door out as the others reached (they merge before discharge, "
                             "BCNYS 1006.3.3)" for e in sorted(got)[1:]})
            got = set(sorted(got)[:1])
        reached[did] = sorted(got)
        if len(got) < 2:
            return {"two": False, "doors": reached,
                    "why": f"the door {door.name} of the room {room.name} reaches "
                           f"{'one exit' if got else 'no exit'} ({', '.join(sorted(got)) or 'none'}) through its own "
                           "space and the corridors"
                           + ("" if within is False else " (a corridor is crossed only where the building states none "
                                                         "is within a dwelling unit)")
                           + "".join(f"; not counted, {doubt[e]}" for e in sorted(set(doubt) - got))}
    roots = dict(discharging or {})
    for e in exits | {e for got in reached.values() for e in got}:
        roots.setdefault((story.level, e), {(story.level, "door " + e)})
    apart, ratio, separate = _apart(story, exits, links, reached, roots)
    if apart is not None:
        return {"two": False, "doors": reached, "why": f"{room.name}: {apart}"}
    return {"two": True, "doors": reached, "remoteness_ratio": ratio, "separate": separate}


def _apart(story, exits, links, reached, discharging=None) -> tuple:
    """(why not, None, None) where the exits a door of the room reaches aren't two separate and distinct ones, else
    (None, the room's remoteness ratio, the fewest separate exits any of its doors reaches) (merge review of #240). Exit rooms joined to each other by a door or passage, or
    whose floors lie within a wall's thickness of each other (a scissor or interlocking stair drawn as two rooms), are
    one exit: BCNYS 1007.1.1 (p.318) "Interlocking or scissor stairways shall be counted as one exit stairway". The
    ratio is 1007.1.1's figure for the exits this room reaches, as straight.py measures the story's: for each of its
    doors, the farthest-apart pair of the exits it reaches (nearest edges of their closest doors) over the story's
    outer diagonal; the room's is the least over its doors. Which ratio is enough is the law's
    (`general.bc_1007_1_1_remoteness`, held in design_checker/escape_openings.py), never this code's. The diagonal
    not measured: (why, None), never two."""
    group = {e: e for e in exits}

    def top(e):
        while group[e] != e:
            e = group[e]
        return e
    near = [(a, b) for a, b in links if a in exits and b in exits]
    near += [(a, b) for a, b in itertools.combinations(sorted(exits), 2)
             if story.rooms.get(a) is not None and story.rooms.get(b) is not None
             and story.rooms[a].outline.distance(story.rooms[b].outline) <= ADJOINING]
    if discharging is not None:                          # traced to a shared door-out room: one exit (they merge
        roots = {e: discharging.get((story.level, e), set()) for e in exits}   # before discharge, 1006.3.3; a third
        near += [(a, b) for a, b in itertools.combinations(sorted(exits), 2) if roots[a] & roots[b]]   # stair beside
                                                         # two merging was read apart from the farther: round 3)
    alias = getattr(story, "exit_alias", None) or {}      # exit rooms the story reads as one (floor._same_exit: a
    near += [(a, b) for a, b in itertools.combinations(sorted(exits), 2)   # vestibule between them; round 3)
             if alias.get(a, a) == alias.get(b, b)]
    for a, b in near:
        if top(a) != top(b):
            group[top(a)] = top(b)

    def one(e):                                          # an exit that isn't a room (a door out) is its own
        return top(e) if e in group else e
    for did, got in sorted(reached.items()):
        if len({one(e) for e in got}) < 2:
            return (f"the exits its door {did} reaches ({', '.join(got)}) are exit rooms joined to or adjoining each "
                    "other, one exit (BCNYS 1007.1.1: interlocking or scissor stairways are counted as one exit "
                    "stairway)"), None, None
    try:
        across = straight.diagonal(story).length
        straight.held(story)       # the outlines hold the story, as the story's own ratio needs (merge with #281)
    except Stop as s:
        return ("the story's diagonal isn't measured, so how far apart the exits it reaches are (BCNYS 1007.1.1) "
                f"isn't known ({s.reason})"), None, None   # a short or inside-face outline would make close exits look
    doors_of = straight._exits(story)
    members = {}                                         # each exit, or group of joined exit rooms, and its doors
    for e, ds in doors_of.items():
        members.setdefault(one(e), []).extend(ds)
    least = None
    for did, got in sorted(reached.items()):
        best = 0.0                                       # one exit entered by several doors: its closest door counts
        for a, b in itertools.combinations(sorted({one(e) for e in got}), 2):
            if a in members and b in members:
                best = max(best, min(straight.opening(x).distance(straight.opening(y))
                                     for x in members[a] for y in members[b]))
        least = best if least is None else min(least, best)   # every door of the room must reach two apart
    return None, (least or 0.0) / across, min(len({one(e) for e in got}) for got in reached.values())


ADJOINING = 12.0             # in: exit rooms this close (a wall between) are one stair drawn as two (1007.1.1)


HALLS = ("corridor",)        # shared circulation, where the building states no corridor is within a dwelling unit


ENTERED_EXITS = ("exit_enclosure", "exit_passageway")    # the exits a door enters as a room (IBC 1016.1's list)


OUTSIDE_FACT = "story_rooms_exit_directly_outside"
# the rooms a story's inner outline doesn't hold (_outside_outline: straight.outside_inner's, and those the routes don't
# read, by their area outlines), by name, or why that couldn't be read (a string): its gross floor area then doesn't
# take them in, so no share of it, door bound or whole-floor reading is worked out (occupant_load, GOD-172)
ROOMS_OUTSIDE = "rooms_outside_outline"
# {room id: sq ft of its area's outline past the story's inner outline}, for rooms the outline holds to within
# straight.SLACK yet not exactly (_beyond_outline, GOD-174): added back to the area outside every room (occupant_load)
ROOMS_BEYOND = "rooms_beyond_outline_area"
# {room id: sq ft of its area's outline another room's also takes in} (_overlapping, GOD-194), or OVERLAP_UNREAD: whose
# that floor is can't be told, so no share of the story's floor and no count of the story (occupant_load)
ROOMS_OVERLAP = "rooms_overlap_area"
OVERLAP_UNREAD = "whether the story's rooms overlap one another couldn't be read (the shapes couldn't be compared)"
# a room on the plan whose shape isn't read (GOD-173): whether the story's outline holds it isn't known
ROOMS_SHAPE_UNREAD = "rooms_shape_unread"
# a room or enclosed space that no story holds (GOD-173 review round 5): set on every story, whose area may be short by it
ROOMS_ON_NO_STORY = "rooms_on_no_story"
OUTSIDE_UNREAD = "whether every room lies inside the story's inner outline couldn't be read (the shapes couldn't be compared)"
UNITS_FACT = "story_dwelling_units"


def rooms_exit_outside(story, items: dict | None = None, building: dict | None = None, stairs=(), listed=(),
                       said: dict | None = None) -> bool:
    """Whether the story relies on BCNYS 1006.3.4 item 2 ("Rooms, areas and spaces complying with Section 1006.2.1 with
    exits that discharge directly to the exterior at the level of exit discharge, are permitted to have one exit or
    access to a single exit", p.317): every space on it has an exit of its own straight outside.

    The spaces (spaces.py): rooms joined by doors or passages without crossing a corridor, a lobby, an exit or the
    outside (a bedroom off a living room, a workroom or closet off a shop: one space, whose occupants reach its exit
    through it, 1016.2); a corridor or lobby opening into one space only is part of it (a vestibule). True only where
    each space has a door to the outside marked as an exterior exit door at the level of exit discharge (exits are
    marked, never guessed). False only where a space reaches the outside through a corridor or lobby shared with
    another tenant, which the model shows only for dwelling units: the corridor (every room of it marked a corridor:
    a lobby may be a dwelling's own foyer) reaches an exit itself (a door outside, or into an exit), two or more of the
    spaces opening into it hold a room whose function is residential, this one among them, the corridor is this
    space's one way out of itself (no other door, opening or stair within it), and the building states no corridor is
    within a dwelling unit (`corridors_within_dwelling_units` no, BCNYS 1020.2 exception 2's fact); a corridor
    otherwise may be a hallway within one dwelling or tenant space (a house's hall, a shop's back corridor to its
    toilets). False too where the story has no door or opening to the outside and no stair that may stand in a room of
    it other than an exit (_any_way_straight_out): an upper floor whose ways off are its exit stairs. Every other case
    is not measured (Stop): a door to
    the outside not marked so, or onto an exterior stair or ramp; a space whose way out is through such a corridor,
    or only through an exit, or none, on a story with a door or opening to the outside or a stair that may be a
    space's own. A story whose routes aren't read isn't measured either."""
    if story.stops:
        raise Stop("story_not_measured", reasons="; ".join(story.stops))
    links_read_here(story, listed, "outside")
    items = items or {}
    found, halls = spaces.spaces(story, _is_exit)
    groups = [set(g) for g in found]
    residential = {i for i, g in enumerate(found) if any(function_of(items.get(r)) == "residential" for r in g)}
    within_units = (building or {}).get("corridors_within_dwelling_units") if isinstance(building, dict) else None
    shared_rooms = {}                                    # each common space: the rooms of the shared corridor it opens into
    common, private = set(), set()                       # spaces opening into a corridor shared between dwelling units
    for rooms, touched in halls:                         # (common), or into one that may be a space's own (private)
        if len(touched) == 1:                            # a vestibule: part of the one space it opens into
            groups[next(iter(touched))] |= rooms
        elif not touched:
            groups.append(set(rooms))
        elif within_units is False and all(story.rooms[r].use == "corridor" for r in rooms) and \
                len(touched & residential) >= 2 and any(
                OUTSIDE in d.sides or any(s != r and _is_exit(story, s) for s in d.sides if s in story.rooms)
                for d in story.doors.values() for r in rooms if r in d.sides):
            for k in touched & residential:
                shared_rooms[k] = shared_rooms.get(k, set()) | set(rooms)
            common |= touched & residential
            private |= touched - residential
        else:
            private |= touched
    if not groups:
        raise Stop("outside_no_rooms")
    unclear = None
    for i, group in enumerate(groups):
        outside = sorted((d for d in story.doors.values() if OUTSIDE in d.sides and group & set(d.sides)),
                         key=lambda d: d.id)
        names = ", ".join(sorted(story.rooms[r].name for r in group))
        if any(d.exit_kind == "exterior_at_discharge" for d in outside):
            continue
        if outside:
            unclear = unclear or Stop("outside_door_not_marked", name=names, door=outside[0].name)
        elif i in common:
            # "no" only where the shared corridor is the space's one way out of itself: any other door or opening
            # (into an exit, or into another hall, a vestibule shared with a closet) may be its own direct way out
            links = [(d.name, set(d.sides)) for d in story.doors.values()] + \
                [(f"the opening between {_room_name(story, a)} and {_room_name(story, b)}", {a, b})
                 for a, b, _ in story.passages]
            other = sorted(name for name, sides in links if sides & group and sides - group
                           and not (sides - group) <= shared_rooms[i])
            if other:
                unclear = unclear or Stop("outside_into_exit", name=names, door=other[0])
                continue
            if any(_stair_in(st, group, story) for st in stairs):   # a stair within it: a way out to another story
                unclear = unclear or Stop("outside_stair", name=names)
                continue
            return False
        elif i in private:
            unclear = unclear or Stop("outside_hall_unclear", name=names)
        else:
            unclear = unclear or Stop("outside_way_unclear", name=names)
    if unclear:
        if not _any_way_straight_out(story, groups, halls, stairs):
            if said is not None:
                said["reading"] = NO_WAY_OUT_READING
            return False
        raise unclear
    return True


NO_WAY_OUT_READING = (
    "Gordium's reading, to confirm: no room on this story exits directly outside (BCNYS 1006.3.4 item 2), since no "
    "door or opening on it leads outside and its only ways off are exit stairs or passageways. Item 2 is read as "
    "rooms at the level of exit discharge, each with its own door straight outside, as Indiana's State Building "
    "Commissioner read the same words (CEB-2019-31-2014): a room whose own exit stair discharges outside on a lower "
    "story is taken not to qualify. If one does, its story may have a single exit.")


def _any_way_straight_out(story, groups, halls, stairs) -> bool:
    """Whether any space on the story may have an exit straight outside from this story (BCNYS 1006.3.4 item 2, p.317:
    "exits that discharge directly to the exterior at the level of exit discharge"): a door (or an opening that may be
    one) of the story to the outside, or a stair that may stand in a room of it that isn't an exit (a space's own stair
    down to its own door out: test_a_stair_within_a_space_on_the_shared_corridor_is_never_a_no). With neither, every
    way off the story is through an exit entered as a room (an exit stair's enclosure, an exit passageway): "no" on
    Gordium's reading of item 2, said beside it to confirm (NO_WAY_OUT_READING, as `rests_on`): rooms at the level of exit
    discharge, each with its own door straight outside. The same words, in the 2014 IBC's 1021.2 exception 1, were so
    read by Indiana's State Building Commissioner (written interpretation CEB-2019-31-2014 IBC-1021.2-Exc1, Indiana
    Register 2020-01-22, https://secure.in.gov/dhs/files/CEB-2019-31-2014-IBC-1021.2-Exc-1-Register-Publication.pdf):
    "Having to leave story "A" in order to exit outside on story "B" eliminates story "A" from qualification", and "a
    full story of exterior stairs ... is considered an exit, and exit discharge does not occur until the stairs have
    been fully traversed". Another state's reading, not New York's: item 5.2 uses the same words for an upper dwelling
    unit's own exit, so a suite whose own exit stair discharges outside may be read otherwise: hence a reading to
    confirm, not a fact (GOD-156, review rounds of
    #609: an upper office floor read "not measured", so its long dead end could never fail). Every link the
    description gives was read on the story (links_read_here) before this is asked."""
    if any(OUTSIDE in d.sides for d in story.doors.values()):
        return True
    spaces_here = set().union(*groups, *[set(h) for h, _ in halls])
    exits = {r for r in story.rooms if r not in spaces_here and story.rooms[r] is not None}
    rooms = {r: room for r, room in story.rooms.items() if room is not None}
    for st in stairs:
        points = st.get("points") if isinstance(st, dict) else None
        if not points:                                   # a stair that may be anywhere: may be a space's own
            return True
        for p in points:
            pt = Point(p)
            if any(rooms[r].outline.buffer(1).contains(pt) for r in spaces_here if r in rooms) or \
                    not any(rooms[r].outline.contains(pt) for r in exits):
                return True                              # in or by a space, or in no exit: may be a space's own
    return False


def _links_listed(description) -> list:
    """Every way between rooms, or out, the description gives: (kind, id, room ids) for each door, passage, and opening
    that may be a door (`openings` lists windows and doors: one whose operation names a door, or doesn't say, may be a
    door to the outside the `doors` list left out: one with a listed door's id, naming one of its rooms or none, is
    that door, as Revit sends each; a fixed unit stating no clear opening doesn't open, so is never a way out); one
    whose rooms can't be read (or a list that isn't one) as ("unread", None, []): it may be any room's."""
    out = []
    given_doors = description.get("doors")
    door_sides = {d["id"]: d.get("sides") for d in given_doors if isinstance(d, dict) and isinstance(d.get("id"), str)} \
        if isinstance(given_doors, list) else {}
    for key, kind, sides_key in (("doors", "door", "sides"), ("passages", "passage", "rooms"),
                                 ("openings", "opening", "room")):
        given = description.get(key)
        if given is None:
            continue
        if not isinstance(given, list):
            out.append(("unread", None, []))
            continue
        for d in given:
            sides = d.get(sides_key) if isinstance(d, dict) else None
            if kind == "opening":
                operation = d.get("operation") if isinstance(d, dict) else None
                if isinstance(operation, str) and (IS_DOOR.get(operation) is False or
                                                   (operation == "fixed" and d.get("stated_clear") is None)):
                    continue                             # a window, or a unit that doesn't open (one stating a clear
                #                                          opening contradicts its "fixed": it may be a door)
                oid = d.get("id") if isinstance(d, dict) else None
                if isinstance(oid, str) and oid in door_sides and \
                        (sides is None or (isinstance(door_sides[oid], list) and sides in door_sides[oid])):
                    continue                             # a listed door, judged as one
                sides = [sides] if isinstance(sides, str) else None
            if not isinstance(sides, list) or not all(isinstance(x, str) for x in sides):
                out.append(("unread", None, []))
                continue
            ref = d.get("id") if kind != "passage" else None
            if not isinstance(ref, str) or (kind == "opening" and ref in door_sides):
                ref = None                               # no id, or a door's id for another room: never a door read
            out.append((kind, ref, list(sides)))
    return out


def links_read_here(story, listed, prefix: str) -> None:
    """Raises Stop (`<prefix>_link_unread` or `<prefix>_link_elsewhere`) unless every door, passage and opening that
    may be a door the description gives (`_links_listed`) touching a room of the story was read on it: one drawn on
    another level (and so stopped only there), a door listed only among the openings, or one whose rooms can't be read,
    may be a space's own way out, which the story would then not show."""
    here = set(story.rooms)
    read_doors = set(story.doors)
    read_pairs = {frozenset((a, b)) for a, b, _ in story.passages}
    for kind, key, sides in listed:
        if kind == "unread":
            raise Stop(f"{prefix}_link_unread")
        mine = set(sides) & here
        if not mine:
            continue
        if (kind in ("door", "opening") and key not in read_doors) or \
                (kind == "passage" and frozenset(sides) not in read_pairs):
            raise Stop(f"{prefix}_link_elsewhere", name=", ".join(sorted(story.rooms[r].name for r in mine)))


def _room_name(story, rid) -> str:
    room = story.rooms.get(rid)
    return room.name if room is not None else rid


def _may_discharge(story, marked_below, reached) -> bool:
    """Whether an exit stair may discharge through this story's rooms (routes/serves.py): a story with a door marked
    an exterior exit door at discharge; any other story with a door to outside, unless no flight reaches it
    (`reached`: a flight stands in one of its rooms, or where they stand isn't known) and a story lower down has a
    door so marked. Where a flight reaches it, another story's occupants may come to it and out its door whatever is
    marked lower down: a marked door in a walk-out basement or a second building down the slope that the stair never
    reaches (review of round 4: they hid the front door, a false pass), or a basement's occupants coming up its stair
    to an unmarked front door. Marks can't tell a balcony's door from a front door, so a story a flight reaches is
    never set aside by them (its doors then carry another story's occupants, not worked out: a review)."""
    out = [d for d in story.doors.values() if OUTSIDE in d.sides]
    if any(d.exit_kind == "exterior_at_discharge" for d in out):
        return True
    return bool(out) and (reached or not marked_below)


def _level_elevations(description) -> dict:
    """{level id: its elevation in inches}; a level that can't be read is left out (then never "lower down")."""
    out = {}
    try:
        reader = Reader(description["units"])
    except Exception:
        return out
    for lv in _listed(description, "levels"):
        try:
            out[lv["id"]] = reader.length(lv["elevation"], "a level's elevation")
        except Exception:
            continue
    return out


def _marked_below(level, marked, elevations) -> bool:
    """Whether a story strictly lower down (by more than 1/16 in) has a marked exterior exit door at discharge."""
    here = elevations.get(level)
    if here is None:
        return False
    return any(elevations.get(m) is not None and elevations[m] < here - 1 / 16 for m in marked)


RISER = 12.0        # in: the most a flight's end may stand from the floor it steps onto (any riser is less)
LANDING = 96.0      # in: the farthest apart in plan a flight's top and the next flight's foot may be (across a landing)


def _flight_lands_unroomed(description) -> bool:
    """Whether where a flight arrives or starts isn't known, so a door's load can't leave that story's stair out
    (routes/serves.py): rooms_holding_stairs counts the highest room at or below each nosing, on any level, which
    misses the room a flight serves where
      - a nosing lies at a story's level (within 1 in) where no room of that level covers it (an opening to below
        left out of a hall's outline); a level marked not a story (a datum such as a plate height) counts only at a
        flight's top, since a flight passing it carries on;
      - a nosing lies just under a room's own floor (more than 1/16 in and at most 1 in below it, where the room
        covers it in plan: a room drawn on a raised slab or a base offset; the confirming skeptics of round 4);
      - its foot (its lowest nosing) stands over no room of the floor it starts from: the highest story level at or
        below it (within 1 in), or where none is, a room within a riser (12 in) below it (a stairwell left out of
        Level 1's outline over a basement room: the room under it was counted, Level 1's never);
      - its top (its highest nosing) stands under a room covering it whose floor is more than 1/16 in and at most a
        riser above it (it steps up into that room), or lands nowhere known: on no level (within 1 in), no room
        covering it with its floor within 1 in below it, and no other flight's foot within a riser above it and
        within 8 ft of it in plan (a landing's next flight); and a landing so joined is known only where no room
        within 8 ft in plan of its top or of the next flights' feet has its floor within a riser of the landing's
        height (a split-level room beside a landing it doesn't cover: people may step from the landing into it), the
        rooms the flights stand over aside (their own stair room).
    Anything unreadable: True (not known)."""
    try:
        reader = Reader(description["units"])
        stories, datums = [], []
        for key in ("levels", "all_levels"):
            for lv in _listed(description, key):
                if isinstance(lv, dict) and "elevation" in lv:
                    z = reader.length(lv["elevation"], "a level's elevation")
                    (datums if key == "all_levels" and lv.get("not_a_story") is True else stories).append(z)
        rooms = [(reader.outline(r.get("floor"), "the room's floor").buffer(1 / 16), floor_elevation(r, reader))
                 for r in _listed(description, "rooms") if isinstance(r, dict) and r.get("floor") is not None]
        flights = []                                      # (the foot's points, the top's points)
        nosings_of = []                                   # each flight's nosings, as flights
        for st in description.get("stairs") or []:
            given = (st.get("nosings") or []) if isinstance(st, dict) else []
            nosings = [reader.points(nosing, 3, f"nosing {n}", 2) for n, nosing in enumerate(given, 1)]
            if not nosings:
                continue
            high = max(z for pts in nosings for _, _, z in pts)
            for pts in nosings:
                for x, y, z in pts:
                    levels = stories + (datums if abs(z - high) <= 1.0 else [])
                    at = [lv for lv in levels if abs(lv - z) <= 1.0]
                    if at and not any(abs(level - z) <= 1.0 and level <= z + 1 / 16 and floor.covers(Point(x, y))
                                      for floor, level in rooms):     # as rooms_holding_stairs counts a room under it
                        return True
                    if any(z + 1 / 16 < level <= z + 1.0 and floor.covers(Point(x, y)) for floor, level in rooms):
                        return True                   # just under a room's own floor: it may arrive in that room
            flights.append((min(nosings, key=lambda pts: min(z for _, _, z in pts)),
                            max(nosings, key=lambda pts: max(z for _, _, z in pts))))
            nosings_of.append(nosings)
        every = stories + datums
        for i, (foot, top) in enumerate(flights):
            for x, y, z in foot:
                below = [lv for lv in stories if lv <= z + 1 / 16]
                under = [level for floor, level in rooms if level <= z + 1 / 16 and floor.covers(Point(x, y))]
                if not under or max(under) < (max(below) - 1.0 if below else z - RISER):
                    return True                   # its foot over no room of the floor it starts from
            for x, y, z in top:
                here = Point(x, y)
                if any(z + 1 / 16 < level <= z + RISER and floor.covers(here) for floor, level in rooms):
                    return True                   # it steps up into a room just above its top
                on_floor = (any(abs(lv - z) <= 1.0 for lv in every)
                            or any(z - 1.0 <= level <= z + 1 / 16 and floor.covers(here) for floor, level in rooms))
                if on_floor:
                    continue
                joined = [j for j, (other, _) in enumerate(flights) if j != i
                          and any(0 <= fz - z <= RISER and here.distance(Point(fx, fy)) <= LANDING
                                  for fx, fy, fz in other)]
                if not joined:
                    return True                   # it stops short of any floor and no flight goes on from there
                # the landing reaches from this top to the next flights' feet; a room beside any of them at about the
                # landing's height may be entered from it, but not the rooms the flights themselves stand over
                ends = [here] + [Point(fx, fy) for j in joined for fx, fy, _ in flights[j][0]]
                stood = [(Point(x2, y2), z2) for k in [i, *joined] for pts in nosings_of[k] for x2, y2, z2 in pts]
                if any(abs(level - z) <= RISER and any(floor.distance(q) <= LANDING for q in ends)
                       and not any(level <= z2 + 1 / 16 and floor.covers(q)
                                   and level >= max(lv for f, lv in rooms if lv <= z2 + 1 / 16 and f.covers(q))
                                   for q, z2 in stood)
                       for floor, level in rooms):          # a room the flights stand over: the highest at or below
                                                            # a nosing, as rooms_holding_stairs counts it
                    return True                   # a room beside the landing at about its height: it may be entered
        return False
    except Exception:                                     # never a crash, never a guess
        return True


def _stair_in(stair, group, story) -> bool:
    """Whether a stair may stand in `group`: a nosing end (plan points, inches) in or within an inch of one of its
    rooms, or the stair not placed wholly in other rooms of the story (its points can't be read, or one stands in no
    room outside the group: a stairwell left out of a room's outline): only a stair placed elsewhere is outside it."""
    points = stair.get("points")
    if not points:
        return True
    rooms = {r: room for r, room in story.rooms.items() if room is not None}
    if any(rooms[r].outline.buffer(1).contains(Point(p)) for p in points for r in group if r in rooms):
        return True
    # elsewhere only in the building's shared circulation: a corridor, lobby or exit, or a room of a space opening into
    # one; a room joined to nothing, or only to rooms like it or the outside, may be this space's own stairwell with
    # its opening left out
    try:
        shared = _circulation(story)
    except Stop:
        return True
    return not all(any(room.outline.contains(Point(p)) for r, room in rooms.items() if r not in group and r in shared)
                   for p in points)


def _circulation(story) -> set:
    """The rooms of the story's circulation shared between spaces: each hall (corridors, lobbies) opening into two or
    more spaces, the exits entered from one, and every room of the spaces such a hall opens into (spaces.py), so a
    stair placed wholly in them is another space's. A hall or exit only one space (or none) opens into may be that
    space's own: not shared."""
    found, halls = spaces.spaces(story, _is_exit)
    shared_halls = [(h, touched) for h, touched in halls if len(touched) >= 2]
    hall_rooms = set().union(*[h for h, _ in shared_halls]) if shared_halls else set()
    grouped = set().union(*found) if found else set()
    all_halls = set().union(*[h for h, _ in halls]) if halls else set()
    exits = {r for r in story.rooms if r not in grouped and r not in all_halls}
    links = [set(d.sides) for d in story.doors.values()] + [{a, b} for a, b, _ in story.passages]
    entered = {r for r in exits if any(r in sides and sides & hall_rooms for sides in links)}
    out = hall_rooms | entered
    for _, touched in shared_halls:
        for i in touched:
            out |= found[i]
    return out


def _is_exit(story, rid) -> bool:
    """Whether the room is itself an exit (an exit stair's enclosure, an exit passageway: exits entered as rooms), not a
    space the exits serve: a door of it marked `exit_enclosure` or `exit_passageway` enters it (its `exit_id` is this
    room, as the format gives an enclosure's doors, docs/interior/interior_description_format.md). A horizontal exit
    leaves the rooms on both its sides spaces (each is a refuge area the other side's exit access reaches, 1026), as
    an exterior exit door at discharge or onto an exterior stair or ramp leaves its room one. No such door of it, or
    each one entering the room on its other side, and it is a space; one whose exit is neither room it joins (a
    stair's own id) leaves it unknown (Stop)."""
    entered = sorted((d for d in story.doors.values() if rid in d.sides and d.exit_kind in ENTERED_EXITS),
                     key=lambda d: d.id)
    if any(d.exit_id == rid for d in entered):
        return True
    for d in entered:
        other = next((s for s in d.sides if s != rid), None)
        if d.exit_id != other:
            raise Stop("exit_side_unclear", name=story.rooms[rid].name if story.rooms.get(rid) else rid,
                       door=d.name, exit_id=d.exit_id)
    return False


def _least_ceiling(p: dict, measure: str, item, reader) -> None:
    """The room's least ceiling height (BCNYS 1003.2, the means of egress's ceiling height) in inches, read from the
    room's own description exactly as the house code's rooms read it (interior/rooms.least_ceiling: a flat
    `ceiling_height`, or the ceiling pieces, which must cover the whole floor; the least over the whole room, a beam,
    duct or soffit drawn under the ceiling included). Not read (no ceiling given, both given, a piece or the floor that
    can't be read, a gap in the pieces): not measured, with its reason, never a figure."""
    if reader is None:                          # called without the description's units: nothing measured
        p["not_measured"][measure] = Stop("not_measured_yet").reason
        return
    try:
        if not isinstance(item, dict):
            raise InteriorStop("no_ceiling")
        floor = reader.outline(item.get("floor"), "the room's floor outline")
        p["measures"][measure] = tidy(least_ceiling(item, reader, floor))
    except InteriorStop as s:
        p["not_measured"][measure] = s.reason


def _withhold_ceilings(parts: dict, floor, description) -> None:
    """BCNYS 1003.2 (review round 3): a room the floor's reading can't place on a story (no level, a level the model
    doesn't list, an entry it can't read) or one a door or passage names that isn't given is no part, so its ceiling
    is no row: the rooms read could all pass while it is 6 ft. Every room's and corridor's least ceiling height is
    withheld then, naming the rooms, never a pass over the rooms read alone. (An outdoor room is the outside here:
    the exterior flag's.)"""
    placed = {rid for story in floor.stories.values() for rid in story.rooms}
    unread = []
    for n, r in enumerate(_listed(description, "rooms"), 1):
        rid = r.get("id") if isinstance(r, dict) else None
        if not isinstance(rid, str) or rid not in placed:
            unread.append(name_of(r) if isinstance(r, dict) and rid is not None else f"room #{n}")
    for key in ("doors", "passages"):
        for d in _listed(description, key):
            sides = (d.get("sides") if key == "doors" else d.get("rooms")) if isinstance(d, dict) else None
            for side in sides if isinstance(sides, list) else []:
                if isinstance(side, str) and side != OUTSIDE and side not in placed:
                    unread.append(f"{side} (named by a {key[:-1]} but not given)")
    if not unread:
        return
    why = Stop("ceiling_rooms_unread", reasons=", ".join(sorted(set(unread)))).reason
    for kind, m in (("space", "space_least_ceiling_height"), ("corridor", "corridor_least_ceiling_height")):
        for p in parts.get(kind) or []:
            if m in p["measures"]:
                del p["measures"][m]
                p["not_measured"][m] = why


ROUTES_NOT_MEASURED = "routes_not_measured"   # a space's `more`: why its story's routes (whose egress passes through
                                              # it, 1004.2) aren't known; design_checker.occupant_load reads it


def _floor_area(p: dict, name: str, item, reader) -> None:
    """`space_floor_area` in sq ft (BCNYS 1004.5, Table 1004.5: the area a room's occupant load is worked out from),
    measured whether or not the story's routes are: the room's outline at its finished wall faces, its outer loop only
    (a column or chase inside it, `holes`, isn't taken off, nor anything standing inside it: the area is never less
    than the floor its occupants have). Read from `floor`, the routes' own outline, where the host gives it (the same
    polygon the routes walk, so the occupant load and every area counted from the story's rooms agree), else from
    `area_outline`, the same outline the host gives for the area alone where it leaves `floor` out (something stands
    inside the room without bounding it, a linked model reaches over it:
    docs/interior/interior_description_format.md). A room off the plan (not enclosed, redundant, unplaced), one with
    neither outline (a curved boundary, never its chord) or one whose outline can't be read: not measured, with why,
    never 0.

    Only the occupant load reads this measure (design_checker.occupant_load) and the rules over it (903.2.1's fire
    area, where more area is never kinder); a minimum floor area (a habitable room, a sleeping room, an efficiency
    unit) is read from `floor` alone by the house measuring (interior/rooms.py), never from this or `area_outline`
    (an outline that may hold a column or a wall standing in it overstates the area a minimum asks)."""
    if not isinstance(item, dict):
        p["not_measured"]["space_floor_area"] = Stop("area_no_outline", name=name).reason
        return
    if item.get("on_plan") is False:
        p["not_measured"]["space_floor_area"] = Stop("area_off_plan", name=name).reason
        return
    key = "floor" if item.get("floor") is not None else "area_outline" if item.get("area_outline") is not None else None
    if key is None:
        p["not_measured"]["space_floor_area"] = Stop("area_no_outline", name=name).reason
        return
    if reader is None:                          # called without the description's units: nothing measured
        p["not_measured"]["space_floor_area"] = Stop("not_measured_yet").reason
        return
    try:
        outline = reader.outline(item[key], "the room's floor outline" if key == "floor" else "the room's area outline")
    except InteriorStop as s:
        p["not_measured"]["space_floor_area"] = Stop("area_not_read", name=name, reason=s.reason).reason
        return
    p["measures"]["space_floor_area"] = outline.area / SF


def _space_part(rid, name, story, routes, room, access, figures, why_not, uses=None, items=None, reader=None,
                drawn_apart=frozenset()) -> dict:
    p = _part(rid, name, story.level)
    _least_ceiling(p, "space_least_ceiling_height", (items or {}).get(rid), reader)
    p["not_measured"]["space_occupant_load"] = Stop("stated_not_given", what=STATED["space_occupant_load"]).reason
    _floor_area(p, name, (items or {}).get(rid), reader)          # whatever its routes (section group 3)
    if room is None:
        why = Stop("room_not_measured", name=name, reason="its story's routes need review").reason
        for m in ("space_exit_count", "space_common_path", SPACE_RATIO, *intervening.MEASURES):
            p["not_measured"][m] = why
        p["more"][ROUTES_NOT_MEASURED] = Stop("story_not_measured", reasons="; ".join(
            story.stops or [story.left_out.get(rid) or "its floor isn't read"])).reason   # (the solid story: its own)
        return p
    if routes is None:
        why = Stop("story_not_measured", reasons="; ".join(story.stops)).reason
        for m in ("space_exit_count", "space_common_path", SPACE_RATIO, *intervening.MEASURES):
            p["not_measured"][m] = why
        p["more"][ROUTES_NOT_MEASURED] = why
        return p
    try:
        p["measures"]["space_is_exit"] = _is_exit(story, rid)
    except Stop as s:
        p["not_measured"]["space_is_exit"] = s.reason
    if isinstance(access, Stop):
        p["not_measured"]["space_exit_count"] = access.reason
        p["not_measured"][SPACE_RATIO] = access.reason
    else:
        p["measures"]["space_exit_count"] = len(access or {})
        p["more"]["exit_access"] = sorted(access or {})
        try:
            got, how = _space_ratio(story, room, access or {}, uses)
            if isinstance(got, list):                    # the room alone, and with the rooms through it
                p.setdefault("readings", {})[SPACE_RATIO] = [{"value": v, "named": {q: a}} for v, q, a in got]
                p["not_measured"][SPACE_RATIO] = Stop("space_ratio_readings", name=name, rooms=", ".join(
                    story.rooms[r].name for r in how["rooms_through"])).reason
            else:
                p["measures"][SPACE_RATIO] = got
            if how is not None:
                p["more"][SPACE_RATIO] = how
        except Stop as s:
            p["not_measured"][SPACE_RATIO] = s.reason
    # the rooms its routes pass through before an exit (1016.2: routes/intervening.py)
    counts, why = intervening.passed(story, rid, access, uses or {}, items, drawn_apart=drawn_apart)
    p["measures"].update(counts)
    p["not_measured"].update(why)
    common = figures.get(rid)
    if isinstance(common, Stop) or common is None:
        p["not_measured"]["space_common_path"] = common.reason if common is not None else why_not
        if isinstance(common, Stop):              # the room it stops at (this one), with its stop's key: the panel's
            p["more"]["space_common_path"] = {"room_ids_not_measured": {
                rid: {"name": name, "why": common.reason, "stop": common.key}}}
        common = None
    if common is not None:
        p["measures"]["space_common_path"] = _feet(common.figure)
        p["more"]["space_common_path"] = _figure(common)
        if len(routes.exits) >= 2:                # sampled, never proved: what is (_common_path_ceilings, GOD-152)
            p["more"]["space_common_path"][PROVED] = _proved_at_most(routes, rid)
    return p


SPACE_TRAVEL = "this space's travel distance"   # what bounds a space's common path, in the words (stops.py's
                                                # common_path_at_most_travel: "no longer than {whose}, {most} ft")
PROVED = "proved"     # a space's common path's `more`: {"at_most": its travel figure, ft} or {"not_proved": why}


def _proved_at_most(routes, rid) -> dict:
    """What is proved of a space's common path where its story has two exits or more (GOD-152): no longer than the
    space's own travel figure. A point's common path is the walk it shares toward two exits, never past the nearer
    exit, so never longer than its travel distance to the nearest exit; and the travel figure is a proved bound over
    the space's floor (decision 3: a route grows no faster than you walk). The sampled common path has no such proof:
    it can grow faster than you walk toward a place where two routes part, then fall to nothing (review round 1 of
    #597: a room's figure 60.44 in, a point 1 in off measuring 60.67 in)."""
    try:
        return {"at_most": _feet(farthest(_TravelOnly(routes, {rid})).figure)}
    except Stop as s:
        return {"not_proved": "its travel distance, which would bound it, isn't measured: " + s.reason}


def _common_path_ceilings(parts) -> None:
    """GOD-152: a space's sampled common path (story with two exits or more), and a story's (review round 1 of #606),
    goes to the rules only as the most it can be, its own travel figure (`bounds`: rule_format.parts.under_bounds, a pass only where every value up to it
    passes, a needs review where they differ); the sampled figure stays in `more` and in the words. Worked last,
    after every step that withholds the figure (an untraced or merged exit, a solid story): a figure withheld stays
    withheld. A figure standing on a reading to confirm, a requirement or a statement of the architect's (`confirm`,
    `rests_on`, `architect_stated`): not measured (a most-it-can-be carries no such words: they would be dropped)."""
    for kind, m, travel, whose in [("space", "space_common_path", None, SPACE_TRAVEL),
                                   ("story", "common_path_of_travel", "egress_travel_distance",
                                    "the story's travel distance"),
                                   ("story", OCCUPIED["common_path_of_travel"], OCCUPIED["egress_travel_distance"],
                                    "the travel distance over the story's occupied rooms")]:
        for p in parts.get(kind) or []:
            if travel is not None:                # a story's: its own travel figure, proved, over the same rooms
                _story_common_proved(p, m, travel)
            _ceiling_of(p, m, whose)


def _story_common_proved(p, m, travel) -> None:
    """A story's sampled common path (review round 1 of #606: Maine's rules read it) is proved only up to the story's
    own travel figure over the same rooms, when that is measured: `PROVED` beside it, as a space's. Equal to it (one
    exit: the common path is the travel distance itself), it is proved: nothing to add."""
    value, most = p["measures"].get(m), p["measures"].get(travel)
    shown = p["more"].get(m)
    if not isinstance(value, (int, float)) or isinstance(value, bool) or not isinstance(shown, dict):
        return
    if isinstance(most, (int, float)) and not isinstance(most, bool) and most == value:
        return
    shown[PROVED] = ({"at_most": float(most)} if isinstance(most, (int, float)) and not isinstance(most, bool)
                     else {"not_proved": "the story's travel distance, which would bound it, isn't measured"})


def _ceiling_of(p, m, whose) -> None:
    """One part's sampled common path m moved to `bounds` (the most it can be: PROVED's), or not measured."""
    value, proved = p["measures"].get(m), ((p["more"].get(m) or {}).get(PROVED) if isinstance(p["more"].get(m),
                                                                                               dict) else None)
    if not isinstance(proved, dict) or isinstance(value, bool) or not isinstance(value, (int, float)):
        return
    del p["measures"][m]
    sampled = f"{value:.2f}"
    stated = any(m in (p.get(k) or {}) for k in ("confirm", "rests_on", "architect_stated"))
    least = (p["more"].get(m) or {}).get("greatest_sample")     # a real point's: never over what is proved
    under = isinstance(least, (int, float)) and isinstance(proved.get("at_most"), (int, float)) and \
        proved["at_most"] < least
    if isinstance(proved.get("at_most"), float) and math.isfinite(proved["at_most"]) and not stated and not under:
        why = Stop("common_path_at_most_travel", sampled=sampled, most=f"{proved['at_most']:.2f}",
                   whose=whose).reason
        p["not_measured"][m] = why
        p.setdefault("bounds", {})[m] = {"at_most": proved["at_most"], "why": why}
    else:
        words = proved.get("not_proved") or (
            "its travel distance, which would bound it, is under a point measured on its floor" if under else
            "its travel distance, which would bound it, isn't a finite number" if not stated else
            "it stands on " + "; ".join(str((p.get(k) or {})[m]) for k in ("confirm", "rests_on",
                                                                            "architect_stated")
                                        if m in (p.get(k) or {})))
        p["not_measured"][m] = Stop("common_path_unproved", sampled=sampled, why=words).reason


def _space_ratio(story, room, access: dict, uses: dict | None = None) -> tuple:
    """(the space's own `space_exit_remoteness_ratio` or its two readings, how it was worked or None): BCNYS 1007.1.1
    asks that the exits or exit access doorways of "spaces, including individual building stories" be placed apart
    (1007.1: "Exits or exit access doorways from spaces, including individual building stories ..."), measured as
    the story's is (straight.py: the nearest edges of the two doors' clear openings, each taken through its whole
    wall, in a straight line, the shortest choice; 1007.1.1.1 item 1 "to any point along the width of the doorway"),
    over "the maximum overall diagonal dimension of the building or area to be served" (the longest straight line
    between two points of its outline grown all round by the thickest wall read on the story, Gordium's reading,
    never the room's own walls' faces: the longer diagonal, the cautious side for an at-least limit, as the story's
    outer outline in straight.py). Its exit access doorways are the room's doors a route leaves by (`access`); the
    two farthest apart count, two doors into one exit (an exit's doors, joined exit rooms: straight._exits) never
    measured apart, as the story's ratio never does (round 1 of #GOD-136's review).

    The area those doors serve is the room and every room whose way out may pass through it (a bedroom off a living
    room, a closet: _served_rooms, never past a corridor or an exit): with none, one figure, exact;
    with some, two readings, the room alone (the most the ratio can be) and the room with them (the least), so a rule
    passes only on the larger area and fails only on the room alone (round 1: a lobby two rooms pass through read its
    doors 0.55 of its own diagonal apart, 0.21 of the area they serve). Fewer than two doors: 0 (parts.yaml), never
    asked by 1007.1.1.

    Never a figure for a room that opens into another without a door (a passage: a room separation line, an opening
    drawn as a gap): the space then runs on beyond the room, its exit access doorways others too (an open kitchen and
    living room drawn as two rooms). A door that isn't read (its width or sides not given) stops the story's routes,
    so no room on it is given a ratio (the story's own reason; #633's round 1)."""
    if len(access) < 2:
        return 0.0, None
    if any(room.id in (a, b) for a, b, _ in story.passages):
        raise Stop("space_ratio_open", name=room.name)
    doors = [story.doors[k] for k in sorted(access)]     # each a door read: a passage was stopped above
    alias = getattr(story, "exit_alias", None) or {}

    def exit_of(d):                                      # one exit's doors share it; any other door is its own
        return ("exit", alias.get(d.exit_id, d.exit_id)) if d.exit_kind and d.exit_id is not None else ("door", d.id)
    pairs = [(straight.opening(x).distance(straight.opening(y)), x.id, y.id)
             for x, y in itertools.combinations(doors, 2) if exit_of(x) != exit_of(y)]
    if not pairs:                                        # every door into one exit: no two apart
        return 0.0, {"doors": sorted(access), "one_exit": True}
    apart, a, b = max(pairs)
    served = _served_rooms(story, room, set(access), uses or {})

    wall = max([straight.WALL_MIN] + [d.thickness for d in story.doors.values()])

    def diagonal(ids):                                   # grown by the thickest wall read on the
        shape = unary_union([story.rooms[r].outline.buffer(wall, join_style=2)   # story round each room (the longer
                             for r in ids]).convex_hull                         # diagonal, the cautious side, as the
        # story's: straight.py; round 2 of the review)
        hull = list(shape.exterior.coords)[:-1] if hasattr(shape, "exterior") else []
        return max((math.dist(p, q) for p, q in itertools.combinations(hull, 2)), default=0.0)
    alone = diagonal([room.id])
    if alone <= 0:
        raise Stop("space_ratio_no_diagonal", name=room.name)
    how = {"doors": [a, b], "apart": _feet(apart), "diagonal": _feet(alone)}   # ft, the ratio their quotient (the
                                                                               # pane says them: RATIO_LENGTHS)
    if not served:
        return apart / alone, how
    whole = diagonal([room.id, *sorted(served)])
    how.update({"rooms_through": sorted(served), "diagonal_with_them": _feet(whole)})
    return [(apart / alone, SPACE_RATIO_QUESTION, SPACE_RATIO_ALONE),
            (apart / whole, SPACE_RATIO_QUESTION, SPACE_RATIO_WITH)], how


SPACE_RATIO_QUESTION = "space_ratio_area_served"         # parts.py READING_QUESTIONS
SPACE_RATIO_ALONE, SPACE_RATIO_WITH = "room_alone", "with_rooms_passing_through"


def _served_rooms(story, room, access: set, uses: dict) -> set:
    """The rooms whose way out may pass through `room`, or that lie beyond its exit access doorways: reached from it by
    any of its doors (a hall beyond one of its doorways, whose people may come back through it to its other doorways:
    round 4 of the review) and on by their doors and their openings without a door (passages: round 2, a room open to
    one behind it), never into a corridor (shared circulation, its own way out), an exit (a door marked one) or
    outside; a room reached keeps going (a bedroom off that hall is in the same place as the hall: never one room deep
    only, the second focused review after round 4). A room reached that has a way out of its own is counted too: it
    may come through (the larger area, the cautious side; where it takes in more than the area really served, the
    rule asks a person, never passes). A room reached that isn't read (a story read in part): Stop, never left out of
    the area (round 2). Each room's neighbours are listed once (the first focused review: a search per door step grew
    with the floor's rooms times its doors)."""
    near = {}
    for d in story.doors.values():
        if d.exit_kind:
            continue
        for a in d.sides:
            near.setdefault(a, []).extend(b for b in d.sides if b != a)
    for a, b, _ in story.passages:
        near.setdefault(a, []).append(b)
        near.setdefault(b, []).append(a)
    got, todo = set(), [room.id]
    while todo:
        here = todo.pop()
        for other in near.get(here, ()):
            if other in (room.id, OUTSIDE) or other in got or uses.get(other) == "corridor":
                continue
            if story.rooms.get(other) is None:
                raise Stop("space_ratio_unread", name=room.name)
            got.add(other)
            todo.append(other)
    return got


def _enclosure_rating(p: dict, item: dict) -> None:
    """`space_enclosure_rating_hours` (the building facts' marks, PR D): for a space that is itself an exit (an exit
    stair's enclosure, an exit passageway: `space_is_exit`), the least Fire Rating of the walls bounding it on its
    story, as the architect typed each wall type's (the description's `boundary_ratings`: one per piece of the room's
    boundary, the wall type's Fire Rating, or null where the piece isn't a wall of this model with one). Measured only
    where every piece is a wall whose rating reads as a duration (model_measurement.fire_rating): a room separation
    line, a curtain wall, a wall in a linked model, a blank or unreadable rating leaves it not measured, never the
    least of the walls that could be read (review round 4 of PR A, on the plan). A space that isn't an exit: not asked."""
    name = p["name"]
    # whether the walls given are every wall around the enclosure on its story: never measured (PR E's proof, read in
    # Revit, is kept as the host's evidence only: five rounds of review each found shapes it missed), so the walls rule
    # never passes on a list that may be short
    p["not_measured"]["space_enclosure_walls_complete"] = Stop("enclosure_walls_unchecked", name=name).reason
    if p["measures"].get("space_is_exit") is not True:
        if "space_is_exit" in p["measures"]:
            p["not_measured"]["space_enclosure_rating_hours"] = Stop("enclosure_not_an_exit", name=name).reason
            p["not_measured"]["space_enclosure_rating_most_hours"] = p["not_measured"]["space_enclosure_rating_hours"]
        else:
            p["not_measured"]["space_enclosure_rating_hours"] = p["not_measured"].get(
                "space_is_exit", Stop("enclosure_rating_not_given", name=name).reason)
            p["not_measured"]["space_enclosure_rating_most_hours"] = p["not_measured"]["space_enclosure_rating_hours"]
        return
    got = item.get("boundary_ratings") if isinstance(item, dict) else None
    if not isinstance(got, list) or not got:
        p["not_measured"]["space_enclosure_rating_hours"] = Stop("enclosure_rating_not_given", name=name).reason
        p["not_measured"]["space_enclosure_rating_most_hours"] = p["not_measured"]["space_enclosure_rating_hours"]
        return
    floor = item.get("floor")
    if not isinstance(floor, list) or len(got) < len(floor):
        # fewer ratings than the floor outline has sides: a piece of the boundary isn't given at all, never read as
        # one of the walls given (the skeptics' check of PR D)
        p["not_measured"]["space_enclosure_rating_hours"] = Stop("enclosure_rating_short", name=name).reason
        p["not_measured"]["space_enclosure_rating_most_hours"] = p["not_measured"]["space_enclosure_rating_hours"]
        return
    read = [fire_rating.minutes(x) for x in got]
    if any(n is None for n in read):
        bad = sorted({("no wall reaching the floor above with a Fire Rating" if x is None else f"\u201c{x}\u201d") for x, n in zip(got, read)
                      if n is None})
        p["not_measured"]["space_enclosure_rating_hours"] = Stop("enclosure_rating_gap", name=name,
                                                                   got=", ".join(bad)).reason
        p["not_measured"]["space_enclosure_rating_most_hours"] = p["not_measured"]["space_enclosure_rating_hours"]
        return
    p["measures"]["space_enclosure_rating_hours"] = min(read) / 60       # hours, as the law states its ratings
    # the highest too: an exterior wall may be unrated (1023.7: its exterior walls per 705), so only where every wall
    # is under 1 hour are the enclosure's own walls known under it (review round 3 of PR D)
    p["measures"]["space_enclosure_rating_most_hours"] = max(read) / 60
    p["more"]["boundary_ratings"] = list(got)


def _corridor_stated(p: dict, item: dict) -> None:
    """The corridor's stated facts (CORRIDOR_STATED) from its room's own keys: a value of the right kind is the
    measure; one given but not of its kind, or one left out, is said, never guessed (needs review)."""
    for m, (key, kind, mark) in CORRIDOR_STATED.items():
        v = item.get(key) if isinstance(item, dict) else None
        if v is None:
            p["not_measured"][m] = Stop("corridor_fact_not_stated", what=STATED[m], mark=mark).reason
        elif kind == "yes_no" and type(v) is bool or kind == "hours" and type(v) in (int, float) and v == v                 and 0 <= v < float("inf"):
            p["measures"][m] = v
        else:
            p["not_measured"][m] = Stop("corridor_fact_not_read", what=STATED[m], got=v,
                                        kind="yes or no" if kind == "yes_no" else "a number of hours, 0 or more").reason


def _corridor_parts(rid, name, story, found, room, item=None, reader=None) -> list:
    """The corridor's part, and one more for each further dead end in it (decision 6: each dead end is its own pair,
    its length with its own least width, never one's length with another's width): the first part holds the
    longest dead end, each further part (id "<corridor> (dead end n)") the corridor's other measures again with
    that dead end's pair, until the branch's `dead_end` part kind exists."""
    p = _part(rid, name, story.level)
    p["not_measured"]["corridor_occupant_load"] = Stop("stated_not_given", what=STATED["corridor_occupant_load"]).reason
    _corridor_stated(p, item)
    _least_ceiling(p, "corridor_least_ceiling_height", item, reader)   # before each dead end's part copies it
    if room is None or found is None:
        why = Stop("room_not_measured", name=name, reason="its story's routes need review").reason
        for m in ("corridor_width", "corridor_dead_end_length", "corridor_dead_end_least_width",
                  "corridor_dead_end_through_door"):
            p["not_measured"][m] = why
        return [p]
    if found.width is not None:
        p["measures"]["corridor_width"] = found.width
    else:
        p["not_measured"]["corridor_width"] = found.width_stop
    p["more"]["centre_lines"] = [[_xy(a), _xy(b)] for a, b in found.centre_lines]
    if found.stop is not None:
        for m in ("corridor_dead_end_length", "corridor_dead_end_least_width", "corridor_dead_end_through_door"):
            p["not_measured"][m] = found.stop
        return [p]
    mine = sorted((d for d in found.dead_ends if d.room == rid), key=lambda d: -d.length[dead_ends.WITHOUT])
    if found.width is None and not mine:
        for m in ("corridor_dead_end_length", "corridor_dead_end_least_width", "corridor_dead_end_through_door"):
            p["not_measured"][m] = found.width_stop
        return [p]
    if not mine:                                         # no dead end: 0, with the corridor's own width
        p["measures"]["corridor_dead_end_through_door"] = False
        p["measures"]["corridor_dead_end_length"] = 0.0
        p["measures"]["corridor_dead_end_least_width"] = _feet(found.width)
        return [p]
    out, base = [], ({**p["measures"]}, {**p["not_measured"]})
    for n, d in enumerate(mine, 1):
        # each further part built fresh: its own measures, reasons, readings and more, never the first part's
        q = p if n == 1 else {"id": f"{rid} (dead end {n})", "name": f"{name} (dead end {n})", "within": p["within"],
                              "measures": dict(base[0]), "not_measured": dict(base[1]), "more": {}}
        q["more"]["dead_end"] = {"from": _xy(d.start), "length": {k: _feet(v) for k, v in d.length.items()},
                                 "least_width": {k: _feet(v) for k, v in d.width.items()},
                                 "centre_line": {k: [_xy(x) for x in v] for k, v in d.line.items()},
                                 "rooms": _dead_end_rooms(d, story)}
        # through a door between corridor rooms: one its rooms hold on both sides (up to its mouth), or one whose
        # clear width is its least width (dead_ends: walked through, or the only ways out at its end; review round 3
        # of 804.8: two doors at its end set it, unflagged). Round 4: a door that isn't the narrowest place may still
        # divide the dead end's length (ICC 68-23), so every door it passes is flagged
        crossed = set(q["more"]["dead_end"]["rooms"])
        q["measures"]["corridor_dead_end_through_door"] = any((getattr(d, "door", None) or {}).values()) or any(
            len(set(door.sides)) == 2 and set(door.sides) <= crossed for door in story.doors.values())
        _dead_end_pair(q, d)
        out.append(q)
    return out


def _dead_end_pair(q: dict, d) -> None:
    """A dead end's length and least width on its part: plain figures, or named readings where an open question
    changes them: open question 7 (a door into a room with another way out: without it, the defined value, and with
    it) and open question 13 (docs/questions_for_architects.md 4.12: round a column or an island, the two gaps added,
    Gordium's reading, and the narrower gap: RT-15, a 20 ft dead end round a 2 ft column read 18 ft, passing exception
    3 at 44 ft by that reading alone). The checker combines them question by question: a rule passing under only
    some answers needs review."""
    rs = (dead_ends.WITHOUT, dead_ends.WITH)
    narrow = getattr(d, "narrow", None) or {}
    pairs = {r: (_feet(d.length[r]), _feet(d.width[r]), _feet(narrow.get(r, d.width[r]))) for r in rs}
    raw = {r: (d.length[r], d.width[r], narrow.get(r, d.width[r])) for r in rs}
    door = raw[dead_ends.WITHOUT] != raw[dead_ends.WITH]                     # question 7 changes a figure
    gaps = any(raw[r][1] - raw[r][2] > SAME for r in rs)                     # question 13 changes the width
    if not door and not gaps:
        q["measures"]["corridor_dead_end_length"] = pairs[dead_ends.WITHOUT][0]
        q["measures"]["corridor_dead_end_least_width"] = pairs[dead_ends.WITHOUT][1]
        return
    door_words = (f"{pairs[dead_ends.WITHOUT][0]:g} ft without the door into a room with another way out (the defined "
                  f"value), {pairs[dead_ends.WITH][0]:g} ft with it")
    if door:
        _readings(q, "corridor_dead_end_length", [(pairs[r][0], dead_ends.QUESTION, r) for r in rs], door_words)
    else:
        q["measures"]["corridor_dead_end_length"] = pairs[dead_ends.WITHOUT][0]
    if not gaps:
        _readings(q, "corridor_dead_end_least_width", [(pairs[r][1], dead_ends.QUESTION, r) for r in rs], door_words)
        return
    named = []
    for r in (rs if door else rs[:1]):
        for k, answer in ((1, dead_ends.ADDED), (2, dead_ends.NARROWER)):
            named.append((pairs[r][k], {**({dead_ends.QUESTION: r} if door else {}), dead_ends.GAPS_QUESTION: answer}))
    gap_words = "; ".join(
        (f"{'without' if r == dead_ends.WITHOUT else 'with'} the door into a room with another way out, " if door
         else "") + f"{pairs[r][1]:g} ft with the free gaps across it added (Gordium's reading), {pairs[r][2]:g} ft by "
        f"its narrowest free gap (something standing off a wall leaves a gap on each side)" for r in (rs if door else rs[:1]))
    q["readings"] = q.get("readings", {})
    q["readings"]["corridor_dead_end_least_width"] = [{"value": v, "named": n} for v, n in named]
    q["not_measured"]["corridor_dead_end_least_width"] = (
        Stop("readings_both", words=gap_words) if door else
        Stop("readings", question=QUESTIONS[dead_ends.GAPS_QUESTION], words=gap_words)).reason


def _dead_end_rooms(d, story) -> list:
    """Every corridor room a dead end runs through, its own (where its closed end is) first: a dead end drawn across two
    rooms (a corridor split where a work area ends, EBCNYS 804.8) is in each (more than an inch of its centre line
    within the room's outline, under either reading). Its centre line only up to its mouth (dead_ends._mouth): the run
    on to point C crosses the corridor it joins, whose floor that is (review round 3 of 804.8: a branch drawn as its own
    room borrowed half the main corridor's width, so a T needed review across the work area's line)."""
    out = [d.room]
    lines = [_to_mouth(line, (getattr(d, "mouth", None) or {}).get(r)) for r, line in d.line.items()]
    for rid, room in sorted(story.rooms.items()):
        if rid == d.room or room is None or room.use != "corridor":
            continue
        for line in lines:
            if len(line) >= 2 and LineString(line).intersection(room.outline).length > 1.0:
                out.append(rid)
                break
    return out


def _to_mouth(line, mouth) -> list:
    """The centre line from the closed end to the mouth: cut on its last stretch within an inch of the mouth; the
    whole line where there is no mouth, or none comes that near (never a room left out on a doubt)."""
    if mouth is None or len(line) < 2:
        return list(line)
    for i in range(len(line) - 2, -1, -1):
        if LineString([line[i], line[i + 1]]).distance(Point(mouth)) <= 1.0:
            return list(line[:i + 1]) + [tuple(mouth)]
    return list(line)


def _not_measured_yet(parts: dict) -> None:
    """A measure parts.yaml lists for a kind that isn't worked out here gets a reason, never silent absence."""
    from rule_format.parts import measure_kinds
    for kind, got in parts.items():
        for part in got or []:
            for name in measure_kinds(kind):
                if name not in part["measures"] and name not in part["not_measured"]:
                    part["not_measured"][name] = Stop("not_measured_yet").reason


__all__ = ["measure", "MEASURED_FORMAT", "KINDS"]
