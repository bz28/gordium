"""The story's areas (decision 8 of docs/decisions/2026-11-20_route_measurement.md): two readings each, the less
favourable governing, as the checker takes readings.

    building_area(story)             -> [Reading inside the exterior walls, Reading to their outer faces]
    accessory_area(story, uses)      -> [Reading inside its walls, Reading to the outer faces of the walls round them]
    day_care_net_area(story, uses)   -> square inches
    net_floor_area(story, uses, ...) -> [Reading of none, Reading of every area that may be occupied]

IBC 2009 502.1 measures building area "within surrounding exterior walls" without saying which face, and nothing
says where a storage room's area stops, so each is two named readings, one open question each (the route note's open
question 3): `story_building_area` the story outline's inner and outer faces (the outlines have no holes: vent shafts
and courts are outside them); `story_accessory_area` the rooms marked `accessory_storage`, inside their walls, and to
the outer faces of the walls round them. The walls round a room aren't each given a thickness, so the outer reading
takes the room's outline grown by the thickest wall the story shows (each door's wall, and the exterior walls'
greatest thickness between the two outlines) and clipped to the story's outer outline less every other room: it can
only take in more than the walls (at a wall's junction with another), never less, the less favourable side for a
limit on storage. A room's columns are counted in (the larger area, again the less favourable).

Net floor area (GOD-129; 2025 BCNYS 202 FLOOR AREA, NET: "The actual occupied area not including unoccupied
accessory areas such as corridors, stairways, ramps, toilet rooms, mechanical rooms and closets"; read by 508.2.3's
"10 percent of the floor area of the story"): two bounds, never a guess. The least is none: no room's outline proves
how much of it is occupied (a room drawn as a whole dwelling unit holds its bath and closets; a mechanical room may be
marked with the unit's function), so a limit on a share of it passes only where there is nothing to limit (no
accessory occupancy at all). The most is every area that may be occupied: every room but those 202 names by their use
(a corridor, toilet or closet), an exit (a stairway enclosure or exit passageway), a vestibule or a room stated
occupied by nobody, with the story's floor inside its exterior walls that no room covers added: a fail on a share of
it is then never claimed on too small an area.

The storage area stands for every accessory occupancy on the story (508.2: "occupancies ancillary to the main
occupancy", storage rooms among them) only where no other room may be one (only_storage_accessory, GOD-129): every
room is storage, a corridor, toilet or closet by its use, an exit with no use or function that says otherwise, a
vestibule (Gordium: Function Vestibule with Use Lobby: with no use it never reaches this, stopping on its missing
use first), stated occupied by nobody (Use Other, with no function that says otherwise), or holds a function of the
building's main occupancy (one group stated; Group R: residential); the rooms cover the story inside its exterior
walls (an open area, such as parking under the building, is no room and would go unseen: GOD-112); and the building
states it has no covered area without walls (`unwalled_covered_areas` false: a carport or parking under the floor
above with no wall on its open side lies outside the story's outline, so neither a room nor the coverage check sees
it). A use and a function that disagree (a corridor marked Assembly standing space or Parking garage, a stair
enclosure marked Storage), Not occupied beside a use or a function of a room that is used (a kitchen, a workroom, a
storage room, a warehouse, a parking garage: the marks disagree), or Use Other beside Accessory storage or
mechanical equipment room (it may be a storeroom: the Dec 2 reading of it as a mechanical room is the exit routes'
alone), hold it for a person. Otherwise the storage area isn't the story's accessory area, and it isn't measured.

Day-care net area: the rooms marked `day_care`, inside their walls (Table 1004.1.1 "net"); the computed occupant load
is that divided by 35 (shown beside a stated one).

Every area that counts uses needs review while a room on the story isn't read, has no `use`, two rooms overlap, an
enclosed space has no room drawn in it (its use unknown), or no room is drawn on the story at all. Square inches here;
the parts give square feet.
"""

from dataclasses import dataclass

from shapely.geometry import JOIN_STYLE
from shapely.ops import unary_union

from model_measurement.routes.floor import SAME, Story, room_words
from model_measurement.routes import room_use
from model_measurement.routes.stops import Stop

