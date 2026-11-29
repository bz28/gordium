"""The work area of work on an existing building, on the route parts (the 2025 Existing Building Code of New York
State, part c3 of docs/decisions/2026-11-29_ny_existing_building_code.md): which rooms, corridors and doors are in it,
as the architect marks each room (the description's rooms[].in_work_area, Revit's Gordium: Work area), whether a story
has any, and the two story figures a room's rule reads beside its own (the story's longest travel distance and its
exits, the bounds 804.6.1.1 is read against). Plain code over the description and the parts already measured: no
geometry of its own, never a guess. A room not marked is not known: its measure is left out, with why (its rules need
review)."""

WORK = "in_work_area"
NOT_MARKED = "{name}: whether it is in the work area isn't marked (Gordium: Work area)"
# a door or a story holds no mark of its own: the rooms not marked are named, the mark being each room's (review round
# 2 of part c3: the door's reason pointed the architect at the door, which can't hold it)
ROOMS_NOT_MARKED = ("{name}: whether it is in the work area depends on its rooms, and {rooms} {be} marked (Gordium: "
                    "Work area, on each room)")
UNMARKED = "room_ids_unmarked"          # a door's or story's `more`: the rooms its ask is set on (panel_data.causes)


def _not_marked(part: dict, measure: str, names: list, ids: list) -> str:
    """The reason a door's or story's work area isn't known, naming its rooms not marked, and those rooms' ids in its
    `more`, so the architect's card opens the mark on them, never on the door or level (review round 3 of part c3)."""
    part.setdefault("more", {})[measure] = {UNMARKED: list(ids)}
    shown = names[:6]
    rooms = (", ".join(shown) + " and others" if len(names) > 6 else
             ", ".join(shown[:-1]) + " and " + shown[-1] if len(shown) > 1 else shown[0] if shown else "")
    return ROOMS_NOT_MARKED.format(name=part.get("name") or part["id"], rooms=rooms,
                                   be="aren't" if len(names) > 1 else "isn't")
NO_STORY_FIGURE = "{name}: its story's {what} isn't measured ({why})"
# the story's figures a room's rule reads, each as the room's own measure
FROM_STORY = {"space_story_travel_distance": ("egress_travel_distance", "longest travel distance"),
              "space_story_exit_count": ("story_exit_count", "exits")}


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
        _put(c, "corridor_in_work_area", marked.get(rid), NOT_MARKED.format(name=c.get("name") or rid))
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
                 if unmarked else f"{d.get('name') or d['id']}: the rooms either side aren't known")
        else:
            _put(d, "moe_door_in_work_area", value, "")
    for sp in stories.values():
        here = [rid for rid, r in rooms.items() if r.get("level") == sp["id"]]
        said = [marked.get(rid) for rid in here]
        value = True if True in said else False if here and all(v is False for v in said) else None
        unmarked = [rid for rid in here if rid not in marked]
        if value is None:
            _put(sp, "story_has_work_area", value,
                 _not_marked(sp, "story_has_work_area", [rooms[r].get("name") or r for r in unmarked], unmarked)
                 if unmarked else f"{sp.get('name') or sp['id']}: no room is drawn on it")
        else:
            _put(sp, "story_has_work_area", value, "")
