"""The work area of work on an existing building, on the route parts (the 2025 Existing Building Code of New York
State, part c3 of docs/decisions/2026-11-29_ny_existing_building_code.md): which rooms, corridors and doors are in it,
as the architect marks each room (the description's rooms[].in_work_area, Revit's Gordium: Work area), whether a story
has any, and the two story figures a room's rule reads beside its own (the story's longest travel distance and its
exits, the bounds 804.6.1.1 is read against). Plain code over the description and the parts already measured: no
geometry of its own, never a guess. A room not marked is not known: its measure is left out, with why (its rules need
review)."""

WORK = "in_work_area"
NOT_MARKED = "whether {name} is in the work area isn't marked (Gordium: Work area)"
ROOM_ON_NO_STORY = "{names}, on no story read, may be in the work area and on this story"
# a door or a story holds no mark of its own: the rooms not marked are named, the mark being each room's (review round
# 2 of part c3: the door's reason pointed the architect at the door, which can't hold it)
ROOMS_NOT_MARKED = ("whether {name} is in the work area depends on its rooms, and {rooms} {be} marked (Gordium: "
                    "Work area, on each room)")
ACROSS = ("whether the dead end of {name} is in the work area: it runs through corridor rooms marked in it and "
          "out of it, a person checks")
UNMARKED = "room_ids_unmarked"          # a door's or story's `more`: the rooms its ask is set on (panel_data.causes)
# a space's `more`: the separate exits it reaches ({"count": n}, or {"why": ...} where that isn't shown:
# model_measurement/routes _separate), and the story's figure over its rooms (EBCNYS 804.5.1.1)
SEPARATE = "separate_exits_reached"
STORY_EXITS = "story_rooms_exits_reached"
# a part's `more` for a measure no mark settles (every room it rests on is marked, and they disagree): its ask is a
# person's check, never a mark on rooms already marked (review round 2 of 804.8; panel_data.causes)
PERSON_CHECK_MARK = "a_person_checks"


def _not_marked(part: dict, measure: str, names: list, ids: list) -> str:
    """The reason a door's or story's work area isn't known, naming its rooms not marked, and those rooms' ids in its
    `more`, so the architect's card opens the mark on them, never on the door or level (review round 3 of part c3)."""
    part.setdefault("more", {})[measure] = {UNMARKED: list(ids)}
    shown = names[:6]
    rooms = (", ".join(shown) + " and others" if len(names) > 6 else
             ", ".join(shown[:-1]) + " and " + shown[-1] if len(shown) > 1 else shown[0] if shown else "")
    return ROOMS_NOT_MARKED.format(name=part.get("name") or part["id"], rooms=rooms,
                                   be="aren't" if len(names) > 1 else "isn't")
NO_STORY_FIGURE = "the {what} of the story of {name} isn't measured ({why})"
# the story's figures a room's rule reads, each as the room's own measure
FROM_STORY = {"space_story_travel_distance": ("egress_travel_distance", "longest travel distance"),
              "space_story_exit_count": ("story_exit_count", "exits")}


# the story's figures a corridor's rule reads (804.8 exception 1, and the Building Code's 1020.5, through 1006.3.4:
# whether the story surely needs two exits), copied once design_checker has worked out the occupant loads
# (corridor_story_figures)
TO_CORRIDOR = {"corridor_story_occupant_load": ("story_occupant_load", "design occupant load"),
               "corridor_story_rooms_exit_directly_outside": ("story_rooms_exit_directly_outside",
                                                              "rooms' exits directly outside"),
               "corridor_story_dwelling_units": ("story_dwelling_units", "count of dwelling units"),
               "corridor_story_first_above_or_below_grade": ("story_first_above_or_below_grade",
                                                             "place (first story above or below grade plane)"),
               "corridor_story_second_above_grade_plane": ("story_second_above_grade_plane",
                                                           "place (second story above grade plane)"),
               "corridor_story_fourth_or_higher": ("story_fourth_or_higher_above_grade_plane",
                                                   "place (fourth story above grade plane or higher)")}
STANDING = ("confirm", "architect_stated", "rests_on")