STORY_AREA_QUESTION = "story_area_face"            # 502.1: inside the exterior walls, or to their outer faces
ACCESSORY_AREA_QUESTION = "accessory_area_face"    # a storage room: inside its walls, or to their outer faces
NET_AREA_QUESTION = "net_area_rooms"           # 202 FLOOR AREA, NET: which rooms are "actual occupied area"
NET_LEAST, NET_MOST = "none_proved", "every_area_that_may_be_occupied"
# the uses 202 FLOOR AREA, NET leaves out by name ("corridors, ... toilet rooms ... and closets"): never in either bound
NOT_NET_USES = ("corridor", "toilet", "closet")
# the Table 1004.5 functions of a building's main occupancy, by its stated groups, where the groups alone settle it
# (508.2: accessory occupancies are "ancillary to the main occupancy of the building"; 302.1 classifies a building by
# its use): Group R is "the use of a building ... for sleeping purposes" (310.1; R-2 to R-4, 310.3 to 310.5; R-1,
# 310.2), Table 1004.5's "Residential"; Group I-4 is "day care facilities" (308.5), "Day care" (which the use Day care
# says too); Group E is "educational purposes" and its "day care facilities" (305.1, 305.2), "Classroom", "Vocational
# shop" and "Day care". Any other group, two or more groups (a mixed building, 508.1: which is main isn't stated, and
# an R-1 part may be accessory to an R-2 building's, its rooms Residential too: #596's review round 2), or none
# stated, settles none: every room that isn't storage or unoccupied keeps the storage area from standing
MAIN_FUNCTIONS = {**{g: frozenset({"residential"}) for g in ("R-1", "R-2", "R-3", "R-4")},
                  "I-4": frozenset({"day_care"}), "E": frozenset({"day_care", "classroom", "vocational_shop"})}
# the uses an exit may carry (BCNYS 1023.1, 1024.1: "a means of egress and a circulation path" only): Other (no
# occupancy named), Corridor; storage is counted and a toilet or closet left out whatever the exit says
EXIT_USES = ("other", "corridor", "accessory_storage", "toilet", "closet")
OUTDOOR_FUNCTIONS = ("porch", "balcony", "deck", "terrace")   # read by routes/outdoor.py: never a room's occupancy here
UNCOVERED_SF = 4.0     # sq ft of the story inside its exterior walls left out of every room (its walls taken in): more
#                        and an area may be no room (open parking, a deck under the roof), which only a person can see
DAY_CARE_FACTOR = 35                               # sq ft per occupant, net (IBC 2009 Table 1004.1.1; NFPA 7.3.1.2)


@dataclass
class Reading:
    value: float              # sq in
    question: str
    answer: str               # "inside" or "outer_faces"


def building_area(story: Story) -> list[Reading]:
    if story.outer is None or story.inner is None:
        raise Stop("outline_needed", reason=story.outline_stop or "no outline is given for it")
    return [Reading(story.inner.area, STORY_AREA_QUESTION, "inside"),
            Reading(story.outer.area, STORY_AREA_QUESTION, "outer_faces")]


def _rooms_known(story: Story, uses: dict, unknown_spaces: list) -> None:
    """Stop unless every room on the story is read, says its use, and no two overlap, and no space is unknown; and
    unless the story has a room at all (no room drawn on it, or none read: its storage or day care area isn't 0, it
    isn't known)."""
    for name in unknown_spaces:
        raise Stop("area_unknown_space", name=name)
    if not story.rooms and not getattr(story, "roomless_stated", False):   # (a level stated with no room: none,
        raise Stop("area_no_rooms", name=story.name)                          # as stated)
    for rid, room in sorted(story.rooms.items()):
        if room is None:
            raise Stop("area_room_not_read", name=room_words(rid, story))   # its name, never its id (GOD-188)
        if uses.get(rid) is None:
            raise Stop("area_no_use", name=room.name)
    rooms = sorted(story.rooms.values(), key=lambda r: r.id)
    for i, a in enumerate(rooms):
        for b in rooms[i + 1:]:
            if a.outline.intersection(b.outline).area > SAME * min(a.outline.length, b.outline.length):
                raise Stop("area_rooms_overlap", a=a.name, b=b.name)


def _thickest_wall(story: Story) -> float:
    walls = [d.thickness for d in story.doors.values()]
    if story.outer is not None and story.inner is not None:
        walls.append(story.inner.exterior.hausdorff_distance(story.outer.exterior))
    return max(walls, default=0.0)


