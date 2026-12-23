"""A room's use read from its function, where the architect marked Gordium: Function (`rooms[].function`, BCNYS
Table 1004.5's row) but not Gordium: Use (`rooms[].use`): Gordium's reading, never the architect's statement.

    read_use(item)   -> the use Gordium reads from the room's function, or None
    reading(item)    -> that reading in the marks' own words, with what settles it, for every reason waiting on it
    readings(items)  -> several rooms' readings, for the rows of a figure standing on them (the parts' `confirm`)
    differ(item)     -> where a stated use and the function disagree, why (said as a person's check), else None

Only where the function settles it (READ_AS), and always the cautious way:
- A kitchen's or a storeroom's function reads the use that is end-only (BCNYS 1016.2 item 6, p.341: "Egress shall
  not pass through kitchens, storage rooms, closets or spaces used for similar purposes"; IBC 2009 1014.2 item 4):
  Commercial kitchen as Kitchen; Accessory storage or mechanical equipment room and Storage, stock or shipping area
  as Accessory storage (item 6's Group M stockroom exception is never taken on a reading: only a stated use with
  Pass through Yes crosses a stockroom, and intervening.py still asks of it). A mechanical room is marked Workroom
  (MECHANICAL_USE): no word of Gordium: Use names one.
- Day care reads Day care: a room of its own use (the day care area, who receives care), never one a route crosses on
  the reading (Day care is crossed only with Pass through Yes stated, and such a room is never read).
- Any other occupied function (an assembly, business, mercantile, residential, classroom room ...) reads Other. That
  never makes a room crossable: Other is crossed only with Pass through Yes and Can be locked No stated, and a room
  with Pass through Yes is never read (below).
- Never read: a function that may be a way through or a storeroom of its own (an airport concourse, a mall, a library
  stack area, a warehouse, a parking garage, an aircraft hangar, an agricultural building, airport baggage handling:
  NEVER_READ), the outdoor words and Vestibule (read by outdoor.py and floor.py), and a room with Pass through Yes and
  no use (read Other it could be crossed as a plain room, escaping a corridor's rules). Corridor, Lobby, Closet,
  Toilet and Workroom are never read: no function names them.
- A stated use always wins; one the function really contradicts (Other beside Commercial kitchen) is said as a
  person's check (`differ`), never settled in silence.

Where a reading settles a figure, every row reading that figure shows it and never passes on it (the parts'
`confirm`: rule_format.parts); where a figure could come out kinder on the reading than on some use the room may
really have (a corridor or a lobby: a function never rules them out, a gross factor taking in the halls), the figure
stays not measured, its reason naming the reading and asking for the mark. Which figure is which:
docs/interior/interior_description_format.md (rooms[].use).
"""

# Gordium: Use's words on a Room (apps/revit_addin: Marks.cs RoomUses; a test reads them from there)
USE_WORDS = {"corridor": "Corridor", "lobby": "Lobby", "day_care": "Day care", "accessory_storage": "Accessory storage",
             "kitchen": "Kitchen", "toilet": "Toilet", "closet": "Closet", "workroom": "Workroom", "other": "Other"}
OTHER = "other"
# Table 1004.5's one row for storerooms and mechanical rooms alike: read Accessory storage (end-only, as both are), but
# never counted in the story's storage area on the reading (a mechanical room is no storage): routes/__init__.py
MECHANICAL = "accessory_storage_mechanical"
# the Gordium: Use word that marks a room of that row as a mechanical room (a furnace or boiler room): end-only, never
# in the storage area, and never said to disagree with the row (no word of Gordium: Use names a mechanical room)
MECHANICAL_USE = "workroom"
# what a room of that row's use is, said where a stated use disagrees with it (`differ`)
MECHANICAL_READ = "Accessory storage (a storeroom) or Workroom (a mechanical room)"
# Table 1004.5's rows a use is read from (rooms[].function's ids), each with the use it reads
READ_AS = {
    "commercial_kitchen": "kitchen",
    "accessory_storage_mechanical": "accessory_storage", "storage_stock_shipping": "accessory_storage",
    "day_care": "day_care",
    **{f: OTHER for f in (
        "airport_baggage_claim", "airport_waiting", "gaming_floor", "exhibit_gallery_museum", "assembly_fixed_seats",
        "assembly_concentrated", "assembly_standing", "assembly_unconcentrated", "bowling_center", "business",
        "concentrated_business", "courtroom", "dormitory", "classroom", "vocational_shop", "exercise_room",
        "h5_fabrication", "industrial", "information_technology", "inpatient_treatment", "outpatient",
        "institutional_sleeping", "library_reading_room", "locker_room", "mercantile", "residential", "rink_pool",
        "pool_deck", "stage_platform")}}
