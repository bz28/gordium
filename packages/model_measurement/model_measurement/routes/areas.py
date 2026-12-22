"""The story's areas (decision 8 of docs/decisions/2026-11-20_route_measurement.md): two readings each, the less
favourable governing, as the checker takes readings.

    building_area(story)             -> [Reading inside the exterior walls, Reading to their outer faces]
    accessory_area(story, uses)      -> [Reading inside its walls, Reading to the outer faces of the walls round them]
    day_care_net_area(story, uses)   -> square inches
    net_floor_area(story, uses, ...) -> [Reading of the rooms surely occupied, Reading of every room that may be]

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
"10 percent of the floor area of the story"): two bounds, never a guess. The least is the rooms surely occupied: a
Table 1004.5 function stated (or read from its Gordium: Use) that holds people, its use none of the definition's
unoccupied areas (corridor, lobby, toilet, closet, storage), not itself an exit or a room a flight stands in (a
stairway), not stated as occupied by nobody; their floors inside their walls, columns and chases taken out. The most
adds every room that may be occupied: all but those surely left out (a corridor, toilet or closet by its use, an exit
or a stair's room, a vestibule, a room stated occupied by nobody), columns and chases counted in. The true net area
is between the two, so a limit on a share of it passes only on the least and fails only on the most.

The storage area stands for every accessory occupancy on the story (508.2: "occupancies ancillary to the main
occupancy", storage rooms among them) only where no other room may be one (only_storage_accessory, GOD-129): every
room is storage, a corridor, toilet or closet by its use, an exit or a stair's room, a vestibule, stated occupied by
nobody, or holds a function of the building's main occupancy (Group R: residential), and the rooms cover the story
inside its exterior walls (an open area, such as parking under the building, is no room and would go unseen: GOD-112).
Otherwise the storage area isn't the story's accessory area, and it isn't measured.

Day-care net area: the rooms marked `day_care`, inside their walls (Table 1004.1.1 "net"); the computed occupant load
is that divided by 35 (shown beside a stated one).

Every area that counts uses needs review while a room on the story isn't read, has no `use`, two rooms overlap, an
enclosed space has no room drawn in it (its use unknown), or no room is drawn on the story at all. Square inches here;
the parts give square feet.
"""

from dataclasses import dataclass

from shapely.geometry import JOIN_STYLE
from shapely.ops import unary_union

from model_measurement.routes.floor import SAME, Story
from model_measurement.routes import room_use
from model_measurement.routes.stops import Stop

STORY_AREA_QUESTION = "story_area_face"            # 502.1: inside the exterior walls, or to their outer faces
ACCESSORY_AREA_QUESTION = "accessory_area_face"    # a storage room: inside its walls, or to their outer faces
NET_AREA_QUESTION = "net_area_rooms"           # 202 FLOOR AREA, NET: which rooms are "actual occupied area"
NET_LEAST, NET_MOST = "rooms_surely_occupied", "rooms_that_may_be_occupied"
# the uses 202 FLOOR AREA, NET leaves out by name ("corridors, ... toilet rooms ... and closets"): never in either bound
NOT_NET_USES = ("corridor", "toilet", "closet")
# the uses that may or may not be occupied area (a lobby is a way through; storage may be a mechanical room): in the
# most, never in the least
MAYBE_NET_USES = ("lobby", "accessory_storage")
# the Table 1004.5 functions that are surely occupied area: every one a use is read from, but storage (a storeroom or
# a mechanical room may be neither); any other (a hangar, a stack, a warehouse, a word not on the list) may or may not be
SURE_NET_FUNCTIONS = frozenset(room_use.READ_AS) - {room_use.MECHANICAL, "storage_stock_shipping"}
# the Table 1004.5 functions of a building's main occupancy, by its groups, where the groups alone settle it: Group R
# (R-1 to R-4) is lived in ("Residential"); Group I-4 and a day care's Group E care for people ("Day care", which the
# use Day care says too); Group E also teaches ("Classroom", "Vocational shop"). Any other group, two groups whose
# functions differ, or none stated, settles none
MAIN_FUNCTIONS = {**{g: frozenset({"residential"}) for g in ("R-1", "R-2", "R-3", "R-4")},
                  "I-4": frozenset({"day_care"}), "E": frozenset({"day_care", "classroom", "vocational_shop"})}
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
            raise Stop("area_room_not_read", name=rid)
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