def accessory_area(story: Story, uses: dict, unknown_spaces=()) -> list[Reading]:
    _rooms_known(story, uses, list(unknown_spaces))
    storage = [r for r in story.rooms.values() if uses[r.id] == "accessory_storage"]
    inside = sum(r.outline.area for r in storage)
    if story.outer is None:
        raise Stop("outline_needed", reason=story.outline_stop or "no outline is given for it")
    t = _thickest_wall(story)
    others = unary_union([r.outline for r in story.rooms.values() if uses[r.id] != "accessory_storage"])
    room_for_walls = story.outer.difference(others) if not others.is_empty else story.outer
    grown = unary_union([r.outline.buffer(t, join_style=JOIN_STYLE.mitre) for r in storage]) if storage else None
    outer = grown.intersection(room_for_walls).area if grown is not None else 0.0
    return [Reading(inside, ACCESSORY_AREA_QUESTION, "inside"),
            Reading(max(outer, inside), ACCESSORY_AREA_QUESTION, "outer_faces")]


def _use_mark(r, use: str, read) -> str:
    """The marks a room's use comes from, as a reason names them: its Gordium: Use where stated, else the function it
    was read from (#596's review round 5: never a Gordium: Use the architect didn't set)."""
    words = room_use.USE_WORDS.get(use, use)
    if r.id in read:
        return f"Gordium: Function {room_use.function_words(r.function)}, read as Use {words}"
    return f"Gordium: Use {words}"


