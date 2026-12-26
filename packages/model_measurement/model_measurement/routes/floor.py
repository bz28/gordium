"""Each story's floor, as routes walk it: its rooms, the rooms a route may cross, the zones they make, the doors
between them and the 12-in rings, read from the interior description's route additions (decisions 1, 1a, 4, 9 and
10 of docs/decisions/2026-11-20_route_measurement.md; the keys: docs/interior/interior_description_format.md).

    read(description) -> Floor(stops, stories)

`Floor.stops` are reasons every story's route measures need review (no `levels`, a part with no `level`, no
`passages` key). Each `Story` has its own `stops` (an unknown space, a room or door not read, a door under 24 in,
no exit ...): while any is there, paths.py gives the story no route, only the reasons. Nothing is defaulted: a key
left out is "not read", and a room whose crossing isn't stated is end-only (it only removes routes).

Lengths are inches (the interior reader turns the description's units into inches), as in `interior/`.
"""

import math
import re
from dataclasses import dataclass, field, replace

import shapely
from shapely.geometry import LineString, Point, Polygon
from shapely.geometry.polygon import orient
from shapely.ops import unary_union

from model_measurement.interior.doors import TEST_STAMP
from model_measurement.interior.read import FORMAT, INCHES, Reader, choice, name_of, number, tidy, yes_no
from model_measurement.interior.stops import Stop as InteriorStop, counted, given_text, items
from model_measurement.routes.stops import DRAWN, HUNG, Stop
from rule_format import readings as reading_words      # one wording (rule_format.readings, GOD-184)

CLEARANCE = 12.0        # in: NFPA 101 7.6.1(2) "with a 12 in. (305 mm) clearance therefrom", both books (decision 1)
SAME = 1 / 16           # in: points this close are the same point (decision 9)
WALKING_SLOPE = 1 / 20  # the steepest floor read as a walking surface (BCNYS 1012.1: steeper is a ramp)
EDGE_STRIP = 1.0        # in: floor on no slab wholly this close to a room's own boundary is a slab's edge short of the
                        # wall's finish face (finish layers, a wall base), never an opening (_unconfirmed)
UNREAD_SIDES = ("an enclosed space with no room drawn in it", "a room that isn't read")   # a door's side left out
NARROWEST = 24.0        # in: a door under this puts its centre inside its jambs' rings (decision 1)
USES = ("corridor", "lobby", "day_care", "accessory_storage", "kitchen", "toilet", "closet", "workroom", "other")
END_ONLY_USES = ("accessory_storage", "kitchen", "toilet", "closet", "workroom")     # IBC 1014.2 item 4, NFPA 7.5.2.1
SERVING_USES = ("closet", "accessory_storage", "toilet")   # decision 1a: may be part of the one room it opens into
READING = (f"{reading_words.prefix(reading_words.ARCHITECTS)}: a closet, storeroom or toilet that opens only into the "
           "room it serves is part of that room, so its route leaves through it ({rooms}; route note decision 1a, "
           "open question 11)")
EXIT_KINDS = ("exterior_at_discharge", "exit_enclosure", "exit_passageway", "horizontal_exit",
              "exterior_stair_or_ramp")                                             # IBC 2009 1016.1's own list
OBSTRUCTION_KINDS = ("casework", "furniture", "equipment", "fixture")
OUTSIDE = "outside"
# the words after "the model doesn't give its rooms: " where the description sends no rooms list (the checker's card
# for it is the model's fix: design_checker.present.LISTS_PLACED)
NO_ROOM_READ = "no room is read"


@dataclass
class Room:
    id: str
    name: str
    level: str
    outline: Polygon                 # inside the finished walls
    holes: list                      # Polygons: columns, chases
    obstructions: list               # Polygons: casework, furniture, equipment, fixtures (every one counts)
    crossable: bool                  # decision 1a: a route may pass through it
    end_only_why: str = ""           # why it isn't crossable (shown with the routes)
    use: str | None = None           # the room's `use`, as given (None: not given)
    function: object = None          # its Table 1004.5 `function` (function_of: trimmed, lower case; vestibule: a way
                                     # out only, behind an exit); None: not given
    lockable: bool | None = None     # as given (None: not given)
    not_occupied: bool = False       # decision 1b: the architect states nobody occupies it (left out or false: occupied)
    end_only_stated: bool = False    # end-only by what is stated (sleeping, an end-only use, lockable, or pass_through
                                     # false), never by a fact left out: no route of anyone's may cross it (section group 6b)
    unconfirmed_why: str | None = None   # why some of its floor isn't walked, in the reader's words (`floor_unconfirmed_why`)
    slope: float = 0.0               # its floor's slope (rise over run, at most 1:20: a walking surface), 0 where level
    unconfirmed: object = None       # shapely (Multi)Polygon: the part of its floor no slab top was found under (an
                                     # opening, a floor not read), slivers under 1/16 in dropped; None: none
    level_reading: str | None = None   # a change in level of 1/4 in or less in its floor, walked as one floor: Gordium's
                                     # reading, in the reader's words (`level_change_reading`), said beside every figure
    high_top_reading: str | None = None   # RT-28: a solid standing in it with a flat top higher than 4 ft, 24 in or
                                     # more across, walked round (its top never floor): Gordium's reading, in the
                                     # reader's words (`high_top_reading`), said beside every figure on its story
    plan_pieces: list = field(default_factory=list)   # [(name, Polygon)]: its obstructions drawn in plan alone, each
                                     # also in `obstructions` (walked round), but maybe floor a person stands on (a rug, a
                                     # curbless shower): the most remote point is bounded inside them too (remote.py)


@dataclass
class Door:
    id: str
    name: str
    level: str
    centre: tuple
    along: tuple                     # unit vector along the wall
    normal: tuple                    # unit vector across it
    width: float                     # clear width
    thickness: float                 # the wall's
    sides: tuple                     # (room id or "outside", room id or "outside")
    exit_kind: str | None
    exit_id: str | None
    face: dict = field(default_factory=dict)     # room id -> +1 or -1: which way across the wall that room lies

    def jambs(self, room_id: str) -> list[tuple]:
        """The two corners of the clear opening on that room's face of the wall."""
        s = self.face[room_id]
        (cx, cy), (ax, ay), (nx, ny) = self.centre, self.along, self.normal
        w, t = self.width / 2, s * self.thickness / 2
        return [(cx + ax * u + nx * t, cy + ay * u + ny * t) for u in (-w, w)]

    def half(self, room_id: str) -> Polygon:
        """The clear opening from the wall's middle (the door centre's line) to that room's face, reaching 1/16 in
        into the room so it joins the room's outline."""
        s = self.face[room_id]
        (cx, cy), (ax, ay), (nx, ny) = self.centre, self.along, self.normal
        w, t = self.width / 2, s * (self.thickness / 2 + SAME)
        return Polygon([(cx - ax * w, cy - ay * w), (cx + ax * w, cy + ay * w),
                        (cx + ax * w + nx * t, cy + ay * w + ny * t), (cx - ax * w + nx * t, cy - ay * w + ny * t)])


@dataclass
class Zone:
    """Floor a route walks freely (decision 2): crossable rooms joined by passages, or one end-only room (with, for
    a start in it, the crossable zones beyond its passages)."""
    rooms: tuple
    crossable: bool
    floor: object                    # shapely (Multi)Polygon: the free floor, door halves in, holes and obstructions out
    corners: list                    # the floor's corners that stick into it (where a route with no clearance bends)
    rings: list                      # centres of the 12-in rings: those corners, every obstruction corner, every jamb
    doors: list                      # ids of the doors with a half on this zone
    passages: list = field(default_factory=list)   # LineStrings between its rooms and the rooms joined for a start


@dataclass
class Story:
    level: str
    name: str
    rooms: dict = field(default_factory=dict)        # id -> Room (the rooms read)
    doors: dict = field(default_factory=dict)        # id -> Door (the doors read)
    passages: list = field(default_factory=list)     # (room id, room id, LineString)
    zones: list = field(default_factory=list)
    zone_of: dict = field(default_factory=dict)      # crossable room id -> its Zone
    served_by: dict = field(default_factory=dict)    # room id -> the one room it opens into and serves (decision 1a)
    not_served: dict = field(default_factory=dict)   # room id -> why it isn't taken as part of the room it opens into
    stops: list = field(default_factory=list)        # reasons the story's route measures need review
    outer: Polygon | None = None                     # the exterior walls' outside faces
    inner: Polygon | None = None                     # and their inside faces
    outline_stop: str | None = None                  # why those aren't read (the diagonal and areas need review)
    outline_why: str | None = None                   # the same in the host's or the reader's own words alone (no
                                                     # "the story's outline isn't read"): the ground's reason names it
    exit_alias: dict = field(default_factory=dict)   # exit id -> the id of the one exit it is part of (joined exit
                                                     # rooms: counted and compared as one, _same_exit)
    exit_areas: list = field(default_factory=list)   # the story's areas, each the rooms joined without passing
                                                     # through an exit room (vestibules apart): each reaches its own
                                                     # exits (BCNYS 1006.3.3, "all spaces ... shall have access")
    left_out: dict = field(default_factory=dict)     # id -> why: each room, enclosed space with no room, or door whose
                                                     # stop is its own (`local_stops`): the story's rooms read are still
                                                     # traced without it (`without_left_out`), never through it
    local_stops: list = field(default_factory=list)  # the stops among `stops` that are those parts' own
    left_out_doors: set = field(default_factory=set) # the ids in `left_out` that are doors (no one starts in a door)
    closed: dict = field(default_factory=dict)       # door id -> Door: a door left out only for a side in a room or
                                                     # space not read, its geometry read (its faces on the sides read):
                                                     # kept as a closed recess in the solid reading (`solid`)
    unread_items: dict = field(default_factory=dict) # room id -> the description's room, for each room not read (its
                                                     # marks: whether a route may cross it, `solid`)
    passages_unread: list = field(default_factory=list)   # (room id, room id): openings onto a room not read

    def exits(self) -> list:
        return [d for d in self.doors.values() if d.exit_kind]


