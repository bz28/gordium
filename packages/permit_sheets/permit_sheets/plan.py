"""The life-safety plan's content: each floor's rooms, stairs, escape-opening tags and exit door, from the interior
description, each tag's result from the check. Plain code, no AI; it draws and labels, it never checks anything (the
way out shown is a schematic, labelled so: no rule checks a route).

What the interior description can't place is said, never drawn as if it were known (docs/permit_sheets/plan.md):
windows and doors have no position in plan (each is drawn in its own elevation), so escape openings are tagged in
their room and the exit door is named; rooms that overlap on one floor have no place in the house, so they are drawn
apart; a room with no outline or floor elevation is listed; a list left out (no `stairs`) is "not read", never none.
"""

from shapely.geometry import Polygon

from design_checker import present
from model_measurement.interior.read import flights_given

from . import words
from .words import worst

# the stairs found only (`stairs_found`: the model doesn't say they are every stair), drawn, and said so
FOUND_ONLY = "Stairs: the stairs found are drawn, but the drawing doesn't say they are every stair"

TO_INCHES = {"in": 1.0, "ft": 12.0, "mm": 1 / 25.4, "m": 1000 / 25.4}


def _poly(points, k):
    try:
        p = Polygon([(float(x) * k, float(y) * k) for x, y in points])
    except (TypeError, ValueError):
        return None
    return p if p.is_valid and p.area > 0 else None


def _door_lines(got: dict, interior: dict) -> list[dict]:
    """The exit door(s), each with its result (the most cautious of its rows), or the statement of what wasn't read.
    "Not read" is judged from what the check read (its measured parts), never the description's key: a `doors` list
    left out or malformed is "not read", never "none marked"."""
    parts = (got["measured"] or {}).get("parts") or {}
    doors = interior.get("doors")
    if parts.get("egress_door") is None or not isinstance(doors, list):
        return [{"text": "Exit door: not read from the drawing", "status": present.REVIEW}]
    xs = [x for law in got["laws"] for x in law["items"] if (x["item"].get("part") or {}).get("part") == "egress_door"]
    exits = [d for d in doors if isinstance(d, dict) and d.get("exit") is True]
    if not exits:
        return [{"text": "Exit door: none marked", "status": worst(x["status"] for x in xs
                                                                   if (x["item"]["part"] or {}).get("id") is None)}]
    out = []
    for d in exits:
        mine = [x["status"] for x in xs if x["item"]["part"].get("id") == d.get("id")]
        out.append({"text": f"Exit door {str(d.get('id')).upper()}: {d.get('name') or d.get('id')} "
                            "(its place in the plan isn't given in the drawing)", "status": worst(mine)})
    return out


