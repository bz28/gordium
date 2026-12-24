"""The rooms a space's path of egress travel passes through before reaching an exit (2025 Building Code of New York
State 1016.2, egress through intervening spaces: the needs-review audit's class 2, docs/audits/2026-11-29_needs_review_audit.md),
from the story's measured routes (decision 2 of docs/decisions/2026-11-20_route_measurement.md):

    passed(story, rid, access, uses, items) -> ({measure: count}, {measure: why not})

the five counts parts.yaml gives a `space` (`space_egress_through_locked_room`, `..._other_room`,
`..._electrically_locked_lobby`, `..._kitchen_storage`, `space_egress_sleeping_through_sleeping_or_toilet`).

The law (BCNYS 1016.2, p.340-341): "2. ... egress from a room or space is allowed to pass through adjoining or
intervening rooms or areas provided that such adjoining rooms or areas and the area served are accessory to one or the
other and provide a discernible path of egress travel to an exit"; "4. An exit access shall not pass through a room that
can be locked to prevent egress" (an electrically locked elevator lobby door excepted, 1010.2.14); "5. Means of egress
from dwelling units or sleeping areas shall not lead through other sleeping areas, toilet rooms or bathrooms"; "6. Egress
shall not pass through kitchens, storage rooms, closets or spaces used for similar purposes".

A space that may be a whole dwelling or sleeping unit drawn as one room (any function but one dwelling_units.py lists
as no dwelling's, NOT_DWELLING: a residential, dormitory or institutional sleeping one, none, one misspelt or not a
word; a room marked sleeping and stating such a function too: a hotel or dormitory room is a whole sleeping unit,
its bathroom not drawn) measures nothing: its
bedrooms, bathrooms and closets aren't drawn, and item 5 is about what a unit's sleeping areas' egress passes. Not so
a room the architect's unit marks (Gordium: Unit) put in a unit with other rooms of the same name, on a story read
whole (no enclosed space without a room, nothing left out: dwelling_units.drawn_apart, GOD-93): its unit is drawn as
several rooms, so it is measured as any other room (its doors into the unit's other rooms then measure as they are:
a door into a room no route crosses still measures nothing). A space
that is itself an exit (an exit stair's enclosure, an exit passageway) passes through nothing on its way to an exit:
it is one (1016.2 governs the exit access).

How: a route only ever crosses a room the architect states may be crossed (decision 1a: a corridor, or a room stated
`pass_through: true`, either stated `lockable: false`): every other room (one that can be locked, a kitchen, a storage
room, a closet, a toilet, a sleeping room, a room whose crossing isn't stated) is end-only, a route may start in it and
never cross it. So the rooms a space's routes can pass through are those of the crossable zones its exit access doors
and passages open into, and of every crossable zone reached from them through a door that isn't an exit's (an exit is
an end, never passed through): all of them, never only the shortest route's, so a count is never less than any route
the space may take. Of those rooms, every one not marked `corridor` is an intervening room (item 2: `other_room`, a
person's judgment whether they are accessory); a `lobby` among them may be an elevator lobby whose door is
electrically locked (item 4, parts.yaml's own words: an enclosed elevator lobby is counted with the rooms that can be
locked), so neither of those two counts is measured; none can be locked, a kitchen or storage room, a sleeping room or a
toilet (each is end-only), so those counts are 0. A lobby is known by its stated use: an enclosed elevator lobby the architect marks a
corridor, not lockable, is taken as the corridor it is said to be (the architect's statement). A crossed room's
function, and the space's own, are read as the floor reads them (floor.function_of: trimmed, lower case, so
"Residential" is residential); a crossed room stating one that is none of the list's words even so ("kitchenette",
"commercial kitchen", a number) may be a kitchen or a bedroom: items 5 and 6 aren't measured, never 0.

Measured only where the space's way out is all the routes show (and no exit is reached only through a room no route crosses, from a
room on the way: a store room at a corridor's end with the story's second exit beyond it): every door of the space is an exit's, its exit
access door (a route from it reaches an exit), a door to the outside (no room), or a door into a closet, storeroom or
toilet it serves (decision 1a's `served_by`: that room's egress runs through this one, not the other way); every
passage of it opens into a crossable zone through which a route reaches an exit. A door to the outside not marked an
exit is passed over: what lies beyond it is no room of the building. A door into any other room (a lockable office off a suite, a kitchen, a
bedroom) is a way the space's egress may also run, through a room no route crosses: nothing is measured, never 0. Nor
for a space whose exits aren't worked out, one taken as part of the room it serves (its egress runs through that room,
on Gordium's reading), or one with no exit access at all.
"""

