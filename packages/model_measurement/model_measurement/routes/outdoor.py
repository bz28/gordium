"""Rooms that are outdoors: a porch, a balcony, a deck or a terrace drawn as a room (the coordinator's decision,
2026-11-29, after review round 4 of the nothing-below-exit-discharge PR, where an upper porch drawn as a Revit Room
read as an indoor room). Such a room is no indoor floor area and no indoor route room: its area is no story's and
no room's occupant load, and a door into it is a door to the outside. Where whether a room is outdoors can't be
told, every figure that depends on it needs review. Plain code, no AI.

    indoors(description) -> (the description with its outdoor rooms read as the outside, [(level, why)])

Which rooms are outdoors, and only these (OUTDOOR):
- a room whose function (`function`, in Revit the room mark Gordium: Function) is `porch`, `balcony`, `deck` or
  `terrace`, whatever its name or use;
- a room that states no function and whose whole name is one of those words, matched as the function vocabulary
  matches a typed word (Gordium.Revit.Reading's RoomFunctions.Of: the word or its id, in any case, spaces around it
  trimmed): "Porch", " BALCONY ". A name is read for nothing else, and never in part.

Which can't be told (each leaves its story's routes, and everything read from them, at needs review, saying why):
- a room that states no function and whose name holds one of those words as a word among others, a plural too
  ("Front porch", "Porch 2", "Pool deck", "Roof terraces"): an outdoor room, or a sunroom, a screened porch, a rink's
  deck indoors;
- a function that is one of those words in other capitals or with spaces round it ("Porch"): not one of the
  vocabulary's ids, so not stated as one.
Any other stated function is the architect's statement that the room is indoors (Table 1004.5's rows), whatever its
name; a room with no function and no such word in its name is read indoors, as before.

What changes for an outdoor room:
- it leaves the description's rooms: its area is in no story's room areas and no occupant load (its occupants are
  1004.7's, the building fact `occupied_outdoor_areas`, unchanged here);
- a door between it and an indoor room becomes a door to the outside, its exit mark kept where it is an exterior exit
  door at the level of exit discharge (the routes read an unmarked door to the outside as no sure way out: a
  balcony's door back in);
- a door marked any other exit (an exit enclosure's, a passageway's, a horizontal exit) that touches it, or names it
  as the exit it enters, can't be read: its story needs review, saying so (mark the door into the outdoor room);
- a door wholly outdoors (between it and the outside, or two outdoor rooms) is no door of the building's interior:
  dropped from the routes, and said as a problem of the drawing (no door rule reads it), never in silence; marked an
  exit, its story needs review too (the building's own exit door is the one into the outdoor room);
- an opening with no door (a passage) between it and an indoor room is no way the routes read: dropped, and its
  story needs review, saying so.
The stairs and levels are read from the whole description as before (a deck's stair is still a stair; a level holding
only a deck still a level that may be a story)."""

import re

OUTSIDE = "outside"
OUTDOOR = ("porch", "balcony", "deck", "terrace")
AT_DISCHARGE = "exterior_at_discharge"
_WORD = re.compile(r"\b(porch(?:es)?|balcon(?:y|ies)|decks?|terraces?)\b", re.IGNORECASE)

UNCLEAR_NAME = ("whether the room {name} is outdoors isn't known: its name holds {word!r} but isn't one of the outdoor "
                "functions ({listed}) on its own, and it states no function, so whether its area is indoor floor area "
                "and its doors lead outside can't be told. State its function (Gordium: Function: Porch, Balcony, Deck "
                "or Terrace where it is outdoors, its Table 1004.5 row where it is indoors)")
UNCLEAR_FUNCTION = ("whether the room {name} is outdoors isn't known: its function {fn!r} isn't one of the function "
                    "words as written ({listed}). State its function as one of them")
EXIT_OUTDOORS = ("the door {door} is marked an exit ({kind}) but touches {room}, which is outdoors: which door is the "
                 "building's own exit can't be told. Mark the door into {room} instead")
DOOR_OUTDOORS = ("the door {door} is wholly outdoors (between {sides}): it is no door of the building's interior, so no "
                 "door rule reads it. Check it yourself where it is on a way out")
PASSAGE_OUTDOORS = ("the opening between {a} and {b}, which is outdoors, is read as no way out: the routes read no "
                    "opening to the outside, so this story's routes aren't measured. Draw a door there, or mark the "
                    "room's function")


