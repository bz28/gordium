"""Rooms that are outdoors: a porch, a balcony, a deck or a terrace drawn as a room (the coordinator's decision,
2026-11-29, after review round 4 of the nothing-below-exit-discharge PR, where an upper porch drawn as a Revit Room
read as an indoor room). Such a room is no indoor floor area and no indoor route room: its area is no story's and
no room's occupant load, and a door into it is a door to the outside. Where whether a room is outdoors can't be
told, every figure that depends on it needs review. Plain code, no AI.

    indoors(description) -> (the description with its outdoor rooms read as the outside, [(levels, why)])

Which rooms are outdoors, and only these (OUTDOOR):
- a room whose function (`function`, in Revit the room mark Gordium: Function) is `porch`, `balcony`, `deck` or
  `terrace`, whatever its name or use;
- a room that states no function and whose whole name is one of those words, matched as the function vocabulary
  matches a typed word (Gordium.Revit.Reading's RoomFunctions.Of: the word or its id, in any case, spaces around it
  trimmed): "Porch", " BALCONY ". A name is read for nothing else, and never in part.
Never a room whose id another room shares, whose level isn't one the description lists, or whose sleeping or use
mark the floor can't read ("yes", a use not of its list): the floor's reading refuses those as it always did (review
rounds 1 and 3: taken out, the duplicate went unsaid, a missing level stopped nothing, a sleeping porch's travel read
0). A sleeping mark left out is no mark (the add-in sends none where Gordium: Sleeping room isn't set).

Which can't be told (each leaves its story's routes, and everything read from them, at needs review, saying why):
- a room that states no function and whose name holds one of those words' roots anywhere, run into other letters or
  digits too ("Front porch", "Porch 2", "Porch1", "Pool deck", "Sundeck", "Balconies", "Roof terraces"): an outdoor
  room, or a sunroom, a screened porch, a rink's deck indoors;
- a function that is none of Table 1004.5's rows (TABLE) and holds such a root ("Porch", "Covered porch", "decks"):
  a word typed outside the vocabulary, sent as typed (review round 1);
- a room reading outdoors but marked a sleeping room (`sleeping` true) or a day care (`use`): the marks and the
  function disagree, so it is read as neither, kept with its story at needs review (review round 2).
A blank function is no function (the add-in leaves a blank mark out).
A stated function that is one of Table 1004.5's rows is the architect's statement that the room is indoors, whatever
its name; any other function, and a room with no function and no such root in its name, is read indoors, as before
(its load is occupant_load's to refuse).

What changes for an outdoor room:
- it leaves the description's rooms: its area is in no story's room areas and no occupant load (its occupants are
  1004.7's, the building fact `occupied_outdoor_areas`, unchanged here);
- a door between it and an indoor room becomes a door to the outside (its `swings_into` too, where it swings into
  the outdoor room), its exit mark kept where it is an exterior exit door at the level of exit discharge (the routes
  read an unmarked door to the outside as no sure way out: a balcony's door back in); marked another exit, its story
  needs review, saying so;
- a door marked an exit (but an exterior exit door at discharge) that names it as the exit it enters can't be read:
  its story needs review;
- a door wholly outdoors (two sides, between it and the outside, or two outdoor rooms) is no door of the building's
  interior: dropped from the routes, and said as a problem of the drawing (no door rule reads it), never in silence;
  marked an exit, its story needs review too (the building's own exit door is the one into the outdoor room). A door
  with other than two sides is left as it is, for the floor's reading to refuse;
- an opening with no door (a passage) between it and an indoor room is no way the routes read: dropped, and its
  story needs review, saying so.
The work area's marks (routes/work_area.py) are read from the whole description: a porch marked in the work area is
in it, and so is its door (review round 2). Each story stop names the levels it may stand on (the door's, its rooms'), the first that is a story taking it; none
that is: every story (review round 1). The stairs and levels are read from the whole description as before (a deck's
stair is still a stair; a level holding only a deck still a level that may be a story)."""

import re
from collections import Counter