from model_measurement.routes.dwelling_units import NOT_DWELLING
from model_measurement.routes.floor import function_of
from model_measurement.routes.stops import Stop

OUTSIDE = "outside"
LOCKED = "space_egress_through_locked_room"
OTHER = "space_egress_through_other_room"
LOBBY = "space_egress_through_electrically_locked_lobby"
KITCHEN = "space_egress_through_kitchen_storage"
SLEEPING = "space_egress_sleeping_through_sleeping_or_toilet"
MEASURES = (LOCKED, OTHER, LOBBY, KITCHEN, SLEEPING)
ENTERED = ("exit_enclosure", "exit_passageway")         # exits entered as rooms (routes._is_exit's)
OUT = ("exterior_at_discharge", "exterior_stair_or_ramp")  # exits that lead outside
# Table 1004.5's functions a crossed room may state that item 6 (kitchens, storage) or item 5 (sleeping areas) bars,
# whatever its use says (a room marked corridor that states a kitchen's function: which is right isn't known)
KITCHEN_FUNCTIONS = ("commercial_kitchen", "storage_stock_shipping", "accessory_storage_mechanical", "warehouse",
                     "library_stack")
SLEEPING_FUNCTIONS = ("residential", "dormitory", "institutional_sleeping")
# every function a crossed room may state that the two lists above are read against (Table 1004.5's rows and the
# vestibule): a crossed room stating any other (a word typed outside the list, "kitchenette", "commercial kitchen", a
# number) may be a kitchen or a bedroom, so items 5 and 6 aren't measured, never 0 (floor.function_of reads every one;
# blank text is no mark, as the add-in leaves one out: the room's use says, as for a room stating none)
KNOWN_FUNCTIONS = NOT_DWELLING | frozenset(SLEEPING_FUNCTIONS)


def _exit_beyond(story, crossed, seen, own, rid=None):
    """The name of a room no route crosses that a crossed zone opens into (a door or an opening) and through which an
    exit is reached (it, or a room beyond it, holds an exit's door), else None: such an exit is reached only through a
    room 1016.2 may bar (a store room, a kitchen, a room that can be locked), and the story's exit count holds it all
    the same."""
    zones = list(seen) + ([own] if own is not None else [])
    walked = {r for z in zones for r in z.rooms} | {rid}
    edges = {}
    for d in story.doors.values():
        if not d.exit_kind and len(d.sides) == 2:
            a, b = d.sides
            edges.setdefault(a, set()).add(b)
            edges.setdefault(b, set()).add(a)
    for a, b, _ in story.passages:
        edges.setdefault(a, set()).add(b)
        edges.setdefault(b, set()).add(a)
    has_exit = {s for d in story.doors.values() if d.exit_kind for s in d.sides}
    for r in crossed:
        for first in edges.get(r, ()):
            if first in walked or first == OUTSIDE or story.zone_of.get(first) is not None:
                continue
            todo, met = [first], {first}
            while todo:
                x = todo.pop()
                if x in has_exit:
                    room = story.rooms.get(first)
                    return room.name if room is not None else first
                for y in edges.get(x, ()):
                    if y not in met and y not in walked and y != OUTSIDE:
                        met.add(y)
                        todo.append(y)
    return None


def _placed(d) -> bool:
    """Whether an exit door is where its kind says: one entering a room joins that room, one leading out has the
    outside on a side (a horizontal exit joins two rooms). An exit door not so placed is no end the routes can trust."""
    if d.exit_kind in ENTERED:
        return d.exit_id in d.sides
    if d.exit_kind in OUT:
        return OUTSIDE in d.sides
    return True


