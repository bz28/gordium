"""Decision 6's dead ends and corridor widths (routes/dead_ends.py), on the route note's tests 3, 8, 11, 16 and 17
(docs/decisions/2026-11-20_route_measurement.md). Every figure is a literal from the note, or worked by hand in the
comment beside it; none is taken from the code under test. Feet in the layouts; the code works in inches."""

import math
import sys
from pathlib import Path

import pytest

from model_measurement.routes import dead_ends
from model_measurement.routes.dead_ends import WITH, WITHOUT, corridors
from model_measurement.routes.paths import StoryRoutes

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import FT, description, door, l_corridor, rect, room, story  # noqa: E402


def measure(desc, uses=None):
    s = story(desc)
    uses = uses or {r["id"]: r.get("use") for r in desc["rooms"]}
    return corridors(s, uses, StoryRoutes(s) if not s.stops else None)


def branch(width=8.0, beyond=16.0, recess=False, cabinet=None):
    """Test 3: a corridor `width` wide, 0 to 60, an exit at each end; a branch as wide at x 20 to 20 + width, its end
    wall `beyond` past the corridor's wall. `recess`: a door's recess 6 in deep, 4 ft wide, in the corridor's south
    wall. `cabinet`: (depth) a cabinet along the branch's west wall."""
    w = width
    south = [(0, 0), (40, 0), (40, -0.5), (44, -0.5), (44, 0), (60, 0)] if recess else [(0, 0), (60, 0)]
    poly = south + [(60, w), (20 + w, w), (20 + w, w + beyond), (20, w + beyond), (20, w), (0, w)]
    obs = [rect(20, w + 2, 20 + cabinet, w + 6)] if cabinet else []
    return description([room("c", poly, obstructions=obs)],
                       [door("a", (-0.25, w / 2), (0, 1), ("c", "outside"), exit_id="A"),
                        door("b", (60.25, w / 2), (0, 1), ("c", "outside"), exit_id="B")])


def ft(x):
    return x / FT


def only(got, rid="c"):
    c = got[rid]
    assert c.stop is None and c.width_stop is None, (c.stop, c.width_stop)
    return c


# --- test 3: at the limit ----------------------------------------------------------------------------------------

def test_3_a_branch_8_ft_wide_16_ft_deep_is_a_dead_end_of_20_ft_exactly():
    c = only(measure(branch()))
    length, width = c.longest(WITHOUT)
    assert ft(length) == 20.0 and ft(width) == 8.0                    # 16 + 4, exactly
    assert c.longest(WITH) == c.longest(WITHOUT)                            # no door in it: one reading
    assert ft(c.width) == 8.0
    assert len(c.dead_ends) == 1                                      # the branch's centre line ends at the crossing


def test_two_ways_to_one_exit_never_end_a_dead_end():
    d = branch()
    d["doors"][1]["exit_id"] = "A"                                   # both ends of the corridor: one exit
    got = measure(d)["c"]
    assert got.stop is not None and "no point of the corridors" in got.stop


def test_an_exit_door_in_the_corridor_itself_ends_a_dead_end():
    # the east end closed at x = 60; exit B in the south wall centred at x = 58: the dead end is the 2 ft beyond it
    d = description([room("c", rect(0, 0, 60, 8))],
                    [door("a", (-0.25, 4), (0, 1), ("c", "outside"), exit_id="A"),
                     door("b", (58, -0.25), (1, 0), ("c", "outside"), exit_id="B")])
    assert [ft(v) for v in only(measure(d)).longest(WITHOUT)] == [2.0, 8.0]


def test_3_a_sixteenth_longer_is_longer():
    length, _ = only(measure(branch(beyond=16 + 1 / 192))).longest(WITHOUT)
    assert ft(length) == pytest.approx(20 + 1 / 192, abs=1e-9)        # 20'-0 1/16"


def test_3_ten_ft_wide_the_dead_end_is_25_ft_or_just_under():
    assert [ft(v) for v in only(measure(branch(10, 20))).longest(WITHOUT)] == [25.0, 10.0]
    length, width = only(measure(branch(10, 20 - 1 / 192))).longest(WITHOUT)
    assert ft(length) == pytest.approx(25 - 1 / 192, abs=1e-9) and ft(width) == 10.0     # 24'-11 15/16"


def test_3_turned_30_degrees_the_figures_are_the_same():
    d = branch()
    a = math.radians(30)

    def turn(p):
        return [p[0] * math.cos(a) - p[1] * math.sin(a), p[0] * math.sin(a) + p[1] * math.cos(a)]

    d["rooms"][0]["floor"] = [turn(p) for p in d["rooms"][0]["floor"]]
    for x in d["doors"]:
        x["plan"]["centre"] = turn(x["plan"]["centre"])
        x["plan"]["along"] = turn(x["plan"]["along"])
    length, width = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(20.0, abs=1e-9) and ft(width) == pytest.approx(8.0, abs=1e-9)


def test_a_recess_shallower_than_12_in_is_ignored():
    c = only(measure(branch(recess=True)))
    assert [ft(v) for v in c.longest(WITHOUT)] == [20.0, 8.0] and ft(c.width) == 8.0


def test_a_recess_in_a_dead_ends_end_wall_never_moves_its_closed_end():
    # an alcove 3 ft wide, 11 in deep, centred in the branch's end wall (x 22.5 to 25.5): filled to find the legs,
    # but the dead end runs to its back: 16 + 11/12 + 4 = 20.917 ft (review round 1: it was 20.0, a pass at 20 ft)
    d = branch()
    poly = [(0, 0), (60, 0), (60, 8), (28, 8), (28, 24), (25.5, 24), (25.5, 24 + 11 / 12), (22.5, 24 + 11 / 12),
            (22.5, 24), (20, 24), (20, 8), (0, 8)]
    d["rooms"][0]["floor"] = [list(p) for p in poly]
    length, width = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(16 + 11 / 12 + 4, abs=1e-9) and ft(width) == 3.0     # the alcove's (round 3)
    # off centre (x 20.5 to 23.5, missing the centre line x = 24): the closed end is the farthest real floor across
    # the leg's whole width, so the same 20.917 ft (review round 2: it was 20.0)
    off = [(0, 0), (60, 0), (60, 8), (28, 8), (28, 24), (23.5, 24), (23.5, 24 + 11 / 12), (20.5, 24 + 11 / 12),
           (20.5, 24), (20, 24), (20, 8), (0, 8)]
    d["rooms"][0]["floor"] = [list(p) for p in off]
    length, _ = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(16 + 11 / 12 + 4, abs=1e-9)
    # the same mirrored (the branch running south, its closed end at the leg's other end): the same figure
    d["rooms"][0]["floor"] = [[x, 8 - y] for x, y in reversed(poly)]
    length, _ = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(16 + 11 / 12 + 4, abs=1e-9)


def test_an_obstruction_narrows_the_dead_ends_least_width():
    # a cabinet 1 ft deep along the branch's west wall: 10 - 1 = 9 ft clear; 2.5 x 9 = 22.5 < 24.995: no exception
    c = only(measure(branch(10, 20 - 1 / 192, cabinet=1)))
    length, width = c.longest(WITHOUT)
    assert ft(width) == pytest.approx(9.0, abs=1e-9) and ft(c.width) == pytest.approx(9.0, abs=1e-9)


def with_obstruction(desc, outline):
    desc["rooms"][0]["obstructions"] = [{"outline": [list(p) for p in outline], "kind": "furniture", "fixed": False}]
    return desc


def test_a_rotated_column_narrows_the_dead_end_at_its_widest():
    # review round 6, P0: a diamond column 4 ft across in a 14 ft branch leaves 10 ft at its widest, never the 12 ft
    # a cut midway between its corners finds; 29 ft against 2.5 x 10 = 25 fails the exception, against 30 it passed
    c = only(measure(with_obstruction(branch(14, 22), [(27, 23), (29, 25), (27, 27), (25, 25)])))
    length, width = c.longest(WITHOUT)
    assert ft(length) == pytest.approx(29.0, abs=1e-6)
    assert ft(width) == pytest.approx(10.0, abs=1e-6)


def test_a_slanted_cabinet_narrows_the_dead_end_at_its_deepest():
    # a triangle 5 ft deep off the 8 ft branch's west wall: 3 ft clear at its point, not the 5.5 ft midway
    c = only(measure(with_obstruction(branch(), [(20, 14), (25, 16), (20, 18)])))
    assert ft(c.longest(WITHOUT)[1]) == pytest.approx(3.0, abs=1e-6)


def test_a_hairline_between_a_cabinet_and_the_wall_is_no_floor():
    # review round 6, P3: a cabinet 1/32 in off the branch's west wall leaves 4 ft clear, not 4 ft 1/32 in
    c = only(measure(with_obstruction(branch(), rect(20 + 1 / 384, 14, 24, 18))))
    assert c.longest(WITHOUT)[1] == pytest.approx(48.0, abs=1e-6)
    assert c.width == pytest.approx(48.0, abs=1e-6)


# --- test 11: a dead end that branches ---------------------------------------------------------------------------

def test_11_a_dead_end_that_branches_runs_on_past_the_crossing_whose_other_way_is_closed():
    """Corridor 0 to 60 by 0 to 8, an exit each end; a stem x 26 to 34 reaching 10 ft past its wall; at its end a
    leg 8 ft wide (y 18 to 26) running 15 ft each side of x = 30, both ends closed: 15 + (4 + 10 + 4) = 33."""
    poly = [(0, 0), (60, 0), (60, 8), (34, 8), (34, 18), (45, 18), (45, 26), (15, 26), (15, 18), (26, 18), (26, 8),
            (0, 8)]
    got = only(measure(description([room("c", poly)],
                                   [door("a", (-0.25, 4), (0, 1), ("c", "outside"), exit_id="A"),
                                    door("b", (60.25, 4), (0, 1), ("c", "outside"), exit_id="B")])))
    assert sorted(ft(d.length[WITHOUT]) for d in got.dead_ends) == [33.0, 33.0]
    assert [ft(v) for v in got.longest(WITHOUT)] == [33.0, 8.0]


# --- test 8: a classroom door in a dead end (open question 7) ------------------------------------------------------

def classroom_in_dead_end():
    """A branch 8 ft wide (x 20 to 28), its end wall 26 ft beyond an 8-ft corridor with an exit at each end; a
    classroom (x 28.5 to 48.5, y 24 to 34) with its door 5 ft from the end (centre (28.25, 29)) and its own exterior
    exit C (centre (48.75, 29))."""
    poly = [(0, 0), (60, 0), (60, 8), (28, 8), (28, 34), (20, 34), (20, 8), (0, 8)]
    return description([room("c", poly), room("k", rect(28.5, 24, 48.5, 34), use="day_care")],
                       [door("a", (-0.25, 4), (0, 1), ("c", "outside"), exit_id="A"),
                        door("b", (60.25, 4), (0, 1), ("c", "outside"), exit_id="B"),
                        door("kd", (28.25, 29), (0, 1), ("c", "k")),
                        door("kx", (48.75, 29), (0, 1), ("k", "outside"), exit_id="C")])


def test_8_a_door_into_a_room_with_another_way_out_gives_two_readings():
    c = only(measure(classroom_in_dead_end()))
    assert ft(c.longest(WITHOUT)[0]) == 30.0                             # 26 + 4: the defined value
    assert ft(c.longest(WITH)[0]) == 5.0                                 # to the door, 5 ft from the end
    assert ft(c.longest(WITHOUT)[1]) == 8.0 and ft(c.longest(WITH)[1]) == 8.0


def test_8_a_door_into_a_room_with_no_other_way_out_ends_nothing():
    d = classroom_in_dead_end()
    d["doors"] = [x for x in d["doors"] if x["id"] != "kx"]
    c = only(measure(d))
    assert ft(c.longest(WITH)[0]) == 30.0 and ft(c.longest(WITHOUT)[0]) == 30.0


def test_8_a_room_whose_other_way_out_cant_be_reached_inside_it_ends_nothing():
    # casework right across the classroom at x 38 to 39: its exit C is beyond it, so no route from the door reaches C
    d = classroom_in_dead_end()
    d["rooms"][1]["obstructions"] = [{"outline": [list(p) for p in rect(38, 24, 39, 34)], "kind": "casework",
                                      "fixed": True}]
    c = only(measure(d))
    assert ft(c.longest(WITH)[0]) == 30.0


# --- test 16: a locked corridor ------------------------------------------------------------------------------------

def locked_side_corridor():
    """A corridor 8 ft wide from a closed end at x = 0; 15 ft along, a side corridor (x 11 to 19, y 8 to 20) with
    `lockable: true` joined by a passage, exit B at its end; the corridor goes on to a crossing (x 26 to 34, y -30 to
    38) whose centre line is 30 ft from the closed end, exits A (north) and C (south)."""
    poly = [(0, 0), (26, 0), (26, -30), (34, -30), (34, 38), (26, 38), (26, 8), (0, 8)]
    return description([room("m", poly), room("s", rect(11, 8, 19, 20), lockable=True)],
                       [door("a", (30, 38.25), (1, 0), ("m", "outside"), exit_id="A"),
                        door("c", (30, -30.25), (1, 0), ("m", "outside"), exit_id="C"),
                        door("b", (15, 20.25), (1, 0), ("s", "outside"), exit_id="B")],
                       passages=[(("m", "s"), [(11, 8), (19, 8)])])