@dataclass
class Floor:
    stops: list
    stories: dict


def read(description, apart=None) -> Floor:
    """Every story's floor from an interior description (`gordium.interior/1` with the route additions). A room's
    floor with no slab under it (`floor_unconfirmed`, less its holes and obstructions: floor no route walks already)
    is a stop of its story: it may be an opening, or floor not read, or any part of it either, so no route figure of
    the story is worked out over it (never walked as floor)."""
    try:
        reader = _reader(description)
    except Stop as s:
        return Floor([s.reason], {})
    stops, stories = [], {}
    levels = _levels(description, reader, stops)
    if levels is None:
        return Floor(stops, {})
    for level_id, level_name in levels.items():
        stories[level_id] = Story(level_id, level_name)

    def story_of(item, what) -> Story | None:
        level = item.get("level")
        if level is None:
            stops.append(Stop("no_level", what=what, name=name_of(item)).reason)
            return None
        if not isinstance(level, str) or level not in stories:
            stops.append(Stop("level_unknown", what=what, name=name_of(item), level=level).reason)
            return None
        return stories[level]

    rooms = _list(description, "rooms", NO_ROOM_READ, stops, required=True)
    if rooms is None:
        return _finish(stops, stories)
    if _twice(rooms, "room", stops):
        return _finish(stops, stories)
    for item in rooms:
        if item.get("on_plan") is False and item.get("level") is None:
            continue                                     # nowhere on the plan: on no story (routes.unread_parts says it)
        story = story_of(item, "room")
        if story is None:
            continue
        if item.get("on_plan") is False:                 # on the plan but not read there: known, its floor not
            _local(story, item["id"], Stop("room_not_on_plan", name=name_of(item)).reason)
            story.rooms.setdefault(item["id"], None)
            story.unread_items[item["id"]] = item
            continue
        try:
            room = _room(item, reader, story.level)
        except Stop as s:
            _local(story, item["id"], s.reason)
            story.rooms.setdefault(item["id"], None)     # known, not read: a door onto it can't be followed
            story.unread_items[item["id"]] = item
            continue
        story.rooms[room.id] = room

    spaces = _list(description, "unknown_spaces", "", stops, required=False)
    unknown_ids = set()
    here = {}                                            # story -> its enclosed spaces, said together where two or more
    from model_measurement.interior import enclosed
    if apart is None:                                    # an id shared: said on its own, never together
        apart = enclosed.alone(description)
    for n, item in enumerate(spaces or [], 1):
        story = story_of(item, "enclosed space")
        if isinstance(item.get("id"), str):
            unknown_ids.add(item["id"])
        if story is None:
            continue
        sid = item.get("id")
        if not isinstance(sid, str) or sid in apart:     # its id shared (or no id): its own stop (no id: the story's)
            _local(story, sid, Stop("unknown_space", name=name_of(item)).reason)
        else:
            here.setdefault(story.level, []).append(item)
            own = Stop("unknown_space", name=name_of(item)).reason
            story.left_out[sid] = own                    # each one left out of the routes on its own
            if len(here[story.level]) == 1:
                story.stops.append(own)
                story.local_stops.append(own)
            elif len(here[story.level]) == 2:            # one stop for the story's areas, never one each
                first = Stop("unknown_space", name=name_of(here[story.level][0])).reason
                story.stops.remove(first)
                story.local_stops.remove(first)
                story.stops.append(None)                 # its place, filled once every area is counted
        if item.get("outline") is not None:
            try:
                reader.outline(item["outline"], "the enclosed space's outline")
            except InteriorStop as s:
                _local(story, item.get("id"), Stop("unknown_space_not_read", n=n, reason=s.reason).reason)
    for level, items in here.items():
        if len(items) >= enclosed.TOGETHER:
            story = stories[level]
            together = Stop("unknown_spaces_story", n=len(items), name=story.name, sizes=enclosed.sizes(items)).reason
            story.stops[story.stops.index(None)] = together
            story.local_stops.append(together)           # the areas' own, each left out alone

    doors = _list(description, "doors", "no door is read", stops, required=True)
    if doors is None:
        return _finish(stops, stories)
    if _twice(doors, "door", stops):
        return _finish(stops, stories)
    marked_left_out = set()                          # stories with a door marked an exit that was left out
    for item in doors:
        story = story_of(item, "door")
        if story is None:
            continue
        try:
            door = _door(item, reader, story, unknown_ids, stories, (doors, description.get("passages")))
        except Stop as s:
            _local(story, item.get("id"), s.reason)      # left out of the routes: a way out never taken through it
            if isinstance(item.get("id"), str) and item["id"] in story.left_out:
                story.left_out_doors.add(item["id"])
            if item.get("exit_kind") is not None and item.get("id") in story.left_out:
                marked_left_out.add(story.level)
            continue
        story.doors[door.id] = door

    passages = _list(description, "passages", "two rooms joined with no wall or door between them can't be told "
                     "from two rooms apart, so no story's routes are measured", stops, required=True)
    for n, item in enumerate(passages or [], 1):
        _passage(n, item, reader, stories)

    outlines = description.get("story_outlines")
    _outlines(outlines, reader, stories, _not_read(description))

    # floor on no slab where a route may walk: the story's routes aren't measured (review round 1: measuring again
    # with it taken out isn't enough, since any part of it may be floor and the rest an opening, and the farthest route
    # isn't bounded by the two ends)
    for story in stories.values():
        names = sorted(r.name for r in story.rooms.values() if r is not None and r.unconfirmed is not None)
        if names:
            why = Stop("floor_unconfirmed", rooms=", ".join(names)).reason
            story.stops.append(why)
            story.local_stops.append(why)
            for k, r in story.rooms.items():             # each such room left out whole: never walked, nor through
                if r is not None and r.unconfirmed is not None:
                    # in the reader's own words where it gives them (no slab drawn, a step, a ramp: review round 1 of
                    # #418, never guessed from how much is on no slab)
                    story.left_out[k] = (Stop("floor_not_walked", name=r.name, reason=r.unconfirmed_why).reason
                                         if r.unconfirmed_why else Stop("floor_unconfirmed", rooms=r.name).reason)

    # a story with no room drawn on it (a level something else stands on: a door, a stair): its routes, and every figure
    # counted from its rooms (its dwelling units, its rooms' ways outside), aren't known, never 0 or none
    for level_id, story in stories.items():
        if not story.rooms and not any(isinstance(s, dict) and s.get("level") == level_id for s in spaces or []):
            story.stops.append(Stop("story_no_rooms", name=story.name).reason)

    if stops:
        return _finish(stops, stories)
    for story in stories.values():
        _same_exit(story)
        _coincident_doors(story)
        _zones(story)
        _served(story)
        if not story.exits() and story.level in marked_left_out:
            # each door marked an exit is left out (not read, or opening from a room left out): never "none marked";
            # the rooms read are traced without them (without_left_out), which then finds no exit itself
            why = Stop("no_exit_read").reason
            story.stops.append(why)
            story.local_stops.append(why)
        elif not story.exits():
            story.stops.append(Stop("no_exit").reason)
    return _finish(stops, stories)


def room_words(rid, story, stories=None) -> str:
    """A room as a reason names it (GOD-188): its name, read or not (a room not read keeps its description's item,
    `unread_items`), on this story or another of `stories`, through name_of (its id only where it has no text name),
    never a host's raw element id where the room has a name; the id itself where no such room is given."""
    for s in [story, *((stories or {}).values())]:
        room = s.rooms.get(rid)
        if room is not None:
            return room.name
        if rid in s.unread_items:
            return name_of(s.unread_items[rid])
    return rid


def _local(story, pid, reason) -> None:
    """A stop of one room, enclosed space or door (`pid`): a stop of its story as before, and that part's own, so the
    story's other rooms can still be traced without it (`without_left_out`). A part with no id is never left out
    alone: its stop is the whole story's."""
    story.stops.append(reason)
    if isinstance(pid, str) and pid.strip():
        story.local_stops.append(reason)
        story.left_out[pid] = reason if pid not in story.left_out else story.left_out[pid] + "; " + reason


def without_left_out(story: Story) -> Story | None:
    """The story as its routes walk it with every part left out taken away (`left_out`: a room not read, a room whose
    floor has no slab under it somewhere, an enclosed space with no room, a door not read), with the doors and passages
    into those rooms: the rooms read, traced among themselves, never through what was left out. None where nothing is
    left out, or the story has a stop that isn't one of those parts' own (then nothing of it is traced). Its own
    `stops` say why even this can't be traced (rooms that overlap, no exit left...).

    A figure traced over it is no bound on the room's own, either way: a way through a room left out may be shorter,
    and a door taken away takes its jambs' 12-in rings with it, so a route may run closer to the jamb than the building
    allows (review round 1: 52.7 ft read where the room's own common path is 53.8). It is shown, never a verdict
    (routes._without_left_out)."""
    if not story.left_out or any(s not in story.local_stops for s in story.stops):
        return None
    rooms = {k: r for k, r in story.rooms.items() if r is not None and k not in story.left_out}
    doors = {k: d for k, d in story.doors.items()
             if k not in story.left_out and all(s == OUTSIDE or s in rooms for s in d.sides)}
    passages = [(a, b, seg) for a, b, seg in story.passages if a in rooms and b in rooms]
    part = Story(story.level, story.name, rooms=rooms, doors=doors, passages=passages, outer=story.outer,
                 inner=story.inner, outline_stop=story.outline_stop,
                 outline_why=story.outline_why)
    if not rooms:
        part.stops.append(Stop("story_no_rooms", name=story.name).reason)
        return part
    _same_exit(part)
    _coincident_doors(part)
    _zones(part)
    _served(part)
    if not part.exits():
        part.stops.append(Stop("no_exit_read").reason)
    return part


