"""The twelve-unit apartment building (test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/): Gordium's
own three-story, twelve-unit Group R-2 test building, drawn as a careful architect would draw it in Revit, so we can
see how few questions Gordium still asks of a well-drawn model and what it still fails to read. NOT A REAL PROJECT
(the lot is real: lot.yaml). It writes, from the plan below (every number here, nothing measured off a drawing):

    revit_build_data.json   what the Revit add-in's ModelBuild draws (BuildData.cs): four levels, the walls of each
                            story with their types' Fire Rating, the doors with their types' Fire Rating and swing, the
                            windows at their sills, the rooms, the floors with their stairwell openings and the roof,
                            two component stairs per enclosure (one a story, two runs and a landing each), the lot,
                            Gordium's spot grades and a Toposolid of the finished ground
    eval_marks.yaml         the marks a careful architect sets on it (eval_marks_request.py turns it into the add-in's
                            set_marks and check_project requests): each room's sleeping, use, can be locked, pass
                            through, function and unit; each door type's maker's clear opening, operation and leaves;
                            each door's hardware and exit; each bedroom window's escape opening and operation; and
                            Project Information's statements

    python apps/revit_addin/tools/evals/make_twelve_unit_building.py            write both
    python apps/revit_addin/tools/evals/make_twelve_unit_building.py --check    exit 1 when either isn't current

The design, in the building's own plan (feet, x east along the street, y north into the lot, from the inside face of
the south and west exterior walls; placed on the lot by lot.yaml's `building_origin`):

  - Three stories (Level 1 at 0, Level 2 at 10 ft, Level 3 at 20 ft, the roof at 30 ft), the same plan on each: every
    wall 6 in thick; the exterior walls' inside faces x 0 to 72.5, y 0 to 58 (73.5 x 59 ft outside).
  - A double-loaded corridor, y 26.5 to 31.5 (5 ft clear), the whole length of the building.
  - Four dwelling units a story: x01 south-west and x02 south-east (two bedrooms, bath, closet, living/kitchen), x03
    north-east (one bedroom), x04 north-west (two bedrooms), each with its entry door from the corridor.
  - Two exit stair enclosures north of the corridor, each 16 x 8 ft inside: Stair 1 at the west end (x 0 to 16) and
    Stair 2 (x 28 to 44). Each story's stair is a U: a floor landing 4'-8" deep at one end (the door from the corridor
    opens onto it), a flight of 9 risers up along the corridor side, a landing, a flight of 9 back. 18 risers of 6 2/3 in,
    treads 11 in, each flight 45 in wide.
  - Ratings (Type V-A construction, typed on each wall type's and door type's Fire Rating): exterior walls 1 hr (Table
    601), stair enclosures 1 hr (1023.2, fewer than four stories), corridor walls and the walls between units 1 hr
    (420.2, 708.3); stair doors 60 min (Table 716.1(2)), unit entry doors 20 min (Table 716.1(2), corridor walls).
  - Level 1: an exterior door at each end of the corridor (the building's entrances, each an exit), and Stair 1's own
    door straight outside from its floor landing (its discharge). Stair 2 discharges into the Level 1 corridor (1028.2
    exception 1), so its Level 1 door swings into the corridor.
  - NFPA 13R sprinklers throughout (903.3.1.2), stated on Project Information.

Three known violations were planted, each a mistake a real design could make (the citation audit, GOD-156, found the
first isn't one: 1020.5 limits dead ends only where more than one exit is required, and with 4 units a story, this 13R
system and escape openings Table 1006.3.4(1) permits a single exit; two planted violations remain):

  1. Stair 2's door is 30.75 ft in from the corridor's east end (its middle at x 41.75, the end at x 72.5), so on
     Levels 2 and 3 the corridor runs on past it to a dead end (1020.5: 20 ft; 50 ft only with an NFPA 13 system,
     903.3.1.1, not this 13R one). Level 1 has its east entrance there, so no dead end.
  2. Stair 2's door on Level 3 is a 32 in leaf, 29 1/2 in clear (1010.1.1: 32 in clear).
  3. Stair 2 from Level 2 to Level 3 has 16 risers of 7 1/2 in (1011.5.2: at most 7 in).

One mistake was not planted, found in review: Stair 2's Level 1 door swings into the 5 ft corridor, taking about 12 in
of its required 36 in width when open 90 degrees (1005.7.1 allows 7): expected.yaml, whole_building. And another:
Level 3's floor landings are open at their edge over the flight below (about 9.4 ft down) with no guard, and each U
stair's 6 in well is open at the landings (1015.2, 1015.4); Level 1's outward-swinging exterior doors open over
ground 6 in below with no landing (1010.1.4); and the 22 upper windows' 24 in sills have no fall-prevention device
(1015.8): expected.yaml, not_planted.

Plain code, no AI. Gordium's own test building: the expected results are worked by hand in expected.yaml, never
from this file's output.
"""

from __future__ import annotations

import hashlib
import json
import math
import sys
from pathlib import Path

import yaml

REPO = Path(__file__).resolve().parents[4]
SITE = REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment"
LOT = SITE / "lot.yaml"
TOOL = "apps/revit_addin/tools/evals/make_twelve_unit_building.py"