def corridor_story_figures(parts: dict) -> None:
    """Each corridor's TO_CORRIDOR measures, in place, from the story it is on: the value, or the two readings a rule
    must comply under both of, with its standing (a reading to confirm, the architect's statement, what it rests on)
    and what it waits on (`more`: the rooms whose function isn't stated, which the architect's card opens); where the
    story's isn't measured, its reason. Run after the occupant loads are worked out (design_checker/egress.py)."""
    stories = {sp["id"]: sp for sp in parts.get("story") or [] if isinstance(sp, dict) and "id" in sp}
    for c in parts.get("corridor") or []:
        if not isinstance(c, dict):
            continue
        story = stories.get(c.get("within"))
        for mine, (theirs, what) in TO_CORRIDOR.items():
            for key in ("measures", "readings", "more") + STANDING:   # run again: never an earlier figure's left
                if isinstance(c.get(key), dict):
                    c[key].pop(mine, None)
            if story is None:
                c["not_measured"][mine] = NO_STORY_FIGURE.format(name=c.get("name") or c["id"], what=what,
                                                                 why="its story isn't read")
                continue
            if theirs in story["measures"]:
                c["measures"][mine] = story["measures"][theirs]
                c["not_measured"].pop(mine, None)
            elif theirs in (story.get("readings") or {}):
                c.setdefault("readings", {})[mine] = [dict(r) for r in story["readings"][theirs]]
            if theirs in story["not_measured"]:
                c["not_measured"][mine] = story["not_measured"][theirs]
            elif mine not in c["measures"]:
                c["not_measured"][mine] = NO_STORY_FIGURE.format(name=c.get("name") or c["id"], what=what,
                                                                 why="it isn't worked out")
            for key in STANDING:
                if isinstance(story.get(key), dict) and theirs in story[key]:
                    c.setdefault(key, {})[mine] = story[key][theirs]
            if isinstance((story.get("more") or {}).get(theirs), dict):
                c.setdefault("more", {})[mine] = dict(story["more"][theirs])


def _base(part_id: str) -> str:
    """A part's room id: a room read two ways (an exit passageway marked corridor) carries its reading in brackets."""
    return part_id.split(" (")[0]


def _put(part: dict, measure: str, value, why: str) -> None:
    if isinstance(value, bool):
        part["measures"][measure] = value
    else:
        part["not_measured"][measure] = why