@dataclass
class Solid:
    """A story measured with its parts left out taken as solid (`solid`): `story`, the story so (no stops); `exact`,
    whether no route of anyone's could cross any of them (each a room stated end-only), so its figures for the rooms
    read are exactly the story's own; `gone`, {id: why} of the rooms and spaces left out; `beside`, the rooms read
    with a door onto one of them; `behind`, the rooms read whose every opening is a door (none an exit) into a part left
    out, a closet, storeroom or toilet beside one, or a room behind one (_served's chain: a closet off a closet off the
    part): their way out may run through the part too (review round 1 of #498)."""
    story: Story
    exact: bool
    gone: dict
    beside: set
    behind: set = field(default_factory=set)


def _stated_end_only(item) -> bool:
    """Whether a room not read is end-only by what is stated of it (floor._room's `end_only_stated`, from the
    description's own marks: sleeping, an end-only use, lockable, or pass_through false with its use and lockable
    given), read strictly: a mark that isn't a plain yes or no, or a use not on the list, is not stated."""
    if not isinstance(item, dict):
        return False
    sleeping, use, lockable, through = (item.get(k) for k in ("sleeping", "use", "lockable", "pass_through"))
    if through is True or not all(v is None or isinstance(v, bool) for v in (sleeping, lockable, through)):
        return False                                     # (pass_through true beside end-only: refused when read)
    if use is not None and use not in USES:
        return False
    if sleeping is True or use in END_ONLY_USES or lockable is True:
        return True
    return use is not None and use != "corridor" and lockable is not None and through is False


def _vestibule_room(room) -> bool:
    """Whether a room read may be a room of a vestibule group, by _vestibules' own test (use corridor, lobby or
    closet, or function vestibule with use none or lobby; never a sleeping room). A room not read: True (not known)."""
    if room is None:
        return True
    return room.end_only_why != "a sleeping room" and (
        room.use in VESTIBULE_USES or room.function == VESTIBULE and room.use in (None, "lobby"))


def _may_be_vestibule(story, pid) -> bool:
    """Whether a part left out could be a room of a vestibule group (_vestibules: use corridor, lobby or closet, or
    function vestibule; not a sleeping room), which can make two exit rooms one exit: an enclosed space with no room
    may be anything."""
    room = story.rooms.get(pid)
    if room is not None:
        return room.end_only_why != "a sleeping room" and (
            room.use in VESTIBULE_USES or room.function == VESTIBULE and room.use in (None, "lobby"))
    item = story.unread_items.get(pid)
    if not isinstance(item, dict):
        return True
    use, fn = item.get("use"), function_of(item)
    if item.get("sleeping") is True:
        return False
    if use is not None and (not isinstance(use, str) or use not in USES):
        return True
    return use in VESTIBULE_USES or fn == VESTIBULE and use in (None, "lobby") or not isinstance(fn, (str, type(None)))


def solid(story: Story) -> Solid | None:
    """The story with every room and space left out (`left_out`: not read, floor with no slab under it, an enclosed
    space with no room) taken as SOLID: an obstacle no route enters, its doors kept as closed recesses on the sides
    read (each door's half and its jambs' 12-in rings on those sides, exactly as a door into a room no route crosses
    is kept), never deleted with them (review round 1 of the left-out PR: deleting a door took its jambs' rings, 52.7
    ft read where 53.8 is true).

    Why a figure so measured is sound (docs/decisions/2026-12-02_rooms_left_out_of_routes.md):

    - Every route it finds is a route of the real story: its free floor, each zone's, is the real zone's (a zone is
      only ever its own rooms, its door halves on its own side and their jambs; no zone holds a room left out, and
      no opening joins one: below). So a figure taken over the rooms read is never SHORTER than the real one: the
      real routes may also cross a room left out, or reach an exit in it, which only shortens them. A "most it can
      be" (a ceiling) from it is sound, so a PASS on an at-most limit is sound; a FAIL isn't, unless
    - `exact`: every part left out is a room stated end-only (sleeping, an end-only use, lockable, or pass_through
      false), so no route of anyone's crosses it, as for any end-only room read. Then each room read not beside one
      (no door onto it) has exactly its own figures, a fail as sound as a pass. A room beside one may have its way out
      through it (a closet whose room it is: decision 1a), so its figures aren't known.
    - The farthest point of a STORY figure (travel, common path, the room-door travel) may lie in a room left out,
      whose floor isn't known: no story figure is ever given, either way, only shown.

    None (nothing measured, as before) where that can't be shown: a stop that isn't one part's own; a door left out
    whose own geometry isn't read (its jambs' rings aren't known); an opening (`passages`) onto a part left out (the
    corners at its ends are rings of the real floor this one lacks); a door marked an exit onto one, or an exit that
    is one (an exit room joined through it may be one exit with another); a part left out that may be a vestibule
    joining exit rooms (_vestibules: two exits read as one), its group found through doors and openings (review round
    1 of #498: a lobby joined to two stairs through openings between rooms read, the two counted as two exits), and
    every room of the group one that may be a vestibule's (the live eval of #498), or exit rooms the solid
    story reads as one exit, or as two, other than the whole story does; a door kept closed whose side is neither a room read
    nor one of this story's parts left out (an enclosed space read on another level: nothing of it is known here, so
    nothing of it was checked; review rounds 1 and 2 of #498), or no room or space left out at all; or the solid story itself not traced (no exit...)."""
    if not story.left_out or any(s not in story.local_stops for s in story.stops):
        return None
    if any(d not in story.closed for d in story.left_out_doors):
        return None                                      # a door's own geometry not read: its rings not known
    gone = {k: why for k, why in story.left_out.items() if k not in story.left_out_doors}
    if not gone or any(s != OUTSIDE and s not in gone and story.rooms.get(s) is None
                       for d in story.closed.values() for s in d.sides):
        return None                                      # a door onto a space not of this story's parts left out
    if story.passages_unread or any(a in gone or b in gone for a, b, _ in story.passages):
        return None
    doors = {}
    for k, d in {**story.doors, **story.closed}.items():
        if gone.keys() & set(d.sides) and d.exit_kind or d.exit_id in gone:
            return None                                  # an exit onto a part left out, or into one
        face = {r: s for r, s in d.face.items() if r not in gone}
        if face:
            doors[k] = d if len(face) == len(d.face) else replace(d, face=face)
    entered = {d.exit_id for d in doors.values() if d.exit_kind in ("exit_enclosure", "exit_passageway")}
    links = [set(d.sides) for d in {**story.doors, **story.closed}.values()] + [{a, b} for a, b, _ in story.passages]
    for pid in gone:
        # its group as _vestibules reads the whole story: the rooms joined to it by doors and openings, never through
        # an exit room or outside. A vestibule only where every room of it may be one (a room read: _vestibules' own
        # test; a part left out: _may_be_vestibule) and it touches an exit room: then it may join exit rooms as one
        # exit (refused). A group with a room someone occupies is no vestibule either way (the live eval of #498: a
        # closet left out off a bedroom refused the whole story)
        group, todo, touches = set(), [pid], False
        while todo:
            r = todo.pop()
            if r in group:
                continue
            group.add(r)
            for sides in links:
                if r in sides:
                    for q in sides - {r}:
                        if q in entered:
                            touches = True
                        elif q != OUTSIDE and q not in group:
                            todo.append(q)
        if touches and all(_may_be_vestibule(story, r) if r in gone else _vestibule_room(story.rooms.get(r))
                           for r in group):
            return None                                  # it may join exit rooms as one exit
    rooms = {k: (None if k in gone else r) for k, r in story.rooms.items()}
    world = Story(story.level, story.name, rooms=rooms, doors=doors, passages=list(story.passages), outer=story.outer,
                  inner=story.inner, outline_stop=story.outline_stop, outline_why=story.outline_why,
                  left_out=dict(story.left_out),
                  unread_items=dict(story.unread_items))
    _same_exit(world)
    if world.exit_alias != story.exit_alias:
        return None                                      # exit rooms joined otherwise than the whole story reads them
    _coincident_doors(world)
    _zones(world)
    _served(world)
    if not world.exits():
        world.stops.append(Stop("no_exit_read").reason)
    if world.stops:
        return None
    exact = all(story.rooms.get(k) is not None and story.rooms[k].end_only_stated
                or k in story.unread_items and _stated_end_only(story.unread_items[k]) for k in gone)
    beside = {r for d in doors.values() if gone.keys() & set(d.sides) for r in d.sides
              if r not in gone and r != OUTSIDE}
    every = {**story.doors, **story.closed}.values()
    opened = {k for a, b, _ in story.passages for k in (a, b)}
    held = {r for r in beside if rooms.get(r) is not None and rooms[r].use in SERVING_USES}
    behind, more = set(), True
    while more:                                          # _served's chain: a room whose every opening is a door, none
        more = False                                     # an exit, into those rooms or the parts left out alone
        for r, room in rooms.items():
            if room is None or r in held or r in behind or r in opened:
                continue
            mine = [d for d in every if r in d.sides]
            if mine and not any(d.exit_kind for d in mine) and                     all(s == r or s in held or s in behind or s in gone for d in mine for s in d.sides):
                behind.add(r)
                more = True
    return Solid(world, exact, gone, beside, behind)