def test_16_a_locked_side_corridor_never_ends_a_dead_end():
    got = measure(locked_side_corridor())
    # s opens onto m's dead end by a passage and can't be crossed: how far the dead end reaches through it isn't
    # worked out (a review of the open-room fix), so m's dead end isn't measured; never ended at s's exit B
    assert got["m"].stop is not None and "opens onto s" in got["m"].stop and not got["m"].dead_ends
    assert got["s"].stop is not None and "can't be crossed" in got["s"].stop
    assert ft(got["s"].width) == 8.0                                  # its width is still its own


# --- test 17: an H-plan corridor ----------------------------------------------------------------------------------

def h_plan():
    """Left leg 14 ft wide (x 0 to 14, y 14 to 70), right leg 8 ft wide (x 60 to 68, y 22 to 70), a bar 8 ft wide
    (y 40 to 48) between them; an exit at the top of each leg. Dead ends: the left leg's foot, 44 - 14 = 30 ft by
    14 ft; the right's, 44 - 22 = 22 ft by 8 ft."""
    poly = [(0, 14), (14, 14), (14, 40), (60, 40), (60, 22), (68, 22), (68, 70), (60, 70), (60, 48), (14, 48),
            (14, 70), (0, 70)]
    return description([room("c", poly)],
                       [door("a", (7, 70.25), (1, 0), ("c", "outside"), exit_id="A"),
                        door("b", (64, 70.25), (1, 0), ("c", "outside"), exit_id="B")])


def test_17_each_dead_end_has_its_own_length_and_least_width_and_the_corridor_the_cautious_pair():
    c = only(measure(h_plan()))
    pairs = sorted((ft(d.length[WITHOUT]), ft(d.width[WITHOUT])) for d in c.dead_ends)
    assert pairs == [(22.0, 8.0), (30.0, 14.0)]                       # 30 < 2.5 x 14 = 35; 22 > 20, not < 20
    assert [ft(v) for v in c.longest(WITHOUT)] == [30.0, 14.0]           # the longest, with its own width


# --- doors between corridors, and what needs review ----------------------------------------------------------------

def two_corridors_and_a_door():
    """Test 3's corridor cut in two by a door at x = 30 (rooms x 0 to 29.75 and 30.25 to 60), its branch on the
    west one: the dead end reaches exit B only through the door."""
    poly = [(0, 0), (29.75, 0), (29.75, 8), (28, 8), (28, 24), (20, 24), (20, 8), (0, 8)]
    return description([room("w", poly), room("e", rect(30.25, 0, 60, 8))],
                       [door("a", (-0.25, 4), (0, 1), ("w", "outside"), exit_id="A"),
                        door("b", (60.25, 4), (0, 1), ("e", "outside"), exit_id="B"),
                        door("x", (30, 4), (0, 1), ("w", "e"))])


def test_a_door_between_two_corridors_carries_the_way_across():
    assert [ft(v) for v in only(measure(two_corridors_and_a_door()), "w").longest(WITHOUT)] == [20.0, 8.0]


def test_one_exit_along_the_corridors_leaves_a_dead_end_unbounded():
    got = measure(l_corridor())["c"]
    assert got.stop is not None and "no point of the corridors" in got.stop
    assert ft(got.width) == 6.0


@pytest.mark.parametrize("poly, why", [
    ([(0, 0), (60, 0), (60, 8), (10, 8), (0, 4)], "right angles"),                     # a slanted wall
    ([(0, 0), (8, 0), (8, 8), (0, 8)], "runs neither way"),                              # a square
])
def test_a_corridor_not_made_of_straight_legs_at_right_angles_needs_review(poly, why):
    d = description([room("c", poly)], [door("a", (-0.25, 2), (0, 1), ("c", "outside"), exit_id="A")])
    got = measure(d)["c"]
    assert why in got.stop and got.stop == got.width_stop and got.dead_ends == []


def test_a_story_with_anything_to_review_measures_no_corridor():
    d = branch()
    d["doors"][0]["plan"]["clear_width"] = 1.5                       # a door under 24 in
    got = corridors(story(d), {"c": "corridor"}, None)["c"]
    assert got.stop and got.width_stop and got.width is None


def test_a_door_that_cant_be_put_on_the_centre_lines_needs_review(monkeypatch):
    monkeypatch.setattr(dead_ends, "_attach", lambda *a, **k: None)
    got = measure(branch())["c"]
    assert got.stop is not None and "isn't on any of the corridor's legs" in got.stop


def slot(width_ft):
    """Test 3's branch (8 ft wide, end wall 16 ft past the corridor) with a slot `width_ft` wide and 11 in deep in
    its end wall at x 23.75 onward."""
    d = branch()
    w = width_ft
    d["rooms"][0]["floor"] = [list(p) for p in [(0, 0), (60, 0), (60, 8), (28, 8), (28, 24), (23.75 + w, 24),
                                                (23.75 + w, 24 + 11 / 12), (23.75, 24 + 11 / 12), (23.75, 24),
                                                (20, 24), (20, 8), (0, 8)]]
    return d


def test_a_recess_that_lengthens_a_dead_end_counts_in_its_least_width():
    # a slot 0.5 ft wide: the dead end runs to its back, 20.917 ft, and its least width is the slot's, 0.5 ft
    # (exception 3: 20.917 < 2.5 x 0.5 = 1.25 is not met). Review round 3: it was the branch's 8 ft.
    length, width = only(measure(slot(0.5))).longest(WITHOUT)
    assert ft(length) == pytest.approx(16 + 11 / 12 + 4, abs=1e-9) and ft(width) == pytest.approx(0.5, abs=1e-9)


def test_a_hairline_sliver_in_the_end_wall_neither_lengthens_nor_narrows_a_dead_end():
    # 1/32 in wide (under the 1/16 in tolerance): 20 ft by 8 ft, as with no slot
    length, width = only(measure(slot(1 / 384))).longest(WITHOUT)
    assert ft(length) == pytest.approx(20.0, abs=1e-9) and ft(width) == 8.0


def end_wall(*notches):
    """Test 3's branch with these notches in its end wall (y 24): each (x0, x1, depth ft), a notch with steps given
    as [(x0, x1, depth), ...] nested, outermost first."""
    d = branch()
    top = [(28, 24)]
    for steps in notches:
        pts = []
        for x0, x1, depth in steps:
            pts.append((x0, x1, depth))
        # walk east to west along the end wall, into each step and back out
        (ox0, ox1, od) = pts[0]
        seq = [(ox1, 24), (ox1, 24 + od)]
        for x0, x1, depth in pts[1:]:
            seq += [(x1, 24 + od), (x1, 24 + depth), (x0, 24 + depth), (x0, 24 + od)]
        seq += [(ox0, 24 + od), (ox0, 24)]
        top += seq
    top += [(20, 24)]
    d["rooms"][0]["floor"] = [list(p) for p in [(0, 0), (60, 0), (60, 8), (28, 8)] + top + [(20, 8), (0, 8)]]
    return d


def test_a_stepped_recess_takes_its_narrowest_section():
    # a mouth 3 ft wide, 4 in deep (x 22.5 to 25.5), and in it a slot 0.5 ft wide (x 23.75 to 24.25) to 11 in: the
    # dead end runs to the slot's back, 20.917 ft, and its least width is the slot's 0.5 ft, never the mouth's 3 ft
    d = end_wall([(22.5, 25.5, 4 / 12), (23.75, 24.25, 11 / 12)])
    length, width = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(16 + 11 / 12 + 4, abs=1e-9) and ft(width) == pytest.approx(0.5, abs=1e-9)


def test_an_alcove_beside_a_separate_narrow_slot_takes_the_alcoves_width():
    # an alcove 3 ft wide, 11 in deep (x 20.5 to 23.5) and a separate slot 0.5 ft wide, 4 in deep (x 25 to 25.5):
    # 20.917 ft long; each slice adds the clear floor across it, so the least width is the alcove's 3 ft (round 5:
    # one width function over the clear floor, no longer the separate slot's 0.5)
    d = end_wall([(25, 25.5, 4 / 12)], [(20.5, 23.5, 11 / 12)])
    length, width = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(16 + 11 / 12 + 4, abs=1e-9) and ft(width) == pytest.approx(3.0, abs=1e-9)


