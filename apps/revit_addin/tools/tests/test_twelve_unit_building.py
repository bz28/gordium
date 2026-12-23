"""The twelve-unit test building's data (make_twelve_unit_building.py) is current and draws what its plan says: every
door and window sits in its wall with room either side, opens from the room it should into the room it should, and
no two openings overlap; every bit of each story's floor not under a wall is in exactly one room (so Revit finds no
enclosed area without a Room); each stair's runs stay in its enclosure, under the opening in the floors above and
off its floor landing; the planted mistakes are where the plan says. Plain geometry, checked before Revit draws it."""

from __future__ import annotations

import json
import math
import sys
from pathlib import Path

import pytest
import yaml

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS / "evals"))

import make_twelve_unit_building as tool  # noqa: E402

DATA = json.loads((tool.SITE / "revit_build_data.json").read_text(encoding="utf-8"))
MARKS = yaml.safe_load((tool.SITE / "eval_marks.yaml").read_text(encoding="utf-8"))
OX, OY = yaml.safe_load(tool.LOT.read_text(encoding="utf-8"))["building_origin"]


def local(p):
    return (p[0] - OX, p[1] - OY)


def inside(p, poly) -> bool:
    x, y = p
    hit = False
    for i in range(len(poly)):
        (x0, y0), (x1, y1) = poly[i - 1], poly[i]
        if (y0 > y) != (y1 > y) and x < x0 + (y - y0) * (x1 - x0) / (y1 - y0):
            hit = not hit
    return hit


def walls_of(level):
    return {w["id"]: w for w in DATA["walls"] if w["level"] == level}


def rooms_of(level):
    return [r for r in DATA["rooms"] if r["level"] == level]


def room_at(level, p):
    got = [r for r in rooms_of(level) if inside(p, [local(q) for q in r["boundary"]])]
    assert len(got) <= 1, (level, p, [r["number"] for r in got])
    return got[0] if got else None


def under_wall(level, p, pad=1e-6) -> bool:
    for w in walls_of(level).values():
        (x0, y0), (x1, y1) = local(w["start"]), local(w["end"])
        half = w["thickness_in"] / 24
        if abs(x0 - x1) < 1e-9:                       # along y
            if abs(p[0] - x0) <= half + pad and min(y0, y1) - pad <= p[1] <= max(y0, y1) + pad:
                return True
        elif abs(p[1] - y0) <= half + pad and min(x0, x1) - pad <= p[0] <= max(x0, x1) + pad:
            return True
    return False


LEVELS = [n for _, n, _ in tool.LEVELS]


def test_the_committed_data_and_marks_are_a_fresh_build():
    assert tool.main(["--check"]) == 0


@pytest.mark.parametrize("level", LEVELS)
def test_every_bit_of_floor_not_under_a_wall_is_in_exactly_one_room(level):
    step = 0.25
    missed = []
    for i in range(int(tool.X1 / step)):
        for j in range(int(tool.Y1 / step)):
            p = ((i + 0.5) * step, (j + 0.5) * step)
            if not under_wall(level, p) and room_at(level, p) is None:
                missed.append(p)
    assert not missed, missed[:10]


def _along(w):
    (x0, y0), (x1, y1) = local(w["start"]), local(w["end"])
    length = math.hypot(x1 - x0, y1 - y0)
    return (x0, y0), ((x1 - x0) / length, (y1 - y0) / length), length


@pytest.mark.parametrize("level", LEVELS)
def test_every_opening_is_in_its_wall_with_rooms_either_side_and_none_overlap(level):
    walls = walls_of(level)
    spans = {}
    for kind, items in (("door", DATA["doors"]), ("window", DATA["windows"])):
        for o in items:
            w = walls.get(o["host_wall"])
            if w is None:
                continue
            (sx, sy), (ux, uy), length = _along(w)
            cx, cy = local(o["center"])
            t = (cx - sx) * ux + (cy - sy) * uy
            off = -(cx - sx) * uy + (cy - sy) * ux
            assert abs(off) < 1e-9, (o["house_id"], "not on its wall's centre line")
            half = o["width_in"] / 24
            assert half + 0.25 <= t <= length - half - 0.25, (o["house_id"], "not within its wall")
            spans.setdefault(w["id"], []).append((t - half, t + half, o["house_id"]))
            normal = (-uy, ux)
            sides = [room_at(level, (cx + s * normal[0] * (w["thickness_in"] / 24 + 0.2), cy + s * normal[1] * (w["thickness_in"] / 24 + 0.2)))
                     for s in (1, -1)]
            if w["exterior"]:
                assert sum(r is None for r in sides) == 1, o["house_id"]
            else:
                assert all(r is not None for r in sides), o["house_id"]
            if kind == "door":
                sx_, sy_ = o["swing_dir"]
                into = room_at(level, (cx + sx_ * 1.0, cy + sy_ * 1.0))
                assert (into is None) == w["exterior"], o["house_id"]
    for wid, s in spans.items():
        s.sort()
        for a, b in zip(s, s[1:]):
            assert a[1] + 0.25 <= b[0], (level, wid, a, b)