def _same_exit(story) -> None:
    """One exit, one id. A stair's or exit passageway's own door straight outside, marked an exterior exit door at
    the level of exit discharge, is that exit's discharge, the same exit as its enclosure (BCNYS 1016.1: the exit is
    entered at "an entrance to a vertical exit enclosure"), never a second one: it takes the exit id the enclosure's
    doors give (the room's). Read with its own id (the Revit reader gives the door's), a two-stair story counted 4
    exits (a false pass for the three- and four-exit rules, on main). And (each a false pass on main, the same count):
    exit rooms joined to each other by a door or an opening (a stair into a passageway, or into another stair) are one
    exit, by the lowest of their ids; a door out of a vestibule that opens only into one exit's room is that exit's."""
    entered = {d.exit_id for d in story.doors.values()
               if d.exit_kind in ("exit_enclosure", "exit_passageway") and d.exit_id in d.sides}
    group = {e: e for e in entered}

    def top(e):
        while group[e] != e:
            e = group[e]
        return e
    links = [tuple(d.sides) for d in story.doors.values()] + [(a, b) for a, b, _ in story.passages]
    for x, y in links:
        if x in entered and y in entered and top(x) != top(y):
            a_, b_ = sorted((top(x), top(y)))
            group[b_] = a_
    vestibule, joined, areas = _vestibules(story, entered, top)
    story.exit_areas = areas    # round 2 and 3 (skeptics): rooms behind exit rooms (a
    for core in joined:                                # vestibule, several in a row, one with a closet, one beside a
        for x in core:                                 # stair with its own door out): their doors out each their
            if top(x) != top(min(core)):               # exit's; exits discharging through one, one
                a_, b_ = sorted((top(x), top(min(core))))
                group[b_] = a_
    story.exit_alias = {e: top(e) for e in entered if top(e) != e}   # (each entry door keeps its own room's id)
    for k, d in list(story.doors.items()):
        if d.exit_kind == "exterior_at_discharge" and OUTSIDE in d.sides:
            inner = next((s for s in d.sides if s != OUTSIDE), None)
            room = inner if inner in entered else vestibule.get(inner)
            if room is None:
                continue
            mine = top(room)
            others = {x.exit_id for kk, x in story.doors.items() if kk != k and x.exit_kind}
            if d.exit_id != mine and d.exit_id != room:
                if d.exit_id in others and (d.exit_id not in group or top(d.exit_id) != mine):     # marked as another exit's (an exit room's, or
                    # another door's, the front door's: a skeptic): the
                    story.stops.append(Stop("exit_door_other_exit", name=d.name,              # drawing and the mark
                                            room=story.rooms[room].name, exit=d.exit_id).reason)   # disagree, never
                    continue                                                                    # one taken over
            story.doors[k] = replace(d, exit_id=room)


VESTIBULE = "vestibule"   # the function (Gordium: Function Vestibule) of a room only a way out, behind an exit
VESTIBULE_USES = ("corridor", "lobby", "closet")   # the uses a room behind an exit may have: a way through, or a closet


def _into_beside_vestibule(story, sides, door=None, doors=(), passages=()):
    """The room a door marked into an exit stair or passageway enters where its exit isn't given: in the textbook
    vestibule only (#374: Revit's reader leaves it unread there, both rooms qualifying), where one of its two rooms is
    marked Gordium: Function Vestibule (use none or lobby, never a sleeping room) and every other door of that room is
    marked an exterior exit door to outside (one at least: never a door out derived from the model, the coordinator),
    and every door of the other room is marked the same kind of exit or opens to outside, neither joined to any room
    by an opening (a skeptic: where neither room qualified, Revit's refusal stands). The other room; None otherwise."""
    if not isinstance(sides, list) or len(sides) != 2 or not all(isinstance(s, str) for s in sides):
        return None
    rooms = [story.rooms.get(s) for s in sides]
    if any(r is None for r in rooms):
        return None
    marked = [r.function == VESTIBULE and r.use in (None, "lobby") and r.end_only_why != "a sleeping room"
              for r in rooms]
    if marked.count(True) != 1:
        return None
    v, x = sides[marked.index(True)], sides[1 - marked.index(True)]
    kind = door.get("exit_kind") if isinstance(door, dict) else None
    others = [d for d in (doors if isinstance(doors, list) else []) if isinstance(d, dict) and d is not door
              and isinstance(d.get("sides"), list) and all(isinstance(s, str) for s in d["sides"])]
    of_v = [d for d in others if v in d["sides"]]
    of_x = [d for d in others if x in d["sides"]]
    if not of_v or not all(OUTSIDE in d["sides"] and d.get("exit_kind") == "exterior_at_discharge" for d in of_v):
        return None
    if not all(OUTSIDE in d["sides"] or d.get("exit_kind") == kind for d in of_x):
        return None
    if passages is not None and not isinstance(passages, list):   # (round 3, skeptic B: never a crash on a
        return None                                              # passages list that isn't one: the door unread)
    for q in passages or []:
        rooms_ = q.get("rooms") if isinstance(q, dict) else None
        if not isinstance(rooms_, list) or not all(isinstance(s, str) for s in rooms_) or {v, x} & set(rooms_):
            return None
    return x


def _vestibules(story, entered, top=lambda e: e) -> tuple:
    """The rooms behind exit rooms, each with the exit room its doors out belong to, and the exit rooms read as one.
    The story's other rooms fall into groups joined by doors and openings, never through an exit room or outside. A
    group is behind its exit rooms where every room of it is a way through or a closet (use corridor, lobby or
    closet: no room anyone occupies) and the story's other rooms reach one of those exit rooms too: its outside door
    is reached from the rest of the story only through those exit rooms, so it is no second exit (BCNYS 1006.3.3: the
    number is kept until arrival at the exit discharge), it is theirs. Exit rooms with no door out of their own that
    discharge through one such group with a door out meet before the discharge: one exit. With no door out, such a
    group between exit rooms one of which is an exit passageway (a stair through a vestibule into one) joins them.
    Never read from the doors' marks (round 4, a skeptic: the format marks every door into a stair, the vestibule's
    too). Returns ({room: exit room}, [exit rooms as one])."""
    near = {}
    for d in story.doors.values():
        a, b = (tuple(d.sides) + (None, None))[:2]
        if a and b:
            near.setdefault(a, set()).add(b)
            near.setdefault(b, set()).add(a)
    for a, b, _ in story.passages:
        near.setdefault(a, set()).add(b)
        near.setdefault(b, set()).add(a)
    passageways = {d.exit_id for d in story.doors.values() if d.exit_kind == "exit_passageway"}

    def outs(r):
        return [d for d in story.doors.values() if set(d.sides) == {r, OUTSIDE}]

    def free(r):
        return r not in entered and r != OUTSIDE and story.rooms.get(r) is not None

    groups, seen = [], set()
    for start in sorted(r for r in near if free(r)):
        if start in seen:
            continue
        rooms, todo = set(), [start]
        while todo:
            r = todo.pop()
            if r in rooms:
                continue
            rooms.add(r)
            todo += [q for q in near.get(r, ()) if free(q) and q not in rooms]
        seen |= rooms
        groups.append((rooms, {q for r in rooms for q in near.get(r, ()) if q in entered}))
    found, joined = {}, []
    for i, (rooms, exits_) in enumerate(groups):
        if not exits_ or any(q != OUTSIDE and q not in entered and story.rooms.get(q) is None
                             for r in rooms for q in near.get(r, ())):
            continue                                     # a room not read beside it: not known
        if any((story.rooms[r].use not in VESTIBULE_USES and not (story.rooms[r].function == VESTIBULE
                                                                    and story.rooms[r].use in (None, "lobby")))
               or story.rooms[r].end_only_why == "a sleeping room"
               for r in rooms):
            continue                                     # a room someone may occupy: an area of the story's own
        if any(outs(r) for r in rooms):
            mine = {top(e) for e in exits_}              # (the confirming skeptic: exit rooms already joined, a
            if not any(mine & {top(e) for e in other} for j, (_, other) in enumerate(groups) if j != i):   # stair
                continue                                 # into a passageway, are one); no other rooms reach its
                                                         # exits: it is the story's own way
            own = sorted(e for e in exits_ if any(d.exit_kind == "exterior_at_discharge" for d in outs(e)))
            target = own[0] if own else min(exits_)      # (skeptic B, round 4: an unmarked door out of a stair is
            for r in rooms:                              # no discharge of its own)
                found[r] = target
            through = {e for e in exits_ if e not in own} | {target}   # the exits discharging through it, one with
            if len(through) >= 2:                        # the exit its doors out go to (a stair through a vestibule
                joined.append(frozenset(through))        # into a passageway with doors out of both)
        elif len(exits_) >= 2 and exits_ & passageways:
            joined.append(frozenset(exits_))
    areas = _areas(story, entered, near, set(found))
    return found, joined, areas


def _areas(story, entered, near, behind) -> list:
    """The story's areas: rooms joined through rooms a route may cross (decision 1a), never through an exit room, a
    vestibule behind one, or outside (a skeptic: a bedroom with its own door out joined the corridor's area, its door
    counted the corridor's). Rooms no route crosses, alone or in a chain (an en-suite bath behind a bedroom, a bedroom
    in a unit drawn as one room), are ends of the area they open toward, their own doors out none of its; a chain
    touching no crossable room is an area of its own, its doors out its exits. Every room of the story counts (one
    with no door at all is an area reaching nothing); closets and rooms nobody occupies are no area of their own.
    Returns [(rooms, ends)]: each area's rooms routes cross (or the chain), and its end rooms."""
    def own(r):
        return story.rooms.get(r) is not None and r not in entered and r not in behind

    every = {r for r in story.rooms if own(r)}
    crossable = {r for r in every if story.rooms[r].crossable}

    def flood(start, inside):
        rooms, todo = set(), [start]
        while todo:
            r = todo.pop()
            if r in rooms:
                continue
            rooms.add(r)
            todo += [q for q in near.get(r, ()) if q in inside and q not in rooms]
        return rooms

    out, seen = [], set()
    ends_of = {}
    for start in sorted(crossable):
        if start in seen:
            continue
        rooms = flood(start, crossable)
        seen |= rooms
        ends = set()
        for r in rooms:                                  # the end rooms beside it, and those behind them
            for q in near.get(r, ()):
                if q in every and q not in crossable and q not in ends:
                    ends |= flood(q, every - crossable)
        out.append((rooms, ends))
        for q in ends:
            ends_of.setdefault(q, []).append(len(out) - 1)
    for r in sorted(every - crossable - set(ends_of)):
        if r in seen:
            continue
        chain = flood(r, every - crossable)
        seen |= chain
        if all(story.rooms[q].not_occupied or story.rooms[q].use == "closet" for q in chain):
            continue
        out.append((chain, set()))
    return out


