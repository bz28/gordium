# "Place Rooms for me": Rooms placed where the model has none, from a list first (2026-12-02)

**Purpose:** what the "Place Rooms for me" button does on the enclosed-areas card and the "no room is read" cards, and why each of its choices keeps Gordium from ever passing a rule it shouldn't.\
**For:** architects whose models have spaces with no Revit Room (the permit models: 422 Auburn, Europa); engineers changing the button, the list, or how enclosed areas reach the pane.\
**Kept current by:** whoever changes `apps/revit_addin` (`PlaceRooms.cs`, `RevitPlaceRooms.cs`, `PlaceRoomsView.cs`), `model_measurement/interior/enclosed.py` (`to_place`) or `design_checker/ui_data.py` (`place_rooms_cards`).

## What was wrong

Real models often have spaces with no Revit Room. Gordium reads rooms from Rooms, so it can't measure those spaces:

- **Europa** (365 Connecticut, the demo model) has 7 enclosed areas with no Room on its 1st floor, 6 on the banquet floor and 8 on the 2nd floor, plus about 90 more on datum levels (top plates, parapets, "t.o. masonry"). They make one card, "Enclosed areas with no Room drawn in them", holding 256 results at review (the enclosed-areas PR, #406).
- **422 Auburn** (the brewery) has 21 Rooms, but all in the phases "Existing" and "New Construction"; Gordium checks the last phase, "Project Completion", where it has none. Its rooms are named only by text notes ("BREWERY (F-2) – 1,734 SF – 9 OCCUPANTS"), and its cards say "no room is read from this model".

Placing dozens of Rooms by hand is tedious, and an architect expects a tool to do it.

## The decision

A button, **Place Rooms for me…**, on the enclosed-areas card and on each "no room is read" card:

1. **Find the areas.** In Revit, in the phase Gordium checks, the card's areas are found again by the id the reader gave them; where no room is read, every enclosed area of the model is found, level by level (not on a level marked Gordium: No rooms on this level). Each is outlined by a Room placed for a moment, in a transaction always rolled back: nothing changes yet.
2. **Name each from its room label.** A text note in the level's floor plans, inside the area, that names something and states an occupancy group in brackets or an area ("BREWERY (F-2) – 1,734 SF") names the Room "BREWERY". Two labels naming different rooms name neither. A note that isn't a room label never names a Room (the first live run named one "FE", a fire extinguisher's tag); it is shown so you can see it.
3. **Readings, never facts.** The group, area and occupants a label states are shown beside the name, to check against the model. They are never written, and never taken as the room's use or its occupancy group. A placed Room is a plain Room with no Gordium marks, exactly as if you had drawn it: its use, function and sleeping-room marks are still asked, and every rule waiting on them stays at review.
4. **The list first.** Level, area, the name proposed (editable), Revit's area, the label and what it reads, each row ticked. Nothing is written until you click Place; Cancel writes nothing.
5. **What starts unticked**, each saying why (you can tick any):
   - under 10 sq ft: wall cavities, chases, slivers between walls. The smallest room a code sizes that a person enters, a water closet compartment, is 30 in by 56 in, 11.7 sq ft (IPC 405.3.1, the NYS Plumbing Code's same section); a habitable room is at least 70 sq ft (IRC R304.1). A reach-in closet can be smaller, so it starts unticked too;
   - a stair or a shaft opening stands in it: a stair's enclosure can be a Room, but only by choice, and a shaft must never count as floor;
   - it lies inside a Room of another level, whose height takes it in (Revit's own room-at-point): the same space twice;
   - no floor is drawn under it at its level: a roof inside parapets, a top plate's or a datum's area;
   - its level is marked Gordium: Not a story, or named as a roof or reference level (roof, parapet, top plate, t.o., b.o., pad, crawl space);
   - it repeats an area ticked on a level less than a story below (7 ft, the lowest ceiling a code allows an occupied space: IRC R305.1; IBC 1208.2 asks 7 ft 6 in): one floor drawn on two levels, as Auburn's "Level 1" and "First Floor", both at 0 ft;
   - the name read is one Gordium reads as outdoors (Porch, Balcony, Deck, Terrace), which would take its area out of floor area.
6. **One transaction.** Only the ticked rows are placed, named as the list last showed them, in one transaction ("Gordium: place Rooms in the enclosed areas": one Ctrl+Z takes it all back). A Room Revit refuses is taken away again and said. Then the project is checked again, so the next check reads the new Rooms and the card clears for every area that got one.
7. **What it never does.** It never places a Room on a level with no floor plan (Revit can't: Europa's 2nd Floor); those levels are named in the list with the fix (make the level's floor plan). Where no room is read, it refuses while a closed workset or a linked model could hold Rooms Gordium can't see. It never sets a mark.

## Why it can't make a result kinder

- A placed Room is read as any Room the architect draws. The checker already holds every rule about a Room with no marks at review where its use, function or sleeping-room mark decides it; that is unchanged.
- An enclosed area's rows were all at review; a Room in it takes them to the rules about plain Rooms, which are measured (its floor area, its doors) or held at review on its marks. The story's own area is the outline of its exterior walls, not the sum of its Rooms, so a Room never grows or shrinks the story.
- The only figure a placed Room adds is its floor area, measured by the next check like any Room's. A Room's area can only add occupants, never take them away; and a Room placed over a stair or shaft, which would add floor that isn't there, starts unticked.
- Nothing read from a note decides anything: the name is the only thing written, and Gordium reads only one name word on its own (Porch, Balcony, Deck, Terrace as outdoors), which starts unticked.
- The answer's list (`view.place_rooms`) is words only: no rule reads it. Europa's round-3 golden changed only in its view.

## How we know

- `PlaceRoomsTests.cs`: Auburn's labels read, a note that isn't a label naming nothing, every reason a row starts unticked, one floor on two levels, and placing writing exactly the rows shown and ticked, named as shown.
- `test_enclosed_areas_card.py`: the offer and the cards it names, for the card's areas and where no room is read.
- The pane renders tool draws the list from Auburn's labels (`60_place_rooms_list.png`).
- Live on Europa and Auburn (the PR's evidence).

## Not here

- Naming from the Rooms of an earlier phase at the same place (Auburn's 21 Rooms): a later PR.
- Setting a Room's Gordium: Function or use from a label's group: never without its own tick, and not in this PR.
