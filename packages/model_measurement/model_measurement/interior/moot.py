"""Which escape-opening and exit-door marks the law makes moot, so a mark left blank there is never asked (the
labelling decision, docs/decisions/2026-12-05_labelling.md). Plain code, no AI: it reads only what the description
states and the architect's own marks, never a guess.

    why_moot(kind, item, scope) -> the reason the item's mark is moot, or None (asked, as before)

Before this, one blank mark anywhere (an unmarked closet door) left every opening or every door unread, so every
escape-opening or exit-door rule needed review until each element was marked. Now a blank mark is set aside only
where no answer to it can be an element the law asks about:

- an escape opening (`openings[].escape`):
  1. a window or door between two rooms (`between_rooms`, or a door's `sides` where both are rooms): an emergency
     escape and rescue opening opens to the outside, RCNYS R319.1 ("Emergency escape and rescue openings shall open
     directly into a public way, or to a yard or court that opens to a public way.") and BCNYS 1031.2 ("Such openings
     shall open directly into a public way or to a yard or court that opens to a public way, or to an egress balcony
     that leads to a public way."); so one between two rooms, neither of which is or may be outdoors, is none;
  2. a window or door of one room (`room`) the architect marks not a sleeping room, in a house the model says has
     no basements, no habitable attics and no sleeping lofts (has_none, each claim taken and stated as a fact, never a reading to confirm): RCNYS R319.1 asks escape
     openings only of "Basements, habitable attics, the room to which a sleeping loft is open, and every sleeping
     room". Without all three claims, a room marked not sleeping may still be a basement or an attic, so it is asked.
     Under the Building Code (NONE_OF_BUILDING, GOD-94) the basement claim alone: BCNYS 1031.2 asks them only of
     "Basements and sleeping rooms below the fourth story above grade plane", no attic or loft.
- the required exit door (`doors[].exit`, the house's egress door, RCNYS R318.2): a door between two rooms, neither of
  which is or may be outdoors. The required egress door opens to the outside: the house rules already read it as an
  exterior door (general.r318_3_1_egress_door_given_as_exterior_door), and the law says so in words: RCNYS 2025
  R318.1 (gov.ny.residential.2025.pdf, p. 99): "The required egress door shall open directly into a public way or to a
  yard or court that opens to a public way." (the IRC's R311.1 sentence since 2015, word for word).

Where the model can't tell, the mark is asked as before: a side that is the outside, no room, an unknown space, a room
not drawn exactly once, a room off the plan, a room whose name or function is or may be outdoors (routes/outdoor.py,
and MAY_BE_OUTSIDE's wider words: a patio, a lanai, a yard drawn as a room), a room whose sleeping mark isn't
stated, or claims missing. A mark the architect set is always read as set: only a blank one is ever set aside.

Why this can't turn a review into a pass: an escape opening set aside is one no answer could make an escape opening
of a sleeping room (rule 2's openings are left out by the measuring whatever their mark), so the
sleeping rooms' own counts and rows are as they would be with the mark answered; an exit door set aside is one the
law says isn't the required egress door, and R318.2's "one egress door" row reads only doors marked Yes (none
marked: it fails). One exception, towards review: where every element of a kind is set aside, the kind is unread
(the all_set_aside stop: needs review, never "none" and never R318.2's or R319.1's fail), since the one to the outside
may be drawn some other way."""

import re

from model_measurement.interior import has_none as none_of

# words a room drawn outdoors may be named: routes/outdoor.py's roots (a porch, balcony, deck or terrace) and more, read
# anywhere in its name or function, in any case, whatever function is stated (outdoors() reads the name only where no
# function is: a "Back Deck" given Residential is still maybe outside, review round 1); a door into it is asked
# (the labelling eval, 2026-12-06: outdoor spaces drawn as rooms beside a window or door also read as maybe outside: a
# window well or areaway, a bulkhead, an exterior stair or landing written "Ext.", a walkway or sidewalk, a fire escape;
# a basement bedroom's escape window opens into its well (RCNYS R319): never set aside. "well" and "ext" are words of
# their own, an underscore or a number beside them included ("Window_Well", "Ext_Stair"), or run into the word before
# them ("WindowWell", "Lightwell", "ExtStair"), so a "Stairwell" or a "Next room" stays indoors (review of the
# labelling eval's fixes, 2026-12-06); no fragment holds a "|": the add-in's test splits the pattern on it)
MAY_BE_OUTSIDE = re.compile(r"porch|balcon|deck|terrac|patio|lanai|veranda|loggia|breezeway|carport|stoop|court|yard|garden|roof|exterior|"
                            r"outdoor|outside|gallery|pergola|gazebo|screen|(?<![a-z])well(?![a-z])|window[\W_]*well|light[\W_]*well|"
                            r"egress[\W_]*well|area[\W_]*way|bulkhead|(?<![a-z])ext(?![a-z])|(?<![a-z])ext[\W_]*stair|"
                            r"(?<![a-z])ext[\W_]*landing|walkway|sidewalk|fire[\W_]*escape", re.IGNORECASE)
# the claims a room marked not sleeping needs beside it before its openings' marks are moot (R319.1's other spaces)
NONE_OF = ("basement", "habitable_attic", "sleeping_loft")
# the Building Code's (GOD-94): BCNYS 1031.2 asks escape openings only of "Basements and sleeping rooms below the fourth
# story above grade plane" (gov.ny.building.2025.pdf p.360), so a room marked not sleeping needs the basement claim alone
# (an attic or a loft is no space 1031.2 names: R319.1's are the house code's)
NONE_OF_BUILDING = ("basement",)