T = 0.5                       # every wall, ft
X1, Y1 = 72.5, 58.0           # the exterior walls' inside faces: x 0..X1, y 0..Y1
STORY = 10.0                  # floor to floor, ft
LEVELS = [("L1", "Level 1", 0.0), ("L2", "Level 2", 10.0), ("L3", "Level 3", 20.0)]
ROOF = ("Roof", 30.0)
CORRIDOR = (26.5, 31.5)       # the corridor's y, inside its walls
GRADE = -0.5                  # the finished ground all round, 6 in below Level 1's floor
DOOR = {"leaf_in": 36, "height_in": 84, "clear_width_in": 33.5, "clear_height_in": 83.25}
NARROW = {"leaf_in": 32, "height_in": 84, "clear_width_in": 29.5, "clear_height_in": 83.25}
RISER_IN, TREAD_IN, FLIGHT_IN = STORY * 12 / 18, 11.0, 45.0
LANDING = 4 + 8 / 12          # each floor landing's depth, ft (4'-8")


def _r(v: float) -> float:
    return round(v + 0.0, 6)


def _ring(rect) -> list:
    x0, y0, x1, y1 = rect
    return [[x0, y0], [x1, y0], [x1, y1], [x0, y1], [x0, y0]]


def _closed(pts) -> list:
    return [list(p) for p in pts] + [list(pts[0])]


def _area(pts) -> float:
    a = 0.0
    for i, p in enumerate(pts):
        q = pts[(i + 1) % len(pts)]
        a += p[0] * q[1] - q[0] * p[1]
    return abs(a) / 2


# ---- the plan of one story --------------------------------------------------------------------------------------

# interior walls of every story, centre lines: (name, start, end, rating). The rated ones are the corridor's, the
# enclosures' and the walls between units; the rest are partitions inside a unit
WALLS = [
    ("corridor south wall", (0, 26.25), (X1, 26.25), "1 hr"),
    ("corridor north wall", (0, 31.75), (X1, 31.75), "1 hr"),
    ("wall between units x01 and x02", (36.25, 0), (36.25, 26), "1 hr"),
    ("Stair 1 east wall", (16.25, 32), (16.25, 40.5), "1 hr"),
    ("Stair 1 north wall", (0, 40.25), (16.5, 40.25), "1 hr"),
    ("Stair 2 west wall", (27.75, 32), (27.75, 40.5), "1 hr"),
    ("Stair 2 north wall", (27.5, 40.25), (44, 40.25), "1 hr"),
    ("Stair 2 east wall and the wall between units x03 and x04", (44.25, 32), (44.25, Y1), "1 hr"),
    # unit x01 (south-west): two bedrooms along the south wall, the bath and closet west of the living room
    ("x01 bedrooms' north wall", (0, 12.25), (25, 12.25), None),
    ("x01 wall between the bedrooms", (12.25, 0), (12.25, 12), None),
    ("x01 bedroom 2 east wall", (24.75, 0), (24.75, 12), None),
    ("x01 bath and closet east wall", (7.75, 12.5), (7.75, 26), None),
    ("x01 wall between bath and closet", (0, 20.25), (7.5, 20.25), None),
    # unit x02 (south-east): x01 mirrored about x 36.25
    ("x02 bedrooms' north wall", (X1, 12.25), (47.5, 12.25), None),
    ("x02 wall between the bedrooms", (60.25, 0), (60.25, 12), None),
    ("x02 bedroom 2 west wall", (47.75, 0), (47.75, 12), None),
    ("x02 bath and closet west wall", (64.75, 12.5), (64.75, 26), None),
    ("x02 wall between bath and closet", (X1, 20.25), (65, 20.25), None),
    # unit x04 (north-west, around both stairs): two bedrooms along the north wall, the bath beside Stair 2
    ("x04 bedrooms' south wall", (0, 45.75), (25, 45.75), None),
    ("x04 wall between the bedrooms", (12.25, 46), (12.25, Y1), None),
    ("x04 bedroom 2 east wall", (24.75, 45.5), (24.75, Y1), None),
    ("x04 bath west wall", (36.25, 40.5), (36.25, 48), None),
    ("x04 bath north wall", (36.5, 47.75), (44, 47.75), None),
    # unit x03 (north-east): one bedroom in the north-east corner, the bath off the corridor wall
    ("x03 bedroom south wall", (60, 45.75), (X1, 45.75), None),
    ("x03 bedroom west wall", (60.25, 46), (60.25, Y1), None),
    ("x03 bath west wall", (66.25, 32), (66.25, 40.5), None),
    ("x03 bath north wall", (66.5, 40.25), (X1, 40.25), None),
]