# the functions no use is read from (a test ties READ_AS and these to every word Gordium: Function takes)
NEVER_READ = frozenset({"agricultural", "aircraft_hangar", "airport_baggage_handling", "airport_concourse",
                        "library_stack", "mall", "parking_garage", "warehouse",
                        "porch", "balcony", "deck", "terrace", "vestibule"})
# Gordium: Function's words for the functions a use is read from (Marks.cs RoomFunctions; a test reads them there)
FUNCTION_WORDS = {
    "accessory_storage_mechanical": "Accessory storage or mechanical equipment room",
    "airport_baggage_claim": "Airport baggage claim", "airport_waiting": "Airport waiting area",
    "gaming_floor": "Gaming floor", "exhibit_gallery_museum": "Exhibit gallery or museum",
    "assembly_fixed_seats": "Assembly with fixed seats",
    "assembly_concentrated": "Assembly concentrated (chairs only, not fixed)",
    "assembly_standing": "Assembly standing space",
    "assembly_unconcentrated": "Assembly unconcentrated (tables and chairs)", "bowling_center": "Bowling center",
    "business": "Business area", "concentrated_business": "Concentrated business use area",
    "courtroom": "Courtroom (other than fixed seating)", "day_care": "Day care", "dormitory": "Dormitory",
    "classroom": "Classroom", "vocational_shop": "Shop or vocational room", "exercise_room": "Exercise room",
    "h5_fabrication": "Group H-5 fabrication or manufacturing area", "industrial": "Industrial area",
    "information_technology": "Information technology equipment facility",
    "inpatient_treatment": "Inpatient treatment area", "outpatient": "Outpatient area",
    "institutional_sleeping": "Institutional sleeping area", "commercial_kitchen": "Commercial kitchen",
    "library_reading_room": "Library reading room", "locker_room": "Locker room", "mercantile": "Mercantile",
    "storage_stock_shipping": "Storage, stock or shipping area", "residential": "Residential",
    "rink_pool": "Rink or pool", "pool_deck": "Rink or pool deck", "stage_platform": "Stage or platform"}
# Gordium: Function's words for the functions no use is read from (Marks.cs RoomFunctions; the same test reads them)
NEVER_READ_WORDS = {
    "agricultural": "Agricultural building", "aircraft_hangar": "Aircraft hangar",
    "airport_baggage_handling": "Airport baggage handling", "airport_concourse": "Airport concourse",
    "library_stack": "Library stack area", "mall": "Mall building (covered or open)",
    "parking_garage": "Parking garage", "warehouse": "Warehouse", "porch": "Porch", "balcony": "Balcony",
    "deck": "Deck", "terrace": "Terrace", "vestibule": "Vestibule"}


def function_words(fn) -> str:
    """A room's Gordium: Function as a reason says it: the mark's own words for every word it takes (#596's review
    round 5: never a lower-case id), a word it doesn't take as given, quoted, and a value that isn't text as it is."""
    if not isinstance(fn, str):
        return repr(fn)
    return FUNCTION_WORDS.get(fn) or NEVER_READ_WORDS.get(fn) or f'"{fn}"'
# what `differ` says: only a stated use the function really contradicts. A kitchen's or a storeroom's function beside
# a use a route may cross (Other, Corridor, Lobby) or a day care (BCNYS 1016.2 item 6 bars egress through the room the
# function names), and a day care's function beside any other use, or a Day care use beside any other function (who
# receives care, and the day care area). Never an end-only use (Kitchen, Accessory storage, Closet, Toilet, Workroom)
# beside an occupied function, nor a closet or a workroom beside a storeroom's function: Table 1004.5's gross factors
# take in the closets, toilets, storerooms and kitchens of the area they are stated for (the cold review, 2026-12-02:
# a closet marked Accessory storage or mechanical equipment room was said to disagree). Other beside Accessory storage
# or mechanical equipment room agrees too (a mechanical room: no Gordium: Use word names one, MECHANICAL_USE), unless
# Pass through Yes is stated: then its own words say so (a route could cross what may be a storeroom)
CROSSED = ("other", "corridor", "lobby", "day_care")
# what every reason waiting on a reading asks, in the marks' words (panel_data reads MARK_USE in a reason as the room
# mark's card: Gordium: Use on the rooms it names)
MARK_USE = "mark Gordium: Use"
READING = "Use: {use}, from its Function: {function} (Gordium's reading: confirm it, or " + MARK_USE + ")"
READINGS = ("the room uses read from their Functions ({rooms}; Gordium's reading: confirm each, or " + MARK_USE + ")")