def annotate(parts: dict, description: dict) -> None:
    """Each part's work-area measures, in place: space_in_work_area and corridor_in_work_area as the room is marked;
    moe_door_in_work_area yes where a room either side is marked in it, no where every room side is marked not (a
    door to outside: its one room), else not known; story_has_work_area yes where a room on the story is marked in
    it, no where every room on it is marked not, else not known; and each space's story figures (FROM_STORY)."""
    def listed(key):                     # a description list that isn't a list reads as none, never a crash
        got = description.get(key) if isinstance(description, dict) else None
        return got if isinstance(got, list) else []
    rooms = {r["id"]: r for r in listed("rooms") if isinstance(r, dict) and isinstance(r.get("id"), str)}
    marked = {rid: r.get(WORK) for rid, r in rooms.items() if isinstance(r.get(WORK), bool)}
    stories = {sp["id"]: sp for sp in parts.get("story") or [] if isinstance(sp, dict)}
    for p in parts.get("space") or []:
        rid = _base(p["id"])
        _put(p, "space_in_work_area", marked.get(rid), NOT_MARKED.format(name=p.get("name") or rid))
        story = stories.get(p.get("within"))
        for mine, (theirs, what) in FROM_STORY.items():
            if story is not None and theirs in story["measures"]:
                p["measures"][mine] = story["measures"][theirs]
                # the story figure's standing comes with it: a reading to confirm, the architect's statement, what it
                # rests on (review round 1 of part c3: a pass on a story figure resting on Gordium's reading of a
                # closet served through its room was a plain pass here)
                for key in ("confirm", "architect_stated", "rests_on"):
                    if isinstance(story.get(key), dict) and theirs in story[key]:
                        p.setdefault(key, {})[mine] = story[key][theirs]
            else:
                why = (story or {}).get("not_measured", {}).get(theirs) or "its story isn't read"
                p["not_measured"][mine] = NO_STORY_FIGURE.format(name=p.get("name") or rid, what=what, why=why)
    for c in parts.get("corridor") or []:
        rid = _base(c["id"])
        # a dead end is in the work area where every corridor room it runs through is marked in it, out of it only
        # where every one is marked out; through rooms marked both ways, not known (how much of it 804.8, "dead-end
        # corridors in any work area", holds isn't Gordium's to say). Review round 1 of 804.8: a dead end drawn
        # across two rooms, its closed end in the one marked out, was not applicable, and the room in it passed
        crossed = ((c.get("more") or {}).get("dead_end") or {}).get("rooms")
        along = [r for r in crossed if isinstance(r, str)] if isinstance(crossed, list) and crossed else [rid]
        said = [marked.get(r) for r in along]
        if all(v is True for v in said):
            _put(c, "corridor_in_work_area", True, "")
        elif all(v is False for v in said):
            _put(c, "corridor_in_work_area", False, "")
        elif True in said and False in said:            # across the line, whatever the rooms not marked say (round 4)
            _put(c, "corridor_in_work_area", None, ACROSS.format(name=c.get("name") or rid))
            c.setdefault("more", {})["corridor_in_work_area"] = {PERSON_CHECK_MARK: True}
        elif len(along) == 1:
            _put(c, "corridor_in_work_area", None, NOT_MARKED.format(name=c.get("name") or rid))
        else:
            unmarked = [r for r in along if r not in marked]
            _put(c, "corridor_in_work_area", None,
                 _not_marked(c, "corridor_in_work_area", [(rooms.get(r) or {}).get("name") or r for r in unmarked],
                             unmarked).replace("depends on its rooms", "depends on the rooms its dead end runs through"))
    doors = {d["id"]: d for d in listed("doors") if isinstance(d, dict) and isinstance(d.get("id"), str)}
    for d in parts.get("means_of_egress_door") or []:
        given = (doors.get(d["id"]) or {}).get("sides")
        sides = [s for s in given if isinstance(s, str) and s in rooms] if isinstance(given, list) else []
        said = [marked.get(s) for s in sides]
        value = True if True in said else False if sides and all(v is False for v in said) else None
        unmarked = [s for s in sides if s not in marked]
        if value is None:
            _put(d, "moe_door_in_work_area", value,
                 _not_marked(d, "moe_door_in_work_area", [rooms[s].get("name") or s for s in unmarked], unmarked)
                 if unmarked else f"the rooms either side of {d.get('name') or d['id']} aren't known")
        else:
            _put(d, "moe_door_in_work_area", value, "")
    # a room on no story (off the plan, its level not one of the stories) that may be in the work area: any story may
    # hold it, so none is "no work area" (review round 3 of the unplaced Rooms PR)
    floating = [str(r.get("name") or rid) for rid, r in rooms.items()          # (a level or a name of any kind:
                if not (isinstance(r.get("level"), str) and r["level"] in stories)   # never a crash)
                and marked.get(rid) is not False]
    for sp in stories.values():
        here = [rid for rid, r in rooms.items() if r.get("level") == sp["id"]]
        said = [marked.get(rid) for rid in here]
        value = True if True in said else False if here and all(v is False for v in said) else None
        unmarked = [rid for rid in here if rid not in marked]
        if value is False and floating:
            _put(sp, "story_has_work_area", None, ROOM_ON_NO_STORY.format(names=", ".join(sorted(floating))))
        elif value is None:
            _put(sp, "story_has_work_area", value,
                 _not_marked(sp, "story_has_work_area", [rooms[r].get("name") or r for r in unmarked], unmarked)
                 if unmarked else f"no room is drawn on {sp.get('name') or sp['id']}")
        else:
            _put(sp, "story_has_work_area", value, "")
        exits = {_base(q["id"]) for q in parts.get("space") or [] if isinstance(q, dict) and isinstance(q.get("id"), str)
                 and (q.get("measures") or {}).get("space_is_exit") is True}
        owned = sorted(rooms[r].get("name") or r for r in here if (rooms[r].get("use") in ("corridor", "lobby")
                       or r in exits) and rooms[r].get("unit") not in (None, ""))   # (an exit room one unit's own,
        # a private stair or back hall marked an exit, lent to the others: #351's confirming skeptic)
        if owned:                                      # round 4: a corridor marked one dwelling unit's own hall lent its
            _put(sp, STORY_EXITS, None,                # exits to another unit's rooms (BCNYS 1016.2.1, "without passing
                 f"{', '.join(owned)} is marked a dwelling unit's own, so whether the other rooms on the story reach "
                 "two exits without passing through that unit isn't shown (BCNYS 1016.2.1)")   # through ... units")
            continue
        _work_area_exits(sp, [r for r in here if rooms[r].get("use") != "corridor"], parts, marked, rooms)
        if STORY_EXITS in sp["measures"] and any(rooms[r].get("use") == "corridor" for r in here):
            said = (sp.get("rests_on") or {}).get(STORY_EXITS)          # what a figure of two rests on, shown with
            sp.setdefault("rests_on", {})[STORY_EXITS] = " ".join(     # the answer (no tenant mark: the coordinator)
                x for x in (said, SHARED_HALLS) if x)