def test_each_door_swings_into_the_room_the_plan_says():
    def into(d):
        cx, cy = local(d["center"])
        r = room_at(d["house_id"].split("-")[0].replace("L", "Level "), (cx + d["swing_dir"][0], cy + d["swing_dir"][1]))
        return r["name"] if r else "outside"
    by = {d["house_id"]: d for d in DATA["doors"]}
    for lv in ("L1", "L2", "L3"):
        for unit in ("01", "02", "03", "04"):
            assert into(by[f"{lv}-{unit}E"]) == "Living"                     # unit entries swing in
        assert into(by[f"{lv}-S1"]) == "Stair 1"                               # into the stair: with egress
    assert into(by["L2-S2"]) == into(by["L3-S2"]) == "Stair 2"
    assert into(by["L1-S2"]) == "Corridor"                                     # Stair 2's discharge into the corridor
    assert into(by["L1-WO"]) == into(by["L1-EO"]) == into(by["L1-S1O"]) == "outside"


def test_the_stairs_stay_in_their_enclosures_under_the_floor_openings_and_off_the_floor_landings():
    floors = {f["level"]: f for f in DATA["floors"]}
    enclosures = {"Stair 1": (0, 32, 16, 40), "Stair 2": (28, 32, 44, 40)}
    for s in DATA["stairs"]:
        x0, y0, x1, y1 = enclosures[s["name"].split(" (")[0]]
        half = s["width_in"] / 24
        for run in s["runs"]:
            for p in (run["start"], run["end"]):
                px, py = local(p)
                assert x0 <= px <= x1 and y0 + half - 1e-9 <= py <= y1 - half + 1e-9, (s["name"], p)
        # the floor above the stair's base (its top level's floor) is open over all its runs
        top = floors[s["top_level"]]
        holes = [[local(q) for q in h] for h in top.get("openings", [])]
        for run in s["runs"]:
            for p in (run["start"], run["end"]):
                q = local(p)
                assert any(inside((q[0] + 0.01 * (1 if q[0] < (x0 + x1) / 2 else -1), q[1]), h) for h in holes), (s["name"], p)
        # the floor landing at the top: the floor's, outside every opening
        landing = (tool.LANDING / 2, 36) if "Stair 1" in s["name"] else (44 - tool.LANDING / 2, 36)
        assert not any(inside(landing, h) for h in holes)
        assert inside(landing, [local(q) for q in top["outline"]])


def test_the_planted_mistakes_are_where_the_plan_says():
    by = {d["house_id"]: d for d in DATA["doors"]}
    assert by["L3-S2"]["width_in"] == 32 and all(by[f"{lv}-S2"]["width_in"] == 36 for lv in ("L1", "L2"))
    assert [(s["name"], s["risers"]) for s in DATA["stairs"]] == [
        ("Stair 1 (Level 1 to Level 2)", 18), ("Stair 2 (Level 1 to Level 2)", 18),
        ("Stair 1 (Level 2 to Level 3)", 18), ("Stair 2 (Level 2 to Level 3)", 16)]
    # Stair 2's door's far jamb to the corridor's east end, on Levels 2 and 3 (no east entrance there)
    cx = local(by["L2-S2"]["center"])[0]
    assert tool.X1 - (cx + 36 / 24) == pytest.approx(29.25)
    assert not any(d["house_id"] == f"{lv}-EO" for d in DATA["doors"] for lv in ("L2", "L3"))


def test_the_marks_name_every_room_door_type_and_exit_of_the_data():
    numbers = {r["number"] for r in DATA["rooms"]}
    assert {r["number"] for r in MARKS["rooms"]} == numbers
    doors = {f"D{k + 1:02d}" for k in range(len(DATA["doors"]))}
    assert {d for t in MARKS["door_types"] for d in t["doors"]} == doors
    assert sorted((t["leaf_in"], t["clear_width_in"]) for t in MARKS["door_types"]) == [(32, 29.5), (36, 33.5), (36, 33.5), (36, 33.5)]
    assert len(MARKS["exits"]) == 3 + 2 + 3        # the stairs on each story; both entrances and Stair 1's door out (D22)
    assert sum(r["sleeping"] for r in MARKS["rooms"]) == 3 * 7