def levels(got: dict, schedule: list[dict]) -> dict:
    """{"levels": [{elevation, rooms, stairs, apart}], "undrawn": rooms that can't be drawn, "notes", "doors"}."""
    interior = got["interior"] or {}
    k = TO_INCHES.get(interior.get("units"), 1.0)
    tags = {}
    for s in schedule:
        tags.setdefault(s.get("Room id"), []).append(s)
    by_level, undrawn, notes = {}, [], []
    sleeping = {r["id"] for r in ((got["measured"] or {}).get("parts") or {}).get("sleeping_room") or []}
    for r in interior.get("rooms") or []:
        if not isinstance(r, dict):
            continue
        room = {"id": r.get("id"), "name": r.get("name") or r.get("id"), "sleeping": r.get("sleeping") is True,
                "checked": r.get("id") in sleeping, "tags": tags.get(r.get("id"), [])}
        poly = _poly(r.get("floor") or [], k) if isinstance(r.get("floor"), list) else None
        elev = r.get("floor_elevation")
        if poly is None or type(elev) not in (int, float):
            undrawn.append(room)
            continue
        room["poly"] = poly
        by_level.setdefault(round(float(elev) * k, 6), []).append(room)
    # stairs read or not: from what the check read (its measured parts), never the description's key
    read_stairs = ((got["measured"] or {}).get("parts") or {}).get("stair")
    stairs = flights_given(interior) if read_stairs is not None else None
    if read_stairs is None:
        notes.append({"text": "Stairs: not read from the drawing", "status": present.REVIEW})
    elif "stairs" not in interior and interior.get("stairs_found"):
        notes.append({"text": FOUND_ONLY, "status": present.REVIEW})
    elif not read_stairs:
        notes.append({"text": "No stairs in the drawing", "status": None})
    stair_rows = [x for law in got["laws"] for x in law["items"] if (x["item"].get("part") or {}).get("part") == "stair"]
    out = []
    for elev in sorted(by_level):
        rooms = by_level[elev]
        apart = any(a["poly"].intersection(b["poly"]).area > 1e-6 for i, a in enumerate(rooms) for b in rooms[i + 1:])
        out.append({"elevation": elev, "rooms": rooms, "stairs": [], "apart": apart})
    for s in stairs or []:
        if not isinstance(s, dict):
            continue
        try:
            nos = [[(float(a[0]) * k, float(a[1]) * k, float(a[2]) * k), (float(b[0]) * k, float(b[1]) * k,
                                                                          float(b[2]) * k)]
                   for a, b in s["nosings"]]
            foot = float(s["bottom_elevation"]) * k
        except (KeyError, TypeError, ValueError, IndexError):
            notes.append({"text": f"Stair {s.get('name') or s.get('id')}: can't be drawn from the drawing",
                          "status": present.REVIEW})
            continue
        status = worst(x["status"] for x in stair_rows if x["item"]["part"].get("id") == s.get("id"))
        stair = {"id": s.get("id"), "name": s.get("name") or s.get("id"), "nosings": nos, "status": status}
        top = nos[-1][0][2]
        placed = False
        for lv in out:
            if lv["apart"]:
                continue
            if abs(lv["elevation"] - foot) < 0.5:
                lv["stairs"].append({**stair, "way": "UP"})
                placed = True
            elif abs(lv["elevation"] - top) < 0.5:
                lv["stairs"].append({**stair, "way": "DN"})
                placed = True
        if not placed:
            notes.append({"text": f"Stair {stair['name']}: no floor drawn at its foot or head to show it on",
                          "status": status})
    # what the check read (its measured parts), never the description's keys: a list left out or malformed is "not
    # read", never "none"
    parts = (got["measured"] or {}).get("parts") or {}
    rooms_read = parts.get("sleeping_room") is not None
    if parts.get("emergency_escape_opening") is None:
        notes.insert(0, {"text": "Escape openings: not read from the drawing", "status": present.REVIEW})
    if not rooms_read:
        notes.insert(0, {"text": "Rooms: not read from the drawing", "status": present.REVIEW})
    # an escape opening the schedule lists whose room is on no floor drawn here (its room not read, or unknown):
    # named in the notes with its result, never dropped from the plan
    known = {r["id"] for lv in out for r in lv["rooms"]} | {r["id"] for r in undrawn}
    for s in schedule:
        if not s.get("statement") and s.get("Room id") not in known:
            notes.append({"text": f"{tag_words(s)} (in {s.get('Room') or 'a room not read'}, not on this plan)",
                          "status": s["status"], "tag": True})
    return {"levels": out, "undrawn": undrawn, "notes": notes, "doors": _door_lines(got, interior),
            "rooms_read": rooms_read}


def tag_words(row: dict, short: bool = False) -> str:
    """An escape opening's tag: its mark (the schedule's) and its result; `short` leaves out its name (on the plan,
    where the schedule names it)."""
    if row["Mark"] == "-":
        return (f"No escape opening marked: {row['Result']}" if row["Opening"] == "none marked"
                else f"{row['Opening'].capitalize()}: {row['Result']}")
    return f"{row['Mark']}: {row['Result']}" if short else f"{row['Mark']} {row['Opening']}: {row['Result']}"



# ---- a Building Code building's floors (rooms on levels, exits at their place, the routes' figures) ----------------

def _ring(points, k):
    """A ring of [x, y] points as a polygon in inches, or None (not a ring this can draw)."""
    if not isinstance(points, list) or len(points) < 3 or not all(isinstance(p, (list, tuple)) and len(p) >= 2
                                                                  for p in points):
        return None
    return _poly([p[:2] for p in points], k)