def only_storage_accessory(story: Story, uses: dict, unknown_spaces=(), exits=(), unsure=(), groups=None,
                           unwalled=None, read=()) -> list[str]:
    """Stop unless the story's storage rooms are all of its accessory occupancies (the module's note): every other room
    is a corridor, toilet or closet by its use (its function never saying otherwise), an exit, a vestibule (Use Lobby,
    Function Vestibule), stated occupied by nobody (Use Other, with no function or one of the main occupancy, Vestibule
    or an outdoor word: any other use or function, a kitchen's, a workroom's, a storeroom's, a warehouse's or a parking
    garage's among them, says it is used, so the two marks disagree and a person checks; a storage room so marked
    too), a mechanical room stated Workroom, or holds a function of the main occupancy (MAIN_FUNCTIONS, one group
    stated); an exit only with Use Other or Corridor (EXIT_USES) and no function or one of those (a storeroom's on a
    stair enclosure, or Use Day care, disagrees); a room
    holding a stair is no exception (an open stair may stand in a lounge: review round 1); the rooms cover the
    story; and `unwalled` (building.unwalled_covered_areas) is stated false. `read`: the rooms whose use was read
    from their function (the reasons name the function, never a Gordium: Use not set). Returns the rooms it takes as
    no accessory occupancy on their Not occupied mark alone (what the storage area says it rests on)."""
    on_mark = []
    _rooms_known(story, uses, list(unknown_spaces))
    one = set(groups) if isinstance(groups, list) and groups and all(isinstance(g, str) for g in groups) else set()
    main = MAIN_FUNCTIONS.get(one.pop()) if len(one) == 1 else None      # one group stated (round 2), else none
    for r in sorted(story.rooms.values(), key=lambda r: r.id):
        use, fn = uses[r.id], r.function
        # a function beside a use of no occupancy that says otherwise: any word but the main occupancy's, a vestibule,
        # an outdoor word, or a storeroom's beside a storage use; a word Gordium reads no use from (a parking garage, a
        # mall, a warehouse), a word it doesn't know, a value that isn't a word, or a storeroom's beside a closet or
        # toilet (left out of the storage area, so it may be uncounted storage) is no exception (rounds 4 and 5)
        fn = None if fn == "" else fn                 # a blank function is none (round 5)
        if use == "accessory_storage" and r.not_occupied:
            # storage marked occupied by nobody ("not a room visited for storage", interior_description_format.md):
            # counted it may fail on a shaft, left out pass on a storeroom; a person checks (#596's review round 2)
            raise Stop("area_not_occupied_use", name=r.name, use=_use_mark(r, use, read))
        if r.id in exits and r.id not in unsure and use not in EXIT_USES and not _vestibule(fn, use):
            # a used room's Gordium: Use on an exit (Day care, Kitchen, Workroom, Lobby): a stated use wins over the
            # function (room_use.py), so it disagrees with the exit as a used function does (#596's review round 3)
            raise Stop("area_exit_use", name=r.name, use=_use_mark(r, use, read))
        if r.id in exits and r.id not in unsure and fn is not None and not (isinstance(fn, str) and (
                fn == "vestibule" or fn in OUTDOOR_FUNCTIONS or (main is not None and fn in main))):
            # an exit used "for any purpose other than as a means of egress and a circulation path" (BCNYS 1023.1,
            # 1024.1) is what its function says: a storeroom or a shop marked on a stair enclosure is two marks that
            # disagree, and which is right decides 508.2.3 (#596's review round 2)
            if main is None:                          # which occupancy is main decides it first (round 5)
                raise Stop("area_main_occupancy_unknown", name=r.name)
            raise Stop("area_exit_function", name=r.name, function=room_use.function_words(fn))
        storeroom = fn in (room_use.MECHANICAL, "storage_stock_shipping") and use == "accessory_storage"
        # anything stated that isn't text reads as none of the list's words (floor.function_of), never no function
        occupied = fn is not None and (not isinstance(fn, str) or (fn != "vestibule" and fn not in OUTDOOR_FUNCTIONS
                                                                   and not storeroom))
        if use in NOT_NET_USES + ("accessory_storage",) and occupied \
                and not (main and isinstance(fn, str) and fn in main):
            if main is None:                          # which occupancy is main decides it first (round 5)
                raise Stop("area_main_occupancy_unknown", name=r.name)
            # a function of people beside a use that says no occupancy (a corridor marked Assembly standing space):
            # which it is decides the row, so a person checks (orchestrator, 2026-12-21: never a false pass)
            raise Stop("area_use_function_contradict", name=r.name, use=room_use.USE_WORDS.get(use, use),
                       function=room_use.function_words(fn))
        if fn == room_use.MECHANICAL and use == "other":
            # Accessory storage or mechanical equipment room with Use Other may be a storeroom: for 508.2.3 it may
            # be storage (the Dec 2 reading of it as a mechanical room stands for the exit routes alone, room_use.py),
            # so a person checks (orchestrator, 2026-12-21)
            raise Stop("area_mechanical_maybe_storage", name=r.name)
        if use in NOT_NET_USES + ("accessory_storage",) or (r.id in exits and r.id not in unsure) \
                or _vestibule(fn, use) or (fn == room_use.MECHANICAL and use == room_use.MECHANICAL_USE):
            continue      # (a mechanical room stated Workroom: no storage, the cold review of 2026-12-02, round 3)
        if r.not_occupied:
            # Not occupied says nobody visits it, not even for storage, maintenance or inspection
            # (interior_description_format.md: a shaft, a chase, an abandoned space), so it is taken as no accessory
            # occupancy only beside Use Other and a function that says nothing else (none, the main occupancy's,
            # Vestibule or an outdoor word). The storage area says it rests on the mark (routes/__init__.py
            # architect_stated, decision 1b) only where the mark is what lets the room stand: no function, Vestibule
            # or an outdoor word (one of the main occupancy stands unmarked too: #596's review round 6). Beside a use
            # of a used room (a kitchen, a workroom, a lobby: #596's review round 1) or a function of one (a storeroom,
            # a warehouse, a parking garage, an office: F1) the two marks disagree and which is right decides 508.2.3,
            # so a person checks; which occupancy is main is said first, where it isn't settled (round 7)
            if use != room_use.OTHER:
                raise Stop("area_not_occupied_use", name=r.name, use=_use_mark(r, use, read))
            if fn is None or (isinstance(fn, str) and (fn in OUTDOOR_FUNCTIONS or fn == "vestibule")):
                on_mark.append(r.id)                  # taken as no accessory occupancy on the mark alone (unmarked,
                continue                              # it would stop: area_accessory_maybe)
            if isinstance(fn, str) and main is None:  # which occupancy is main decides it first (rounds 5, 7)
                raise Stop("area_main_occupancy_unknown", name=r.name)
            if isinstance(fn, str) and fn in main:
                continue                              # the main occupancy's own: stands with or without the mark
            raise Stop("area_not_occupied_function", name=r.name, function=room_use.function_words(fn))
        if main is None:
            raise Stop("area_main_occupancy_unknown", name=r.name)
        words = " or ".join(room_use.FUNCTION_WORDS.get(f, f) for f in sorted(main))   # the marks' own words (round 4)
        if use == "day_care":
            # a stated use always wins (room_use.py): a Day care room is day care whatever its function (round 2)
            if "day_care" not in main:
                raise Stop("area_day_care_not_main", name=r.name, use=_use_mark(r, use, read), main=words)
            # but beside a function of another occupancy (a storeroom, a parking garage, a kitchen, Residential: a
            # dwelling unit may be accessory to an I-4 building) the two marks disagree, and which is right decides
            # 508.2.3, as for every other use (#596's review round 4, confirmed by two skeptics)
            # a function of the main occupancy itself (an E building's Classroom or Shop) agrees: neither mark makes
            # the room an accessory occupancy (#596's review round 5); an I-4 building's main is Day care alone, so
            # Residential or Classroom there still disagrees
            if fn is not None and not (isinstance(fn, str) and (fn in main or fn == "vestibule"
                                                                or fn in OUTDOOR_FUNCTIONS)):
                raise Stop("area_use_function_contradict", name=r.name, use=room_use.USE_WORDS[use],
                           function=room_use.function_words(fn))
        elif not (isinstance(fn, str) and fn in main):
            raise Stop("area_accessory_maybe", name=r.name, main=words)
    left = uncovered(story)
    if left > UNCOVERED_SF * 144.0:
        raise Stop("area_not_covered", name=story.name, sf=f"{left / 144.0:,.1f}")
    if unwalled is not False:
        # #596's review, F2: a carport or tuck-under parking with no wall on its open side is outside the story's
        # outline (the add-in's ring Room), so neither a room nor the coverage check above sees it, and it may be an
        # accessory occupancy (508.2; 202 FLOOR AREA, GROSS counts "the usable area under the horizontal projection of
        # the roof or floor above"): the storage area stands only where the building states it has none
        raise Stop("area_unwalled_covered", name=story.name)
    return on_mark


