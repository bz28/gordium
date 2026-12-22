"""What a click writes: the marks and their new text, worked out here so Revit's side only writes them. Nothing is
written but by a click, and each click is one undo."""
import copy

from . import connect_rooms, exit_limits, fire_protection, mixed_use, occupant_count, stage1, stated, tables

USE, FACTS, GROUP, NOT_ROOMS, OCCUPANCY, MIXED = "use", "facts", "group", "not_rooms", "occupancy", "mixed_use"
PROJECT = "project"


def writes(read: dict, action: dict) -> dict:
    do = {"use": _use, "fact": _fact, "group": _group, "not_rooms": _not_rooms, "mixed": _mixed, "fire": fire_protection.writes, "occupants": _occupants, "exit": _exit, "connect": connect_rooms.writes, "several": _several}.get(action.get("do"))
    if do is None:
        raise ValueError(f"no such action: {action.get('do')}")
    undo, got = do(read, action)
    return {"undo": undo, "writes": [{"element": e, "mark": m, "text": t} for e, m, t in got]}


def _several(read, action):
    """Text typed and the click that came after it: each worked out from what the one before wrote, all in one undo."""
    read, last, name, numbered = copy.deepcopy(read), {}, "", set()
    for one in action["actions"]:
        if one.get("do") == "mixed" and one.get("key") == "story":
            numbered.add(one.get("level"))
        # a floor's number typed, then a click on one of its basement ticks: once the number isn't 0 the tick means
        # nothing, and it is let go rather than losing the number with it
        if one.get("do") == "mixed" and one.get("key") == "basement" and one.get("level") in numbered and _lapsed(read, one):
            continue
        got = writes(read, one)
        name = got["undo"]
        for w in got["writes"]:
            on = connect_rooms.element(read, w["element"])[0] if w["mark"] == connect_rooms.CONNECT \
                else read.setdefault("building", {}) if w["element"] == PROJECT else next(r for r in read["rooms"] if r["id"] == w["element"])
            on[w["mark"]] = last[w["element"], w["mark"]] = w["text"]
    return name, [(e, m, t) for (e, m), t in last.items()]


def _lapsed(read: dict, tick: dict) -> bool:
    """A tick of one of 202's tests, well formed, for a level that isn't given as 0 (any more)."""
    level = next((l for l in read["levels"] if l["id"] == tick.get("level")), None)
    if level is None or tick.get("value") not in [t["id"] for t in mixed_use.basement_tests()] or not isinstance(tick.get("on"), bool):
        return False
    name = level["name"].replace(";", ",").replace(":", " ").strip()
    return mixed_use.picks((read.get("building") or {}).get(MIXED)).get(name, {}).get("story") != 0


def _rooms(read: dict, action: dict) -> list[dict]:
    by = {r["id"]: r for r in read["rooms"]}
    missing = [i for i in action["rooms"] if i not in by]
    if missing or not action["rooms"]:
        raise ValueError("that room isn't in the model any more: check again")
    return [by[i] for i in action["rooms"]]


def _use(read, action):
    """Confirms a use, or takes it back (use: null). `uses`: one for each room, when they differ."""
    rooms = _rooms(read, action)
    uses = action.get("uses") or [action.get("use")] * len(rooms)
    if len(uses) != len(rooms) or any(u is not None and u not in tables.uses() for u in uses):
        raise ValueError("no such use")
    return ("Confirm room use" if any(uses) else "Take back room use",
            [(r["id"], USE, tables.uses()[u].label if u else "") for r, u in zip(rooms, uses)])


def _fact(read, action):
    key, value = action["key"], action.get("value")
    fact = tables.facts().get(key)
    if fact is None or value is not None and stated.value_of(fact, value) is None:
        raise ValueError(f"{fact['short'] if fact else key}: {value} isn't an answer")
    def kept(text, scope):
        facts = stated.read(text, scope)
        facts[key] = None if value is None else stated.value_of(fact, value)
        return stated.write(facts)
    return fact["short"], _facts(read, action, fact, kept)


def _facts(read, action, fact, kept):
    if fact["scope"] == "building":
        return [(PROJECT, FACTS, kept((read.get("building") or {}).get("facts"), "building"))]
    return [(r["id"], FACTS, kept(r.get("facts"), "room")) for r in _rooms(read, action)]