from model_measurement.routes.dwelling_units import NOT_DWELLING
from model_measurement.routes.floor import USES

OUTSIDE = "outside"
OUTDOOR = ("porch", "balcony", "deck", "terrace")
AT_DISCHARGE = "exterior_at_discharge"
# Table 1004.5's rows, the function vocabulary's indoor ids (dwelling_units' list, tied to the frozen table by test)
TABLE = frozenset(NOT_DWELLING | {"residential", "dormitory", "institutional_sleeping"})
# an outdoor word's root anywhere in a name, or in a function not of the vocabulary: can't be told
_ROOT = re.compile(r"[A-Za-z]*(?:porch|balcon|deck|terrac)[A-Za-z]*", re.IGNORECASE)

UNCLEAR_NAME = ("whether the room {name} is outdoors isn't known: its name holds {word!r} but isn't one of the outdoor "
                "functions ({listed}) on its own, and it states no function, so whether its area is indoor floor area "
                "and its doors lead outside can't be told. State its function (Gordium: Function: Porch, Balcony, Deck "
                "or Terrace where it is outdoors, its Table 1004.5 row where it is indoors)")
UNCLEAR_FUNCTION = ("whether the room {name} is outdoors isn't known: its function {fn!r} is none of Table 1004.5's "
                    "rows and none of the outdoor words as written ({listed}). State its function as one of them")
EXIT_INTO = ("the door {door}, into {room}, which is outdoors, is marked an exit ({kind}): a door to the outside is a "
             "way out only as an exterior exit door at the level of exit discharge, so which door is the building's "
             "exit can't be told. Mark it so, or clear its exit mark")
EXIT_BEYOND = ("the door {door} is marked an exit ({kind}) but stands beyond {room}, which is outdoors: the building's "
               "own exit door is the one into {room}, so which door is the exit can't be told. Mark the door into "
               "{room} instead")
EXIT_NAMES = ("the door {door} is marked an exit ({kind}) entering {room}, which is outdoors, so which exit it enters "
              "can't be told. Correct the door's exit or the room's function")
OTHER_STORY = ("the door {door} opens onto {room}, which is outdoors, but is on another story than it, so where it "
               "leads can't be told. Put the door on the room's level, or correct its sides")
DOOR_OUTDOORS = ("the door {door} is wholly outdoors (between {sides}): it is no door of the building's interior, so no "
                 "door rule reads it. Check it yourself where it is on a way out")
MARKED_INDOORS = ("whether the room {name} is outdoors isn't known: it reads as outdoors (its function or name "
                  "says {word}) but is marked {mark}, which an outdoor room isn't, so it is read as neither. Correct "
                  "its function or its mark")
PASSAGE_OUTDOORS = ("the opening between {a} and {b}, which is outdoors, is read as no way out: the routes read no "
                    "opening to the outside, so this story's routes aren't measured. Draw a door there, or mark the "
                    "room's function")


def outdoors(room: dict):
    """True where the room is outdoors, False where it is read indoors, or ("name", word) or ("function", fn) where
    it can't be told (the module's words)."""
    fn = room.get("function")
    if isinstance(fn, str) and not fn.strip():  # blank: not stated, as the add-in leaves a blank mark out
        fn = None
    if isinstance(fn, str) and fn in OUTDOOR:
        return True
    if isinstance(fn, str) and fn in TABLE:
        return False
    if isinstance(fn, str):                   # none of the vocabulary's ids: an outdoor word in it can't be told
        return ("function", fn) if _ROOT.search(fn) else False
    if fn is not None:                         # not text: occupant_load says so; it names nothing outdoors
        return False
    name = room.get("name") if isinstance(room.get("name"), str) else ""
    if name.strip().casefold() in OUTDOOR:
        return True
    word = _ROOT.search(name)
    return ("name", word.group(0)) if word else False


def _text(x) -> bool:
    return isinstance(x, str)


def _name(room: dict) -> str:
    return room["name"] if _text(room.get("name")) and room["name"].strip() else room["id"]