def passed(story, rid, access, uses, items=None, drawn_apart=frozenset()) -> tuple:
    """({measure: count}, {measure: why not}) for the space of room `rid` on `story` (routes.floor's Story, its zones
    read), `access` its exit access (routes._exit_access's: {door id or "passage #n": travel} or a Stop), `uses`
    {room id: its use as given}, `items` {room id: the description's room}, `drawn_apart` the rooms that are each one
    room of a dwelling unit drawn as several (dwelling_units.drawn_apart: the architect's unit marks on a story read
    whole), which are no unit drawn as one room. See the module's words."""
    def none(why):
        return {}, {m: why for m in MEASURES}

    room = story.rooms.get(rid)
    name = room.name if room is not None else rid
    if room is None or isinstance(access, Stop):
        return none(access.reason if isinstance(access, Stop) else Stop("passed_unread", name=name).reason)
    if not access:
        return none(Stop("passed_no_exit_access", name=name).reason)
    if rid in story.served_by:                          # its egress runs through the room it serves (decision 1a)
        return none(Stop("passed_served_through", name=name, room=story.rooms[story.served_by[rid]].name).reason)
    entered = [d for d in story.doors.values() if rid in d.sides and d.exit_kind in ENTERED]
    is_exit = any(d.exit_id == rid for d in entered)
    odd = next((d for d in story.doors.values() if rid in d.sides and d.exit_kind and not _placed(d)), None)
    if not is_exit and odd is not None:                  # an exit door the routes can't place
        return none(Stop("passed_exit_unclear", name=name, door=odd.name).reason)
    item = (items or {}).get(rid) or {}
    fn = function_of(item)
    if not is_exit and not (isinstance(fn, str) and fn in NOT_DWELLING) and rid not in drawn_apart:
        # a dwelling or sleeping unit drawn as one room (or a room that may be one): its bedrooms, bathrooms and
        # closets, which its sleeping areas' egress may pass through (items 4 to 6), aren't drawn
        return none(Stop("passed_unit_inside", name=name).reason)
    own = story.zone_of.get(rid)
    start = []
    for d in story.doors.values():
        if rid not in d.sides:
            continue
        other = next((s for s in d.sides if s != rid), rid)
        if d.exit_kind or other == OUTSIDE:
            continue                                     # an exit (an end), or no room beyond it
        if story.served_by.get(other) == rid:
            continue                                     # its own closet, storeroom or toilet: egress comes this way
        zone = story.zone_of.get(other)
        if d.id not in access or zone is None or not zone.crossable or zone is own:
            beyond = story.rooms.get(other)
            return none(Stop("passed_door_elsewhere", name=name, door=d.name,
                             room=beyond.name if beyond is not None else other).reason)
        start.append(zone)
    for n, (a, b, _) in enumerate(story.passages):
        if rid not in (a, b):
            continue
        zone = story.zone_of.get(b if a == rid else a)
        if zone is None or not zone.crossable or (zone is not own and f"passage #{n + 1}" not in access):
            # into a room no route crosses, or one through which no route reaches an exit (as a door's, above)
            return none(Stop("passed_passage_elsewhere", name=name).reason)
        if zone is not own:
            start.append(zone)
    seen, todo = [], list(start)
    while todo:                                          # every crossable zone a route from the space can reach
        zone = todo.pop()
        if any(z is zone for z in seen):
            continue
        seen.append(zone)
        for did in zone.doors:
            d = story.doors.get(did)
            if d is not None and d.exit_kind and not _placed(d):
                return none(Stop("passed_exit_unclear", name=name, door=d.name).reason)   # an end it can't trust
            if d is None or d.exit_kind:
                continue                                 # an exit: an end, never passed through
            for s in d.sides:
                z = story.zone_of.get(s)
                if z is not None and z.crossable and z is not own and not any(z is x for x in seen):
                    todo.append(z)
    crossed = sorted({r for z in seen for r in z.rooms if r != rid})
    behind = _exit_beyond(story, crossed, seen, own, rid)
    if behind is not None:                               # an exit reached only through a room no route crosses
        return none(Stop("passed_exit_behind", name=name, room=behind).reason)
    others = [r for r in crossed if uses.get(r) != "corridor"]
    got = {OTHER: len(others), KITCHEN: 0, SLEEPING: 0}
    why = {}
    fns = {r: function_of((items or {}).get(r)) for r in crossed}     # trimmed, lower case: as the floor reads it
    unread = [f"{story.rooms[r].name} ({f!r})" for r, f in sorted(fns.items()) if story.rooms.get(r) is not None
              and f not in (None, "") and not (isinstance(f, str) and f in KNOWN_FUNCTIONS)]   # (blank: no mark)
    for measure, listed in ((KITCHEN, KITCHEN_FUNCTIONS), (SLEEPING, SLEEPING_FUNCTIONS)):
        named = [story.rooms[r].name for r, f in fns.items()
                 if isinstance(f, str) and f in listed and story.rooms.get(r) is not None]
        if named:                                        # a crossed room stating a kitchen's or a bedroom's function
            got.pop(measure)
            why[measure] = Stop("passed_function_on_the_way", name=name, rooms=", ".join(named)).reason
        elif unread:                                     # one stating a function none of the list's: may be either
            got.pop(measure)
            why[measure] = Stop("passed_function_unknown", name=name, rooms=", ".join(unread)).reason
    lobbies = [story.rooms[r].name for r in crossed if uses.get(r) == "lobby" and story.rooms.get(r) is not None]
    if lobbies:                                          # an elevator lobby's door may be electrically locked
        why[LOCKED] = why[LOBBY] = Stop("passed_lobby", name=name, lobbies=", ".join(lobbies)).reason
    else:
        got[LOCKED] = got[LOBBY] = 0
    return got, why