def _group(read, action):
    """Approves a group, or takes it back. The Room's own Occupancy says it too, so the schedule does, unless the architect
    typed something else there: that is left as it is, and the pane shows both."""
    rooms = _rooms(read, action)
    groups = action.get("groups") or [action.get("group")] * len(rooms)
    if len(groups) != len(rooms) or any(g is not None and g not in tables.all_groups() for g in groups):
        raise ValueError("no such group")
    out = []
    for r, g in zip(rooms, groups):
        out.append((r["id"], GROUP, g or ""))
        if (r.get("occupancy") or "") in ("", r.get("group") or ""):                   # blank, or what an approval wrote
            out.append((r["id"], OCCUPANCY, g if g in tables.groups() else ""))
    return "Approve occupancy group" if any(groups) else "Take back occupancy group", out


def _not_rooms(read, action):
    names = {l["id"]: l["name"] for l in read["levels"]}
    now = {s["id"]: s for s in read.get("empty_areas") or []}
    spaces = [now[i] for i in action["spaces"] if i in now and now[i].get("at")]
    if not spaces or any(i not in now for i in action["spaces"]):
        raise ValueError("that space isn't in the model any more: check again")
    have = (read.get("building") or {}).get("not_rooms") or ""
    new = [f"{names[s['level']].replace(';', ',')}@{s['at'][0]:.2f},{s['at'][1]:.2f},{s['area_sf']:.1f}" for s in spaces]
    return "Not a room", [(PROJECT, NOT_ROOMS, "; ".join(filter(None, [have, *new])))]


def _mixed(read, action):
    """Step 03: a story's approach (saved, or taken back with null), its main group, its number above grade plane, the tests
    of 202 ticked for a floor given as 0, its floor area when the walls don't give it, or that a level with rooms only in
    another phase has none in the finished building (rooms: none). Kept by level name in one mark on Project Information (mixed_use.picks)."""
    key, value = action.get("key"), action.get("value")
    if key == "rooms":
        level = next(({"name": p["level"]} for p in mixed_use.other_phase_levels(read) or [] if p["id"] == action.get("level")), None)
    else:
        level = next((l for l in read["levels"] if l["id"] == action.get("level")), None)
    if level is None:
        raise ValueError("that level isn't in the model any more: check again")
    if key == "approach" and value not in (None, *mixed_use.APPROACHES) or key == "main" and value not in (None, *tables.groups()) \
            or key in ("area", "story") and value is not None and not (str(value).isascii() and str(value).isdecimal() and len(str(value)) <= 9 and (int(value) > 0 or key == "story")) \
            or key == "rooms" and value not in (None, "none") or key not in ("approach", "main", "area", "story", "basement", "rooms"):
        raise ValueError(f"{key}: {value} isn't an answer")
    all_ = mixed_use.picks((read.get("building") or {}).get(MIXED))
    name = level["name"].replace(";", ",").replace(":", " ").strip()
    mine = all_.setdefault(name, {})
    if key == "basement":
        # one test of 202 ticked (on: true) or unticked (on: false) for a floor given as 0. The other ticks are the mark's
        # own as it is read now, never the pane's: a click on a pane not yet redrawn can't bring back a tick taken off
        ids = [t["id"] for t in mixed_use.basement_tests()]
        if mine.get("story") != 0 or value not in ids or not isinstance(action.get("on"), bool):
            raise ValueError("basement: that isn't an answer for this floor")
        value = [i for i in ids if (action["on"] if i == value else i in (mine.get("basement") or []))] or None
    elif key == "story" and (None if value is None else int(value)) != mine.get("story"):
        mine.pop("basement", None)          # another number, or none: the tests ticked for a basement don't carry over
    mine[key] = int(value) if key in ("area", "story") and value is not None else value
    undo = {"approach": "Save mixed-use approach" if value else "Take back mixed-use approach", "main": "Main group", "area": "Story area",
            "story": "Story above grade plane", "basement": "Basement tests (202)", "rooms": "No occupied rooms on a floor"}[key]
    return undo, [(PROJECT, MIXED, mixed_use.write_picks(all_))]


def _occupants(read, action):
    """Step 05: the occupant load schedule made, or its counts brought up to date (occupant_count.writes)."""
    return occupant_count.writes(read, stage1.check(read))


def _exit(read, action):
    """Step 06: a room's point, its "unoccupied" tick or its "each way leads to a different exit" tick, kept in one mark
    on Project Information (exit_limits.picks)."""
    return exit_limits.write(read, action, stage1.check(read)["exits"])