def _marks_read(r: dict) -> bool:
    """Whether a room reading outdoors states its sleeping and use marks so the floor would read them (sleeping true
    or false, or left out; a use of the list, or none): a mark it can't read leaves it for the floor to
    refuse, as it always did (review round 3)."""
    sleeping, use = r.get("sleeping"), r.get("use")
    # a sleeping mark left out (the add-in sends none where Gordium: Sleeping room isn't set) is no mark: the
    # function or name says the room is outdoors, and an outdoor room is no sleeping room of the routes
    return (isinstance(sleeping, bool) or "sleeping" not in r) and (use is None or _text(use) and use in USES)


def _sorted(description) -> tuple[dict, dict, list]:
    """({id: room} of the rooms taken out as outdoors, {id: (room, why)} of those that can't be told, [the rooms that
    read outdoors but are left for the floor to refuse]): the module's words. A room whose id another shares, on no
    listed level, or whose sleeping or use mark can't be read, is left as it is (the floor refuses it); a room reading
    outdoors yet marked sleeping or a day care is one that can't be told (review round 2: taken out, its sleeping
    travel read 0)."""
    listed = ", ".join(OUTDOOR)
    rooms = description.get("rooms") if isinstance(description, dict) else None
    if not isinstance(rooms, list):
        return {}, {}, []
    ids = Counter(r["id"] for r in rooms if isinstance(r, dict) and _text(r.get("id")))
    given = description.get("levels")
    levels = {lv.get("id") for lv in given if isinstance(lv, dict) and _text(lv.get("id"))} \
        if isinstance(given, list) else set()
    gone, unclear, refused = {}, {}, []
    for r in rooms:
        if not isinstance(r, dict):
            continue
        got = outdoors(r)
        if got is True:
            mark = "a sleeping room" if r.get("sleeping") is True else "a day care" if r.get("use") == "day_care" \
                else None
            if not (_text(r.get("id")) and ids[r["id"]] == 1 and _text(r.get("level")) and r["level"] in levels):
                refused.append(r)                    # the floor refuses it; the work area's share reads it both ways
            elif mark:
                fn = r.get("function")
                word = fn if _text(fn) and fn.strip() else _name(r)
                unclear[r["id"]] = (r, MARKED_INDOORS.format(name=_name(r), word=repr(word), mark=mark))
            elif not _marks_read(r):
                refused.append(r)
            else:
                gone[r["id"]] = r
            continue
        if not (_text(r.get("id")) and ids[r["id"]] == 1):
            if got:
                refused.append(r)
            continue
        elif isinstance(got, tuple):
            unclear[r["id"]] = (r, UNCLEAR_NAME.format(name=_name(r), word=got[1], listed=listed) if got[0] == "name"
                                else UNCLEAR_FUNCTION.format(name=_name(r), fn=got[1], listed=listed))
    return gone, unclear, refused


def outdoor_ids(description) -> set:
    """The ids of the rooms taken out as outdoors."""
    return set(_sorted(description)[0])


def maybe_outdoors(description) -> list:
    """Every room that is or may be outdoors (taken out, can't be told, or left for the floor to refuse), as the
    description's own room objects: a room whose id another shares is told apart from it."""
    gone, unclear, refused = _sorted(description)
    return list(gone.values()) + [r for r, _ in unclear.values()] + refused