def outdoors(room: dict):
    """True where the room is outdoors, False where it is indoors, or a Stop-like (why) string's template key and
    words where it can't be told: ("name", word) or ("function", fn)."""
    fn = room.get("function")
    if isinstance(fn, str) and fn in OUTDOOR:
        return True
    if isinstance(fn, str) and fn.strip().casefold() in OUTDOOR:
        return "function", fn
    if fn is not None:
        return False
    name = room.get("name") if isinstance(room.get("name"), str) else ""
    if name.strip().casefold() in OUTDOOR:
        return True
    word = _WORD.search(name)
    return ("name", word.group(0)) if word else False


def _name(room: dict) -> str:
    return room.get("name") if isinstance(room.get("name"), str) and room["name"].strip() else room["id"]


def indoors(description):
    """(the description with each outdoor room read as the outside, [(level id or None, why)]): the module's words.
    The description given is never changed. One that isn't a mapping, or has no rooms list, is returned as it is."""
    if not isinstance(description, dict) or not isinstance(description.get("rooms"), list):
        return description, []
    listed = ", ".join(OUTDOOR)
    gone, stops, keep = {}, [], []
    for r in description["rooms"]:
        got = outdoors(r) if isinstance(r, dict) and isinstance(r.get("id"), str) else False
        if got is True:
            gone[r["id"]] = r
            continue
        keep.append(r)
        if got:
            why = (UNCLEAR_NAME.format(name=_name(r), word=got[1], listed=listed) if got[0] == "name" else
                   UNCLEAR_FUNCTION.format(name=_name(r), fn=got[1], listed=listed))
            stops.append((r.get("level"), why))
    if not gone:
        return description, stops
    out = {**description, "rooms": keep}
    side = lambda s: OUTSIDE if isinstance(s, str) and s in gone else s
    word = lambda s: _name(gone[s]) if isinstance(s, str) and s in gone else "the outside" if s == OUTSIDE else str(s)
    if isinstance(description.get("doors"), list):
        doors = []
        for d in description["doors"]:
            sides = d.get("sides") if isinstance(d, dict) else None
            touched = isinstance(sides, list) and any(isinstance(s, str) and s in gone for s in sides)
            enters = isinstance(d, dict) and isinstance(d.get("exit_id"), str) and d["exit_id"] in gone
            if not touched and not enters:
                doors.append(d)
                continue
            name = d.get("name") if isinstance(d.get("name"), str) else str(d.get("id"))
            kind = d.get("exit_kind")
            new = [side(s) for s in sides] if isinstance(sides, list) else sides
            outdoor = [s for s in (sides if isinstance(sides, list) else []) if isinstance(s, str) and s in gone] or \
                [d["exit_id"]]
            if isinstance(new, list) and new and all(s == OUTSIDE for s in new):
                stops.append((None, DOOR_OUTDOORS.format(door=name, sides=" and ".join(word(s) for s in sides))))
                if kind is not None:
                    stops.append((d.get("level"), EXIT_OUTDOORS.format(door=name, kind=kind,
                                                                       room=_name(gone[outdoor[0]]))))
                continue
            if kind is not None and (kind != AT_DISCHARGE or enters):
                stops.append((d.get("level"), EXIT_OUTDOORS.format(door=name, kind=kind, room=_name(gone[outdoor[0]]))))
            doors.append({**d, "sides": new})
        out["doors"] = doors
    if isinstance(description.get("passages"), list):
        passages = []
        names = {r["id"]: _name(r) for r in keep if isinstance(r, dict) and isinstance(r.get("id"), str)}
        for p in description["passages"]:
            rooms = p.get("rooms") if isinstance(p, dict) else None
            if isinstance(rooms, list) and any(isinstance(s, str) and s in gone for s in rooms):
                inner = [s for s in rooms if not (isinstance(s, str) and s in gone)]
                outer = [s for s in rooms if isinstance(s, str) and s in gone]
                level = gone[outer[0]].get("level")
                if inner:
                    a = names.get(inner[0], inner[0]) if isinstance(inner[0], str) else str(inner[0])
                    stops.append((level, PASSAGE_OUTDOORS.format(a=a, b=_name(gone[outer[0]]))))
                continue                                     # between two outdoor rooms: no way of the building
            passages.append(p)
        out["passages"] = passages
    return out, stops