def _finish(stops, stories) -> Floor:
    """A problem with the whole description is every story's: each story carries it, so no story's routes are
    measured while it stands (a story left unzoned is never measured without a reason)."""
    for story in stories.values():
        for reason in stops:
            if reason not in story.stops:
                story.stops.append(reason)
    return Floor(stops, stories)


def _coincident_doors(story) -> None:
    """Two doors with one centre (a door listed twice): which one a route passes is unclear."""
    doors = list(story.doors.values())
    for i, a in enumerate(doors):
        for b in doors[i + 1:]:
            if math.dist(a.centre, b.centre) <= SAME:
                story.stops.append(Stop("doors_same_centre", a=a.name, b=b.name).reason)


# --- reading -------------------------------------------------------------------------------------------------------

def _reader(description) -> Reader:
    if not isinstance(description, dict):
        raise Stop("description", reason="it isn't a set of named entries")
    if description.get("format") != FORMAT:
        raise Stop("description", reason=f"it is in a form Gordium doesn't read "
                                               f"({given_text(description.get('format'), 'no form named')}, not {FORMAT})")
    units = description.get("units")
    if not isinstance(units, str) or units not in INCHES:
        raise Stop("description", reason=f"it gives its sizes in {given_text(units, 'no unit named')}, not in "
                                               "inches, feet, millimetres or metres")
    return Reader(units)


def _list(description, key, words, stops, required):
    got = description.get(key)
    if got is None:
        if required:
            stops.append(Stop("key_left_out", key=key.replace("_", " "), words=words).reason)
        return None
    if not isinstance(got, list) or not all(isinstance(i, dict) for i in got):
        stops.append(Stop("description", reason=f"the model's {key.replace('_', ' ')} can't be read (they aren't a "
                                                  "list of entries)").reason)
        return None
    return got


def _twice(items, what, stops) -> bool:
    ids = [i.get("id") for i in items]
    bad = False
    for n, item in enumerate(items, 1):
        if not isinstance(item.get("id"), str) or not item["id"].strip():
            stops.append(Stop("description", reason=f"{what} #{n} has no id").reason)
            bad = True
    for i in sorted({i for i in ids if isinstance(i, str) and ids.count(i) > 1}):
        stops.append(Stop("id_twice", count=ids.count(i), what=what, id=i).reason)
        bad = True
    return bad


def _levels(description, reader, stops):
    got = description.get("levels")
    if got is None:
        stops.append(Stop("no_levels").reason)
        return None
    if not isinstance(got, list):
        stops.append(Stop("description", reason="the model's levels can't be read (they aren't a list)").reason)
        return None
    levels = {}
    for n, item in enumerate(got, 1):
        try:
            if not isinstance(item, dict):
                raise InteriorStop("not_a_mapping", what="level", n=n)
            if not isinstance(item.get("id"), str) or not item["id"].strip():
                raise InteriorStop("missing", what="its id")
            if not isinstance(item.get("name"), str):
                raise InteriorStop("missing", what="its name")
            reader.length(item.get("elevation"), "its elevation")
        except InteriorStop as s:
            stops.append(Stop("level_entry", n=n, reason=s.reason).reason)
            return None
        if item["id"] in levels:
            stops.append(Stop("level_twice", count=[i.get("id") for i in got].count(item["id"]), id=item["id"]).reason)
            return None
        levels[item["id"]] = item["name"]
    return levels


NO_FLOOR_SAID = "the model gives none, and doesn't say why"


FLAG_QUESTIONS = {"lockable": "it can be locked", "pass_through": "an exit route may pass through it",
                  "not_occupied": "it is not occupied"}


def function_of(item):
    """A room's stated Table 1004.5 function (rooms[].function) as every reader compares it: text trimmed and in lower
    case, so "Residential" and " Commercial_Kitchen " read as residential and commercial_kitchen, as the floor's own
    Room.function always did; None only where none is given (the room isn't a mapping, the key is left out, or null).
    Anything else (a number, a list) comes back as it is, so it reads as none of the list's words (said, needs
    review), never as no function; so does a word not on the list ("commercial kitchen", "kitchenette")."""
    fn = item.get("function") if isinstance(item, dict) else None
    return fn.strip().lower() if isinstance(fn, str) else fn


def _flag(item, key):
    """True, False, or None (not given); anything else isn't read (interior.read.yes_no: said as the question it
    answers, never the field's name)."""
    return yes_no(item, key, "it", FLAG_QUESTIONS[key], required=False)


def _room(item, reader, level) -> Room:
    name = name_of(item)
    if item.get("floor") is None:
        # why, in the host's words (`floor_not_read`: something people stand on inside it, a curved or broken boundary,
        # a link over it), or that none is said: never a reason Gordium guesses (Europa round 7: a 6.5 in slab in the
        # Stair Hall was said to be a curved wall)
        why = item.get("floor_not_read")
        why = " ".join(why.split()) if isinstance(why, str) and why.strip() else NO_FLOOR_SAID
        raise Stop("room_no_floor", name=name, reason=why)
    try:
        sleeping = yes_no(item, "sleeping", "it", "it is a sleeping room", required=True)
        outline = reader.outline(item["floor"], "the room's floor outline")
        use = item.get("use")
        if use is not None:
            choice(use, USES, "the room's use")
        lockable, through = _flag(item, "lockable"), _flag(item, "pass_through")
        not_occupied = _flag(item, "not_occupied") is True       # decision 1b: only true leaves it out
        holes = _outlines_of(item, "holes", reader, "a hole")
        if item.get("floor_unconfirmed") is None:
            raise InteriorStop("missing", what="where its floor has no slab under it (an empty list for nowhere)")
        on_no_slab = _outlines_of(item, "floor_unconfirmed", reader, "a part of its floor on no slab")
        obstructions, plan_pieces, hung = [], [], {}
        why_unwalked = item.get("floor_unconfirmed_why")
        why_unwalked = " ".join(why_unwalked.split()) if isinstance(why_unwalked, str) and why_unwalked.strip() else None
        level_reading = item.get("level_change_reading")
        if level_reading is not None and not (isinstance(level_reading, str) and level_reading.strip()):
            raise InteriorStop("missing", what="where a change in level of 1/4 in or less is in its floor (words)")
        level_reading = " ".join(level_reading.split()) if level_reading is not None else None
        high_top = item.get("high_top_reading")
        if high_top is not None and not (isinstance(high_top, str) and high_top.strip()):
            raise InteriorStop("missing", what="what stands in it with a top higher than 4 ft walked round (words)")
        high_top = " ".join(high_top.split()) if high_top is not None else None
        slope = item.get("floor_slope", 0)
        if slope != 0:
            slope = number(slope, "its floor's slope")
            if not (0 <= slope <= WALKING_SLOPE + 1e-9):
                raise Stop("floor_slope_ramp", name=name, value=slope)
        got = item.get("obstructions")
        if got is None:
            raise InteriorStop("missing", what="what stands on its floor (an empty list for nothing)")
        if not isinstance(got, list):
            raise InteriorStop("not_a_list", key="obstructions (what stands on its floor)")
        for n, ob in enumerate(got, 1):
            if not isinstance(ob, dict):
                raise InteriorStop("not_a_mapping", what="obstruction", n=n)
            if ob.get("outline") is None and ob.get("plan_lines") is not None:
                pieces = _symbol(ob, n, reader, name)          # a fixture drawn in plan alone: its drawing
                label = ob["name"] if isinstance(ob.get("name"), str) and ob["name"].strip() else f"obstruction #{n}"
                obstructions.extend(pieces)
                plan_pieces.extend((f"{label}{DRAWN}", p) for p in pieces)
            elif ob.get("hung") is not None:                   # a piece of something standing off the floor over
                label = ob["name"] if isinstance(ob.get("name"), str) and ob["name"].strip() else f"obstruction #{n}"
                hung.setdefault(str(ob["hung"]), (label, []))[1].append(_hung_region(ob, n, reader))   # joined below
            else:
                obstructions.append(reader.outline(ob.get("outline"), f"obstruction #{n}'s outline"))
            choice(ob.get("kind"), OBSTRUCTION_KINDS, f"obstruction #{n}'s kind")
            yes_no(ob, "fixed", f"obstruction #{n}", "it is fixed", required=True)
        for label, parts in hung.values():
            pieces = _joined(parts)
            obstructions.extend(pieces)
            plan_pieces.extend((f"{label}{HUNG}", p) for p in pieces)
        plan = {id(p) for _, p in plan_pieces}           # a piece drawn in plan alone never hides floor on no slab:
        unconfirmed = _unconfirmed(on_no_slab, outline,  # it may be floor (remote.py takes it so)
                                   holes + [o for o in obstructions if id(o) not in plan], holes)
    except InteriorStop as s:
        raise Stop("room_not_read", name=name, reason=s.reason) from None
    # decision 1b: a room whose own use is occupancy (sleeping, the day care's rooms) is never one nobody occupies
    occupied_by_use = "a sleeping room" if sleeping else "a day_care room" if use == "day_care" else ""
    if not_occupied and occupied_by_use:
        raise Stop("not_occupied_refused", name=name, why=occupied_by_use)
    # decision 1a: end-only always wins
    end_only = ("a sleeping room" if sleeping else f"a {use} room" if use in END_ONLY_USES
                else "it can be locked" if lockable is True else "")
    if through is True and end_only:
        raise Stop("pass_through_refused", name=name, why=f"it is {end_only}" if not end_only.startswith("it")
                   else end_only)
    why = (end_only or ("no use is given" if use is None else
                        "whether it can be locked isn't given" if lockable is None else
                        "whether an exit route may pass through it isn't given" if through is None else
                        "it isn't a corridor, nor marked as a room an exit route may pass through"
                        if not (use == "corridor" or through)
                        else ""))
    stated = bool(end_only) or (use is not None and use != "corridor" and lockable is not None and through is False)
    return Room(item["id"], name, level, outline, holes, obstructions, crossable=not why, end_only_why=why, use=use,
                function=function_of(item),
                lockable=lockable, not_occupied=not_occupied, end_only_stated=stated, unconfirmed=unconfirmed,
                slope=float(slope), unconfirmed_why=why_unwalked, plan_pieces=plan_pieces, level_reading=level_reading,
                high_top_reading=high_top)