def indoors(description):
    """(the description with each outdoor room read as the outside, [(levels, why)]): the module's words. `levels`:
    the level ids whose story the why stops, the first of them that is a story (none: every story), or None for a
    problem of the drawing that stops no story. The description given is never changed. One that isn't a mapping,
    or has no rooms list, is returned as it is."""
    if not isinstance(description, dict) or not isinstance(description.get("rooms"), list):
        return description, []
    gone, unclear, _ = _sorted(description)
    stops = [((r.get("level"),), why) for r, why in unclear.values()]
    keep = [r for r in description["rooms"] if not (isinstance(r, dict) and _text(r.get("id")) and r["id"] in gone)]
    if not gone:
        return description, stops
    out = {**description, "rooms": keep}
    level_of = {r["id"]: r.get("level") for r in keep if isinstance(r, dict) and _text(r.get("id"))}
    names = {r["id"]: _name(r) for r in keep if isinstance(r, dict) and _text(r.get("id"))}

    def outward(s):
        return OUTSIDE if _text(s) and s in gone else s

    def word(s):
        return _name(gone[s]) if _text(s) and s in gone else "the outside" if s == OUTSIDE else str(s)

    if isinstance(description.get("doors"), list):
        doors = []
        for d in description["doors"]:
            sides = d.get("sides") if isinstance(d, dict) else None
            kind = d.get("exit_kind") if isinstance(d, dict) else None
            touched = isinstance(sides, list) and any(_text(s) and s in gone for s in sides)
            enters = kind not in (None, AT_DISCHARGE) and _text(d.get("exit_id")) and d["exit_id"] in gone
            if not (touched or enters):
                doors.append(d)
                continue
            name = d["name"] if _text(d.get("name")) else str(d.get("id"))
            if enters and not touched:                       # it names the outdoor room as its exit: kept as it is
                stops.append(((d.get("level"), gone[d["exit_id"]].get("level")),
                              EXIT_NAMES.format(door=name, kind=kind, room=_name(gone[d["exit_id"]]))))
            if not touched or not isinstance(sides, list) or len(sides) != 2:
                doors.append(d)                              # a door with other than two sides: the floor refuses it
                continue
            outdoor = [s for s in sides if _text(s) and s in gone]
            inside = [s for s in sides if _text(s) and s not in gone and s != OUTSIDE]
            other = [s for s in outdoor if gone[s].get("level") != d.get("level")]
            if other:                                        # on another story than the outdoor room: kept as it is,
                stops.append(((d.get("level"),), OTHER_STORY.format(door=name, room=_name(gone[other[0]]))))
                doors.append(d)                              # for the floor to refuse (review round 4: read as a
                continue                                     # door outside, another story's exit was counted)
            at = (d.get("level"), *(level_of.get(s) for s in inside), *(gone[s].get("level") for s in outdoor))
            new = [outward(s) for s in sides]
            if all(s == OUTSIDE for s in new):
                stops.append((None, DOOR_OUTDOORS.format(door=name, sides=" and ".join(word(s) for s in sides))))
                if kind is not None:
                    stops.append((at, EXIT_BEYOND.format(door=name, kind=kind, room=_name(gone[outdoor[0]]))))
                continue
            if enters:
                stops.append((at + (gone[d["exit_id"]].get("level"),),
                              EXIT_NAMES.format(door=name, kind=kind, room=_name(gone[d["exit_id"]]))))
            elif touched and kind not in (None, AT_DISCHARGE):
                stops.append((at, EXIT_INTO.format(door=name, kind=kind, room=_name(gone[outdoor[0]]))))
            moved = {"sides": new}
            if _text(d.get("swings_into")) and d["swings_into"] in gone:
                moved["swings_into"] = OUTSIDE               # the side it swings into, as its sides now read
            doors.append({**d, **moved})
        out["doors"] = doors
    if isinstance(description.get("passages"), list):
        passages = []
        for p in description["passages"]:
            rooms = p.get("rooms") if isinstance(p, dict) else None
            # only a passage of two different rooms: any other is the floor's to refuse (review round 2)
            if isinstance(rooms, list) and len(rooms) == 2 and rooms[0] != rooms[1] and \
                    any(_text(s) and s in gone for s in rooms):
                inner = [s for s in rooms if not (_text(s) and s in gone)]
                outer = [s for s in rooms if _text(s) and s in gone]
                if inner:
                    a = names.get(inner[0], inner[0]) if _text(inner[0]) else str(inner[0])
                    at = (*(level_of.get(s) for s in inner if _text(s)), gone[outer[0]].get("level"))
                    stops.append((at, PASSAGE_OUTDOORS.format(a=a, b=_name(gone[outer[0]]))))
                continue                                     # between two outdoor rooms: no way of the building
            passages.append(p)
        out["passages"] = passages
    return out, stops