def _named(got: dict) -> dict:
    parts = (got["measured"] or {}).get("parts") or {}
    return {p["id"]: p.get("name") or p["id"] for kind in ("space", "corridor", "means_of_egress_door", "story")
            for p in parts.get(kind) or [] if isinstance(p, dict) and "id" in p}


def _listed(names: list, most: int = 40) -> str:
    """Names in a note, at most `most`, then how many more (each is on G-001's table B)."""
    return ", ".join(names[:most]) + (f" and {len(names) - most} more (G-001 table B)" if len(names) > most else "")


def building_levels(got: dict, loads: list[dict], exits_rows: list[dict]) -> dict:
    """{"levels": [...], "notes": [...]}: one level per story the check read, lowest first, each with its rooms (the
    floor outline read, else the room's own Revit outline, drawn dashed and said so), its enclosed areas with no Room,
    its stairs, the doors the check measured as exits (at their place in the plan where the drawing gives one), and
    the routes' figures where measured (the most remote point and its travel distance; the common path's). Nothing
    unmeasured is drawn as if known: a story whose routes aren't measured says so, and draws no route."""
    from . import building
    interior = got["interior"] or {}
    k = TO_INCHES.get(interior.get("units"), 1.0)
    parts = (got["measured"] or {}).get("parts") or {}
    named = _named(got)
    rooms = {r.get("id"): r for r in interior.get("rooms") or [] if isinstance(r, dict)}
    load_of = {row["id"]: row for e in loads for row in e["rows"]}
    elev = {lv.get("id"): lv.get("elevation") for key in ("all_levels", "levels") for lv in interior.get(key) or []
            if isinstance(lv, dict)}
    plans = {d.get("id"): d for d in interior.get("doors") or [] if isinstance(d, dict)}
    unknown = [u for u in interior.get("unknown_spaces") or [] if isinstance(u, dict)]
    by_story = {row["story"]: row for row in exits_rows}
    out, notes = [], []
    not_drawn, dashed = [], []
    for e in loads:
        s = e["story"]
        level = {"id": s["id"], "name": s.get("name") or s["id"], "elevation": (elev.get(s["id"]) or 0) * k,
                 "rooms": [], "unknown": [], "stairs": [], "apart": False, "exits": [], "markers": [],
                 "building": True}
        for row in e["rows"]:
            r = rooms.get(row["id"])
            if r is None:                   # an enclosed-area group or a part the description doesn't hold
                continue
            poly = _ring(r.get("floor"), k)
            outline = "floor"
            if poly is None:
                poly, outline = _ring(r.get("area_outline"), k), "revit"
            if poly is None:
                not_drawn.append(row["name"])
                continue
            if outline == "revit":
                dashed.append(row["name"])
            lw = building.load_words(row) if row["load"] is not None or row["at_least"] is not None else "?"
            level["rooms"].append({"id": row["id"], "name": row["name"], "poly": poly, "sleeping": r.get("sleeping")
                                   is True, "tags": [], "dashed": outline == "revit",
                                   "sub": (f"OL {row['load']}" + (f" {building.SEVEN}" if row.get("seven") else "")
                                           + (" own ?" if row.get("own") else " ?" if row["status"] else ""))
                                   if row["load"] is not None else
                                   (f"OL at least {row['at_least']} ?" if row["at_least"] is not None else "OL ?"),
                                   "sub_status": row["status"], "_lw": lw})
        for u in unknown:
            if u.get("level") == s["id"]:
                poly = _ring(u.get("outline"), k)
                if poly is not None:
                    level["unknown"].append({"poly": poly, "area": u.get("area_sq_ft")})
        for d in parts.get("means_of_egress_door") or []:
            if not isinstance(d, dict) or d.get("within") != s["id"] or (d.get("measures") or {}).get(
                    "moe_door_exit") is not True:
                continue
            plan_ = (plans.get(d["id"]) or {}).get("plan") or {}
            at = plan_.get("centre")
            w = (d.get("measures") or {}).get("moe_door_clear_width")
            level["exits"].append({"id": d["id"], "name": building._door_name(d), "full": d.get("name") or d["id"],
                                   "at": (float(at[0]) * k, float(at[1]) * k) if isinstance(at, list)
                                   and len(at) >= 2 else None,
                                   "width": words.length(w, "down") + " clear" if type(w) in (int, float) else
                                   "clear width not measured"})
        m, more = s.get("measures") or {}, s.get("more") or {}
        ex = by_story.get(level["name"]) or {}
        for key, label, col in (("egress_travel_distance", "Most remote point: travel", "travel"),
                                ("common_path_of_travel", "Common path", "common")):
            v, info = m.get(key), more.get(key) or {}
            at = info.get("at") if isinstance(info, dict) else None
            said = f"{building.feet(v)} (measured)" if type(v) in (int, float) else (
                building.sampled_common(s, key) if col == "common" else None)    # sampled, read as at most (GOD-152)
            if said and isinstance(at, list) and len(at) >= 2:
                level["markers"].append({"kind": col, "at": (float(at[0]) * k, float(at[1]) * k),
                                         # the measured figure alone, uncoloured: its result may turn on something
                                         # else (Table 1006.2.1 fails a one-exit space with no sprinklers at any
                                         # length), so the result and the rule deciding it are in the side list
                                         "text": f"{label} {said}", "status": None})
        count = m.get("story_exit_count")
        ratio = more.get("exit_remoteness_ratio") if isinstance(more.get("exit_remoteness_ratio"), dict) else {}
        if type(count) in (int, float):
            which = [named.get(x, x) for x in ratio.get("exits") or []]
            level["routes"] = (f"The routes read {int(count)} exit{'s' if count != 1 else ''} from this story"
                               + (f": {', '.join(which)}" if which and len(which) == count else "") + " (measured)",
                               None)
        else:
            why = (s.get("not_measured") or {}).get("story_exit_count") or ""
            level["routes"] = ("Routes not measured on this story, so no route, travel distance or exit count is "
                               f"drawn: {building.short(why, 150)}"
                               + (f" (the whole reason: workbook line {e['line']})" if e.get("line") else ""),
                               present.REVIEW)
        out.append(level)
    # stairs, as a house's: drawn on the level at their foot (UP) and head (DN) where the drawing gives them
    read_stairs = parts.get("stair")
    stair_rows = [x for law in got["laws"] for x in law["items"] if (x["item"].get("part") or {}).get("part") == "stair"]
    if read_stairs is None:
        notes.append({"text": "Stairs: not read from the drawing", "status": present.REVIEW})
    elif "stairs" not in interior and interior.get("stairs_found"):
        notes.append({"text": FOUND_ONLY, "status": present.REVIEW})
    for st in (flights_given(interior) or []) if read_stairs is not None else []:
        try:
            nos = [[(float(a[0]) * k, float(a[1]) * k, float(a[2]) * k), (float(b[0]) * k, float(b[1]) * k,
                                                                          float(b[2]) * k)] for a, b in st["nosings"]]
            foot = float(st["bottom_elevation"]) * k
        except (KeyError, TypeError, ValueError, IndexError):
            notes.append({"text": f"Stair {st.get('name') or st.get('id')}: can't be drawn from the drawing",
                          "status": present.REVIEW})
            continue
        status = worst(x["status"] for x in stair_rows if x["item"]["part"].get("id") == st.get("id"))
        stair = {"id": st.get("id"), "name": st.get("name") or st.get("id"), "nosings": nos, "status": status}
        top = nos[-1][0][2]
        for lv in out:
            if abs(lv["elevation"] - foot) < 0.5:
                lv["stairs"].append({**stair, "way": "UP"})
            elif abs(lv["elevation"] - top) < 0.5:
                lv["stairs"].append({**stair, "way": "DN"})
    if dashed:
        notes.append({"text": "Drawn from the room's own Revit outline (dashed), its floor not read: "
                              + _listed(dashed), "status": None})
    if not_drawn:
        notes.append({"text": "Not drawn (no outline in the drawing): " + _listed(not_drawn) + ": their loads are on "
                              "G-001", "status": present.REVIEW})
    placed = {(lv["name"], x["name"]) for lv in out for x in lv["exits"] if x["at"] is None}
    if placed:
        notes.append({"text": "Exit doors with no place in the plan (listed, not drawn): "
                              + ", ".join(f"{n} ({lv})" for lv, n in sorted(placed)), "status": None})
    return {"levels": out, "notes": notes}
