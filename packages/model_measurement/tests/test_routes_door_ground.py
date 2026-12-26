"""GOD-243: a stair's door out derived from the finished ground the model gives just outside the door
(`openings[].ground_outside`: in Revit, GroundReader's, from a Toposolid stated or shown to be the finished ground),
not only from stated flat ground. The same tests as the flat ground's (routes._discharging): the lowest level, the
stair room's own floor, an unmarked door straight outside past the outline, never onto a porch room; and the floor at
the ground at the door: not below its highest, nor more than AT_GRADE (1/2 in) over its lowest along its width."""

import copy
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))

import make_ny_build_data as build  # noqa: E402

from model_measurement.routes import _discharging, measure, work_area  # noqa: E402
from model_measurement.routes.floor import read  # noqa: E402

WEST, EAST = ("L1", "L1SW"), ("L1", "L1SE")


def _four_unit(ground=None, **more):
    """The four-unit eval (apartment.yaml) with its stairs' doors out unmarked; `ground`: each door's ground_outside
    (ft), the same for both unless `more` names one."""
    d = build.interior_of()
    for x in d["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    given = {"L1WO": ground, "L1EO": ground, **more}
    # as Revit sends a door's ground: beside the bounds of its clear opening's bottom (InteriorReader.DoorBottom)
    # (and, GOD-246, the lowest ground over its 44 in landing, its 2 percent fall allowed: GroundReader.LandingLow)
    d["openings"] = [{"id": i, "ground_outside": g, "clear_bottom_between": [0, 0.25],
                      "landing_low": min(g) if isinstance(g, list) and g and all(isinstance(v, (int, float)) for v in g)
                      else g if isinstance(g, (int, float)) else 0}
                     for i, g in given.items() if g is not None]
    return d


def _traced(d, ground=None):
    return _discharging(read(d).stories, d, ground)


def test_a_door_whose_ground_is_at_its_floor_is_the_stairs_door_out():
    got = _traced(_four_unit([0, 0, 0]))
    assert got[("L2", "L2SW")] == {WEST} and got[("L2", "L2SE")] == {EAST}
    assert got.ground == work_area.DOOR_GROUND
    assert got.derived_doors == {"L1WO", "L1EO"}
    assert WEST in _traced(_four_unit(0))            # one value, not a list
    assert WEST in _traced(_four_unit([-0.04]))      # the floor 1/2 in over the ground (AT_GRADE)


def test_without_any_ground_nothing_is_derived():
    assert WEST not in _traced(_four_unit())
    # ground on another door only (a window's, an apartment door's): neither stair's
    assert WEST not in _traced(_four_unit(L1DS=[0]))


@pytest.mark.parametrize("ground, why", [
    ([-7 / 12] * 3, "a raised stoop: the floor 7 in over the ground, a step the model doesn't show"),
    ([-5.0], "the door far above the ground (a deck)"),
    ([0, 0, -0.5], "the ground falling away at one end of the door (a step there)"),
    ([0, -3.0, 0], "a sunken areaway or well at the door's middle, the threshold's ground at its ends"),
    ([0.5], "the ground over the floor (a door down into a sunk court)"),
    ([0, 0.2, 0], "the ground rising over the floor at the middle"),
])
def test_a_door_not_at_the_ground_along_its_whole_width_is_never_derived(ground, why):
    assert WEST not in _traced(_four_unit(ground)), why


def test_a_ground_not_read_derives_nothing():
    for bad in (["x"], [True], [], [None]):
        assert WEST not in _traced(_four_unit(bad)), bad


def test_with_flat_ground_stated_too_both_must_hold():
    # agreeing: derived, and the words say both
    got = _traced(_four_unit([0, 0, 0]), {"flat": 0})
    assert WEST in got and got.ground == f"the ground stated, flat at 0 ft, and {work_area.DOOR_GROUND}"
    # the door's ground a step down while the flat ground is at the floor: never derived on the flat ground alone
    assert WEST not in _traced(_four_unit([-1.0]), {"flat": 0})
    # the flat ground 5 ft below while the door's ground is at the floor: not derived
    assert WEST not in _traced(_four_unit([0]), {"flat": -5})
    # flat ground alone, as before: derived, said as before
    got = _traced(_four_unit(), {"flat": 0})
    assert WEST in got and got.ground == "the ground stated, flat at 0 ft"


def test_every_other_test_still_holds_with_the_doors_ground():
    base = _four_unit([0])
    sunk = copy.deepcopy(base)                       # the stair room sunk below the ground
    for r in sunk["rooms"]:
        if r["id"] == "L1SW":
            r["floor_elevation"] = -1
    assert WEST not in _traced(sunk)
    no_floor = copy.deepcopy(base)                   # no floor of its own
    for r in no_floor["rooms"]:
        r.pop("floor_elevation", None)
    assert WEST not in _traced(no_floor)
    marked = copy.deepcopy(base)                     # a door marked otherwise is the architect's
    for x in marked["doors"]:
        if x["id"] == "L1WO":
            x["exit_kind"] = "exit_enclosure"
            x["exit_id"] = "L1SW"
    assert "L1WO" not in _traced(marked).derived_doors
    under = copy.deepcopy(base)                      # the outline running on past the door (an open undercroft)
    for o in under.get("story_outlines") or []:
        o["outer"] = [[x - 20 if x <= 0 else x, y] for x, y in o["outer"]]
    assert WEST not in _traced(under)


def test_a_derived_door_out_says_the_ground_it_was_derived_at():
    out = measure(_four_unit([0, 0, 0]))
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    said = l1["rests_on"]["story_exit_count"]
    assert "worked out from the model" in said and work_area.DOOR_GROUND in said, said
    assert "checked every 2 in, so a hole or trench narrower than about 3 in may be missed" in said, said      # the landing's limit, shown to the architect (GOD-246)
    assert [s["measures"].get("story_exit_count") for s in out["parts"]["story"]] == [2, 2]


def test_stairs_derived_by_different_grounds_are_said_as_each_was():
    # review round 1: one stair by the flat ground alone, the other by its door's ground too: never "and the finished
    # ground just outside it" for both
    got = _traced(_four_unit(None, L1WO=[0]), {"flat": 0})
    assert WEST in got and EAST in got
    assert got.ground == f"the ground stated, flat at 0 ft, and {work_area.DOOR_GROUND_WHERE}"


def test_an_opening_listed_twice_with_a_ground_is_never_at_grade():
    # review round 1: the last one listed won, so an unread or low ground before a good one derived the door
    d = _four_unit(None)
    d["openings"] = [{"id": "L1WO", "ground_outside": [-5]}, {"id": "L1WO", "ground_outside": [0]}]
    assert WEST not in _traced(d)
    d["openings"].reverse()
    assert WEST not in _traced(d)


def test_a_stair_with_two_doors_out_one_with_its_ground_is_said_as_each_was():
    # review round 2: two doors straight out of one stair, the flat ground stated and only one door's ground given:
    # never "and the finished ground just outside it" for the other
    d = _four_unit(None, L1WO=[0], L1EO=[0])          # the east stair by its own ground too
    w = next(x for x in d["doors"] if x["id"] == "L1WO")
    twin = copy.deepcopy(w)
    twin["id"] = "L1WO2"
    cx, _ = w["plan"]["centre"]                       # both on the stair room's west wall (y 12 to 18)
    w["plan"]["centre"], twin["plan"]["centre"] = [cx, 16.4], [cx, 13.6]
    d["doors"].append(twin)
    got = _traced(d, {"flat": 0})
    assert {"L1WO", "L1WO2"} <= got.derived_doors, got.derived_doors
    assert got.ground == f"the ground stated, flat at 0 ft, and {work_area.DOOR_GROUND_WHERE}"


@pytest.mark.parametrize("change, why", [
    (lambda d, o: d.update(sill_elevation=4), "the door set 4 ft up its wall (its Sill Height), its room at the ground"),
    (lambda d, o: o.update(clear_bottom_between=[4, 4.25]), "the door as placed 4 ft over the ground"),
    (lambda d, o: o.update(clear_bottom_between=[-1, 0.25]), "the door as placed reaching 1 ft under the ground"),
    (lambda d, o: (o.pop("clear_bottom_between"), d.pop("sill_elevation")), "the door's bottom not given at all"),
    (lambda d, o: o.update(clear_bottom_between=["x", 0]), "the door's bottom not read"),
    (lambda d, o: d.update(sill_elevation="x"), "its sill not read"),
])
def test_a_door_whose_own_bottom_is_not_at_the_ground_is_never_derived(change, why):
    # review round 3: only the room's floor was held to the ground, never the door's own bottom
    d = _four_unit([0])
    for i in ("L1WO", "L1EO"):
        change(next(x for x in d["doors"] if x["id"] == i), next(o for o in d["openings"] if o["id"] == i))
    assert WEST not in _traced(d) and EAST not in _traced(d), why


def test_a_door_whose_sill_is_at_the_ground_without_bounds_is_derived():
    d = _four_unit([0])
    for i in ("L1WO", "L1EO"):
        next(o for o in d["openings"] if o["id"] == i).pop("clear_bottom_between")
        assert next(x for x in d["doors"] if x["id"] == i)["sill_elevation"] == 0     # the eval's, at its floor
    assert WEST in _traced(d) and EAST in _traced(d)
    for i in ("L1WO", "L1EO"):                         # its bounds alone, no sill sent
        next(x for x in d["doors"] if x["id"] == i).pop("sill_elevation")
        next(o for o in d["openings"] if o["id"] == i)["clear_bottom_between"] = [0, 0.25]
    assert WEST in _traced(d) and EAST in _traced(d)


@pytest.mark.parametrize("landing, derived, why", [
    (0, True, "a landing at grade (or one falling at 2 percent: GroundReader raises each place by the fall allowed)"),
    (-0.04, True, "the landing's low 0.48 in under the floor (within AT_GRADE)"),
    (-0.045, False, "the landing's low 0.54 in under the floor (past AT_GRADE: review round 2)"),
    (-0.5, False, "a strip of ground at grade and then a drop 6 in down within 44 in (GOD-246)"),
    (-3.0, False, "a pit or an areaway starting 2 ft out"),
    (None, False, "no landing given (an older reader, or one it couldn't read)"),
    ("x", False, "a landing that can't be read"),
])
def test_a_door_is_derived_only_with_its_landing_at_grade(landing, derived, why):
    d = _four_unit([0, 0, 0])
    for o in d["openings"]:
        if landing is None:
            o.pop("landing_low")
        else:
            o["landing_low"] = landing
    got = _traced(d)
    assert (WEST in got and EAST in got) == derived and (WEST in got or EAST in got) == derived, why