def alcove_10_ft(blocker=None, hole=None):
    """A corridor 0 to 60 by 0 to 10, exits at both ends; a branch 10 ft wide (x 20 to 30) whose end wall is 20 ft
    past the corridor's wall (y 30), and in it an alcove 10 ft wide... the whole branch end: an alcove 10 ft wide,
    11 in deep (y 30 to 30.917). `blocker` / `hole`: casework / a column (x0, y0, x1, y1) in the alcove."""
    poly = [(0, 0), (60, 0), (60, 10), (30, 10), (30, 30), (29, 30), (29, 30 + 11 / 12), (21, 30 + 11 / 12), (21, 30),
            (20, 30), (20, 10), (0, 10)]
    return description([room("c", poly, obstructions=[rect(*blocker)] if blocker else (),
                             holes=[rect(*hole)] if hole else ())],
                       [door("a", (-0.25, 5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("b", (60.25, 5), (0, 1), ("c", "outside"), exit_id="B")])


@pytest.mark.parametrize("kind", ["blocker", "hole"])
def test_casework_or_a_column_in_an_end_alcove_narrows_the_dead_end(kind):
    # the alcove is 8 ft wide (x 21 to 29); casework or a column x 22 to 29 leaves 1 ft clear in it: the least width
    # is 1 ft (the dead end, 20 + 11/12 + 5 = 25.917 ft, then needs width over 10.37 for exception 3: not met)
    got = only(measure(alcove_10_ft(**{kind: (22, 30, 29, 30 + 11 / 12)})))
    length, width = got.longest(WITHOUT)
    assert ft(length) == pytest.approx(20 + 11 / 12 + 5, abs=1e-9)           # an obstruction never shortens it
    assert ft(width) == pytest.approx(1.0, abs=1e-9)


def test_walls_narrowing_an_end_alcove_narrow_the_dead_end():
    # the alcove walled down to 1 ft (x 21 to 22): its least width 1 ft
    d = alcove_10_ft()
    d["rooms"][0]["floor"] = [list(p) for p in [(0, 0), (60, 0), (60, 10), (30, 10), (30, 30), (22, 30),
                                                (22, 30 + 11 / 12), (21, 30 + 11 / 12), (21, 30), (20, 30), (20, 10),
                                                (0, 10)]]
    length, width = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(20 + 11 / 12 + 5, abs=1e-9) and ft(width) == pytest.approx(1.0, abs=1e-9)


def test_an_obstruction_in_the_leg_itself_narrows_the_dead_end():
    # casework 2 ft deep along the branch's west wall at y 15 to 18: 10 - 2 = 8 ft clear there
    length, width = only(measure(alcove_10_ft(blocker=(20, 15, 22, 18)))).longest(WITHOUT)
    assert ft(width) == pytest.approx(8.0, abs=1e-9)


def test_a_deep_mouth_with_a_short_slot_still_takes_the_slots_width():
    # a mouth 3 ft wide, 8 in deep, a slot 0.5 ft wide to 11 in in it: sliced at every corner, the slot's 0.5 ft
    d = end_wall([(22.5, 25.5, 8 / 12), (23.75, 24.25, 11 / 12)])
    length, width = only(measure(d)).longest(WITHOUT)
    assert ft(length) == pytest.approx(16 + 11 / 12 + 4, abs=1e-9) and ft(width) == pytest.approx(0.5, abs=1e-9)


# --- test 23: corridors that jog, widen or step (decision 6, amended 2026-11-22) -----------------------------------

def corridor_with(top, width=8.0):
    """A corridor 0 to 60 by 0 to `width`, an exit at each end (centre line y = width / 2), its north wall replaced
    between x 15 and 45 by `top` (the points from (45, width) back to (15, width), west-going)."""
    poly = [(0, 0), (60, 0), (60, width), *top, (0, width)]
    return description([room("c", poly)], [door("a", (-0.25, width / 2), (0, 1), ("c", "outside"), exit_id="A"),
                                           door("b", (60.25, width / 2), (0, 1), ("c", "outside"), exit_id="B")])


def test_23a_an_l_runs_along_both_centre_lines():
    # a stem x 20 to 28 to y 26 turning east into an arm y 18 to 26 closed at x 40: from (40, 22), 16 + 18 = 34 ft
    # (|40 - 24| + |22 - 4| = 34); least width 8
    c = only(measure(corridor_with([(28, 8), (28, 18), (40, 18), (40, 26), (20, 26), (20, 8)])))
    (d,) = c.dead_ends
    assert [ft(v) for v in d.start] == [40.0, 22.0]
    assert [ft(v) for v in c.longest(WITHOUT)] == [34.0, 8.0]
    assert ft(c.width) == 8.0                                         # straight legs at right angles: measured


def test_23b_a_jog_steps_across_and_its_throat_is_its_least_width():
    # a stem x 20 to 28 to y 20, jogging into x 23 to 31 closed at y 32: from (27, 32), 12 + 3 + 16 = 31 ft
    # (|27 - 24| + |32 - 4|); least width 5 ft, the throat between the jog's corners (23, 20) and (28, 20)
    c = measure(corridor_with([(28, 8), (28, 20), (31, 20), (31, 32), (23, 32), (23, 20), (20, 20), (20, 8)]))["c"]
    assert c.stop is None
    (d,) = c.dead_ends
    assert [ft(v) for v in d.start] == [27.0, 32.0]
    assert ft(d.length[WITHOUT]) == 31.0 and ft(d.width[WITHOUT]) == pytest.approx(5.0, abs=1e-9)
    assert c.width is None and "step, widen or jog" in c.width_stop          # which stretches give it: not worked out


def test_23c_a_widened_crossing_corridor_ends_the_dead_end_at_its_farther_centre_line():
    # the north wall stepped back to y 12 over x 15 to 45, a branch x 26 to 34 from there to y 30: from (30, 30), to
    # the corridor's own centre line y 4 (point C, the farther of its two): 26 ft; the widened part's y 6: 24; the
    # near edge: 18
    c = measure(corridor_with([(45, 8), (45, 12), (34, 12), (34, 30), (26, 30), (26, 12), (15, 12), (15, 8)]))["c"]
    assert c.stop is None
    (d,) = c.dead_ends
    assert [ft(v) for v in d.start] == [30.0, 30.0]
    assert ft(d.length[WITHOUT]) == 26.0 and ft(d.width[WITHOUT]) == 8.0
    assert [ft(v) for v in d.line[WITHOUT][-1]] == [30.0, 4.0]


def test_23d_a_t_ends_at_the_crossing_corridors_centre_line_never_its_near_edge():
    # the corridor 10 ft wide (centre line y 5), a branch x 27 to 33 to y 30: 30 - 5 = 25 ft (20 + 5); least width 6.
    # Over 20 and not under 2.5 x 6 = 15: it fails 1018.4, where the near edge (20) would comply
    c = only(measure(corridor_with([(33, 10), (33, 30), (27, 30), (27, 10)], width=10.0)))
    assert [ft(v) for v in c.longest(WITHOUT)] == [25.0, 6.0]
    assert ft(c.width) == 6.0


def test_23e_a_wall_stepping_under_12_in_moves_no_centre_line():
    # test 3's branch with its east wall stepped out 4 in from y 14 to its end: one centre line, x 24 1/6, midway
    # between the outermost walls: 24 - 4 = 20 ft, as with no step; least width 8 (at y 8 to 14)
    d = branch()
    d["rooms"][0]["floor"] = [list(p) for p in [(0, 0), (60, 0), (60, 8), (28, 8), (28, 14), (28 + 1 / 3, 14),
                                                (28 + 1 / 3, 24), (20, 24), (20, 8), (0, 8)]]
    c = measure(d)["c"]
    assert c.stop is None
    (de,) = c.dead_ends
    assert ft(de.start[0]) == pytest.approx(24 + 1 / 6, abs=1e-9) and ft(de.start[1]) == 24.0
    assert ft(de.length[WITHOUT]) == 20.0 and ft(de.width[WITHOUT]) == pytest.approx(8.0, abs=1e-9)
    assert c.width is None and "step, widen or jog" in c.width_stop


def test_23e_walls_wandering_12_in_or_more_in_all_need_review():
    # two steps of 8 in each (x 28 2/3 from y 14, 29 1/3 from y 19): 16 in in all
    d = branch()
    d["rooms"][0]["floor"] = [list(p) for p in [(0, 0), (60, 0), (60, 8), (28, 8), (28, 14), (28 + 2 / 3, 14),
                                                (28 + 2 / 3, 19), (29 + 1 / 3, 19), (29 + 1 / 3, 24), (20, 24),
                                                (20, 8), (0, 8)]]
    c = measure(d)["c"]
    assert c.dead_ends == [] and "12 in or more" in c.stop and c.stop == c.width_stop


def test_23f_an_island_needs_review_a_column_doesnt():
    # a corridor 0 to 12 wide round an island 20 by 4 ft (x 20 to 40, y 4 to 8): two passages, not followed
    d = corridor_with([], width=12.0)
    d["rooms"][0]["holes"] = [[list(p) for p in rect(20, 4, 40, 8)]]
    c = measure(d)["c"]
    assert c.dead_ends == [] and "island" in c.stop and c.stop == c.width_stop
    d["rooms"][0]["holes"] = [[list(p) for p in rect(29.5, 5.5, 30.5, 6.5)]]      # a column 1 ft square
    c = measure(d)["c"]
    assert c.stop is None and c.dead_ends == [] and ft(c.width) == 11.0        # it narrows the width: 12 - 1


# --- test 24: one corridor, one centre line at each place (review round 1, 2026-11-22) -----------------------------

def test_24a_a_narrower_stretch_never_runs_its_centre_line_inside_a_wider_one():
    # a branch x 20 to 32 from the corridor's wall (y 8) to y 30, narrowing to x 20 to 26 up to y 46: from (23, 46),
    # 16 down to the narrowing, a step 3 ft east to the wide stretch's centre line x 26, 26 down to y 4: 45 ft
    # (|23 - 26| + |46 - 4|). The narrow stretch's line run on inside the wide one made a loop of two parallel lines,
    # whose two sides were read as two ways: 16 ft
    c = measure(corridor_with([(32, 8), (32, 30), (26, 30), (26, 46), (20, 46), (20, 8)]))["c"]
    assert c.stop is None
    (d,) = c.dead_ends
    assert [ft(v) for v in d.start] == [23.0, 46.0] and ft(d.length[WITHOUT]) == 45.0


def test_24b_a_corridor_narrowing_toward_its_closed_end_is_one_line_past_an_unrelated_branch():
    # 12 ft wide for x 0 to 40, 6 ft for x 40 to 60 (closed at x 60), a branch x 10 to 18 to y 30; exit A in the west
    # wall (centre y 6), exit B in the south wall at x 30. From (60, 3): 20 west to the narrowing, a step 3 ft to the
    # wide stretch's centre line y 6, 10 on to exit B's door: 33 ft, the branch or no branch (it was 20.0 with it)
    poly = [(0, 0), (60, 0), (60, 6), (40, 6), (40, 12), (18, 12), (18, 30), (10, 30), (10, 12), (0, 12)]
    doors = [door("a", (-0.25, 6), (0, 1), ("c", "outside"), exit_id="A"),
             door("b", (30, -0.25), (1, 0), ("c", "outside"), exit_id="B")]
    for shape in (poly, [(0, 0), (60, 0), (60, 6), (40, 6), (40, 12), (0, 12)]):
        c = measure(description([room("c", shape)], doors))["c"]
        assert c.stop is None
        east = [d for d in c.dead_ends if ft(d.start[0]) == 60.0]
        assert [ft(d.length[WITHOUT]) for d in east] == [33.0]
        assert [ft(v) for v in east[0].start] == [60.0, 3.0]


# --- test 25: a step only between two centre lines that run there (review round 2, 2026-11-22) --------------------

def test_25a_a_staircase_branch_never_ends_its_dead_end_at_a_step_that_lands_on_no_line():
    # a corridor 0 to 60 by 0 to 6, exits at both ends (centre line y 3); a branch whose walls step one side at a time:
    # x 25 to 40 from y 6 to 10, 25 to 38 to y 16, 24 to 38 to y 30, 23 to 37 to y 40, closed. From (30, 40): 10 down
    # to y 30, a step 1 east, 14 down to y 16, a step 0.5, 6 down to y 10, a step 1, 7 down to the corridor's centre
    # line: 39.5 ft (|30 - 32.5| + |40 - 3| = 39.5). A step drawn at the end of a stretch where a centre line no
    # longer runs ended on no line, made a triangle of no area with others there, and the dead end stopped at 10 ft
    poly = [[60, 0], [0, 0], [0, 6], [25, 6], [25, 16], [24, 16], [24, 30], [23, 30], [23, 40], [37, 40], [37, 30],
            [38, 30], [38, 10], [40, 10], [40, 6], [60, 6]]
    c = measure(description([room("c", poly)], [door("a", (-0.25, 3), (0, 1), ("c", "outside"), exit_id="A"),
                                                door("b", (60.25, 3), (0, 1), ("c", "outside"), exit_id="B")]))["c"]
    assert c.stop is None
    (d,) = c.dead_ends
    assert [ft(v) for v in d.start] == [30.0, 40.0] and ft(d.length[WITHOUT]) == 39.5


def test_25b_anything_unexpected_is_the_corridors_needs_review_never_a_crash(monkeypatch):
    def boom(*a, **k):
        raise KeyError(None)
    monkeypatch.setattr(dead_ends, "_dead_ends", boom)
    got = measure(branch())["c"]
    assert got.dead_ends == [] and "failed" in got.stop and "KeyError" in got.stop and got.stop == got.width_stop
    # a Stop raised inside is the corridor's reason too, never out of the story (review round 3)
    monkeypatch.setattr(dead_ends, "_dead_ends", lambda *a, **k: (_ for _ in ()).throw(
        dead_ends.Stop("corridor_not_legs", why="x")))
    got = measure(branch())["c"]
    assert got.dead_ends == [] and "(x)" in got.stop and got.stop == got.width_stop


def test_25c_the_fuzzs_seed_14_is_measured_never_a_crash():
    # a corridor with one-sided steps in both walls, a staircase branch north (x 3 to 13, widening to 3 to 14.5 and
    # 6 to 14.5) and a short one (x 44.5 to 50.5), exits in its east end and its south wall: before the fix a node
    # joined by a step alone looked like a closed end and the story failed with KeyError(None). Now each dead end is
    # measured and none is shorter than the brute-force bound (test_routes_dead_end_cross_check.py, fuzz seed 14)
    poly = [[35.0, -4.5], [35.0, -1.5], [20.0, -1.5], [20.0, 0.0], [0.0, 0.0], [0.0, 6.0], [3.0, 6.0], [3.0, 24.0],
            [6.0, 24.0], [6.0, 32.0], [14.5, 32.0], [14.5, 12.0], [13.0, 12.0], [13.0, 6.0], [44.5, 6.0], [44.5, 14.0],
            [49.5, 14.0], [49.5, 10.0], [50.5, 10.0], [50.5, 6.0], [60.0, 6.0], [60.0, -4.5]]
    c = measure(description([room("c", poly)], [door("b", (60.25, 0.75), (0, 1), ("c", "outside"), exit_id="B"),
                                                door("m", (26.5, -1.75), (1, 0), ("c", "outside"), exit_id="M")]))["c"]
    assert c.stop is None and len(c.dead_ends) == 3



def two_corridors():
    """Review rounds 3 and 4: "a", a corridor far off (y 100 to 111) whose centre lines can't be worked out (a notch 5
    ft wide, 2 to 3 ft deep in its north wall: "don't all meet", found only after its centre lines are drawn on the
    graph the story's corridors share); "c1", a corridor 0 to 60 by 0 to 6 with a branch x 28 to 34 to y 30. Floors
    are worked in the order of their ids, so "a" goes first and its centre lines are on the graph before c1's."""
    return description([room("a", [[0, 100], [0, 110], [20, 110], [20, 113], [25, 113], [25, 111], [60, 111],
                                   [60, 100], [25, 100], [20, 100]]),
                        room("c1", [[0, 0], [60, 0], [60, 6], [34, 6], [34, 30], [28, 30], [28, 6], [0, 6]])],
                       [door("a1", (-0.25, 105), (0, 1), ("a", "outside"), exit_id="C"),
                        door("a2", (60.25, 105.5), (0, 1), ("a", "outside"), exit_id="E"),
                        door("c", (-0.25, 3), (0, 1), ("c1", "outside"), exit_id="A"),
                        door("d", (60.25, 3), (0, 1), ("c1", "outside"), exit_id="B")])


def test_25d_one_corridor_that_cant_be_worked_out_never_takes_anothers_figure():
    # c1's branch: 30 - 3 = 27 ft; "a" needs review for its own reason. Two things keep "a"'s leftover centre lines
    # (left on the shared graph when it stops) from c1: "a" takes them away when it stops (test 25e), and a closed end
    # on no corridor's stretch is never measured. With neither, a leftover closed end belonged to no floor and the
    # story failed (KeyError: None), c1's figure lost with it
    got = measure(two_corridors())
    assert got["c1"].stop is None and [ft(d.length[WITHOUT]) for d in got["c1"].dead_ends] == [27.0]
    assert "don't all meet" in got["a"].stop and "failed" not in got["a"].stop


def test_25e_a_floor_that_fails_leaves_nothing_on_the_shared_graph():
    s = story(two_corridors())
    g, legs = dead_ends._Graph(), []
    with pytest.raises(dead_ends.Stop):
        dead_ends._group(s, [s.rooms["a"]], g, legs)
    assert g.xy == [] and g.edges == [] and g.adj == [] and g.steps == {} and legs == []


def test_25f_a_step_passing_a_third_place_or_a_place_reached_by_steps_alone_needs_review():
    # the guards, on a graph built by hand: a step from (0, 0) to (0, 10) passing the place (0, 5); a place joined
    # only by a step. Each is checked over the floor's own places only
    g = dead_ends._Graph()
    a, m, b = g.node((0.0, 0.0)), g.node((0.0, 60.0)), g.node((0.0, 120.0))
    with pytest.raises(dead_ends.Stop) as stop:
        dead_ends._step_passes_none(g, a, b, range(3))
    assert "passes a third" in stop.value.reason
    dead_ends._step_passes_none(g, a, b, [a, b])                     # another floor's place is never looked at
    c = g.node((120.0, 0.0))
    g.edge(a, c, 0, (0.0, 120.0))                                    # a centre line
    g.edge(c, b, None, (0.0, 0.0))                                   # a step alone to b
    with pytest.raises(dead_ends.Stop) as stop:
        dead_ends._every_place_on_a_line(g, range(4))
    assert "ends on none" in stop.value.reason
    dead_ends._every_place_on_a_line(g, [a, c])



def test_25g_a_floors_checks_look_at_its_own_places_only():
    # pins the place-reached-by-steps-alone check's scoping only (the step-passing-a-third-place check's scoping is
    # unpinned: no step of the branch lies near the leftover). An earlier floor's place on the shared graph joined by a step alone (built by hand: no real layout was found to
    # leave one, see test 25d), far off; then test 3's branch, a healthy floor, on the same graph: its checks look at
    # its own places only, so it is worked out (20 ft). Looking at every place of the graph, it would need review
    # ("a step of its centre lines ends on none")
    s = story(branch())
    g, legs = dead_ends._Graph(), []
    a, b = g.node((0.0, 5000.0)), g.node((120.0, 5000.0))
    g.edge(a, b, None, (0.0, 0.0))
    floor = dead_ends._group(s, [s.rooms["c"]], g, legs)
    assert floor.legs and len(g.xy) > 2


# ---- the least width over corners, crossings and doors (2026-11-29: a false pass under 1020.5 exception 3) ---------

def _casework(o):
    return {"outline": [list(p) for p in o], "kind": "casework", "fixed": True}


def test_casework_at_a_junction_inside_a_dead_end_narrows_its_least_width():
    """A 10 ft corridor m (x 0 to 80, exits at its ends); a 10 ft branch s north from x 35 to 45, closed at y 29; a
    closed stub b east off s (y 14 to 24); casework 5 ft deep on s's west wall opposite the stub (x 35 to 40, y 14 to
    24), in the junction's floor, nobody's own stretch: before, it counted nowhere (least width 10: 24 ft is under 2.5
    x 10, no limit); by hand the least width there is 10 - 5 = 5 (24 ft is not under 12.5: the 20 ft limit holds)."""
    def t(casework):
        s = room("s", rect(35, 10, 45, 29))
        if casework:
            s["obstructions"] = [_casework(rect(35, 14, 40, 24))]
        return description([room("m", rect(0, 0, 80, 10)), s, room("b", rect(45, 14, 55, 24))],
                           [door("a", (-0.25, 5), (0, 1), ("m", "outside"), exit_id="A"),
                            door("b", (80.25, 5), (0, 1), ("m", "outside"), exit_id="B")],
                           passages=[(("m", "s"), [(35, 10), (45, 10)]), (("s", "b"), [(45, 14), (45, 24)])])
    (plain,) = measure(t(False))["s"].dead_ends
    assert ft(plain.length[WITHOUT]) == pytest.approx(24, abs=0.1) and ft(plain.width[WITHOUT]) == pytest.approx(10)
    (narrow,) = measure(t(True))["s"].dead_ends
    assert ft(narrow.length[WITHOUT]) == pytest.approx(24, abs=0.1) and ft(narrow.width[WITHOUT]) == pytest.approx(5)


def test_casework_in_a_corner_of_a_dead_end_narrows_its_least_width():
    """A 6 ft stem s (x 37 to 43) north from m to y 40, turning east into t (y 34 to 40), closed at x 70; casework 3 ft
    deep in the corner square (x 37 to 43, y 37 to 40). By hand: 34 ft up s's centre line (y 3 to 37) and 30 east
    (x 40 to 70), 64 ft; least width 6 - 3 = 3 at the corner (before: 6)."""
    s = room("s", rect(37, 6, 43, 40))
    s["obstructions"] = [_casework(rect(37, 37, 43, 40))]
    found = measure(description([room("m", rect(0, 0, 80, 6)), s, room("t", rect(43, 34, 70, 40))],
                                [door("a", (-0.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
                                 door("b", (80.25, 3), (0, 1), ("m", "outside"), exit_id="B")],
                                passages=[(("m", "s"), [(37, 6), (43, 6)]), (("s", "t"), [(43, 34), (43, 40)])]))
    (de,) = [d for c in found.values() for d in c.dead_ends]
    assert ft(de.length[WITHOUT]) == pytest.approx(64, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(3, abs=0.01)


def test_a_door_between_corridors_in_a_dead_end_is_its_least_width():
    """Gordium's reading (docs/questions_for_architects.md 4.8): a dead-end corridor d 20 ft wide (x 20 to 40, y 8.5
    to 38.5) reached from m through a 3 ft door (x 28.5 to 31.5 in the 6 in wall): its least width is the doorway's
    3 ft, not the corridor's 20 (before: 20, and 34.5 ft passed as under 2.5 x 20). By hand 30 ft up d's centre line
    (x 30) and 4.5 across the door to m's (y 4): 34.5 ft."""
    found = measure(description([room("m", rect(0, 0, 60, 8)), room("d", rect(20, 8.5, 40, 38.5))],
                                [door("a", (-0.25, 4), (0, 1), ("m", "outside"), exit_id="A"),
                                 door("b", (60.25, 4), (0, 1), ("m", "outside"), exit_id="B"),
                                 door("x", (30, 8.25), (1, 0), ("m", "d"))]))
    (de,) = found["d"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(34.5, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(3)
    assert de.door[WITHOUT] is True and de.mouth[WITHOUT] == pytest.approx((30 * 12, 8.5 * 12))   # mouth: d's side


def test_casework_in_a_corners_outer_quarter_narrows_the_turn_to_its_gap():
    """Review round 1 (two skeptics): casework in a corner's outer quarter, past both centre lines, was in no cut (10
    ft read; 24 ft passed as under 2.5 x 10). A 10 ft stem s (x 35 to 45) north from m to y 22, turning east into t (y
    12 to 22), closed at x 52; casework x 35 to 40, y 17 to 22. By hand, turning, a person passes between the inner
    corner (45, 12) and the casework's corner (40, 17): 7.07 ft, the least width (24 ft is not under 17.7)."""
    s = room("s", rect(35, 10, 45, 22))
    s["obstructions"] = [_casework(rect(35, 17, 40, 22))]
    found = measure(description([room("m", rect(0, 0, 80, 10)), s, room("t", rect(45, 12, 52, 22))],
                                [door("a", (-0.25, 5), (0, 1), ("m", "outside"), exit_id="A"),
                                 door("b", (80.25, 5), (0, 1), ("m", "outside"), exit_id="B")],
                                passages=[(("m", "s"), [(35, 10), (45, 10)]), (("s", "t"), [(45, 12), (45, 22)])]))
    (de,) = [d for c in found.values() for d in c.dead_ends]
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(5, 5), abs=0.05)


def test_an_obstruction_in_the_crossing_before_point_c_is_the_crossing_corridors():
    """Review round 1 (three reviewers): the last stretch, from the branch's own walls to point C on m's centre line,
    lies on m's floor; a 2 ft column there (x 39 to 41, y 6 to 8) narrowed the branch's dead end to 8 ft (a false
    fail at 23 ft). It is m's floor, and round 1 kept the branch's 10 ft; but sparing the crossing's obstructions read
    wider than main where the crossing is a widening drawn in the dead end's own room (a skeptic on the throat fix,
    seed 52867, below), so the dead end is never read wider than its walk read whole to point C: the column's two
    diagonal gaps to the branch's wall ends, 2 x sqrt(4^2 + 2^2) = 8.94 ft (main reads 10; a false fail at worst,
    never a pass)."""
    m = room("m", rect(0, 0, 80, 10))
    m["obstructions"] = [_casework(rect(39, 6, 41, 8))]
    found = measure(description([m, room("s", rect(35, 10, 45, 28))],
                                [door("a", (-0.25, 5), (0, 1), ("m", "outside"), exit_id="A"),
                                 door("b", (80.25, 5), (0, 1), ("m", "outside"), exit_id="B")],
                                passages=[(("m", "s"), [(35, 10), (45, 10)])]))
    (de,) = found["s"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(23, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(2 * math.hypot(4, 2), abs=0.01)


def test_casework_in_a_widening_drawn_in_the_dead_ends_room_is_never_read_past():
    """A skeptic on the throat fix (focused fuzz seed 52867; main 3.25 ft, #343 7.0, true 3.90): s's lower part (x 15
    to 28.75, y 6 to 12) is joined to m (y 0 to 6) by a passage its whole width, so the corridors read it as m's
    widening, point C on its centre line (y 6), the mouth at its top (y 12, the 7 ft throat into s's upper part).
    Casework in it (x 24.5 to 28.25, y 7 to 10) was past the mouth, so left out: 7 ft, though the length runs through
    it. Never wider than the walk read whole: at most main's 3.25 ft."""
    s = room("s", [(28.75, 6.0), (28.75, 12.0), (35.5, 12.0), (35.5, 31.25), (21.75, 31.25), (21.75, 12.0),
                   (15.0, 12.0), (15.0, 6.0)])
    s["obstructions"] = [_casework(rect(16.25, 6.0, 19.0, 6.75)), _casework(rect(15.0, 6.0, 16.0, 7.75)),
                         _casework(rect(24.5, 7.0, 28.25, 10.0))]
    found = measure(description([room("m", rect(0, 0, 80, 6)), s],
                                [door("a", (-0.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
                                 door("b", (80.25, 3), (0, 1), ("m", "outside"), exit_id="B")],
                                passages=[(("m", "s"), [(15, 6), (28.75, 6)])]))
    (de,) = found["s"].dead_ends
    assert ft(de.width[WITHOUT]) <= 3.25 + 0.01


# ---- review round 2 (2026-11-29): the true gap through a corner, crossing or mouth; two doors side by side ----------

def _exits_m():
    return [door("a", (-0.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
            door("b", (80.25, 3), (0, 1), ("m", "outside"), exit_id="B")]


def test_a_table_in_a_crossing_passed_straight_through_narrows_it_only_by_what_it_leaves():
    """A 5 ft corridor (x 38 to 43) north from m (y 0 to 6) crosses a closed 10 ft hall h (y 20 to 30, x 20 to 60) and
    runs on to its closed end at y 50; a 3 ft table in the crossing (x 39 to 42, y 23 to 26). Before, the cut across
    the 5 ft corridor through the table read 2 ft, though the hall's floor opens on both sides of it (a false fail).
    By hand: the corridor's own walls end at the hall's corners (38, 20), (43, 20), (38, 30), (43, 30); between the
    corners 5 ft; round the table, (38, 20) to the table's corner (39, 23) is 3.16 ft and as much on the other side:
    the least width stays 5. Its length: 50 - 3 = 47 ft."""
    h = room("h", rect(20, 20, 60, 30))
    h["obstructions"] = [_casework(rect(39, 23, 42, 26))]
    rooms = [room("m", rect(0, 0, 80, 6)), room("s1", rect(38, 6, 43, 20)), h, room("s2", rect(38, 30, 43, 50))]
    found = measure(description(rooms, _exits_m(), passages=[(("m", "s1"), [(38, 6), (43, 6)]),
                                                            (("s1", "h"), [(38, 20), (43, 20)]),
                                                            (("h", "s2"), [(38, 30), (43, 30)])]))
    (de,) = found["s2"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(47, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(5)


@pytest.mark.parametrize("widths", [(3, 5), (5, 3)])
def test_two_doors_side_by_side_between_corridors_count_by_the_narrower(widths):
    """Gordium's reading (4.8), round 2: two doors side by side in the 6 in wall between a 10 ft corridor v (x 35 to
    45, north from m to y 40) and a 20 ft dead-end corridor d (x 30 to 50, y 40.5 to 70.5), 3 ft and 5 ft wide, both
    meeting v's and d's centre lines at the same places: the dead end's least width is the narrower door's, 3 ft,
    whichever comes first in the file (before: the first's). By hand 70.5 - 5 = 65.5 ft down x 40 to m's centre line."""
    ds = [door("a", (-0.25, 5), (0, 1), ("m", "outside"), exit_id="A"),
          door("b", (80.25, 5), (0, 1), ("m", "outside"), exit_id="B"),
          door("x1", (37.5, 40.25), (1, 0), ("v", "d"), width=widths[0]),
          door("x2", (42.5, 40.25), (1, 0), ("v", "d"), width=widths[1])]
    rooms = [room("m", rect(0, 0, 80, 10)), room("v", rect(35, 10, 45, 40)), room("d", rect(30, 40.5, 50, 70.5))]
    (de,) = measure(description(rooms, ds, passages=[(("m", "v"), [(35, 10), (45, 10)])]))["d"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(65.5, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(3)


def test_casework_at_a_corners_inner_corner_narrows_the_turn_to_its_gap_from_the_outer_walls():
    """Round 2: casework 3 ft square at a corner's inner corner (x 40 to 43, y 34 to 37) read 0 ft (the gap from the
    inner corner, which it stands on: a false fail). A 6 ft stem s (x 37 to 43) north from m to y 40, turning east
    into t (y 34 to 40), closed at x 70. By hand, turning, a person passes between the casework and s's west wall (x
    37 to 40) or t's north wall (y 37 to 40): 3 ft, the least width; 34 + 30 = 64 ft long."""
    s = room("s", rect(37, 6, 43, 40))
    s["obstructions"] = [_casework(rect(40, 34, 43, 37))]
    found = measure(description([room("m", rect(0, 0, 80, 6)), s, room("t", rect(43, 34, 70, 40))], _exits_m(),
                                passages=[(("m", "s"), [(37, 6), (43, 6)]), (("s", "t"), [(43, 34), (43, 40)])]))
    (de,) = [d for c in found.values() for d in c.dead_ends]
    assert ft(de.length[WITHOUT]) == pytest.approx(64, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(3, abs=0.01)


def test_casework_on_a_run_to_an_exit_door_in_the_corridor_narrows_its_dead_end():
    """Round 2: a dead end ending at an exit door in its corridor's own wall has no crossing at its end; its whole run
    is its own. A 10 ft corridor (x 0 to 60, y 0 to 10), an exit at its west end and one in its south wall at x 45, a
    6 ft stub south (x 47 to 53, y -12 to 0); casework 7 ft deep on the north wall at x 46 to 49. The corridor's east
    end is a dead end from x 60 along y 5 to the door at x 45: 15 ft, its least width 10 - 7 = 3 ft at the casework
    (before: 10, the run to the door left out as a crossing's floor; 15 ft passed as under 2.5 x 10)."""
    c = room("c", [(47, -12), (47, 0), (0, 0), (0, 10), (60, 10), (60, 0), (53, 0), (53, -12)])
    c["obstructions"] = [_casework(rect(46, 3, 49, 10))]
    found = measure(description([c], [door("a", (-0.25, 5), (0, 1), ("c", "outside"), exit_id="A"),
                                      door("b", (45, -0.25), (1, 0), ("c", "outside"), exit_id="B")]))
    (de,) = [d for d in found["c"].dead_ends if ft(d.length[WITHOUT]) == pytest.approx(15, abs=0.1)]
    assert ft(de.width[WITHOUT]) == pytest.approx(3)


def test_a_dead_end_opening_onto_its_corridor_through_a_narrower_mouth_is_as_wide_as_the_mouth():
    """Round 2: a dead end wider than the opening it leaves by. An 8 ft room-like dead end (x 18 to 26, y 13.5 to
    23.5) opens onto a widened part of the corridor (x 20 to 45, y 8 to 13.5; the corridor y 0 to 8, x 0 to 60) that
    starts 2 ft east of its west wall. By hand the opening at y 13.5 runs from the widened part's corner (20, 13.5) to
    the dead end's east wall (26): 6 ft, its least width (before: 8). 23.5 - 6.75 = 16.75 ft to the widened part's
    centre line."""
    c = room("c", [(60, 8), (60, 0), (0, 0), (0, 8), (20, 8), (20, 13.5), (18, 13.5), (18, 23.5), (26, 23.5),
                   (26, 13.5), (45, 13.5), (45, 8)])
    found = measure(description([c], [door("a", (-0.25, 4), (0, 1), ("c", "outside"), exit_id="A"),
                                      door("b", (60.25, 4), (0, 1), ("c", "outside"), exit_id="B")]))
    (de,) = found["c"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(16.75, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(6)


def test_a_turn_out_of_a_room_offset_from_the_corridor_below_is_as_wide_as_the_opening():
    """Round 2: a 4 ft deep, 5.5 ft wide room-like end (x 27 to 32.5, y 22 to 26) sits 2 ft west of the 5.5 ft
    corridor below it (x 29 to 34.5, y 16 to 22; 6 ft, x 28.5 to 34.5, from y 10). The dead end turns out of it into
    the corridor below: by hand through the opening at y 22 from the corridor's west wall (29) to the room's east wall
    (32.5), 3.5 ft, its least width (before: 4, the room's depth across its centre line)."""
    c = room("c", [(0, 0), (0, 10), (28.5, 10), (28.5, 16), (29, 16), (29, 22), (27, 22), (27, 26), (32.5, 26),
                   (32.5, 22), (34.5, 22), (34.5, 10), (50, 10), (50, 3), (45, 3), (45, 0)])
    found = measure(description([c], [door("m", (47.5, 2.75), (1, 0), ("c", "outside"), exit_id="M"),
                                      door("a", (-0.25, 5), (0, 1), ("c", "outside"), exit_id="A")]))
    (de,) = [d for d in found["c"].dead_ends if ft(d.length[WITHOUT]) > 20]
    assert ft(de.width[WITHOUT]) == pytest.approx(3.5)


def test_a_walk_through_a_walls_corner_keeps_the_cut_across_the_leg():
    """Round 2: where the dead end's centre lines jog through a wall's very corner, the walls on its two sides touch
    there and the gap read 0 ft (a false fail); the sides can't be told apart, so the cut across the leg is kept. A
    stub stepping out from 3 ft (x 43.5 to 46.5, y -23 to -17) to 4 (x 42.5, to y -11) to 8 (x 38.5, to y -3), into a
    widened corridor (x 25 to 55, y -3 to 10): by hand its least width is the 3 ft at its closed end."""
    c = room("c", [(43.5, -23), (43.5, -17), (42.5, -17), (42.5, -11), (38.5, -11), (38.5, -3), (25, -3), (25, 0),
                   (0, 0), (0, 10), (60, 10), (60, 0), (55, 0), (55, -3), (46.5, -3), (46.5, -23)])
    found = measure(description([c], [door("m", (34, -3.25), (1, 0), ("c", "outside"), exit_id="M"),
                                      door("a", (-0.25, 5), (0, 1), ("c", "outside"), exit_id="A")]))
    (de,) = [d for d in found["c"].dead_ends if ft(d.length[WITHOUT]) > 30]
    assert ft(de.width[WITHOUT]) == pytest.approx(3)


# ---- review round 3 (2026-11-30): doors at a dead end's end; the diagonal gap between staggered casework ----------

def _exits_m5():
    return [door("a", (-0.25, 5), (0, 1), ("m", "outside"), exit_id="A"),
            door("b", (80.25, 5), (0, 1), ("m", "outside"), exit_id="B")]


@pytest.mark.parametrize("widths", [(5, 3), (3, 5)])
def test_a_dead_end_left_only_through_doors_is_as_wide_as_the_narrower_door(widths):
    """Round 3 (a cold reviewer, two skeptics): a 20 ft dead-end corridor d (x 30 to 50, y 10.5 to 40.5) opens onto m
    (y 0 to 10, an exit at each end) through two doors in the 6 in wall, at x 38 and x 43, 5 ft and 3 ft wide. Both meet
    d's centre line at its south end but m's at two places, so the dead end ends at d's wall (30 ft) and walked no door:
    it read 20 ft wide, and 30 ft passed as under 2.5 x 20 (with one 3 ft door it fails). By hand it is left only
    through the doors: the narrower, 3 ft, counts (Gordium's reading, 4.8), whichever comes first in the file."""
    ds = _exits_m5() + [door("x1", (38, 10.25), (1, 0), ("m", "d"), width=widths[0]),
                        door("x2", (43, 10.25), (1, 0), ("m", "d"), width=widths[1])]
    (de,) = measure(description([room("m", rect(0, 0, 80, 10)), room("d", rect(30, 10.5, 50, 40.5))], ds))["d"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(30, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(3)
    assert de.door[WITHOUT] is True                      # a door's width is its least (a rule failing on it reviews)


@pytest.mark.parametrize("y0", [23, 13])
def test_benches_staggered_on_a_dead_ends_two_walls_count_by_the_diagonal_gap(y0):
    """Round 3: a 12 ft branch s (x 30 to 42) north from m to y 29, 24 ft to m's centre line; 2 ft benches on its two
    walls, staggered by 6 in (west x 30 to 32, y0 to y0 + 2; east x 40 to 42, y0 + 2.5 to y0 + 4.5). Each straight cut
    across reads 10 ft (24 < 25: no limit). By hand people pass between the benches' corners (32, y0 + 2) and (40,
    y0 + 2.5): sqrt(8^2 + 0.5^2) = 8.016 ft (2.5 x 8.016 = 20.04: the 20 ft limit holds), wherever they stand (before:
    8.016 only near the mouth)."""
    s = room("s", rect(30, 10, 42, 29))
    s["obstructions"] = [_casework(rect(30, y0, 32, y0 + 2)), _casework(rect(40, y0 + 2.5, 42, y0 + 4.5))]
    (de,) = measure(description([room("m", rect(0, 0, 80, 10)), s], _exits_m5(),
                                passages=[(("m", "s"), [(30, 10), (42, 10)])]))["s"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(24, abs=0.1)
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(8, 0.5), abs=0.01)


def test_casework_just_past_a_widening_counts_by_its_gap_to_the_widenings_corner():
    """Round 3: a 12 ft corridor (x 0 to 50, y 0 to 12), an exit at its west end and one in its south wall at x 46,
    widening 1 ft each side (y -1 to 13) on to its closed end at x 70: a 24 ft dead end. Casework 4 ft deep on the wide
    part's north wall 6 in past the widening (x 50.5 to 52.5, y 9 to 13). By hand people pass between its corner (50.5,
    9) and the widening's south corner (50, 0): sqrt(0.5^2 + 9^2) = 9.014 ft (before: 10, the cut across; 24 < 25
    passed, though 2.5 x 9.014 = 22.5 holds it to 20 ft)."""
    c = room("c", [(0, 0), (50, 0), (50, -1), (70, -1), (70, 13), (50, 13), (50, 12), (0, 12)])
    c["obstructions"] = [_casework(rect(50.5, 9, 52.5, 13))]
    found = measure(description([c], [door("a", (-0.25, 6), (0, 1), ("c", "outside"), exit_id="A"),
                                      door("b", (46, -0.25), (1, 0), ("c", "outside"), exit_id="B")]))
    (de,) = found["c"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(24, abs=0.1)
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(0.5, 9), abs=0.01)


def test_staggered_casework_at_a_corner_beside_a_door_counts_by_its_gap():
    """Round 3: a dead-end corridor d (x 35 to 45 north from y 10.5, turning east at y 20 to 30 to x 75), reached from
    m through an 8 ft door in the 6 in wall at x 40. Casework on the stem's east wall (x 39 to 45, y 18 to 20) and on
    the corner's west wall (x 35 to 41, y 20.5 to 22.5): by hand the gap between them is 0.5 ft (over x 39 to 41). The
    door beside the corner made the gap give up (the walk leaves the floor there) and the cut across read 4 ft; past the
    door, where the corridor ends, is its wall and m's floor, cut away as at a mouth."""
    d = room("d", [(35, 10.5), (45, 10.5), (45, 20), (75, 20), (75, 30), (35, 30)])
    d["obstructions"] = [_casework(rect(39, 18, 45, 20)), _casework(rect(35, 20.5, 41, 22.5))]
    ds = _exits_m5() + [door("x", (40, 10.25), (1, 0), ("m", "d"), width=8.0)]
    (de,) = measure(description([room("m", rect(0, 0, 80, 10)), d], ds))["d"].dead_ends
    assert ft(de.length[WITHOUT]) == pytest.approx(55, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(0.5, abs=0.01)


def test_staggered_casework_beside_a_wide_door_in_a_side_wall_counts_by_its_gap():
    """Round 3 (a skeptic): a dead-end corridor d, a 12 ft box (x 34 to 46, y 10.5 to 25.5) with a 12 ft arm east (y
    13.5 to 25.5) to its closed end at x 52, reached from m through an 11 ft door at x 40 in its south wall; the door
    meets d's centre line (y 18) in the middle of the box. Casework 1 ft deep on its two walls, staggered: x 45 to 46,
    y 11 to 13.5, and x 34 to 35, y 13.75 to 15. The walk left the floor by the door mid-box, the gap gave up, and the
    cut across read 11 ft: 26.5 ft passed as under 27.5. By hand people pass between (35, 13.75) and (45, 13.5):
    sqrt(10^2 + 0.25^2) = 10.003 ft (2.5 x 10.003 = 25.008: the 20 ft limit holds). The walk is followed along the
    door's line to the wall's face, and cut there."""
    d = room("d", [(34, 10.5), (46, 10.5), (46, 13.5), (52, 13.5), (52, 25.5), (34, 25.5)])
    d["obstructions"] = [_casework(rect(45, 11, 46, 13.5)), _casework(rect(34, 13.75, 35, 15))]
    ds = _exits_m5() + [door("x", (40, 10.25), (1, 0), ("m", "d"), width=11.0)]
    found = measure(description([room("m", rect(0, 0, 80, 10)), d], ds))["d"].dead_ends
    (de,) = [x for x in found if ft(x.length[WITHOUT]) == pytest.approx(26.5, abs=0.1)]
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(10, 0.25), abs=0.01)


# ---- a dead end leading into a loop (review round 2 of EBCNYS 804.8: the "lollipop") ------------------------------

def _lollipop(branch=False, second_link=False):
    """A 6 ft corridor m, 0 to 80, an exit at each end; a 6 ft stem s north from x 37 to 43, 40 ft, the only way to a
    ring of 6 ft corridors (r1 along y 46 to 52, r2 along y 82 to 88, r3 and r4 down its sides) round a block.
    `branch`: a 20 ft corridor t north off r2, closed at its end. `second_link`: a second stem, from r4 down to m."""
    rooms = [room("m", rect(0, 0, 80, 6)), room("s", rect(37, 6, 43, 46)),
             room("r1", rect(20, 46, 60, 52)), room("r2", rect(20, 82, 60, 88)),
             room("r3", rect(20, 52, 26, 82)), room("r4", rect(54, 52, 60, 82))]
    passages = [(("m", "s"), [(37, 6), (43, 6)]), (("s", "r1"), [(37, 46), (43, 46)]),
                (("r1", "r3"), [(20, 52), (26, 52)]), (("r1", "r4"), [(54, 52), (60, 52)]),
                (("r3", "r2"), [(20, 82), (26, 82)]), (("r4", "r2"), [(54, 82), (60, 82)])]
    if branch:
        rooms.append(room("t", rect(37, 88, 43, 108)))
        passages.append((("r2", "t"), [(37, 88), (43, 88)]))
    if second_link:
        rooms[2] = room("r1", rect(20, 46, 66, 52))
        rooms.append(room("s2", rect(60, 6, 66, 46)))
        passages += [(("m", "s2"), [(60, 6), (66, 6)]), (("s2", "r1"), [(60, 46), (66, 46)])]
    return description(rooms, [door("a", (-0.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
                               door("b", (80.25, 3), (0, 1), ("m", "outside"), exit_id="B")], passages=passages)


def _longest(found):
    return {k: max((d.length[WITHOUT] for d in c.dead_ends), default=0.0) for k, c in found.items()}


def test_a_ring_reached_by_one_stem_is_a_dead_end_from_its_farthest_point():
    """Before, every point of the ring had two ways out (both round the ring, then down the one stem), so nothing was a
    dead end. By hand, from the middle of r2 (40, 85) to point C on m's centre line (40, 3): half the ring, 17 + 36 + 17
    = 70 ft (centre lines at x 23 and y 49, 85), and the stem from y 49 to 3, 46 ft: 116 ft, on r2, where it starts."""
    found = measure(_lollipop())
    assert {k for k, c in found.items() if c.stop} == set()
    got = _longest(found)
    assert ft(got["r2"]) == pytest.approx(116, abs=0.1)
    assert {k for k, v in got.items() if v} == {"r2"}
    (de,) = found["r2"].dead_ends
    assert ft(de.start[0]) == pytest.approx(40, abs=0.1) and ft(de.start[1]) == pytest.approx(85, abs=0.1)


def test_a_closed_branch_off_the_ring_measures_its_real_way_out():
    """The branch t was 23 ft (its closed end to r2's centre line), the ring taken as two ways. By hand: 108 - 85 = 23 ft
    up t, half the ring 70 ft, the stem 46 ft: 139 ft. The ring's own farthest point is where t joins it: it is a
    dead end of its own too, 116 ft from there (review round 2: its far side's width counts), never left out."""
    got = _longest(measure(_lollipop(branch=True)))
    assert ft(got["t"]) == pytest.approx(139, abs=0.1) and ft(got["r2"]) == pytest.approx(116, abs=0.1)
    assert {k for k, v in got.items() if v} == {"t", "r2"}


def test_a_ring_with_two_ways_to_the_corridor_is_no_dead_end():
    """The same ring joined to m by a second stem (s2, x 60 to 66): from any point of it two ways out share no point,
    so no dead end, as before."""
    got = _longest(measure(_lollipop(second_link=True)))
    assert {k for k, v in got.items() if v} == set()


def test_every_loop_is_measured_not_only_the_farthest_point_of_its_part():
    """Review round 1 of the loop fix: a narrow ring beside a longer, wider closed branch was missed (only the part's
    farthest point was measured), so the branch's width carried 1020.5 exception 3. A 4 ft corridor m (x -50 to 100), a
    30 ft wide branch q north from x 0 to 30 closed at y 70, and a 4 ft ring (e1, v, e2) off q at y 10 and y 26. By hand:
    q from (15, 70) to m's centre line (y 2): 68 ft, 30 ft wide; the ring from (48, 26), where its two ways back meet,
    round to q (49 ft along centre lines y 10, x 48, y 26 and back) and down q's centre line x 15 to y 2: 57 ft, 4 ft."""
    rooms = [room("m", rect(-50, 0, 100, 4)), room("q", rect(0, 4, 30, 70)), room("e1", rect(30, 8, 50, 12)),
             room("v", rect(46, 12, 50, 24)), room("e2", rect(30, 24, 50, 28))]
    passages = [(("m", "q"), [(0, 4), (30, 4)]), (("q", "e1"), [(30, 8), (30, 12)]), (("q", "e2"), [(30, 24), (30, 28)]),
                (("e1", "v"), [(46, 12), (50, 12)]), (("v", "e2"), [(46, 24), (50, 24)])]
    found = measure(description(rooms, [door("a", (-50.25, 2), (0, 1), ("m", "outside"), exit_id="A"),
                                        door("b", (100.25, 2), (0, 1), ("m", "outside"), exit_id="B")],
                                passages=passages))
    (q,) = found["q"].dead_ends
    assert ft(q.length[WITHOUT]) == pytest.approx(68, abs=0.1) and ft(q.width[WITHOUT]) == pytest.approx(30, abs=0.1)
    (ring,) = found["e2"].dead_ends
    assert ft(ring.length[WITHOUT]) == pytest.approx(57, abs=0.1) and ft(ring.width[WITHOUT]) == pytest.approx(4, abs=0.1)


@pytest.mark.parametrize("at", [(40, 45.75), (23, 45.75)])     # mid r1, and at its corner with r3
def test_a_ring_with_one_exit_and_no_closed_end_needs_review_never_none(at):
    """Review round 1 of the loop fix: a ring of corridors with one exit (none to a second along the corridors) and no
    closed end read no dead end at all; with a closed stub it was unbounded. Now unbounded either way: needs review."""
    rooms = [room("r1", rect(20, 46, 60, 52)), room("r2", rect(20, 82, 60, 88)),
             room("r3", rect(20, 52, 26, 82)), room("r4", rect(54, 52, 60, 82))]
    passages = [(("r1", "r3"), [(20, 52), (26, 52)]), (("r1", "r4"), [(54, 52), (60, 52)]),
                (("r3", "r2"), [(20, 82), (26, 82)]), (("r4", "r2"), [(54, 82), (60, 82)])]
    found = measure(description(rooms, [door("a", at, (1, 0), ("r1", "outside"), exit_id="A")],
                                passages=passages))
    assert all(c.stop and "two distinct exits" in c.stop for c in found.values()), {k: c.stop for k, c in found.items()}


def test_a_loops_farthest_point_inside_a_step_is_measured():
    """Review round 1 of the loop fix (the cold reviewer and a skeptic): the ring's top corridor drawn as two rooms of
    different widths (r2w 6 ft, r2e 8 ft, at x 40), the routes round meeting inside the step between them, made the
    whole floor need review ("a closed end ... on no stretch"): the point is now on the step's first leg's floor."""
    rooms = [room("m", rect(0, 0, 80, 6)), room("s", rect(37, 6, 43, 46)),
             room("r1", rect(20, 46, 59.75, 52)), room("r2w", rect(20, 82, 40, 88)), room("r2e", rect(40, 82, 59.75, 90)),
             room("r3", rect(20, 52, 26, 82)), room("r4", rect(53.75, 52, 59.75, 82))]
    passages = [(("m", "s"), [(37, 6), (43, 6)]), (("s", "r1"), [(37, 46), (43, 46)]),
                (("r1", "r3"), [(20, 52), (26, 52)]), (("r1", "r4"), [(53.75, 52), (59.75, 52)]),
                (("r3", "r2w"), [(20, 82), (26, 82)]), (("r4", "r2e"), [(53.75, 82), (59.75, 82)]),
                (("r2w", "r2e"), [(40, 82), (40, 88)])]
    found = measure(description(rooms, [door("a", (-0.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
                                        door("b", (80.25, 3), (0, 1), ("m", "outside"), exit_id="B")],
                                passages=passages))
    assert not any("on no stretch" in (c.stop or "") for c in found.values())
    assert ft(max(d.length[WITHOUT] for c in found.values() for d in c.dead_ends)) > 100


def test_a_loop_meeting_inside_a_door_between_corridors_is_measured_from_its_farther_end():
    """Review round 2: a ring whose two ways back meet inside a door between two corridor rooms (r1 split by door y at
    x 30, r2 by door x at x 40) put the start on no floor and made every corridor need review: it starts at the door's
    farther end now. By hand about 116 ft (the plain ring's), less the door's half width."""
    rooms = [room("m", rect(0, 0, 80, 6)), room("s", rect(37, 6, 43, 46)),
             room("r1w", rect(20, 46, 29.75, 52)), room("r1e", rect(30.25, 46, 60, 52)),
             room("r2w", rect(20, 82, 39.75, 88)), room("r2e", rect(40.25, 82, 60, 88)),
             room("r3", rect(20, 52, 26, 82)), room("r4", rect(54, 52, 60, 82))]
    passages = [(("m", "s"), [(37, 6), (43, 6)]), (("s", "r1e"), [(37, 46), (43, 46)]),
                (("r1w", "r3"), [(20, 52), (26, 52)]), (("r1e", "r4"), [(54, 52), (60, 52)]),
                (("r3", "r2w"), [(20, 82), (26, 82)]), (("r4", "r2e"), [(54, 82), (60, 82)])]
    doors = [door("a", (-0.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
             door("b", (80.25, 3), (0, 1), ("m", "outside"), exit_id="B"),
             door("x", (40, 85), (0, 1), ("r2w", "r2e")), door("y", (30, 49), (0, 1), ("r1w", "r1e"))]
    found = measure(description(rooms, doors, passages=passages))
    assert not any("on no stretch" in (c.stop or "") for c in found.values()), {k: c.stop for k, c in found.items()}
    assert ft(max(dd.length[WITHOUT] for c in found.values() for dd in c.dead_ends)) == pytest.approx(116, abs=0.5)


def test_a_loop_whose_branch_joins_at_its_meeting_point_still_counts_its_narrow_side():
    """Review rounds 2 and 3: the ring's two ways back meet where the closed branch t joins (r4 narrowed evenly to 4 ft,
    x 55 to 59, its centre line at x 57 as the 6 ft ring's was, r1 and r2 ending at x 59), so the ring had no start of
    its own and its 4 ft side was in no dead end's least width; now the ring's own dead end, 116 ft from (40, 85), has
    it."""
    d = _lollipop(branch=True)
    for r in d["rooms"]:
        if r["id"] == "r4":
            r["floor"] = [list(p) for p in rect(55, 52, 59, 82)]
        if r["id"] == "r1":
            r["floor"] = [list(p) for p in rect(20, 46, 59, 52)]
        if r["id"] == "r2":
            r["floor"] = [list(p) for p in rect(20, 82, 59, 88)]
    for pz in d["passages"]:
        if set(pz["rooms"]) == {"r1", "r4"}:
            pz["line"] = [[55, 52], [59, 52]]
        if set(pz["rooms"]) == {"r4", "r2"}:
            pz["line"] = [[55, 82], [59, 82]]
    found = measure(d)
    (ring,) = found["r2"].dead_ends
    assert ft(ring.length[WITHOUT]) == pytest.approx(116, abs=0.1) and ft(ring.width[WITHOUT]) == pytest.approx(4, abs=0.1)


def _grid(edges, entry, pinch=None, h=3):
    """A grid of 6 ft corridors (review round 3): a room for each node (a square 2h across) and each edge between two
    nodes (axis-aligned), joined by passages; a stem s from the corridor m (y -3 to 3, exits at its ends) up to the
    entry node; `pinch`: the edge narrowed 1 ft by casework at its middle."""
    nodes = sorted({p for e in edges for p in e} | {entry})
    nid = {p: f"n{i}" for i, p in enumerate(nodes)}
    rooms = [room("m", rect(-60, -3, 160, 3))] + [room(nid[p], rect(p[0] - h, p[1] - h, p[0] + h, p[1] + h))
                                                    for p in nodes]
    passages = []
    for i, (a, b) in enumerate(edges):
        a, b = sorted((a, b))
        if a[1] == b[1]:
            r = rect(a[0] + h, a[1] - h, b[0] - h, a[1] + h)
            obs = [rect((a[0] + b[0]) / 2, a[1] - h, (a[0] + b[0]) / 2 + 1, a[1] - h + 1)] if i == pinch else []
            passages += [((nid[a], f"e{i}"), [(a[0] + h, a[1] - h), (a[0] + h, a[1] + h)]),
                         ((f"e{i}", nid[b]), [(b[0] - h, b[1] - h), (b[0] - h, b[1] + h)])]
        else:
            r = rect(a[0] - h, a[1] + h, a[0] + h, b[1] - h)
            obs = [rect(a[0] - h, (a[1] + b[1]) / 2, a[0] - h + 1, (a[1] + b[1]) / 2 + 1)] if i == pinch else []
            passages += [((nid[a], f"e{i}"), [(a[0] - h, a[1] + h), (a[0] + h, a[1] + h)]),
                         ((f"e{i}", nid[b]), [(b[0] - h, b[1] - h), (b[0] + h, b[1] - h)])]
        one = room(f"e{i}", r)
        one["obstructions"] = [{"outline": [list(q) for q in o], "kind": "casework", "fixed": True} for o in obs]
        rooms.append(one)
    rooms.append(room("s", rect(entry[0] - h, 3, entry[0] + h, entry[1] - h)))
    passages += [(("m", "s"), [(entry[0] - h, 3), (entry[0] + h, 3)]),
                 (("s", nid[entry]), [(entry[0] - h, entry[1] - h), (entry[0] + h, entry[1] - h)])]
    return description(rooms, [door("a", (-60.25, 0), (0, 1), ("m", "outside"), exit_id="A"),
                               door("b", (160.25, 0), (0, 1), ("m", "outside"), exit_id="B")], passages=passages)


@pytest.mark.parametrize("pinch", [7, 14])
def test_where_three_ways_back_meet_each_counts_in_the_least_width(pinch):
    """Review round 3: a grid of 6 ft corridors (x 0, 20, 50, 80; y 40, 60, 100) entered at (50, 40), whose three
    shortest ways back meet at (50, 100), 120 ft from the entry each: only the walked way and one other counted in the
    least width, so a 5 ft stretch on (50, 100)-(80, 100) or (80, 60)-(80, 100) showed in no dead end."""
    xs, ys = (0, 20, 50, 80), (40, 60, 100)
    at = lambda i, j: (xs[i], ys[j])
    edges = [(at(0, 0), at(1, 0)), (at(1, 0), at(2, 0)), (at(2, 0), at(3, 0)), (at(0, 1), at(1, 1)),
             (at(1, 1), at(2, 1)), (at(2, 1), at(3, 1)), (at(1, 2), at(2, 2)), (at(2, 2), at(3, 2)),
             (at(0, 0), at(0, 1)), (at(0, 1), at(0, 2)), (at(1, 0), at(1, 1)), (at(1, 1), at(1, 2)),
             (at(2, 1), at(2, 2)), (at(3, 0), at(3, 1)), (at(3, 1), at(3, 2))]
    found = measure(_grid(edges, at(2, 0), pinch=pinch))
    assert not any(c.stop for c in found.values())
    assert min(ft(d.width[WITHOUT]) for c in found.values() for d in c.dead_ends) == pytest.approx(5, abs=0.1)


# ---- review round 4 (2026-11-30): the floor before point C, doors along a wall, float noise, a hall behind --------

def test_a_hall_and_an_opening_between_a_dead_end_and_point_c_are_its_own():
    """Round 4 (a cold reviewer): one room: m (x 0 to 80, y 0 to 10, an exit at each end), a 6 in wall (y 10 to 10.5)
    with a 4 ft opening (x 32 to 36), a hall v (x 10 to 60, y 10.5 to 20.5) closed at both ends, and a 12 ft branch s
    (x 28 to 40) north from v to y 33.5. Every way out of s and v passes the opening: by hand each dead end is 4 ft at
    its least (s: 33.5 - 5 = 28.5 ft). The mouth is where the walk enters m, point C's corridor; before, everything
    past s's own stretch was left out and s read 12 ft (28.5 < 30), v 10."""
    poly = [(0, 0), (80, 0), (80, 10), (36, 10), (36, 10.5), (60, 10.5), (60, 20.5), (40, 20.5), (40, 33.5),
            (28, 33.5), (28, 20.5), (10, 20.5), (10, 10.5), (32, 10.5), (32, 10), (0, 10)]
    found = measure(description([room("c", poly)], [door("a", (-0.25, 5), (0, 1), ("c", "outside"), exit_id="A"),
                                                    door("b", (80.25, 5), (0, 1), ("c", "outside"), exit_id="B")]))
    des = found["c"].dead_ends
    assert len(des) == 3 and all(ft(d.width[WITHOUT]) == pytest.approx(4) for d in des)
    (s,) = [d for d in des if ft(d.start[1]) == pytest.approx(33.5, abs=0.1)]
    assert ft(s.length[WITHOUT]) == pytest.approx(28.5, abs=0.1)


@pytest.mark.parametrize("xs", [(25, 30), (22, 58)])
def test_a_dead_end_corridor_reached_only_through_doors_along_its_wall_is_as_wide_as_the_narrower(xs):
    """Round 4: a 14 ft dead-end corridor d (x 20 to 60, y 10.5 to 24.5) beside m, joined only by two 3 ft doors in the
    6 in wall. The dead end from d's east end stops at the nearer door, where it can also run on along d to the other:
    no door was walked and it read 14 ft (30 ft passed as under 35). Every way out of d passes a door: by hand 3 ft."""
    ds = _exits_m5() + [door(f"x{i}", (x, 10.25), (1, 0), ("m", "d"), width=3.0) for i, x in enumerate(xs)]
    des = measure(description([room("m", rect(0, 0, 80, 10)), room("d", rect(20, 10.5, 60, 24.5))], ds))["d"].dead_ends
    assert des and all(ft(d.width[WITHOUT]) == pytest.approx(3) for d in des)


def test_benches_beside_a_door_in_a_plain_corridors_side_wall_count_by_their_gap():
    """Round 4: a 12 ft dead-end corridor d (x 20 to 52, y 10.5 to 22.5) reached from m by an 11 ft door at x 40 in its
    south wall; 2 ft benches staggered on its two walls east of the door (x 44 to 46 on the north wall, x 46.5 to 48.5
    on the south). Cutting away everything past the door's wall left that side with no wall, the gap gave up, and the
    cut across read 10 ft (23.5 ft passed as under 25); only the door's own width is cut now. By hand: the east dead
    end, 12 ft along y 16.5 and 11.5 across the door, between (46, 20.5) and (46.5, 12.5): sqrt(0.5^2 + 8^2) = 8.016."""
    d = room("d", rect(20, 10.5, 52, 22.5))
    d["obstructions"] = [_casework(rect(44, 20.5, 46, 22.5)), _casework(rect(46.5, 10.5, 48.5, 12.5))]
    ds = _exits_m5() + [door("x", (40, 10.25), (1, 0), ("m", "d"), width=11.0)]
    des = measure(description([room("m", rect(0, 0, 80, 10)), d], ds))["d"].dead_ends
    (de,) = [x for x in des if ft(x.length[WITHOUT]) == pytest.approx(23.5, abs=0.1)]
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(0.5, 8), abs=0.01)
    assert de.door[WITHOUT] is False                     # the benches' gap, not the 11 ft door, is its least width


def _benches(hall_gap=None, noise=None, seed=0):
    """Round 3's staggered benches in a 12 ft branch (by hand 8.016 ft), with a hall of the same floor `hall_gap` ft
    behind the branch's end wall (reached by a corridor far east), or every coordinate moved by up to `noise` ft."""
    import random
    s = room("s", rect(30, 10, 42, 29))
    s["obstructions"] = [_casework(rect(30, 23, 32, 25)), _casework(rect(40, 25.5, 42, 27.5))]
    rooms, passages = [room("m", rect(0, 0, 80, 10)), s], [(("m", "s"), [(30, 10), (42, 10)])]
    if hall_gap is not None:
        y0 = 29 + hall_gap
        rooms += [room("r", rect(70, 10, 78, y0)), room("h", rect(20, y0, 78, y0 + 8))]
        passages += [(("m", "r"), [(70, 10), (78, 10)]), (("r", "h"), [(70, y0), (78, y0)])]
    desc = description(rooms, _exits_m5(), passages=passages)
    if noise:
        rng = random.Random(seed)
        move = lambda p: [p[0] + rng.uniform(-noise, noise), p[1] + rng.uniform(-noise, noise)]
        for r in desc["rooms"]:
            r["floor"] = [move(p) for p in r["floor"]]
            for o in r["obstructions"]:
                o["outline"] = [move(p) for p in o["outline"]]
        for p in desc["passages"]:
            p["line"] = [move(q) for q in p["line"]]
    return measure(desc)["s"].dead_ends


@pytest.mark.parametrize("gap", [0.5, 2.0])
def test_a_hall_behind_a_dead_ends_end_wall_never_hides_its_benches_gap(gap):
    """Round 4: a hall of the same floor just behind the branch's end wall made the gap give up (floor past its closed
    end) and the cut across read 10 ft; floor its window can't reach from the walk is wall there. By hand 8.016."""
    (de,) = _benches(hall_gap=gap)
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(8, 0.5), abs=0.01)


@pytest.mark.parametrize("seed", range(1, 9))
def test_float_noise_in_a_plans_coordinates_never_hides_the_benches_gap(seed):
    """Round 4: every coordinate moved by up to 1e-12 ft (a real model's float noise) left a hairline of wall across
    the closed end, joining the walk's two sides: the gap gave up in about half the seeds and read 10 ft. The closed
    end's cut starts a hair inside the floor, and the window's walls are the floor's unclipped. By hand 8.016."""
    (de,) = _benches(noise=1e-12, seed=seed)
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(8, 0.5), abs=0.01)


# ---- after round 4 (two skeptics, 2026-11-30): point C with nothing crossing; a door joined slantwise -------------

def test_a_dead_end_running_along_a_corridor_to_an_exit_door_off_a_branchs_line_keeps_that_run():
    """A skeptic after round 4: one room, m (x 0 to 80, y 0 to 10, its west end closed, exit B at its east end, exit A
    in its south wall at x 52), a 16 ft branch s (x 30 to 46) north to y 20, and a closed branch n (x 50 to 58) north
    to y 40 whose centre line (x 54) misses the door. The dead end from s runs (20 - 5) + (52 - 38) = 29 ft, 14 of them
    along m, 10 ft wide: by hand its least width is 10 (29 is not under 25: the 20 ft limit holds). Nothing crosses at
    point C, and taking m's whole rectangle as its corridor dropped the run along m: it read 16 (29 < 40 passed)."""
    poly = [(0, 0), (80, 0), (80, 10), (58, 10), (58, 40), (50, 40), (50, 10), (46, 10), (46, 20), (30, 20),
            (30, 10), (0, 10)]
    found = measure(description([room("c", poly)], [door("a", (52, -0.25), (1, 0), ("c", "outside"), exit_id="A"),
                                                    door("b", (80.25, 5), (0, 1), ("c", "outside"), exit_id="B")]))
    (de,) = [d for d in found["c"].dead_ends if ft(d.start[1]) == pytest.approx(20, abs=0.1)]
    assert ft(de.length[WITHOUT]) == pytest.approx(29, abs=0.1) and ft(de.width[WITHOUT]) == pytest.approx(10)


@pytest.mark.parametrize("dx", [35.9, 35])
def test_benches_before_a_door_set_off_the_centre_line_count_by_their_gap(dx):
    """A skeptic after round 4: d (x 30 to 42, y 10.5 to 26, closed north), benches staggered on its two walls (x 30 to
    32, y 13 to 15; x 40 to 42, y 15.5 to 17.5), a 10 ft door in its south end wall centred at x `dx`, just off its
    centre line (x 36), so the door is joined to it slantwise. Giving up there read the cut across, 10 ft (21 < 25
    passed); the walk runs on into the doorway, which it meets. By hand sqrt(8^2 + 0.5^2) = 8.016 (21 is not under
    20.04: the 20 ft limit holds)."""
    d = room("d", rect(30, 10.5, 42, 26))
    d["obstructions"] = [_casework(rect(30, 13, 32, 15)), _casework(rect(40, 15.5, 42, 17.5))]
    ds = _exits_m5() + [door("x", (dx, 10.25), (1, 0), ("m", "d"), width=10.0)]
    (de,) = measure(description([room("m", rect(0, 0, 80, 10)), d], ds))["d"].dead_ends
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(8, 0.5), abs=0.01)


# ---- a room open onto a dead end (a skeptic on #344, 2026-11-30) ------------------------------------------------------

def _open_lobby(use, joined=True):
    """A 6 ft corridor m (x 0 to 100, y 0 to 6): an exit door at its east end, a stair's door (exit S) in its north
    wall at x 30. At its west end, a 20 by 20 ft room L (x -20 to 0, y -7 to 13) with no other way out, joined by a
    passage across the corridor's full width (no wall, no door) or, unjoined, by a wall."""
    return description([room("m", rect(0, 0, 100, 6)), room("L", rect(-20, -7, 0, 13), use=use)],
                       [door("a", (100.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
                        door("s", (30, 6.25), (1, 0), ("m", "outside"), exit_id="S")],
                       passages=[(("m", "L"), [(0, 0), (0, 6)])] if joined else [])


@pytest.mark.parametrize("use", ["lobby", "other"])
def test_a_room_open_onto_a_dead_end_leaves_its_length_unknown(use):
    """The corridor's floor is its corridor rooms only, so the passage into L read as a wall: the dead end read 30 ft
    (its walk to the stair's door) and passed 804.8's 35 ft, though by hand one walks from L's far wall, 50 ft, with
    one way out. How far a dead end runs into an open room isn't worked out, so its length isn't known: needs review."""
    got = measure(_open_lobby(use))
    assert got["m"].stop is not None and "opens onto L" in got["m"].stop
    assert not got["m"].dead_ends
    walled = measure(_open_lobby(use, joined=False))                 # walled off: its own 30 ft, as before
    assert [round(ft(v), 2) for v in only(walled, "m").longest(WITHOUT)] == [30.0, 6.0]


def _loop_with_lobby(on):
    """A corridor m (x 0 to 80, y 0 to 6, exits A and B at its ends); off it a stem s (x 37 to 43) up to a ring of
    corridors r1 to r4 (x 30 to 50, y 10 to 28, 6 ft wide); a 30 ft lobby L open off r3's west side or r4's east side
    (no other way out), or none."""
    rooms = [room("m", rect(0, 0, 80, 6)), room("s", rect(37, 6, 43, 10)), room("r1", rect(30, 10, 50, 16)),
             room("r2", rect(30, 22, 50, 28)), room("r3", rect(30, 16, 36, 22)), room("r4", rect(44, 16, 50, 22))]
    ps = [(("m", "s"), [(37, 6), (43, 6)]), (("s", "r1"), [(37, 10), (43, 10)]), (("r1", "r3"), [(30, 16), (36, 16)]),
          (("r1", "r4"), [(44, 16), (50, 16)]), (("r3", "r2"), [(30, 22), (36, 22)]), (("r4", "r2"), [(44, 22), (50, 22)])]
    if on == "r4":
        rooms.append(room("L", rect(50, 16, 80, 22), use="lobby"))
        ps.append((("r4", "L"), [(50, 16), (50, 22)]))
    elif on == "r3":
        rooms.append(room("L", rect(0, 16, 30, 22), use="lobby"))
        ps.append((("r3", "L"), [(30, 16), (30, 22)]))
    return description(rooms, [door("a", (-0.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
                               door("b", (80.25, 3), (0, 1), ("m", "outside"), exit_id="B")], passages=ps)


def _beyond_a_door(split):
    """A 6 ft corridor (x 0 to 100, y 0 to 6; exit A at its east end, exit S in its north wall at x 30), drawn as one
    room or split by a door at x 10.25 into m1 and m2; a lobby L (x 14 to 24, 30 ft deep, no other way out) open off
    its south side."""
    if split:
        rooms, doors, host = [room("m1", rect(0, 0, 10, 6)), room("m2", rect(10.5, 0, 100, 6))],             [door("d", (10.25, 3), (0, 1), ("m1", "m2"))], "m2"
    else:
        rooms, doors, host = [room("m2", rect(0, 0, 100, 6))], [], "m2"
    rooms.append(room("L", rect(14, -30, 24, 0), use="lobby"))
    doors += [door("a", (100.25, 3), (0, 1), (host, "outside"), exit_id="A"),
              door("s", (30, 6.25), (1, 0), (host, "outside"), exit_id="S")]
    return description(rooms, doors, passages=[((host, "L"), [(14, 0), (24, 0)])])


def test_a_room_open_onto_a_loops_far_half_or_a_corridor_beyond_a_door_leaves_its_length_unknown():
    """Review of the open-room fix: a passage was tested only against the walked line. A ring reached by one stem: the
    dead end (36 ft) walks one half of the ring, and a lobby off the other half (r4) went unchecked: 56 ft by hand. And
    a dead end in m1 running through a door into m2, a lobby open off m2 beside it: m2's passage wasn't m1's (44 ft by
    hand, 30 ft read). Each passage on a stretch with no routes to two exits now stops its dead end."""
    assert [ft(v) for v in measure(_loop_with_lobby(None))["r2"].longest(WITHOUT)][0] == 36.0
    for on in ("r3", "r4"):
        got = measure(_loop_with_lobby(on))
        assert got["r2"].stop is not None and "opens onto L" in got["r2"].stop and not got["r2"].dead_ends, on
    for split in (False, True):
        got = measure(_beyond_a_door(split))
        first = "m1" if split else "m2"
        assert got[first].stop is not None and "opens onto L" in got[first].stop and not got[first].dead_ends, split
        assert "the corridor m2 opens onto L" in got[first].stop       # the corridor the opening is on (round 2)


@pytest.mark.parametrize("width, opening, wall, south", [(20, 5.0, "west", 20), (12, 2.0, "north", 15)])
def test_a_room_open_at_a_turns_outer_corner_leaves_the_dead_end_unknown(width, opening, wall, south):
    """Review round 2 (a skeptic): a wide dead end turning a corner (m: a leg south from y 0, the corridor east to an
    exit at x 100), a 50 ft room L open only at the turn's outer corner (a passage `opening` ft long on its west or north
    wall, ending at the corner). The corner lies 1.41 times half the width from the turn's node, past half the width
    plus 12 in of either centre line: the dead end read 45 ft (20 ft wide) or 32 ft (12 ft wide), though it runs on into
    L. Round a node of a dead stretch, 1.41 times that is tested."""
    w = width
    if wall == "west":
        lobby, seg = rect(-50, w - opening, 0, w + 40), [(0, w - opening), (0, w)]
    else:
        lobby, seg = rect(-40, w, opening, w + 50), [(0, w), (opening, w)]
    got = measure(description([room("m", [(0, -south), (w, -south), (w, 0), (100, 0), (100, w), (0, w)]),
                               room("L", lobby, use="lobby")],
                              [door("a", (100.25, w / 2), (0, 1), ("m", "outside"), exit_id="A"),
                               door("x", (w + 5, w + 0.25), (1, 0), ("m", "outside"), exit_id="S")],
                              passages=[(("m", "L"), seg)]))
    assert got["m"].stop is not None and "opens onto L" in got["m"].stop and not got["m"].dead_ends


def test_a_room_open_past_the_dead_end_is_no_reason_whatever_corridors_are_elsewhere():
    """Review round 3 (over-caution, never a pass): m (x 0 to 100, 6 ft; exit S at x 30, two room doors at x 21 and 26),
    a lobby L open at x 32 to 34, past S, on the stretch with two ways out. A 20 ft corridor W elsewhere on the story
    made a door's leftover edge reach 1.41 times W's half width round m's dead end, and stopped it; and a short dead
    end's closed end reached past its mouth. Its 30 ft is measured whatever is elsewhere."""
    rooms = [room("m", rect(0, 0, 100, 6)), room("R1", rect(19, 6.5, 23, 12), use="other"),
             room("R2", rect(24, 6.5, 28, 12), use="other"), room("L", rect(32, -10, 34, 0), use="lobby"),
             room("W", rect(0, 40, 100, 60))]
    doors = [door("a", (100.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
             door("s", (30, 6.25), (1, 0), ("m", "outside"), exit_id="S"),
             door("r1", (21, 6.25), (1, 0), ("m", "R1"), width=2.0), door("r2", (26, 6.25), (1, 0), ("m", "R2"), width=2.0),
             door("wa", (-0.25, 50), (0, 1), ("W", "outside"), exit_id="A"),
             door("wb", (100.25, 50), (0, 1), ("W", "outside"), exit_id="B")]
    got = measure(description(rooms, doors, passages=[(("m", "L"), [(32, 0), (34, 0)])]))
    assert [round(ft(v), 2) for v in only(got, "m").longest(WITHOUT)][0] == 30.0


def test_a_room_open_behind_nested_shallow_recesses_leaves_the_dead_end_unknown():
    """Review round 4 (a skeptic): m (x 0 to 60, 12 ft; exit A at its east end, S at x 30 in its south wall) has a
    0.9 ft recess in its north wall (x 5 to 13) and, in it, another 0.9 ft one (x 7 to 11); a lobby L opens at the inner
    one's back, 1.8 ft beyond the wall line. Each recess is under 12 in and filled, but together they reach past the
    band of half the width plus 12 in: no stop, the dead end measured. Each passage's nearest stretch is now tested too."""
    from shapely.geometry import Polygon
    from shapely.ops import unary_union
    w = 12
    floor = unary_union([Polygon(rect(0, 0, 60, w)), Polygon(rect(5, w, 13, w + 0.9)),
                         Polygon(rect(7, w + 0.9 - 0.01, 11, w + 1.8))])
    poly = [(round(x, 4), round(y, 4)) for x, y in list(floor.exterior.coords)[:-1]]
    back = w + 1.8
    got = measure(description([room("m", poly), room("L", rect(8, back, 10, back + 8), use="lobby")],
                              [door("a", (60.25, w / 2), (0, 1), ("m", "outside"), exit_id="A"),
                               door("s", (30, -0.25), (1, 0), ("m", "outside"), exit_id="S")],
                              passages=[(("m", "L"), [(8, back), (10, back)])]))
    assert got["m"].stop is not None and "opens onto L" in got["m"].stop and not got["m"].dead_ends


def test_a_room_open_behind_nested_recesses_beside_another_corridor_leaves_the_dead_end_unknown():
    """Review round 5 (a skeptic): m (x 0 to 40, 6 ft; exit A at its east end, S at x 16 in its south wall: a 16 ft dead
    end) with three recesses one in another in its north wall at x 3 to 7, 2.7 ft deep together, a room L open at the
    innermost one's back; beyond a wall, corridor n (y 10 to 16, two exits). n's centre line (4.3 ft away) was nearer
    the passage than m's (5.7 ft): the dead end measured 16 ft though it runs on into L. The nearest stretch is now the
    nearest seen across the passage's own corridor floor."""
    from shapely.geometry import box
    from shapely.ops import unary_union
    shapes = [box(0, 0, 40, 6), box(3, 6, 7, 6.9), box(3.4, 6.89, 6.6, 7.8), box(3.8, 7.79, 6.2, 8.7)]
    poly = [(round(a, 6), round(b, 6)) for a, b in list(unary_union(shapes).exterior.coords)[:-1]]
    got = measure(description(
        [room("m", poly), room("n", rect(-10, 10, 40, 16)),
         room("L", [(-10, 8.7), (6.2, 8.7), (6.2, 9.5), (-10, 9.5)], use="other")],
        [door("a", (40.25, 3), (0, 1), ("m", "outside"), exit_id="A"),
         door("s", (16, -0.25), (1, 0), ("m", "outside"), exit_id="S"),
         door("nw", (-10.25, 13), (0, 1), ("n", "outside"), exit_id="C"),
         door("ne", (40.25, 13), (0, 1), ("n", "outside"), exit_id="D")],
        passages=[(("m", "L"), [(3.8, 8.7), (6.2, 8.7)])]))
    assert got["m"].stop is not None and "opens onto L" in got["m"].stop and not got["m"].dead_ends


@pytest.mark.parametrize("mirror", [False, True])
def test_a_room_open_where_the_dead_and_live_stretches_are_equally_near_reads_the_same_mirrored(mirror):
    """Review round 5 (a skeptic): nested recesses straddling the stair door S (x 30) of a 12 ft corridor m, a lobby open
    at their back, as near the dead stretch as the live one: the lower-numbered edge won, so the plan read needs review
    and, mirrored, 30 ft measured. Every stretch tied nearest is tested: needs review both ways."""
    from shapely.geometry import Polygon
    from shapely.ops import unary_union
    w, x0, x1 = 12, 24, 36
    floor = unary_union([Polygon(rect(0, 0, 60, w)), Polygon(rect(x0, w, x1, w + 0.9)),
                         Polygon(rect(x0 + 2, w + 0.9 - 0.01, x1 - 2, w + 1.8))])
    poly = [(round(x, 4), round(y, 4)) for x, y in list(floor.exterior.coords)[:-1]]
    back = w + 1.8
    got = measure(description([room("m", poly), room("L", rect(x0 + 3, back, x1 - 3, back + 8), use="lobby")],
                              [door("a", (-0.25, w / 2) if mirror else (60.25, w / 2), (0, 1), ("m", "outside"),
                                    exit_id="A"),
                               door("s", (30, -0.25), (1, 0), ("m", "outside"), exit_id="S")],
                              passages=[(("m", "L"), [(x0 + 3, back), (x1 - 3, back)])]))
    assert got["m"].stop is not None and "opens onto L" in got["m"].stop and not got["m"].dead_ends




# ---- carried from the casework follow-up (2026-11-30): a walk along a jog's face; seed 1273, a regression on #343 ---

def test_casework_just_below_a_jogs_throat_counts_by_its_gap():
    """A skeptic after #343's round 4 (older than #343): a dead end jogging west through a throat at y 18.25 (the lower
    stretch x 28 to 39.25, the upper x 20 to 31.25: the throat x 28 to 31.25, 3.25 ft), joined to m by an open passage;
    casework x 28.5 to 30.25, y 16.75 to 17.75 just below the throat. The walk's step runs along the throat line, the
    walls' faces, and the gap gave up (3.25 read). By hand people pass west of the casework through 0.5 ft or east of
    it from (30.25, 17.75) to the throat's corner (31.25, 18.25), 1.118 ft: 1.618 ft together."""
    s = room("s", [(39.25, 18.25), (31.25, 18.25), (31.25, 34.0), (20.0, 34.0), (20.0, 18.25), (28.0, 18.25),
                   (28.0, 10.0), (39.25, 10.0)])
    s["obstructions"] = [_casework(rect(28.5, 16.75, 30.25, 17.75))]
    found = measure(description([room("m", rect(0, 0, 80, 10)), s], _exits_m5(),
                                passages=[(("m", "s"), [(28, 10), (39.25, 10)])]))
    (de,) = found["s"].dead_ends
    assert ft(de.width[WITHOUT]) == pytest.approx(0.5 + math.hypot(1, 0.5), abs=0.01)


def test_casework_below_a_jog_in_a_dead_end_left_through_two_doors_counts_by_its_gap():
    """Fuzz seed 1273 (older than #343): s jogs at y 22.75 (lower x 28.75 to 36.75 from y 10.5, upper x 23.75 to 31.75 to
    its closed end at y 35: the throat x 28.75 to 31.75), left only through two doors in its south wall (4 ft at x 34.75,
    3.25 ft at x 30.5); casework x 28.75 to 31.25, y 16.75 to 20.25 on the lower stretch's west wall. Its walk ends on
    the wall's face at the doors and the gap gave up (a half inch of wall kept past the end): the throat's 3 ft was
    read. By hand from the casework's corner (31.25, 20.25) to the throat's corner (31.75, 22.75): sqrt(0.5^2 + 2.5^2)
    = 2.55 ft."""
    s = room("s", [(36.75, 22.75), (31.75, 22.75), (31.75, 35.0), (23.75, 35.0), (23.75, 22.75), (28.75, 22.75),
                   (28.75, 10.5), (36.75, 10.5)])
    s["obstructions"] = [_casework(rect(28.75, 16.75, 31.25, 20.25))]
    ds = _exits_m5() + [door("x0", (34.75, 10.25), (1, 0), ("m", "s"), width=4.0),
                        door("x1", (30.5, 10.25), (1, 0), ("m", "s"), width=3.25)]
    (de,) = measure(description([room("m", rect(0, 0, 80, 10)), s], ds))["s"].dead_ends
    assert ft(de.width[WITHOUT]) == pytest.approx(math.hypot(0.5, 2.5), abs=0.01)