SHARED_HALLS = ("Gordium's reading, to confirm: the rooms marked corridor with no Gordium: Unit mark are counted as "
                "shared, so each room reaches its exits along them without passing through another tenant's or dwelling "
                "unit's space (BCNYS 1016.2.1); mark a tenant's or a unit's own corridor with Gordium: Unit if it isn't.")


# what a stair's door out derived from the model was derived at (DERIVED_DOORS's {ground}): the stated flat ground
# (routes._discharging's words for it), or the finished ground the model gives just outside the door (GOD-243) and
# over its landing, read at places 2 in apart (GOD-246: GroundReader.Grid, so a narrower gap may be missed; said here so
# the architect sees the limit, not only the format)
GROUND_STATED = "the ground stated, stated"
LANDING_READ = ("and over its {length} in landing, checked every 2 in, so a hole or trench narrower than about 3 in may "
                "be missed")


def door_ground(where: bool, length: int = 44) -> str:
    """DERIVED_DOORS's {ground} for the doors derived by their own ground: every one (`where` False) or only where the
    model gives one, its landing `length` in (BCNYS 1010.1.5: 44, or 36 in for Groups R-3 and U, GOD-249)."""
    read = LANDING_READ.format(length=length)
    return (f"where the model gives one, the finished ground just outside it {read}" if where
            else f"the finished ground the model gives just outside it {read}")


DOOR_GROUND = door_ground(False)
DOOR_GROUND_WHERE = door_ground(True)

# a stair's door out its landing alone keeps from being taken to be at grade (GOD-249): the stair's reason, where it
# stays untraced. A lawn at R401.3's 5 percent is the common case: no compliant landing (1010.1.4's 2 percent; RCNYS
# R318.3's too), so it stays refused, and the architect is told why and what to do.
LANDING_FALLS = ("{door} isn't taken to be at grade: the ground over its {length} in landing is more than 1/2 in under "
                 "its floor or the bottom of its opening once an exterior landing's 2 percent fall is allowed (BCNYS "
                 "1010.1.4, 1010.1.5): a drop, a pit, or ground graded away faster than 2 percent, such as a lawn at "
                 "RCNYS R401.3's 5 percent. Draw the landing (sloped 2 percent at most), or mark the door Gordium: Exit, "
                 "Exterior door at discharge, if it is one")
# why the 44 in landing is read though every group stated is R-3 or U (GOD-249): the stated groups and the model disagree
LONG_UNITS = ("Landing read at 44 in, not 36 in: {groups} stated, but the model shows {n} dwelling units, and a "
              "building with more than two is Group R-2 (BCNYS 310.3, 310.4), whose landings outside a unit are 44 in")