def _words(text) -> str:
    """A name or a style as plain words: split at capitals ("ClearFloorSpace"), underscores, digits and marks, lower case."""
    text = text if isinstance(text, str) else ""
    text = re.sub(r"([A-Z]+)([A-Z][a-z])", r"\1 \2", text)   # "ADAClearance": "ADA Clearance"
    text = re.sub(r"([a-z])([A-Z])", r"\1 \2", text)
    return " ".join(re.sub(r"[^A-Za-z]+", " ", text).lower().split())


NOT_THERE = re.compile(r"\b(hidden|overhead|beyond|above)\b")   # a line showing what isn't at the cut: kept
                                                 # aside; reaching past the solid outline, its height isn't known
MARKS = re.compile(r"\b(swings?|clearances?|clear (floor|space|area)s?|turning (space|circle|radius)|(accessible|wheelchair) (clearance|route|space|turning)s?)\b")   # a line style marking where something
                                                 # goes or floor (a door's swing, a clear floor space), exact
                                                 # phrases only (its skeptics: "Accessible Counter" is a counter)
STAND_ON = 24.0          # in: a face of a plan drawing this wide (its inscribed circle) may be floor a person stands on


def _symbol(ob, n, reader, room) -> list:
    """The outline of a fixture drawn in plan alone (the plan-symbol PR), from its drawing, never its name or its box.

    - Never its name: no name makes a fixture vanish (its skeptics: "Panel - 36in Clearance", "Wardrobe 2 Door - Mat
      White", "Dining Table w/ Runner" are real fixtures). A rug drawn as one plain outline is read as solid, as a plain
      2D table is: a reading, never a vanished fixture.
    - Its solid, visible lines close its outline: noded where they cross or meet, every face they close. A line in a
      style marking where something goes or floor (a swing, a clearance, a turning space: exact phrases) never closes
      the outline, and outside it is left out; inside a piece it counts as a line inside it (a stall's swing).
      A dashed line, or one in a hidden, overhead, beyond or above style, is kept aside: inside a piece it counts as a
      line inside it (a dashed X to a shower's drain), and reaching past the outline (upper cabinets over a U's mouth, a
      shelf 5 ft up), what it shows stands at a height that isn't known, which the routes never walk under (a 3D one in
      the band blocks): refused.
    - A fill is never taken as evidence of material (a masking region can't be told from a hatch marking floor).

    Refused (the room isn't read, it needs review), never guessed: a line pattern not read; nothing closed, or a line
    closed into no face; a fill or a line kept aside reaching outside the outline; a piece of the drawing (each
    connected outline, judged whole) 24 in or more across (its inscribed circle) with any line or fill inside it (a U
    closed across its mouth, a ring counter's well, an X to a shower's drain: it may be floor a person stands on).
    One exception, by category (GOD-14 (e)): equipment (`kind` "equipment": a refrigerator, a range, a washer) drawn
    as a four-cornered box whose only drawing inside is its own X, corner to corner (an appliance's mark), is that
    box: no U, ring or stall is a box crossed by its own diagonals, and an X holds no part of the box apart from the
    rest, so the box is all material or all floor, and as a piece drawn in plan alone it is measured both ways
    (remote.py). A plumbing fixture's X (a curbless shower's, to its drain) still refuses.
    Its polygons."""
    who = ob.get("name") if isinstance(ob.get("name"), str) and ob["name"].strip() else f"obstruction #{n}"
    lines, raw_fills = ob.get("plan_lines"), ob.get("fills", [])
    if not isinstance(lines, list):
        raise InteriorStop("not_a_list", key=f"obstruction #{n}'s plan lines")
    if not isinstance(raw_fills, list) or not all(isinstance(f, list) and f for f in raw_fills):
        raise InteriorStop("not_a_list", key=f"obstruction #{n}'s fills")
    fills = []
    for f in raw_fills:                                  # each its outline (the largest loop) less its holes
        loops = sorted((reader.outline(loop, f"obstruction #{n}'s fill") for loop in f), key=lambda q: -q.area)
        fill = loops[0]
        for hole in loops[1:]:
            fill = fill.difference(hole)
        fills.append(fill)
    drawn, aside, marks = [], [], []
    for k, line in enumerate(lines, 1):
        if not isinstance(line, dict):
            raise InteriorStop("not_a_mapping", what=f"obstruction #{n}'s plan line", n=k)
        solid, style = line.get("solid"), _words(line.get("style"))
        if type(solid) is not bool:
            raise Stop("symbol_pattern_unread", name=who, room=room)
        points = LineString(reader.points(line.get("points"), 2, f"obstruction #{n}'s plan line", 2))
        if MARKS.search(style):
            marks.append(points)                         # a swing, a clearance: where something goes, never what
            continue                                     # stands; inside a piece, evidence it is floor
        (drawn if solid and not NOT_THERE.search(style) else aside).append(points)
    if not drawn:
        raise Stop("symbol_not_closed", name=who, room=room)
    net = unary_union(shapely.snap(unary_union(drawn), unary_union(drawn), SAME))   # ends within 1/16 in meet
    faces = [f for f in shapely.ops.polygonize_full(net)[0].geoms if f.area > SAME * SAME]
    region = unary_union(faces)
    if region.is_empty or net.difference(region.buffer(SAME)).length > SAME:
        raise Stop("symbol_not_closed", name=who, room=room)
    if any(f.difference(region.buffer(SAME)).area > SAME * SAME for f in fills):
        raise Stop("symbol_fill_outside", name=who, room=room)
    if aside and unary_union(aside).difference(region.buffer(SAME)).length > SAME:
        raise Stop("symbol_unseen_outside", name=who, room=room)
    # each piece of the drawing judged whole (its skeptic: lines splitting a face, an X to a shower's drain, made every
    # piece of it pass alone): with any line inside it (off its outer envelope), or any fill inside it (the edge of
    # something drawn within), it must be under 24 in across, or it may hold floor a person stands on: refused
    pieces = [p for p in getattr(region, "geoms", [region]) if p.geom_type == "Polygon" and p.area > 0]
    drawing = unary_union([net, *aside, *marks])         # a dashed or hidden line, a swing or a turning circle
                                                         # inside counts too (round 3's skeptics: a stall's floor)
    for p in pieces:
        envelope = p.exterior.buffer(SAME)
        lines_in = drawing.intersection(p.buffer(SAME)).difference(envelope)
        filled = any(f.intersects(p) and f.intersection(p).area > SAME * SAME for f in fills)
        inside = lines_in.length > SAME or filled
        if (inside and 2 * shapely.maximum_inscribed_circle(Polygon(p.exterior), SAME).length >= STAND_ON - 1e-9
                and not (ob.get("kind") == "equipment" and not filled and _crossed_box(p, lines_in))):
            raise Stop("symbol_face_may_be_floor", name=who, room=room)
    return pieces


def _hung_region(ob, n, reader):
    """A `hung` record's region: its outline less its holes (where what reaches the floor stands inside it). The add-in
    sends the union of an element's pieces, whose rings may touch themselves at a corner or hold a seam of no area: each
    ring is taken as the area it encloses (shapely's make_valid), never refused for that, and a hole holding no area
    takes nothing out; a region left with no area is no outline."""
    what = f"obstruction #{n}'s outline"
    shape = shapely.make_valid(Polygon(reader.points(ob.get("outline"), 2, what, 3)))
    cut = ob.get("holes")
    if cut is not None:
        if not isinstance(cut, list):
            raise InteriorStop("not_a_list", key=f"obstruction #{n}'s holes")
        for k, h in enumerate(cut, 1):
            shape = shape.difference(shapely.make_valid(Polygon(reader.points(h, 2, f"obstruction #{n}'s hole #{k}", 3))))
    parts = [g for g in getattr(shape, "geoms", [shape]) if g.geom_type in ("Polygon", "MultiPolygon")]
    region = unary_union(parts) if parts else Polygon()
    if region.is_empty or region.area <= 0:
        raise InteriorStop("not_an_outline", what=what)
    return region


def _joined(parts) -> list:
    """An element's pieces standing off the floor over bare floor (`hung`: its regions, each less its holes, where what
    reaches the floor stands under it) as the polygons they make together, gaps under 1/16 in between them closed (more taken
    out: each is measured solid and as floor alike, so never a shorter route)."""
    got = unary_union([p.buffer(SAME / 2, join_style=2) for p in parts]).buffer(-SAME / 2, join_style=2)
    return [orient(Polygon(p.exterior, p.interiors)) for p in getattr(got, "geoms", [got])
            if p.geom_type == "Polygon" and p.area > SAME * SAME]


def _crossed_box(piece, lines_in) -> bool:
    """Whether a piece of a plan drawing is a box with four corners whose only lines inside are its own two diagonals,
    each drawn along (nearly) its whole length: an appliance's X (`_symbol`'s one exception)."""
    corners = list(Polygon(piece.exterior).simplify(SAME).exterior.coords)[:-1]
    if len(corners) != 4 or piece.interiors:
        return False
    diagonals = [LineString([corners[0], corners[2]]), LineString([corners[1], corners[3]])]
    near = unary_union(diagonals).buffer(SAME)
    if lines_in.difference(near).length > SAME:          # anything off the diagonals: a swing, a basin, a U's inside
        return False
    return all(lines_in.intersection(d.buffer(SAME)).length >= d.length - 4 * SAME for d in diagonals)