# the rooms of every story: (key, name, polygon, use, function, lockable, pass_through, sleeping, unit suffix)
RES = "Residential"
ROOMS = [
    ("01-1", "Bedroom 1", [(0, 0), (12, 0), (12, 12), (0, 12)], "Other", RES, True, False, True, "01"),
    ("01-2", "Bedroom 2", [(12.5, 0), (24.5, 0), (24.5, 12), (12.5, 12)], "Other", RES, True, False, True, "01"),
    ("01-3", "Bath", [(0, 12.5), (7.5, 12.5), (7.5, 20), (0, 20)], "Toilet", None, True, False, False, "01"),
    ("01-4", "Closet", [(0, 20.5), (7.5, 20.5), (7.5, 26), (0, 26)], "Closet", None, False, False, False, "01"),
    ("01-5", "Living", [(25, 0), (36, 0), (36, 26), (8, 26), (8, 12.5), (25, 12.5)], "Other", RES, False, True, False, "01"),
    ("02-1", "Bedroom 1", [(60.5, 0), (X1, 0), (X1, 12), (60.5, 12)], "Other", RES, True, False, True, "02"),
    ("02-2", "Bedroom 2", [(48, 0), (60, 0), (60, 12), (48, 12)], "Other", RES, True, False, True, "02"),
    ("02-3", "Bath", [(65, 12.5), (X1, 12.5), (X1, 20), (65, 20)], "Toilet", None, True, False, False, "02"),
    ("02-4", "Closet", [(65, 20.5), (X1, 20.5), (X1, 26), (65, 26)], "Closet", None, False, False, False, "02"),
    ("02-5", "Living", [(36.5, 0), (47.5, 0), (47.5, 12.5), (64.5, 12.5), (64.5, 26), (36.5, 26)], "Other", RES, False, True, False, "02"),
    ("03-1", "Bedroom", [(60.5, 46), (X1, 46), (X1, Y1), (60.5, Y1)], "Other", RES, True, False, True, "03"),
    ("03-2", "Bath", [(66.5, 32), (X1, 32), (X1, 40), (66.5, 40)], "Toilet", None, True, False, False, "03"),
    ("03-3", "Living", [(44.5, 32), (66, 32), (66, 40.5), (X1, 40.5), (X1, 45.5), (60, 45.5), (60, Y1), (44.5, Y1)], "Other", RES,
     False, True, False, "03"),
    ("04-1", "Bedroom 1", [(0, 46), (12, 46), (12, Y1), (0, Y1)], "Other", RES, True, False, True, "04"),
    ("04-2", "Bedroom 2", [(12.5, 46), (24.5, 46), (24.5, Y1), (12.5, Y1)], "Other", RES, True, False, True, "04"),
    ("04-3", "Bath", [(36.5, 40.5), (44, 40.5), (44, 47.5), (36.5, 47.5)], "Toilet", None, True, False, False, "04"),
    ("04-4", "Living", [(16.5, 32), (27.5, 32), (27.5, 40.5), (36, 40.5), (36, 48), (44, 48), (44, Y1), (25, Y1), (25, 45.5),
                        (0, 45.5), (0, 40.5), (16.5, 40.5)], "Other", RES, False, True, False, "04"),
    ("C", "Corridor", [(0, CORRIDOR[0]), (X1, CORRIDOR[0]), (X1, CORRIDOR[1]), (0, CORRIDOR[1])], "Corridor", None, False, True, False, None),
    ("S1", "Stair 1", [(0, 32), (16, 32), (16, 40), (0, 40)], "Other", None, False, False, False, None),
    ("S2", "Stair 2", [(28, 32), (44, 32), (44, 40), (28, 40)], "Other", None, False, False, False, None),
]

# the doors of every story: (key, name, wall, centre, swing (the side its leaf opens to), kind, rating)
UNIT_ENTRY, STAIR_DOOR = "20 min", "60 min"
DOORS = [
    ("01E", "Unit x01 entry", "corridor south wall", (20, 26.25), (0, -1), "entry", UNIT_ENTRY),
    ("02E", "Unit x02 entry", "corridor south wall", (52.5, 26.25), (0, -1), "entry", UNIT_ENTRY),
    ("03E", "Unit x03 entry", "corridor north wall", (50, 31.75), (0, 1), "entry", UNIT_ENTRY),
    ("04E", "Unit x04 entry", "corridor north wall", (22, 31.75), (0, 1), "entry", UNIT_ENTRY),
    ("S1", "Stair 1 door", "corridor north wall", (2.25, 31.75), (0, 1), "stair", STAIR_DOOR),
    ("S2", "Stair 2 door", "corridor north wall", (41.75, 31.75), (0, 1), "stair", STAIR_DOOR),
    ("01B1", "Unit x01 bedroom 1 door", "x01 bedrooms' north wall", (10, 12.25), (0, -1), "inside", None),
    ("01B2", "Unit x01 bedroom 2 door", "x01 bedrooms' north wall", (22, 12.25), (0, -1), "inside", None),
    ("01BA", "Unit x01 bath door", "x01 bath and closet east wall", (7.75, 16.5), (-1, 0), "inside", None),
    ("01CL", "Unit x01 closet door", "x01 bath and closet east wall", (7.75, 23.25), (-1, 0), "inside", None),
    ("02B1", "Unit x02 bedroom 1 door", "x02 bedrooms' north wall", (62.5, 12.25), (0, -1), "inside", None),
    ("02B2", "Unit x02 bedroom 2 door", "x02 bedrooms' north wall", (50.5, 12.25), (0, -1), "inside", None),
    ("02BA", "Unit x02 bath door", "x02 bath and closet west wall", (64.75, 16.5), (1, 0), "inside", None),
    ("02CL", "Unit x02 closet door", "x02 bath and closet west wall", (64.75, 23.25), (1, 0), "inside", None),
    ("03B", "Unit x03 bedroom door", "x03 bedroom west wall", (60.25, 52), (1, 0), "inside", None),
    ("03BA", "Unit x03 bath door", "x03 bath north wall", (69.5, 40.25), (0, -1), "inside", None),
    ("04B1", "Unit x04 bedroom 1 door", "x04 bedrooms' south wall", (6, 45.75), (0, 1), "inside", None),
    ("04B2", "Unit x04 bedroom 2 door", "x04 bedrooms' south wall", (18.5, 45.75), (0, 1), "inside", None),
    ("04BA", "Unit x04 bath door", "x04 bath west wall", (36.25, 44.25), (1, 0), "inside", None),
]
# Level 1 only: the two entrances (exits) and Stair 1's door straight outside (its discharge)
GROUND_DOORS = [
    ("WO", "West entrance", "west", (-0.25, 29), (-1, 0), "outside", None),
    ("EO", "East entrance", "east", (X1 + 0.25, 29), (1, 0), "outside", None),
    ("S1O", "Stair 1 outside door", "west", (-0.25, 36.5), (-1, 0), "outside", None),
]