WHY = {
    "between_rooms": "left blank, and not needed: it is between two rooms ({a} and {b}), and an emergency escape and "
                     "rescue opening opens to the outside (R319.1, BCNYS 1031.2)",
    "not_sleeping": "left blank, and not needed: its room {room} is marked not a sleeping room, and the model says "
                    "the house has no basements, habitable attics or sleeping lofts (R319.1)",
    "not_sleeping_building": "left blank, and not needed: its room {room} is marked not a sleeping room, and the model "
                             "says the building has no basements (BCNYS 1031.2: escape openings in basements and "
                             "sleeping rooms)",
    "exit_between_rooms": "left blank, and not needed: it is between two rooms ({a} and {b}), and the required egress "
                          "door opens to the outside (R318.1, R318.2)",
}


class Scope:
    """What the description says that decides mootness, read once: its rooms drawn exactly once (by id), its doors'
    two sides (by id), and whether its claims rule out the spaces `spaces` names beside sleeping rooms (NONE_OF, the
    house code's R319.1: basements, habitable attics and sleeping lofts; NONE_OF_BUILDING, the Building Code's 1031.2:
    basements)."""

    def __init__(self, description, whole=None, claims=None, spaces=NONE_OF):
        src = whole if isinstance(whole, dict) else description if isinstance(description, dict) else {}
        own = description if isinstance(description, dict) else {}
        rooms = [r for r in (own.get("rooms") if isinstance(own.get("rooms"), list) else []) if isinstance(r, dict)]
        ids = [r.get("id") for r in rooms]
        self.rooms = {r["id"]: r for r in rooms
                      if isinstance(r.get("id"), str) and ids.count(r["id"]) == 1 and r.get("on_plan") is not False}
        doors = [d for d in (src.get("doors") if isinstance(src.get("doors"), list) else []) if isinstance(d, dict)]
        door_ids = [d.get("id") for d in doors]
        self.doors = {d["id"]: d for d in doors if isinstance(d.get("id"), str) and door_ids.count(d["id"]) == 1}
        claims = claims if claims is not None else none_of.read(own)[0]
        # only claims stated as facts: a Gordium reading ("reading": true, shown as one to confirm) never settles them,
        # as egress._house_windows reads them too (review round 2 of the labelling eval, 2026-12-06)
        self.none_of = tuple(spaces)
        self.no_other_spaces = bool(self.none_of) and all(
            isinstance((claims or {}).get(k), dict) and not claims[k].get("reading") for k in self.none_of)

    def room(self, rid):
        """The room drawn once with this id, or None (not text, not drawn, drawn twice, or off the plan)."""
        return self.rooms.get(rid) if isinstance(rid, str) else None


def may_be_outside(room: dict) -> bool:
    """Whether a room is or may be outdoors: routes/outdoor.py's reading (outdoors, or can't be told), or one of
    MAY_BE_OUTSIDE's words in its name or function."""
    from model_measurement.routes.outdoor import outdoors
    if outdoors(room):
        return True
    return any(isinstance(room.get(k), str) and MAY_BE_OUTSIDE.search(room[k]) for k in ("name", "function"))


def _label(room: dict) -> str:
    name = room.get("name")
    return name.strip() if isinstance(name, str) and name.strip() else room["id"]


def two_rooms(item: dict, scope: Scope, door=None):
    """(room a, room b) where the item is between two different rooms each drawn once and neither is or may be
    outdoors, else None. Read from its own `between_rooms` and `sides`, and (an opening that is a door) its door's:
    every one given must name the same two rooms (the host's two readings of a door disagreeing: asked)."""
    pairs = []
    for source in (item, door):
        if not isinstance(source, dict):
            continue
        for key in ("between_rooms", "sides"):
            got = source.get(key)
            if got is None:
                continue
            if not (isinstance(got, list) and len(got) == 2 and all(isinstance(s, str) for s in got)
                    and got[0] != got[1]):
                return None                      # given but can't be read as two rooms: asked
            pairs.append(frozenset(got))
    if not pairs or len(set(pairs)) != 1:
        return None
    a, b = sorted(pairs[0])
    rooms = [scope.room(a), scope.room(b)]
    if any(r is None or may_be_outside(r) for r in rooms):
        return None
    return rooms[0], rooms[1]


def why_moot(kind: str, item, scope: Scope):
    """The reason an item's blank mark of `kind` ("emergency_escape_opening" or "egress_door") is moot, or None."""
    if not isinstance(item, dict):
        return None
    if kind == "emergency_escape_opening":
        pair = two_rooms(item, scope, scope.doors.get(item.get("id")) if isinstance(item.get("id"), str) else None)
        if pair:
            return WHY["between_rooms"].format(a=_label(pair[0]), b=_label(pair[1]))
        room = scope.room(item.get("room"))
        if room is not None and room.get("sleeping") is False and scope.no_other_spaces and not may_be_outside(room):
            return WHY["not_sleeping" if scope.none_of == NONE_OF else "not_sleeping_building"].format(room=_label(room))
        return None
    if kind == "egress_door":
        pair = two_rooms(item, scope)
        if pair:
            return WHY["exit_between_rooms"].format(a=_label(pair[0]), b=_label(pair[1]))
    return None