def only_storage_accessory(story: Story, uses: dict, unknown_spaces=(), exits=(), stair_rooms=None, unsure=(),
                           groups=None) -> None:
    """Stop unless the story's storage rooms are all of its accessory occupancies (the module's note)."""
    _rooms_known(story, uses, list(unknown_spaces))
    main = {MAIN_FUNCTIONS.get(g) for g in groups} if isinstance(groups, list) and groups and \
        all(isinstance(g, str) for g in groups) else {None}
    main = None if None in main or len(main) != 1 else main.pop()
    for r in sorted(story.rooms.values(), key=lambda r: r.id):
        use, fn = uses[r.id], r.function
        if use in NOT_NET_USES + ("accessory_storage",) or r.id in exits or r.not_occupied or fn == "vestibule" \
                or (stair_rooms is not None and r.id in stair_rooms and r.id not in unsure) \
                or (fn == room_use.MECHANICAL and use in (room_use.MECHANICAL_USE, "other")):
            continue      # (a mechanical room stated no storage: the cold review of 2026-12-02, round 3, finding 1)
        if main is None:
            raise Stop("area_main_occupancy_unknown", name=r.name)
        if not (fn in main if isinstance(fn, str) else use == "day_care" and "day_care" in main):
            raise Stop("area_accessory_maybe", name=r.name, main=" or ".join(sorted(main)).replace("_", " "))
    if story.inner is None:
        raise Stop("outline_needed", reason=story.outline_stop or "no outline is given for it")
    t = _thickest_wall(story)
    rooms = unary_union([r.outline.buffer(t, join_style=JOIN_STYLE.mitre) for r in story.rooms.values()])
    left = story.inner.difference(rooms).area / 144.0 if not rooms.is_empty else story.inner.area / 144.0
    if left > UNCOVERED_SF:
        raise Stop("area_not_covered", name=story.name, sf=f"{left:,.1f}")


def day_care_net_area(story: Story, uses: dict, unknown_spaces=()) -> float:
    _rooms_known(story, uses, list(unknown_spaces))
    return sum(r.outline.area for r in story.rooms.values() if uses[r.id] == "day_care")


def net_floor_area(story: Story, uses: dict, unknown_spaces=(), exits=(), stair_rooms=None,
                   unsure=()) -> list[Reading]:
    """The story's net floor area as two bounds (the module's note), square inches. `uses`: each room's use, stated or
    read; `exits`: the ids of the rooms that are themselves exits; `stair_rooms`: the ids of the rooms a flight stands
    in, None where that isn't known (then no room is surely occupied: any may hold a stair); `unsure`: the rooms whose
    being an exit can't be told (in the most, never the least)."""
    _rooms_known(story, uses, list(unknown_spaces))
    least = most = 0.0
    for r in story.rooms.values():
        use, fn = uses[r.id], r.function
        if use in NOT_NET_USES or r.id in exits or (stair_rooms is not None and r.id in stair_rooms) \
                or r.not_occupied or fn == "vestibule":
            continue                                       # surely no occupied area: in neither bound
        most += r.outline.area
        sure = isinstance(fn, str) and fn in SURE_NET_FUNCTIONS and use not in MAYBE_NET_USES \
            and stair_rooms is not None and r.id not in unsure
        if sure:
            least += max(0.0, r.outline.area - sum(h.area for h in r.holes))
    return [Reading(least, NET_AREA_QUESTION, NET_LEAST), Reading(most, NET_AREA_QUESTION, NET_MOST)]