# the windows of every story: (key, room key, wall, centre x or y along it, width, height, sill, operation, escape)
BED, LIVING = (36, 60, 24), (48, 60, 24)
WINDOWS = [
    ("01-1", "01-1", "south", 6, *BED, "Casement", True), ("01-2", "01-2", "south", 18.5, *BED, "Casement", True),
    ("01-5", "01-5", "south", 30.5, *LIVING, "Double hung", False),
    ("02-1", "02-1", "south", 66.5, *BED, "Casement", True), ("02-2", "02-2", "south", 54, *BED, "Casement", True),
    ("02-5", "02-5", "south", 42, *LIVING, "Double hung", False),
    ("03-1", "03-1", "north", 66.5, *BED, "Casement", True), ("03-3", "03-3", "north", 52, *LIVING, "Double hung", False),
    ("04-1", "04-1", "north", 6, *BED, "Casement", True), ("04-2", "04-2", "north", 18.5, *BED, "Casement", True),
    ("04-4", "04-4", "north", 34.5, *LIVING, "Double hung", False),
]


def _flight_runs(x_landing: float, toward: int, risers: int, at) -> tuple[list, float]:
    """A U stair's two runs in an enclosure 8 ft wide (y 32 to 40): up from the floor landing's edge at x_landing
    toward +x or -x (toward) along the corridor side, then back along the north side; each run's path from its first
    riser to its last, centred on the flight. The x where the first run ends (the landing's edge)."""
    per = risers // 2
    length = (per - 1) * TREAD_IN / 12
    far = x_landing + toward * length
    south, north = 32 + FLIGHT_IN / 24, 40 - FLIGHT_IN / 24
    return [{"start": at((x_landing, south)), "end": at((far, south)), "risers": per},
            {"start": at((far, north)), "end": at((x_landing, north)), "risers": per}], far


def stairs(at) -> list:
    out = []
    for (lid, base, z0), (_, top, _) in zip(LEVELS, LEVELS[1:]):
        for name, x_landing, toward in (("Stair 1", LANDING, 1), ("Stair 2", 44 - LANDING, -1)):
            planted = name == "Stair 2" and top == "Level 3"
            risers = 16 if planted else 18
            runs, _ = _flight_runs(x_landing, toward, risers, at)
            out.append({"name": f"{name} ({base} to {top})", "base_level": base, "top_level": top, "risers": risers,
                        "tread_in": TREAD_IN, "width_in": FLIGHT_IN, "runs": runs,
                        "source": f"{name}: a U stair, {risers} risers of {_r(STORY * 12 / risers)} in, two flights of {risers // 2}"
                                  + (" (PLANTED: 7 1/2 in risers, 1011.5.2 allows 7 in)" if planted else "")})
    return out


def _lot() -> dict:
    return yaml.safe_load(LOT.read_text(encoding="utf-8"))


