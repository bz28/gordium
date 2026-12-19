# A room's use read from its Function, held until confirmed (2026-12-02)

**Purpose:** why Gordium reads a room's use from its Gordium: Function where Gordium: Use isn't marked, and why nothing passes on that reading until Gordium: Use is marked (one click in Revit takes the reading).\
**For:** architects marking a model for egress (the demo's Europa); engineers changing how a room's use reaches the escape routes, the story's areas or the pane.\
**Kept current by:** whoever changes `model_measurement/routes/room_use.py`, the readers of a room's use in `model_measurement/routes/`, or the Gordium: Use card's confirm (`apps/revit_addin`: `UseReadings.cs`).

## What was wrong

Europa's walkthrough (round 3) marked 14 rooms with Gordium: Function (Table 1004.5's row, for the occupant load) but not Gordium: Use (the escape routes' corridor, kitchen, storage... word). Every one of those rooms said "has no use given": 126 rows, and no route passed through them. The architect had already said what each room is, once.

## The decision

Gordium reads the use from the Function only where the Function settles it, and always the cautious way:

- Commercial kitchen reads Kitchen; Accessory storage or mechanical equipment room, and Storage, stock or shipping area, read Accessory storage: rooms no exit route passes through (BCNYS 1016.2 item 6, p.341: "Egress shall not pass through kitchens, storage rooms, closets or spaces used for similar purposes"). A mechanical room (a furnace room) is marked Workroom: no word of Gordium: Use names one, and Workroom, like Other without Pass through Yes, is never said to disagree with that row.
- Day care reads Day care: a room of its own use (the day care area, who receives care), never crossed on the reading.
- Any other occupied function reads Other.
- Never read: a function that may be a way through or a storeroom of its own (airport concourse, mall, library stack area, warehouse, parking garage, aircraft hangar, agricultural building, airport baggage handling), the outdoor words, Vestibule, and any room with Pass through Yes (read Other, it could be crossed as a plain room, escaping a corridor's rules).
- A reading never makes a room crossable: the room stays end-only, as with no use.
- Every figure a reading could make kinder than the room's real use waits on the mark, its reason naming the reading. A Function never rules out a corridor or a lobby (Table 1004.5's gross factors take in an area's halls, closets, toilets, storerooms and kitchens), so whether the room may be a corridor, a door's side to a corridor and the story's dwelling units stay at needs review. The story's storage and day care areas count the reading, and every row reading them shows it and never passes on it (a pass waits on the reading; a fail stands, the reading beside it). A room read from Accessory storage or mechanical equipment room never counts in the storage area on the reading (it may be a furnace room): that area waits on its mark.
- A stated Use always wins. Where it really contradicts the Function (Other, Corridor or Lobby beside a kitchen's or a storeroom's function; a day care mismatch) it is said as a person's check; an end-only use beside a gross-area function agrees.
- In Revit "Confirm the readings" is offered on the page of each result waiting on the Gordium: Use card (2026-12-17: it was on the card itself, in a list the calm pane never shows; moved as ST-16 moved "Is this a stair?"): the list first (each room, the use read, the Function it came from), the rooms a route may cross once confirmed (Other, Day care) shown apart under what confirming says ("not a corridor or lobby"), each room ticked; the ticked ones are written into Gordium: Use as stated marks in one transaction, and the project is checked again. Only the rooms listed are ever written.

## How we know

- No reading ever makes a room crossable, over every Function x Pass through x Can be locked (`test_routes_room_use.py`).
- Over the whole Building Code check of the four-unit apartment taken as apartments, a restaurant, an office and a day care, a reading never moves a row toward a pass compared with no use, and never passes where the reading stated wouldn't (`test_room_use_readings.py`).
- Europa's round-3 request, as Revit sent it, is a golden (`goldens.REVIT_REQUESTS`): its 14 rooms are read and sent for the confirm, and "has no use given" is left only on the 4 rooms that state neither mark.
- The confirm writes exactly the readings shown and ticked (`UseReadingsTests.cs`, and the Python pin on `room_use.listed`).

## Open

- One choice in Mark for egress for a room's Gordium: Use and Gordium: Function together, so a room is never marked one without the other (to do).
