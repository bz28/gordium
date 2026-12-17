"""A room's floor area (`space_floor_area`, routes._floor_area: the area its occupant load is worked out from, BCNYS
1004.5) is measured whether or not its story's routes are: the live eval on a real restaurant model (Europa, 2026-12-02)
had every story's routes stopped (an enclosed area with no Room, a room something stands in), so no room had an area
and no occupant load was worked out. Read from `floor` where given, else `area_outline` (the host's outline for the area
alone); never less than the room's floor (a column isn't taken off), never a guess (no outline: not measured, with why).
Where the routes aren't measured the space says so (`more`), for the occupant load (whose egress passes through it,
1004.2, is the routes'). And `area_outline` is read nowhere else: a minimum floor area (a habitable room, a sleeping
room) is read from `floor` alone, which `area_outline` would overstate."""

import re
import sys
from pathlib import Path

from model_measurement.routes import ROUTES_NOT_MEASURED, measure
from model_measurement.routes.stops import STOPS
sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import column_room, description, door, rect, room  # noqa: E402

PACKAGES = Path(__file__).resolve().parents[2]


def _spaces(desc):
    return {p["id"]: p for p in measure(desc)["parts"]["space"]}


def _two_rooms(**b_fields):
    """An office (0-20 by 0-15) with a door out, and a store room beside it (20.5-30.5 by 0-10) opening into it."""
    b = room("b", rect(20.5, 0, 30.5, 10), use="accessory_storage")
    for k, v in b_fields.items():
        if v is None:
            b.pop(k, None)
        else:
            b[k] = v
    return description([room("a", rect(0, 0, 20, 15), use="other", lockable=False), b],
                       [door("x", (-0.25, 5), (0, 1), ("a", "outside"), exit_id="A"),
                        door("ab", (20.25, 5), (0, 1), ("a", "b"))])


def test_with_the_routes_measured_the_area_is_the_floor_outline_as_before():
    got = _spaces(_two_rooms())
    assert got["a"]["measures"]["space_floor_area"] == 300.0
    assert got["b"]["measures"]["space_floor_area"] == 100.0
    assert ROUTES_NOT_MEASURED not in got["a"]["more"]
    assert "space_exit_count" in got["a"]["measures"]


def test_a_column_is_never_taken_off():
    # 30 x 10 with a 4 ft column in it: 300 sq ft, not 284 (the occupant load never counts less floor than the room)
    assert _spaces(column_room())["r"]["measures"]["space_floor_area"] == 300.0


def test_an_enclosed_area_with_no_room_stops_the_routes_but_not_the_areas():
    desc = _two_rooms()
    desc["unknown_spaces"] = [{"id": "u", "name": "An enclosed area with no Room", "level": "L1"}]
    got = _spaces(desc)
    for rid, area in (("a", 300.0), ("b", 100.0)):
        p = got[rid]
        assert p["measures"]["space_floor_area"] == area
        # (GOD-14: the routes are measured round the area as solid, floor.solid; whose egress passes through each
        # room still isn't known, so its occupant load stays its own)
        assert p["more"][ROUTES_NOT_MEASURED].startswith(STOPS["solid_load"].split("{")[0])


def test_a_room_with_no_floor_is_measured_from_its_area_outline():
    # Revit leaves `floor` out where something stands inside the room without bounding it (shelving, a wall): the
    # area outline is the same outline, sent for the area alone; the room isn't read for routes
    got = _spaces(_two_rooms(floor=None, area_outline=[list(p) for p in rect(20.5, 0, 30.5, 10)]))
    assert got["b"]["measures"]["space_floor_area"] == 100.0
    assert got["a"]["measures"]["space_floor_area"] == 300.0
    assert ROUTES_NOT_MEASURED in got["b"]["more"] and ROUTES_NOT_MEASURED in got["a"]["more"]


def test_the_floor_wins_where_both_are_given():
    # the routes' own outline, so every area counted from the story's rooms agrees with the occupant load's
    got = _spaces(_two_rooms(area_outline=[list(p) for p in rect(20.5, 0, 40.5, 10)]))
    assert got["b"]["measures"]["space_floor_area"] == 100.0