def build_data() -> dict:
    lot = _lot()
    ox, oy = lot["building_origin"]

    def at(p, z=None):
        q = [_r(p[0] + ox), _r(p[1] + oy)]
        return q + [_r(z)] if z is not None else q

    walls, doors, windows, rooms, floors = [], [], [], [], []
    outer = [(-T, -T), (X1 + T, -T), (X1 + T, Y1 + T), (-T, Y1 + T)]
    for lid, name, z in LEVELS:
        ids = {}
        c = T / 2
        ext = {"south": ((-T, -c), (X1 + T, -c)), "east": ((X1 + c, -T), (X1 + c, Y1 + T)),
               "north": ((X1 + T, Y1 + c), (-T, Y1 + c)), "west": ((-c, Y1 + T), (-c, -T))}
        for side, (s, e) in ext.items():
            ids[side] = len(walls) + 1
            walls.append({"id": ids[side], "level": name, "start": at(s), "end": at(e), "thickness_in": T * 12,
                          "status": "New", "smoke_partition": False, "fire_rating": "1 hr", "height_ft": STORY,
                          "exterior": True, "source": f"the {side} exterior wall (Type V-A: 1 hr, Table 601)"})
        for wname, s, e, rating in WALLS:
            ids[wname] = len(walls) + 1
            walls.append({"id": ids[wname], "level": name, "start": at(s), "end": at(e), "thickness_in": T * 12,
                          "status": "New", "smoke_partition": False, "fire_rating": rating, "height_ft": STORY,
                          "exterior": False, "source": wname})
        for key, dname, wall, centre, swing, kind, rating in DOORS + (GROUND_DOORS if lid == "L1" else []):
            size = DOOR
            if key == "S2" and lid == "L3":
                size = NARROW                                   # PLANTED: a 32 in leaf, 29 1/2 in clear
            if key == "S2" and lid == "L1":
                swing = (0, -1)                                 # Stair 2 discharges into the corridor
            doors.append({"center": at(centre), "width_in": size["leaf_in"], "height_in": size["height_in"],
                          "kind": "single", "host_wall": ids[wall], "swing_dir": list(swing),
                          **({"fire_rating": rating} if rating else {}), "house_id": f"{lid}-{key}",
                          "source": f"{dname}, {name}" + (" (PLANTED: 32 in leaf)" if size is NARROW else "")
                                    + (" (Stair 2's discharge into the corridor: swings out of the stair)" if key == "S2" and lid == "L1" else "")})
        for key, room, side, along, w, h, sill, op, escape in WINDOWS:
            centre = (along, -c) if side == "south" else (along, Y1 + c)
            windows.append({"center": at(centre), "width_in": w, "height_in": h, "sill_in": sill, "host_wall": ids[side],
                            "house_id": f"{lid}-{key}", "source": f"room {lid[1]}{room}'s window, {op.lower()}"})
        for key, rname, poly, *_ in ROOMS:
            number = f"{lid[1]}{key}" if key[0].isdigit() else f"{key}-{lid[1]}"
            xs, ys = [p[0] for p in poly], [p[1] for p in poly]
            tag = _tag_point(poly)
            rooms.append({"number": number, "name": rname, "level": name, "tag_point": at(tag),
                          "boundary": [at(p) for p in poly], "sleeping": rname.startswith("Bedroom"),
                          "house_id": f"{lid}-{key}", "area_sf": _r(_area(poly)), "source": f"room {number} on {name}"})
        openings = [] if lid == "L1" else [_closed([at(p) for p in _rect(LANDING, 32, 16, 40)]),
                                            _closed([at(p) for p in _rect(28, 32, 44 - LANDING, 40)])]
        floors.append({"level": name, "outline": _closed([at(p) for p in outer]), "thickness_in": 6.0 if lid == "L1" else 12.0,
                       **({"openings": openings} if openings else {}),
                       "source": "Level 1's slab on grade, 6 in" if lid == "L1" else
                                 f"{name}'s floor, 12 in, open over each stair's flights (its floor landing kept)"})
    floors.append({"level": ROOF[0], "outline": _closed([at(p) for p in outer]), "thickness_in": 12.0,
                   "source": "the flat roof, 12 in, its top at the walls' top"})
    lot_ring = [list(p) for p in lot["ring_local_ft"]]
    if lot_ring[0] != lot_ring[-1]:
        lot_ring.append(list(lot_ring[0]))
    xs, ys = [p[0] for p in lot_ring], [p[1] for p in lot_ring]
    spots = [((X1 / 2), -T - 1), (X1 + T + 1, Y1 / 2), (X1 / 2, Y1 + T + 1), (-T - 1, Y1 / 2)]
    # the finished ground: today's ground at the lot's corners (and its middle), the pad graded flat at GRADE within
    # lot.yaml's pad_ft of the building
    datum, pad = lot["datum_navd88_ft"], lot["pad_ft"]
    # (a lot corner within 1 ft of the line between its neighbours left out: on the hull's edge, Revit's Toposolid drops
    # it, so the ground drawn would not be the data's; the Revit build of review round 3 dropped the rear jog, 18.02 ft)
    ring = [tuple(p) for p in lot["ring_local_ft"][:-1]]
    kept = {ring[i] for i in range(len(ring)) if _off_line(ring[i - 1], ring[i], ring[(i + 1) % len(ring)]) > 1}
    topo = [[_r(g["x"]), _r(g["y"]), _r(g["ft"] - datum)] for g in lot["ground_navd88_ft"]["points"]
            if not any(abs(g["x"] - x) < 0.02 and abs(g["y"] - y) < 0.02 for x, y in ring) or any(
                abs(g["x"] - x) < 0.02 and abs(g["y"] - y) < 0.02 for x, y in kept)]
    # the pad: its edge every 5 ft or less and a 10 ft grid inside it, so the ground Revit triangulates is flat over it
    px0, py0, px1, py1 = -T - pad, -T - pad, X1 + T + pad, Y1 + T + pad
    nx, ny = math.ceil((px1 - px0) / 5), math.ceil((py1 - py0) / 5)
    edge = [(px0 + (px1 - px0) * i / nx, y) for i in range(nx + 1) for y in (py0, py1)]
    edge += [(x, py0 + (py1 - py0) * j / ny) for j in range(1, ny) for x in (px0, px1)]
    grid = [(px0 + (px1 - px0) * i / 8, py0 + (py1 - py0) * j / 7) for i in range(1, 8) for j in range(1, 7)]
    topo += [[*at(p), GRADE] for p in edge + grid]
    return {
        "project": "Twelve-unit apartment building (Gordium's test building for the NY Building Code, not a real project)",
        "units": "feet", "type_suffix": "twelve-unit",
        "levels": [{"name": n, "elevation_ft": z, "source": f"{n}, {z:g} ft"} for _, n, z in LEVELS]
                  + [{"name": ROOF[0], "elevation_ft": ROOF[1], "source": "the roof's top"}],
        "walls": walls, "doors": doors, "windows": windows, "rooms": rooms, "floors": floors, "stairs": stairs(at),
        "lot": {"outline": lot_ring, "source": f"lot.yaml: {lot['address']}, tax parcel {lot['parcel']['id']}"},
        # finished spot grades (GOD-218): Project Information says Ground from: Finished spot grades, which reads only
        # these (drawn plain, they were never read: the ground was missing in live Revit)
        "spot_grades": [{"at": at(p, GRADE), "finished": True,
                         "source": "the finished ground, 6 in below Level 1, 1 ft outside each wall's middle"} for p in spots],
        "toposolid": {"points": topo, "source": f"the finished ground: today's at the lot's corners and middle (lot.yaml, Level 1 at "
                                                f"{datum:g} ft NAVD88), graded flat 6 in below Level 1 within {pad:g} ft of the building"},
        "plan": "x along the street, y into the lot, feet; the building's own plan moved by lot.yaml's building_origin",
        "made_from": {"tool": TOOL, "sources": [{"file": LOT.relative_to(REPO).as_posix(),
                                                 "sha256": hashlib.sha256(LOT.read_bytes()).hexdigest()}]},
        "stats": {"walls": len(walls), "doors": len(doors), "windows": len(windows), "rooms": len(rooms)},
    }