LONG_MARKS = ("Landing read at 44 in, not 36 in: one unit mark's name is on several stories, so Gordium can't tell "
              "whether the building holds more than two dwelling units (BCNYS 310.3)")
LONG_DECIDED = ("Landing read at 44 in, not 36 in: Gordium reads 36 in only where its code decision settles the "
                "building at two dwelling units or fewer (BCNYS 310.4), and here it says: {why}")
LONG_ACCESSORY = ("Landing read at 44 in, not 36 in: accessory occupancies are stated, and each is classified by its own group (BCNYS "
                  "508.2.1), which the occupancy groups listed may not name")


DERIVED_DOORS = ("Gordium's reading, to confirm: {names} taken to discharge by {its} worked out from the model, not "
                 "marked (an unmarked door from the stair's room straight outside, its floor at {ground}); mark {each} "
                 "Gordium: Exit, Exterior door at discharge, if it is one.")


def _work_area_exits(sp: dict, here: list, parts: dict, marked: dict, rooms: dict) -> None:
    """The story's STORY_EXITS, in place: the fewest separate and distinct exits any room on it reaches (EBCNYS
    804.5.1.1: "Only one exit is required from buildings and stories ... of the following occupancies"; 804.5.1: "Every
    story ... on which there is a work area ... shall be provided with the minimum number of exits", and BCNYS 1006.3:
    "All spaces located on a story ... shall have access to the required number of separate and distinct exits": every
    room on the story, in the work area or not, review of 804.5.1.1). Its rooms: those drawn on the story, not marked
    corridor, never a room that is itself an exit (space_is_exit). Not measured where any of them has no figure (its
    reach not two, not shown to lead out, not shown apart, its routes not worked out, a room not read: never left
    out), or where it has none (never a figure over no rooms)."""
    spaces = {}
    for p in parts.get("space") or []:
        if isinstance(p, dict) and isinstance(p.get("id"), str):
            spaces.setdefault(_base(p["id"]), []).append(p)
    counts, derived, leans = [], [], []
    for rid in here:
        mine = spaces.get(rid) or []
        if mine and all(p["measures"].get("space_is_exit") is True for p in mine):
            continue                                       # an exit itself, not a room exits serve
        name = (rooms[rid].get("name") or rid)
        got = [((p.get("more") or {}).get(SEPARATE) or {}) for p in mine]
        if not got or any(not isinstance(g.get("count"), int) for g in got):
            why = next((g.get("why") for g in got if g.get("why")), None)
            if why is None:                                # its own reason: the room's exit count's, if any
                why = next((p["not_measured"].get("space_exit_count") for p in mine
                            if (p.get("not_measured") or {}).get("space_exit_count")), None) or "it isn't measured"
            _put(sp, STORY_EXITS, None, f"whether {name} reaches two separate exits isn't shown ({why})")
            return
        counts += [g["count"] for g in got]
        derived += [(n, g.get("ground")) for g in got for n in g.get("derived") or []]
        leans += [w for g in got for w in g.get("readings") or []]
    if not counts:
        _put(sp, STORY_EXITS, None, f"no room other than corridors and exits is drawn on {sp.get('name') or sp['id']}")
        return
    sp["measures"][STORY_EXITS] = min(counts)
    if derived:                                       # (merge train 2: resting on a stair's derived door out, said)
        names = sorted({n for n, _ in derived})
        sp.setdefault("rests_on", {})[STORY_EXITS] = DERIVED_DOORS.format(
            names=(", ".join(names[:-1]) + " and " + names[-1] + " are") if len(names) > 1 else f"{names[0]} is",
            its="their doors out" if len(names) > 1 else "its door out", each="each" if len(names) > 1 else "it",
            ground=next((g for _, g in derived if g), GROUND_STATED))
    if leans:                                         # (1028 round 2, #370: resting on a reading of the trace, a
        said = (sp.get("rests_on") or {}).get(STORY_EXITS)   # stair through the level or by plan alone, said)
        sp.setdefault("rests_on", {})[STORY_EXITS] = "; ".join(x for x in (said, *sorted(set(leans))) if x)