def test_no_outline_off_the_plan_or_one_unreadable_is_never_a_figure():
    cases = {
        "none": (dict(floor=None), STOPS["area_no_outline"].format(name="b")),
        "off_plan": (dict(floor=None, on_plan=False), STOPS["area_off_plan"].format(name="b")),
        # a bow tie: its two halves' areas would cancel
        "crossing": (dict(floor=None, area_outline=[[20.5, 0], [30.5, 10], [30.5, 0], [20.5, 10]]), None),
        "too_few": (dict(floor=None, area_outline=[[20.5, 0], [30.5, 10]]), None),
    }
    for name, (fields, words) in cases.items():
        p = _spaces(_two_rooms(**fields))["b"]
        assert "space_floor_area" not in p["measures"], name
        why = p["not_measured"]["space_floor_area"]
        if words is not None:
            assert why == words, (name, why)
        else:
            assert why.startswith("the room b's floor area isn't measured: "), (name, why)
            assert "area outline" in why, (name, why)


def test_area_outline_is_read_only_for_the_floor_area():
    """The split the coordinator asked pinned (2026-12-02): `area_outline` (which may hold a column, or a wall or shelving
    standing in the room) is read by routes._floor_area alone, never by the house measuring (a habitable or sleeping
    room's minimum floor area reads `floor`, interior/rooms.py), the routes, or any other package; and
    `space_floor_area` is read by the occupant load alone among the packages' code (design_checker/occupant_load.py),
    whose rules more floor area never makes kinder (rule_format's test_area_never_kinder)."""
    readers, area_readers = set(), set()
    for path in PACKAGES.glob("*/*/**/*.py"):
        if "tests" in path.parts:
            continue
        text = path.read_text(encoding="utf-8")
        if re.search(r"[\"']area_outline[\"']", text):
            readers.add(path.relative_to(PACKAGES).as_posix())
        if re.search(r"[\"']space_floor_area[\"']", text):
            area_readers.add(path.relative_to(PACKAGES).as_posix())
    # and the permit sheets' life-safety plan, which draws a room from it (dashed, said "its floor not read") where
    # `floor` is left out: a drawing only, never a measure (permit_sheets/plan.py building_levels; its area is the
    # check's space_floor_area, never worked out on the sheet)
    assert readers == {"model_measurement/model_measurement/routes/__init__.py",
                       "permit_sheets/permit_sheets/plan.py"}, readers
    # (and the permit sheets' G-001, which prints it in its occupant-load table: the check's measure, shown, never a
    # rule's input; permit_sheets/building.py occupant_loads)
    assert area_readers == {"model_measurement/model_measurement/routes/__init__.py",
                            "design_checker/design_checker/occupant_load.py",
                            "permit_sheets/permit_sheets/building.py"}, area_readers


def test_the_day_care_net_area_needs_every_room_read_by_its_floor():
    """NFPA 101's day-care load "not less than" one per 35 sq ft (16.1.7.1) is the one check more occupants make kinder
    (rule_format's test_area_never_kinder: KINDER). It reads `story_day_care_net_area`, which needs every room on the
    story read with its `floor`: a room measured from its area outline alone leaves it not measured, so the story's
    load, worked out from that outline, is never checked against a net area that leaves the room out."""
    def story_of(desc):
        (sp,) = measure(desc)["parts"]["story"]
        return sp
    whole = story_of(_day_care())
    assert whole["measures"]["story_day_care_net_area"] == 100.0
    desc = _day_care()
    b = next(r for r in desc["rooms"] if r["id"] == "b")
    b["area_outline"] = b.pop("floor")
    got = story_of(desc)
    assert "story_day_care_net_area" not in got["measures"]
    assert got["not_measured"]["story_day_care_net_area"]
    assert _spaces(desc)["b"]["measures"]["space_floor_area"] == 100.0


def _day_care():
    desc = _two_rooms()
    next(r for r in desc["rooms"] if r["id"] == "b")["use"] = "day_care"
    return desc
