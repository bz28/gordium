"""What a click writes: the marks and their new text, worked out here so Revit's side only writes them. Nothing is
written but by a click, and each click is one undo."""
import copy

from . import stage1, stated, tables

USE, FACTS, GROUP, NOT_ROOMS, OCCUPANCY = "use", "facts", "group", "not_rooms", "occupancy"
PROJECT = "project"


def writes(read: dict, action: dict) -> dict:
    do = {"use": _use, "fact": _fact, "group": _group, "not_rooms": _not_rooms, "several": _several}.get(action.get("do"))
    if do is None:
        raise ValueError(f"no such action: {action.get('do')}")
    undo, got = do(read, action)
    return {"undo": undo, "writes": [{"element": e, "mark": m, "text": t} for e, m, t in got]}


def _several(read, action):
    """Text typed and the click that came after it: each worked out from what the one before wrote, all in one undo."""
    read, last, name = copy.deepcopy(read), {}, ""
    for one in action["actions"]:
        got = writes(read, one)
        name = got["undo"]
        for w in got["writes"]:
            on = read.setdefault("building", {}) if w["element"] == PROJECT else next(r for r in read["rooms"] if r["id"] == w["element"])
            on[w["mark"]] = last[w["element"], w["mark"]] = w["text"]
    return name, [(e, m, t) for (e, m), t in last.items()]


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