def _unconfirmed(parts, outline, cut, holes=()):
    """The room's floor on no slab: its parts joined, within its outline and outside its holes and obstructions (`cut`:
    a column's footprint, a stairwell sent as an obstruction, is walked by no route already), opened by 1/32 in (a sliver under 1/16 in wide, where a slab's edge and the room's
    boundary differ by a hair, is nobody's footing to lose); None when nothing is left. Its polygons' holes (a slab
    island inside an opening) are filled: the more taken out, the more figures checked, never fewer. A piece lying
    wholly within 1 in of the room's own boundary (its outline, a column it goes round: `holes`) is dropped: a slab's
    edge short of the wall's finish face (Europa's dry storage, 0.57 in along a wall), never a gap in the middle of the
    floor (the coordinator, 2026-12-02)."""
    if not parts:
        return None
    got = unary_union(parts).intersection(outline)
    if cut:
        got = got.difference(unary_union(cut))
    got = got.buffer(-SAME / 2, join_style=2).buffer(SAME / 2, join_style=2)
    # the edge strip judged before any hole is filled (review round 3 of #418: a strip along every wall, or all round a
    # column, is a ring whose hole, filled, is the whole room)
    edge = unary_union([outline.boundary, *(h.boundary for h in holes)]).buffer(EDGE_STRIP)
    polys = [Polygon(p.exterior) for p in getattr(got, "geoms", [got]) if p.geom_type == "Polygon" and p.area > 0
             and not p.difference(edge).area <= SAME * SAME]
    return unary_union(polys) if polys else None


def _outlines_of(item, key, reader, what) -> list:
    got = item.get(key)
    if got is None:
        raise InteriorStop("missing", what=f"its {key.replace('_', ' ')} (an empty list for none)")
    if not isinstance(got, list):
        raise InteriorStop("not_a_list", key=key.replace("_", " "))
    return [reader.outline(h, f"{what} #{n}") for n, h in enumerate(got, 1)]


def _door(item, reader, story, unknown_ids, stories, raw=((), ())) -> Door:
    name = name_of(item)
    plan, sides = item.get("plan"), item.get("sides")
    try:
        if plan is None:
            raise InteriorStop("missing", what="the door's plan (where its clear opening is)")
        if sides is None:
            raise InteriorStop("missing", what="the door's sides (what it joins)")
        if not isinstance(plan, dict):
            raise InteriorStop("not_a_mapping", what="the door's plan", n=1)
        centre = reader.point(plan.get("centre"), 2, "the door's centre")
        along = plan.get("along")
        if not isinstance(along, (list, tuple)) or len(along) != 2:
            raise InteriorStop("not_a_point", what="the door's direction along its wall", n=2)
        ax, ay = (number(v, "the door's direction along its wall") for v in along)
        size = math.hypot(ax, ay)
        if not (size > 0 and math.isfinite(size)):
            raise InteriorStop("not_positive", what="the length of the door's direction along its wall", value=size)
        # a plan's width beside a test-stamped maker's clear opening is made up too (GOD-74): never where a route
        # passes, whatever the host sends (the Revit add-in sends no plan for one)
        if isinstance(item.get("stated_clear"), dict) and TEST_STAMP in item["stated_clear"]:
            raise InteriorStop("clear_test_stamp", what="door")
        width = reader.size(plan.get("clear_width"), "the door's clear width")
        thickness = reader.size(plan.get("wall_thickness"), "the door's wall thickness")
        if not isinstance(sides, list) or len(sides) != 2:
            raise Stop("door_sides", got=counted(sides, "side", "sides"))
        if not all(isinstance(s, str) and s.strip() for s in sides):
            raise Stop("door_side_items", items=items(sides))
        kind, exit_id = item.get("exit_kind"), item.get("exit_id")
        if kind is not None:
            choice(kind, EXIT_KINDS, "the kind of exit the door is")
            if (not isinstance(exit_id, str) or not exit_id.strip()) and kind in ("exit_enclosure", "exit_passageway"):
                exit_id = _into_beside_vestibule(story, sides, item, *raw)   # (#374: Revit's reader can't tell a textbook
            if not isinstance(exit_id, str) or not exit_id.strip():   # vestibule from its stair; the mark can)
                raise InteriorStop("missing", what="which exit the exit door leads into")
        elif exit_id is not None:
            raise InteriorStop("missing", what="the kind of exit the door is (it says which exit it leads into)")
    except (InteriorStop, Stop) as s:                  # (Stop: the door's sides, door_sides)
        raise Stop("door_not_read", name=name, reason=s.reason) from None
    if width < NARROWEST:
        raise Stop("door_narrow", name=name, width=tidy(width))
    if kind == "exterior_stair_or_ramp":
        raise Stop("exit_stair_or_ramp", name=name)
    a = (ax / size, ay / size)
    door = Door(item["id"], name, story.level, centre, a, (-a[1], a[0]), width, thickness, tuple(sides), kind,
                exit_id)
    if sides == [OUTSIDE, OUTSIDE]:
        raise Stop("door_side", name=name, side=OUTSIDE, what="on both sides")
    unread = None                                    # the first side in a room or space not read (its stop)
    for side in sides:
        if side == OUTSIDE:
            continue
        what = ("an enclosed space with no room drawn in it" if side in unknown_ids else
                "a room that isn't read" if side in story.rooms and story.rooms[side] is None else
                "a room on another story" if any(side in s.rooms for s in stories.values() if s is not story) else
                "not a room given" if side not in story.rooms else "")
        # a room's name, never its raw id (GOD-188); an enclosed space or a side that isn't a room keeps its id, even
        # where a room shares it (review round 2: never a room's name beside "no room drawn in it")
        said = room_words(side, story, stories) if what in ("a room that isn't read", "a room on another story") \
            else side
        if what and unread is None and what in UNREAD_SIDES:
            unread = Stop("door_side", name=name, side=said, what=what)
            continue
        if what:
            raise unread or Stop("door_side", name=name, side=said, what=what)
        try:
            door.face[side] = _face(door, story.rooms[side])
        except Stop:
            if unread is not None:                   # the first side's stop, as ever; never kept closed
                raise unread from None
            raise
    if unread is not None:                           # left out, as ever; its geometry kept, a closed recess on the
        if isinstance(item.get("id"), str) and item["id"].strip():   # sides read (`solid`)
            story.closed[item["id"]] = door
        raise unread
    if len(door.face) == 2 and len(set(door.face.values())) == 1:
        raise Stop("door_same_side", name=name)
    return door


def _face(door: Door, room: Room) -> int:
    """Which way across the wall the room lies: its face of the opening is on the room's outline (within 1/16 in)
    and a point 1 in beyond that face is in the room."""
    fits = []
    for s in (1, -1):
        door.face[room.id] = s
        face = door.jambs(room.id)
        mid = ((face[0][0] + face[1][0]) / 2, (face[0][1] + face[1][1]) / 2)
        probe = Point(mid[0] + door.normal[0] * s, mid[1] + door.normal[1] * s)
        if all(room.outline.boundary.distance(Point(p)) <= SAME for p in (*face, mid)) and room.outline.contains(probe):
            fits.append(s)
    del door.face[room.id]
    if len(fits) != 1:
        raise Stop("door_not_in_wall", name=door.name, room=room.name)
    return fits[0]


def _passage(n, item, reader, stories) -> None:
    rooms, line = item.get("rooms"), item.get("line")
    holder = None
    for story in stories.values():
        if isinstance(rooms, list) and any(isinstance(r, str) and r in story.rooms for r in rooms):
            holder = story
            break
    try:
        if not isinstance(rooms, list) or len(rooms) != 2:
            raise Stop("passage_rooms", got=counted(rooms, "room", "rooms"))
        if not all(isinstance(r, str) and r.strip() for r in rooms):
            raise Stop("passage_room_items", items=items(rooms))
        if rooms[0] == rooms[1]:
            raise Stop("passage_to_itself", room=rooms[0])
        points = reader.points(line, 2, "the passage's line", 2)
        if len(points) != 2 or math.dist(*points) <= SAME:
            raise InteriorStop("not_a_polyline", what="the passage's line (two points apart)")
        if holder is None or not all(r in holder.rooms for r in rooms):
            raise InteriorStop("missing", what="one of the passage's rooms on its story")
    except (InteriorStop, Stop) as s:                  # (Stop: the passage's rooms)
        for story in ([holder] if holder else stories.values()):
            story.stops.append(Stop("passage_not_read", n=n, reason=s.reason).reason)
        return
    if any(holder.rooms[r] is None for r in rooms):
        holder.passages_unread.append(tuple(rooms))  # a room not read: its story needs review already (and no
        return                                       # solid reading: what bounds the opening isn't known)
    seg = LineString(points)
    for r in rooms:
        if not holder.rooms[r].outline.buffer(SAME).covers(seg):
            holder.stops.append(Stop("passage_off", n=n, room=holder.rooms[r].name).reason)
            return
    holder.passages.append((rooms[0], rooms[1], seg))


def _not_read(description) -> dict:
    """{level id: why the host sends no outline for it, in its words} (`story_outlines_not_read: [{level, why}]`,
    GOD-266: Revit's add-in, for a building outline in separate pieces, a curved side...). An entry that isn't a level
    id and words is passed over: that level's outline is still not read, said in Gordium's own words."""
    got = description.get("story_outlines_not_read") if isinstance(description, dict) else None
    return {e["level"]: e["why"].strip() for e in (got if isinstance(got, list) else [])
            if isinstance(e, dict) and isinstance(e.get("level"), str) and isinstance(e.get("why"), str)
            and e["why"].strip()}


def _unread(story, why) -> None:
    story.outline_stop, story.outline_why = Stop("outline_not_read", reason=why).reason, why