def _vestibule(fn, use) -> bool:
    """A vestibule by its marks as the floor reads them (floor.py: Gordium: Function Vestibule with no use or Lobby):
    never by its function alone, beside a use that says it is something else (review round 2). Every area reader
    stops first on a room with no use (_rooms_known: Vestibule is never read as a use, room_use.NEVER_READ), so here
    only Use Lobby reaches it. The floor's own test also refuses a sleeping room; such contradicting marks only take a
    room out of the net area's most here."""
    return fn == "vestibule" and use in (None, "lobby")


def uncovered(story: Story) -> float:
    """Square inches of the story inside its exterior walls in no room, the walls between rooms taken in (each room
    grown by the thickest wall a door stands in: review round 1, never the gap between the outlines, which may be wide
    where they differ). Stop where the story has no outline."""
    if story.inner is None:
        raise Stop("outline_needed", reason=story.outline_stop or "no outline is given for it")
    t = max((d.thickness for d in story.doors.values()), default=0.0)
    rooms = unary_union([r.outline.buffer(t, join_style=JOIN_STYLE.mitre) for r in story.rooms.values()])
    return story.inner.difference(rooms).area if not rooms.is_empty else story.inner.area


def day_care_net_area(story: Story, uses: dict, unknown_spaces=()) -> float:
    _rooms_known(story, uses, list(unknown_spaces))
    return sum(r.outline.area for r in story.rooms.values() if uses[r.id] == "day_care")


def _no_net_area(r, uses: dict, exits=(), unsure=()) -> bool:
    """A room surely holding no occupied area, whatever its marks: a corridor, toilet or closet by its use, an exit
    (one that can't be told stays in), or a vestibule."""
    use = uses.get(r.id)
    return use in NOT_NET_USES or (r.id in exits and r.id not in unsure) or _vestibule(r.function, use)


def net_left_on_mark(story: Story, uses: dict, exits=(), unsure=()) -> list[str]:
    """The rooms the net area's most leaves out on their Not occupied mark alone (by id, sorted): every room so marked
    that isn't surely without occupied area anyway. The one list the most leaves out and the figure names beside it
    (routes/__init__.py architect_stated: #596's review round 8, a storeroom so marked left out but never named)."""
    return sorted(k for k, r in story.rooms.items()
                  if r is not None and r.not_occupied and not _no_net_area(r, uses, exits, unsure))


def net_floor_area(story: Story, uses: dict, unknown_spaces=(), exits=(), unsure=()) -> list[Reading]:
    """The story's net floor area as two bounds (the module's note), square inches: none, and every area that may be
    occupied. `exits`: the rooms that are themselves exits; `unsure`: those whose being one can't be told (in the
    most)."""
    _rooms_known(story, uses, list(unknown_spaces))
    left = set(net_left_on_mark(story, uses, exits, unsure))
    most = 0.0
    for r in story.rooms.values():
        if _no_net_area(r, uses, exits, unsure) or r.id in left:
            continue                                       # surely no occupied area, or none on the mark
        most += r.outline.area
    most += uncovered(story)                               # floor in no room may be occupied area
    return [Reading(0.0, NET_AREA_QUESTION, NET_LEAST), Reading(most, NET_AREA_QUESTION, NET_MOST)]