def function_of(item) -> str | None:
    """The room's function as every reader compares it (floor.function_of: trimmed, lower case), or None where it
    isn't text (a number or a list settles no use: no reading, so the room waits on its own Gordium: Use)."""
    from model_measurement.routes.floor import function_of as read
    fn = read(item)
    return fn if isinstance(fn, str) else None


def read_use(item) -> str | None:
    """The use Gordium reads from the room's function (READ_AS), or None: a use stated, Pass through Yes stated, or a
    function that settles none."""
    if not isinstance(item, dict) or item.get("use") is not None or item.get("pass_through") is True:
        return None
    return READ_AS.get(function_of(item))


def reading(item) -> str:
    """One room's reading in the marks' words, with what settles it: "Use: Kitchen, from its Function: Commercial
    kitchen (Gordium's reading: confirm it, or mark Gordium: Use)"."""
    return READING.format(use=USE_WORDS[read_use(item)], function=FUNCTION_WORDS[function_of(item)])


def readings(items) -> str:
    """Several rooms' readings, each by its room's name, for the rows of a figure standing on them all (the parts'
    `confirm`)."""
    from model_measurement.interior.read import name_of
    rooms = "; ".join(f"{name_of(i)}, Use: {USE_WORDS[read_use(i)]}, from its Function: "
                      f"{FUNCTION_WORDS[function_of(i)]}" for i in items)
    return READINGS.format(rooms=rooms)


def differ(item, name=None) -> str | None:
    """Why the room's stated use and its function disagree, or None where they don't (or either isn't given)."""
    if not isinstance(item, dict):
        return None
    use, fn = item.get("use"), function_of(item)
    if not isinstance(use, str) or use not in USE_WORDS or fn not in READ_AS:
        return None
    own = READ_AS[fn]
    apart = (use in CROSSED if own in ("kitchen", "accessory_storage")
             else use != own if own == "day_care" else use == "day_care")
    from model_measurement.interior.read import name_of
    from model_measurement.routes.stops import Stop
    if fn == MECHANICAL and use == OTHER:
        # a mechanical room (a furnace room) is no storage and no way through: no Gordium: Use word names it, so Other
        # (or Workroom, MECHANICAL_USE) agrees, a room no route crosses unless Pass through Yes is stated (the cold
        # review's round 2, finding 1: Europa's Furnace (30) marked Other was said to disagree forever); with it, the
        # reason is the crossing, said as such (round 3, finding 2)
        return (Stop("pass_through_function_differ", name=name or name_of(item), function=FUNCTION_WORDS[fn]).reason
                if item.get("pass_through") is True else None)
    if not apart:
        return None
    return Stop("use_function_differ", name=name or name_of(item), use=USE_WORDS[use],
                function=FUNCTION_WORDS[fn], read=MECHANICAL_READ if fn == MECHANICAL else USE_WORDS[own]).reason


def listed(description) -> list:
    """Every room of the description whose use Gordium reads from its function, each as a host's one confirm shows it
    and writes it (Revit: "Confirm the readings" on the page of each result waiting on the Gordium: Use card, writing
    each use word into the room's Gordium: Use as if the architect had set it): {"id", "name", "use" (Gordium: Use's
    word), "function" (Gordium: Function's)}, in the description's order, each room once. A room left out of it (a use stated, Pass through Yes, a
    function no use is read from, a room with no text id) is never confirmed: nothing else is written."""
    from model_measurement.interior.read import name_of
    rooms = description.get("rooms") if isinstance(description, dict) else None
    out, seen = [], set()
    for r in rooms if isinstance(rooms, list) else []:
        use = read_use(r)
        rid = r.get("id") if isinstance(r, dict) else None
        if use is None or not isinstance(rid, str) or not rid.strip() or rid in seen:
            continue
        seen.add(rid)
        out.append({"id": rid, "name": name_of(r), "use": USE_WORDS[use],
                    "function": FUNCTION_WORDS[function_of(r)]})
    return out