def _outlines(outlines, reader, stories, whys=None) -> None:
    whys = whys or {}
    if outlines is None:
        for level, story in stories.items():
            if level in whys:
                _unread(story, whys[level])
                continue
            story.outline_stop = Stop("key_left_out", key="story outlines", words="the diagonal and the story's "
                                      "area aren't measured").reason
            story.outline_why = "the model doesn't give the stories' outlines"
        return
    given = {}
    for n, item in enumerate(outlines if isinstance(outlines, list) else [None], 1):
        level = item.get("level") if isinstance(item, dict) else None
        if not isinstance(level, str) or level not in stories:
            for story in stories.values():
                _unread(story, f"story outline #{n} isn't on one of the model's levels")
            return
        given.setdefault(level, []).append(item)
    for level, story in stories.items():
        items = given.get(level, [])
        if len(items) != 1:
            _unread(story, whys[level] if not items and level in whys else
                    "no outline is given for it" if not items else f"{len(items)} outlines are given for it")
            continue
        try:
            story.outer = reader.outline(items[0].get("outer"), "the story's outer outline")
            story.inner = reader.outline(items[0].get("inner"), "the story's inner outline")
        except InteriorStop as s:
            _unread(story, s.reason)


# --- zones (decision 1) --------------------------------------------------------------------------------------------

def _zones(story: Story) -> None:
    rooms = {k: r for k, r in story.rooms.items() if r is not None}
    ids = sorted(rooms)
    for i, a in enumerate(ids):
        for b in ids[i + 1:]:
            ra, rb = rooms[a], rooms[b]
            if not ra.outline.intersects(rb.outline):
                continue
            area = ra.outline.intersection(rb.outline).area
            if area > SAME * min(ra.outline.length, rb.outline.length):
                story.stops.append(Stop("rooms_overlap", a=ra.name, b=rb.name, area=tidy(area)).reason)
    # crossable rooms joined by passages: one zone each group (an end-only room is never merged)
    group = {k: k for k in rooms if rooms[k].crossable}

    def top(k):
        while group[k] != k:
            k = group[k]
        return k

    for a, b, _ in story.passages:
        if a in group and b in group:
            group[top(a)] = top(b)
    together = {}
    for k in sorted(group):
        together.setdefault(top(k), []).append(k)
    for members in together.values():
        try:
            zone = region(story, members, crossable=True)
        except Stop as s:
            story.stops.append(s.reason)
            continue
        story.zones.append(zone)
        for k in members:
            story.zone_of[k] = zone


def _served(story: Story) -> None:
    """Decision 1a, amended 2026-11-21 (Gordium's reading, open question 11): a closet, storeroom or toilet that
    isn't crossable, whose every opening is a door (none an exit) into one end-only room, is part of that room, the
    room it serves, when that room gives its `use` and `lockable: false`. A door into a room behind it (one whose
    every opening is a door into this room alone: a closet off it) is no way out of it, so a chain is found (a closet
    off a storeroom off a storeroom). A room with a passage keeps decision 1a's rule. Fills `served_by`, and
    `not_served` with why a room that opens only into one end-only room isn't taken so."""
    rooms = {k: r for k, r in story.rooms.items() if r is not None}
    passages = {k for a, b, _ in story.passages for k in (a, b)}
    doors_of = {k: [d for d in story.doors.values() if k in d.sides] for k in story.rooms}

    def beyond(rid) -> set:
        return {s for d in doors_of[rid] for s in d.sides if s != rid}

    def behind(rid) -> set:
        """The rooms whose every opening is a door into this room alone (none an exit, no passage)."""
        return {k for k in beyond(rid) - {OUTSIDE} if k in doors_of and k not in passages and doors_of[k]
                and not any(d.exit_kind for d in doors_of[k]) and beyond(k) == {rid}}

    for rid, room in sorted(rooms.items()):
        if room.crossable or room.use not in SERVING_USES or rid in passages:
            continue
        if not doors_of[rid] or any(d.exit_kind for d in doors_of[rid]):
            continue
        ways = beyond(rid) - behind(rid)
        if len(ways) != 1:
            continue
        host = rooms.get(next(iter(ways)))
        if host is None or host.crossable:
            continue
        if host.use is None or host.lockable is not False:
            story.not_served[rid] = (f"opens only into {host.name}, which "
                                     + ("doesn't give its use" if host.use is None else
                                        "can be locked" if host.lockable else
                                        "doesn't say whether it can be locked")
                                     + ", so a route never passes through it (IBC 1014.2 item 2, NFPA 7.5.2.1)")
            continue
        story.served_by[rid] = host.id


class Kept:
    """Points kept, found again by a grid of 1-in cells: `near(c, every)` is whether any is within SAME of c, by the
    same math.dist test as reading every one (a point within SAME is within the 3 by 3 cells round c's own; Europa's
    dining room has 8,594 obstruction corners, so reading every ring kept for each was 42 million tests). A point that
    isn't finite is tested against every one (`every`, the list kept), as ever."""
    CELL = 1.0

    def __init__(self, points=()):
        self.cells = {}
        for q in points:
            self.add(q)

    def _cell(self, p):
        return math.floor(p[0] / self.CELL), math.floor(p[1] / self.CELL)

    def add(self, p) -> None:
        if math.isfinite(p[0]) and math.isfinite(p[1]):
            self.cells.setdefault(self._cell(p), []).append(p)
        else:
            self.cells.setdefault(None, []).append(p)

    def near(self, c, every) -> bool:
        if not (math.isfinite(c[0]) and math.isfinite(c[1])) or None in self.cells:
            return not all(math.dist(c, q) > SAME for q in every)
        ix, iy = self._cell(c)
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for q in self.cells.get((ix + dx, iy + dy), ()):
                    if not math.dist(c, q) > SAME:
                        return True
        return False


def _under_plan(rooms) -> list:
    """The corners under the zone's pieces drawn in plan alone (each corner and crossing of its rooms' outlines, holes
    and obstructions there, every room's together: a corner of the next room on this room's wall): rings, as if each
    piece were floor (a rug over a column's corner), so a route with the pieces solid keeps clear of every corner it
    would have with any of them floor (round 4 of the plan-symbol PR: remote.py bounds the most remote point inside
    them on that)."""
    pieces = [p for r in rooms for _, p in r.plan_pieces]
    if not pieces:
        return []
    under = unary_union(pieces).buffer(SAME)
    lines = unary_union([r.outline.boundary for r in rooms] + [h.boundary for r in rooms for h in r.holes]
                        + [o.boundary for r in rooms for o in r.obstructions])
    return [tuple(c[:2]) for g in getattr(lines, "geoms", [lines]) for c in g.coords if under.covers(Point(c[:2]))]


def with_floor(story: Story, rid, pieces) -> Story:
    """The story with these pieces of the room drawn in plan alone taken as floor (taken out of its obstructions), its
    zones made again: remote.py bounds the most remote point on them so (round 4 of the plan-symbol PR)."""
    room = story.rooms[rid]
    gone = {id(p) for p in pieces}
    rooms = dict(story.rooms)
    rooms[rid] = replace(room, obstructions=[o for o in room.obstructions if id(o) not in gone],
                         plan_pieces=[(n, p) for n, p in room.plan_pieces if id(p) not in gone])
    world = replace(story, rooms=rooms, zones=[], zone_of={}, stops=[])
    _zones(world)
    return world


def region(story: Story, room_ids, crossable: bool = False, joined=()) -> Zone:
    """The free floor of these rooms (joined by the passages between them), with its corners and rings. `joined`:
    extra passages to take (an end-only room's, for a start in it)."""
    ids = set(room_ids)
    rooms = [story.rooms[k] for k in sorted(ids)]
    lines = [seg for a, b, seg in story.passages if a in ids and b in ids] + list(joined)
    doors = []
    pieces = [r.outline for r in rooms] + [seg.buffer(SAME, cap_style="flat") for seg in lines]
    for door in story.doors.values():
        mine = [k for k in door.face if k in ids]
        if len(mine) == 2:
            raise Stop("door_within_zone", name=door.name)
        if mine:
            doors.append(door.id)
            pieces.append(door.half(mine[0]))
    whole = unary_union(pieces)
    if whole.geom_type != "Polygon":
        raise Stop("zone_in_pieces", rooms=", ".join(r.name for r in rooms), count=len(getattr(whole, "geoms", [])))
    cut = [h for r in rooms for h in r.holes] + [o for r in rooms for o in r.obstructions]
    floor = whole.difference(unary_union(cut)) if cut else whole
    polys = [orient(p, 1.0) for p in getattr(floor, "geoms", [floor]) if p.geom_type == "Polygon" and p.area > 0]
    corners = [v for p in polys for v in _reflex(p)]
    rings, kept = [], Kept()
    for c in [j for d in doors for k in story.doors[d].face if k in ids for j in story.doors[d].jambs(k)] + corners \
            + [v for r in rooms for o in r.obstructions for v in o.exterior.coords[:-1]] + _under_plan(rooms):
        if not kept.near(c, rings):
            rings.append(tuple(c))
            kept.add(tuple(c))
    for d in doors:                                  # decision 2: no route is defined through it
        if any(math.dist(story.doors[d].centre, c) < CLEARANCE - 1e-6 for c in rings):
            raise Stop("door_centre_in_ring", name=story.doors[d].name)
    return Zone(tuple(sorted(ids)), crossable, floor, corners, rings, doors, lines)


def _reflex(poly: Polygon) -> list[tuple]:
    """The corners of a polygon (exterior counter-clockwise, holes clockwise) that stick into it: a right turn."""
    out = []
    for ring in [poly.exterior, *poly.interiors]:
        pts = list(ring.coords)[:-1]
        for i, v in enumerate(pts):
            a, b = pts[i - 1], pts[(i + 1) % len(pts)]
            e1, e2 = (v[0] - a[0], v[1] - a[1]), (b[0] - v[0], b[1] - v[1])
            cross = e1[0] * e2[1] - e1[1] * e2[0]
            if cross < -1e-9 * math.hypot(*e1) * math.hypot(*e2):
                out.append(tuple(v))
    return out