def _off_line(a, p, b) -> float:
    """How far p is from the line through a and b (ft)."""
    (ax, ay), (px, py), (bx, by) = a, p, b
    return abs((bx - ax) * (ay - py) - (ax - px) * (by - ay)) / math.hypot(bx - ax, by - ay)


def _rect(x0, y0, x1, y1):
    return [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]


def _tag_point(poly) -> tuple:
    """A point well inside the room: the middle of its bounding box when inside, else of its largest rectangle piece
    (an L-shaped room's tag on its long leg)."""
    xs, ys = [p[0] for p in poly], [p[1] for p in poly]
    mid = ((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2)
    if _inside(mid, poly):
        return mid
    best = None
    for x0, x1 in zip(sorted(set(xs)), sorted(set(xs))[1:]):
        for y0, y1 in zip(sorted(set(ys)), sorted(set(ys))[1:]):
            m = ((x0 + x1) / 2, (y0 + y1) / 2)
            if _inside(m, poly) and (best is None or (x1 - x0) * (y1 - y0) > best[0]):
                best = ((x1 - x0) * (y1 - y0), m)
    return best[1]


def _inside(p, poly) -> bool:
    x, y = p
    inside = False
    for i in range(len(poly)):
        (x0, y0), (x1, y1) = poly[i - 1], poly[i]
        if (y0 > y) != (y1 > y) and x < x0 + (y - y0) * (x1 - x0) / (y1 - y0):
            inside = not inside
    return inside


# ---- the marks ------------------------------------------------------------------------------------------------

def marks() -> dict:
    data = build_data()
    lot = _lot()
    numbers = [r["number"] for r in data["rooms"]]
    rooms = []
    for lid, name, _ in LEVELS:
        for key, rname, _, use, function, lockable, through, sleeping, unit in ROOMS:
            number = f"{lid[1]}{key}" if key[0].isdigit() else f"{key}-{lid[1]}"
            assert number in numbers
            extra = {}
            if function:
                extra["Gordium: Function"] = function
            if unit:
                extra["Gordium: Unit"] = f"{lid[1]}{unit}"
            if key == "C":
                extra["Gordium: Corridor rating minutes"] = 60
            rooms.append({"number": number, "name": f"{rname.upper()}", "sleeping": sleeping, "use": use,
                          "lockable": lockable, "pass_through": through, **({"marks": extra} if extra else {})})
    marks_of = {d["house_id"]: f"D{k + 1:02d}" for k, d in enumerate(data["doors"])}
    windows_of = {w["house_id"]: f"WN{k + 1:02d}" for k, w in enumerate(data["windows"])}
    types = {}
    for d in data["doors"]:
        size = NARROW if d["width_in"] == NARROW["leaf_in"] else DOOR
        key = (d["width_in"], d.get("fire_rating"))
        types.setdefault(key, {"leaf_in": d["width_in"], "rating": d.get("fire_rating"), "doors": [],
                               "clear_width_in": size["clear_width_in"], "clear_height_in": size["clear_height_in"],
                               "operation": "Side-hinged door",
                               "source": f"the maker's figure for a {size['leaf_in']} x {size['height_in']} in hollow metal door "
                                         "in a frame with 5/8 in stops, open 90 degrees (the architect's door schedule)"})
        types[key]["doors"].append(marks_of[d["house_id"]])
    element_marks = []
    for k, d in enumerate(data["doors"]):
        element_marks.append({"door": marks_of[d["house_id"]], "marks": {"Gordium: Hardware": "Other latch or lock"},
                              "why": "every door latches (a lever latch; a unit entry also a deadbolt)"})
    for t in types.values():
        element_marks.append({"door": t["doors"][0], "marks": {"Gordium: Leaves": 1}, "why": "a single leaf (a type mark)"})
    exits = []
    for lid, name, _ in LEVELS:
        exits.append({"door": marks_of[f"{lid}-S1"], "exit": "Exit stair enclosure", "why": f"Stair 1's door on {name}"})
        if lid != "L1":
            exits.append({"door": marks_of[f"{lid}-S2"], "exit": "Exit stair enclosure", "why": f"Stair 2's door on {name}"})
    exits += [{"door": marks_of["L1-WO"], "exit": "Exterior door at discharge", "why": "the west entrance, Level 1"},
              {"door": marks_of["L1-EO"], "exit": "Exterior door at discharge", "why": "the east entrance, Level 1"},
              {"door": marks_of["L1-S1O"], "exit": "Exterior door at discharge",
               "why": "Stair 1's own door straight outside from its Level 1 floor landing (its discharge; re-saved 2026-12-21)"}]
    windows = []
    for lid, name, _ in LEVELS:
        for key, room, side, along, w, h, sill, op, escape in WINDOWS:
            if escape:
                windows.append({"window": windows_of[f"{lid}-{key}"], "escape": True, "operation": op,
                                "why": f"room {lid[1]}{room}'s window, the bedroom's escape opening"})
            else:
                element_marks.append({"window": windows_of[f"{lid}-{key}"], "marks": {"Gordium: Operation": op},
                                      "why": f"room {lid[1]}{room}'s window (a type mark)"})
    stories = len(LEVELS)
    pi = [
        ("Gordium: Address", lot["address"], "the sample's lot (lot.yaml address; which codes apply turns on the place, re-saved 2026-12-21)"),
        ("Gordium: Place", f"regulations/jurisdictions/new_york/ithaca_city | {lot['address']}",
         "what Look up writes once the City of Ithaca's own parcel map finds the lot (SavedPlace; the City's zoning is then checked)"),
        ("Gordium: Zone", lot["zoning"]["district"], f"the City zoning map ({lot['zoning']['source']})"),
        ("Gordium: Use", "multiple_family", "twelve dwelling units in one building"),
        ("Gordium: Lot surveyed", False, "the lot is the tax map's outline (lot.yaml), not a survey"),
        ("Gordium: Corner lot", False, "one street"),
        ("Gordium: Street edge", lot["street_edge_mark"], "the lot's street edge (Revit's internal feet)"),
        ("Gordium: Ground from", "Finished spot grades", "the finished ground (the graded pad), drawn as four finished spot grades"),
        ("Gordium: Stories", stories, "three stories"),
        ("Gordium: Stories above grade plane", stories, "three stories, Level 1 6 in above the finished ground"),
        ("Gordium: Dwelling units", 12, "four a story"),
        ("Gordium: Occupancy groups", "R-2", "BCNYS 310.3: more than two dwelling units, permanent occupants"),
        ("Gordium: Sprinkler system", "NFPA 13R", "an NFPA 13R system throughout (903.3.1.2)"),
        ("Gordium: 13R heights within limits", True,
         "the roof (442.5 ft NAVD88) is about 33 ft above Floral Ave at the street (409.2 to 409.75 ft, lot.yaml), under 45 ft; "
         "Level 1 is about 3 ft above the street, no story below it (903.3.1.2 items 2, 3)"),
        ("Gordium: R-2 sleeping units", "All dwelling units", "apartments"),
        ("Gordium: Project work", "New building", "a new building"),
        ("Gordium: 1031 escape openings", True, "every bedroom has a casement escape window (36 x 60 in, sill 24 in)"),
        ("Gordium: Townhouse units", False, "apartments over each other, not townhouses"),
        ("Gordium: Separate means of egress", False, "the units share the corridor and stairs"),
        ("Gordium: Care facility", False, "apartments"),
        ("Gordium: Fixed assembly seating", False, "none"),
        ("Gordium: Special egress spaces", False, "none: no mall, stage, atrium or other space with its own egress limits"),
        ("Gordium: Merchandise pads", False, "none"),
        ("Gordium: Egress balcony increase", False, "no egress balconies"),
        ("Gordium: Occupied outdoor areas", False, "no patios, decks or roof terraces are designed"),
        ("Gordium: Occupant load increased", False, "Table 1004.5's loads"),
        ("Gordium: Other levels reach corridors", False, "both stairs are enclosed; no mezzanine"),
        ("Gordium: Ambulatory care facility", False, "apartments"),
        ("Gordium: Corridors within dwelling units", False, "no unit has a corridor"),
        ("Gordium: Emergency voice/alarm system", False, "smoke alarms and a fire alarm, no voice system"),
        ("Gordium: Mezzanines", False, "none"),
        ("Gordium: Loads not by area", False, "every load by Table 1004.5's factors"),
        ("Gordium: High-rise building", False, "30 ft to the roof"),
        ("Gordium: Underground building", False, "on grade"),
        ("Gordium: Stages or platforms", False, "none"),
        ("Gordium: Aircraft-related occupancy", False, "none"),
        ("Gordium: Service corridors", False, "none"),
        ("Gordium: Assembly spaces", False, "none"),
        ("Gordium: Manual fire alarm system", False,
         "not required (907.2.9.1: no unit three or more stories above discharge, 12 units)"),
        ("Gordium: Standpipe system", "None",
         "not required: three stories, Level 3's floor about 23 ft above the street (not over 30), no story below it (905.3.1)"),
        ("Gordium: Atrium", False, "none"),
        ("Gordium: Abuts R-1 land", False, "no R-1a or R-1b land within 30 ft (lot.yaml)"),
        ("Gordium: Primary buildings", 1, "one building on the lot"),
        ("Gordium: Conversion", False, "a new building, not a conversion"),
        ("Gordium: Accessory dwelling unit", False, "no accessory dwelling unit on the lot"),
        ("Gordium: Home occupation", False, "no home business is planned"),
        ("Gordium: Rooms let for profit", 0, "none: twelve apartments, no rooms let"),
        ("Gordium: These are all the stairs", True, "the two stairs, one a story each"),
        ("Gordium: These are all the guards and handrails", True, "the stairs' railings only"),
        ("Gordium: Toposolid is finished ground", True, "the Toposolid is the graded finished ground"),
        # the building's facts and "has none" ticks (re-saved 2026-12-21: the add-in's checklist asks each)
        ('Gordium: Construction type', 'VA',
         "Type V-A (BCNYS 602.5, Table 601: one hour for the structure, bearing walls, floors and roof): the eval's stated construction type; the exterior, corridor and stair walls (36 of 93) are typed one hour, the walls inside each unit carry none (non-bearing partitions, 0 hours in Table 601), and the floors' ratings aren't read (README finding 8) (re-saved 2026-12-21: the mark began 2026-12-15)"),
        ('Gordium: Special height and area provisions', False,
         'none: the building is within Tables 504.3, 504.4 and 506.2 without an exception'),
        ('Gordium: Covered areas without walls', False,
         'no canopy, covered porch or balcony; the entrances are flush doors in the end walls'),
        ('Gordium: Fire-rated glazing', False,
         'no fire windows; the rated doors (stair 60 min, unit entry 20 min) are solid leaves without lites, sidelights or transoms'),
        ('Gordium: Elevators or lifts', False,
         'a three-story walk-up; no elevator, escalator or lift'),
        ('Gordium: Special rooms or uses', False,
         'twelve apartments; no chute, hazardous exhaust or any listed room or use'),
        ('Gordium: Special interior finishes', False,
         'gypsum board walls and ceilings, painted; no exposed foam plastic or textile wall coverings'),
        ('Gordium: Shafts or floor openings', False,
         'the only floor openings are the two exit stair enclosures (1023); no shaft, chute or open stair'),
        ('Gordium: Exit passageways', False,
         'Stair 1 discharges straight outside through D22; Stair 2 into the Level 1 corridor (1028.2 exception 1); no passageway'),
        ('Gordium: Smoke barriers', False,
         'none; corridor walls are fire partitions (1020.2)'),
        ('Gordium: Horizontal exits', False,
         'none; both exits are stair enclosures and the Level 1 entrances'),
        ('Gordium: Exterior exit stairways', False,
         'both stairs are interior exit stairways in their enclosures'),
        ('Gordium: Smoke partitions', False,
         'none'),
        ('Gordium: Fire shutters or special fire doors', False,
         'every rated door is a side-hinged swinging door'),
        ('Gordium: Areas of refuge', False,
         'none (1009.3.3 exceptions 2 and 5: a stairway in a building sprinklered throughout, or in Group R-2, needs none)'),
        ('Gordium: Egress balconies', False,
         'no egress balconies'),
        ('Gordium: Smoke control or pressurization', False,
         'none'),
        ('Gordium: Smokeproof enclosures', 'None',
         'neither stair is a smokeproof enclosure (not a high-rise or underground building)'),
        ('Gordium: Special door hardware', False,
         "every door's Gordium: Hardware is Other latch or lock (a lever latch, a unit entry also a deadbolt, as the door marks say); no panic hardware, electric or delayed egress locks"),
        ('Gordium: Alternative systems or exit signs', False,
         'NFPA 13R sprinklers and smoke alarms; no alternative system, and no exit sign is drawn'),
        ('Gordium: Accessory occupancies', False,
         'every room is part of a dwelling unit, a corridor or a stair'),
        ('Gordium: This house has no basements', True,
         'Level 1 is on grade, 6 in above the finished ground; nothing is below it'),
        ('Gordium: This house has no ramps', True,
         'none, inside or out'),
        ('Gordium: This house has no alternating tread devices', True,
         'none'),
        ('Gordium: This house has no ship ladders', True,
         'none; the roof is reached by no stair or ladder'),
    ]
    return {
        "model": "twelve_unit_apartment_built.rvt",
        "by": "eval assumption (Gordium standing in for a careful architect)",
        "date": "2026-11-29",
        "room_defaults": {"sleeping": False},
        "rooms": rooms,
        "door_types": [{k: v for k, v in t.items() if k != "rating"} for t in types.values()],
        "exits": exits,
        "windows": windows,
        "element_marks": element_marks,
        "project_information": [{"mark": m, "value": v, "why": w} for m, v, w in pi],
    }


HEADER = """# The twelve-unit apartment building's marks (written by apps/revit_addin/tools/evals/make_twelve_unit_building.py,
# never edited by hand): what a careful architect sets on the model the build draws (revit_build_data.json), for
# apps/revit_addin/tools/eval_marks_request.py to turn into the add-in's set_marks and check_project requests.
# Gordium standing in for the architect; Gordium's own test building, not a real project.
# Not a rulebook: no `rules:` key.

"""


def texts() -> dict:
    return {SITE / "revit_build_data.json": json.dumps(build_data(), indent=1, ensure_ascii=False) + "\n",
            SITE / "eval_marks.yaml": HEADER + yaml.safe_dump(marks(), sort_keys=False, allow_unicode=True, width=120)}


def main(argv: list[str]) -> int:
    got = texts()
    if "--check" in argv:
        stale = [p for p, t in got.items() if not p.exists() or p.read_text(encoding="utf-8") != t]
        for p in stale:
            print(f"{p.relative_to(REPO)} isn't current: run {TOOL}")
        return 1 if stale else 0
    for p, t in got.items():
        p.write_text(t, encoding="utf-8", newline="\n")
        print(f"wrote {p.relative_to(REPO)}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
