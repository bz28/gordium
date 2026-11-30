"""Decision 5's common path (routes/common_path.py), on the route note's tests
(docs/decisions/2026-11-20_route_measurement.md, tests 4, 6 and 7). Every figure is a literal from the note, or worked
by hand in the comment beside it; none is taken from the code under test. Tolerance 1e-3 ft."""

import math
import sys
from pathlib import Path

import pytest

from model_measurement.routes import common_path, dead_ends
from model_measurement.routes.common_path import at_point, shared, story_figure
from model_measurement.routes.paths import Route, Tied
from model_measurement.routes.remote import farthest
from model_measurement.routes.stops import Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import FT, at, column_room, description, door, rect, room, room_on_corridor, routes  # noqa: E402

TOL = 1e-3


def ft(x):
    return x / FT


def l_room():
    """Test 6: legs 0 to 30 by 0 to 10 and 20 to 30 by 10 to 40, exit doors centred at (22, 40.25) and (28, 40.25),
    each its own exit."""
    return description([room("l", [(0, 0), (30, 0), (30, 40), (20, 40), (20, 10), (0, 10)], use="day_care")],
                       [door("a", (22, 40.25), (1, 0), ("l", "outside"), exit_id="A"),
                        door("b", (28, 40.25), (1, 0), ("l", "outside"), exit_id="B")])


def open_room():
    """Test 4: an open room 0 to 20 by 0 to 15, its west door (centre (-0.25, 7.5)) exit A, its east door (centre
    (20.25, 7.5)) exit B."""
    return description([room("r", rect(0, 0, 20, 15), use="day_care")],
                       [door("a", (-0.25, 7.5), (0, 1), ("r", "outside"), exit_id="A"),
                        door("b", (20.25, 7.5), (0, 1), ("r", "outside"), exit_id="B")])


# --- the note's figures ------------------------------------------------------------------------------------------

def test_6_both_routes_round_the_inside_corner_share_its_tangent_and_arc():
    got = at_point(routes(l_room()), at(0, 0))
    assert ft(got.length) == pytest.approx(23.263, abs=TOL)          # tangent 22.338 + arc together 0.925
    assert set(got.exits) == {"A", "B"}


def test_6_the_rooms_common_path_is_a_number_never_needs_review():
    got = story_figure(routes(l_room()))
    assert ft(got.figure) >= 23.263 - TOL and math.isfinite(got.figure)


def test_4_two_doors_seen_directly_part_at_the_start():
    # from (10, 2) both door centres are seen in straight lines, 12 in clear of every jamb: they share only the start
    assert at_point(routes(open_room()), at(10, 2)).length == pytest.approx(0.0, abs=1e-9)


def test_4_a_rooms_one_door_on_a_corridor_both_routes_part_at_the_door_centre():
    got = at_point(routes(room_on_corridor()), at(0, 0))
    assert ft(got.length) == pytest.approx(18.236, abs=TOL)          # the straight line to (10, 15.25)


def test_6_two_exits_and_a_column_the_tie_is_broken_toward_more_shared():
    """At (30, 5) both routes reach the ring at (17, 7) by one tangent (13.115) and go round it together until B's
    leaves (0.155): 13.270. Just below y = 5 the route to A goes under: they part at the start (0); just above, a
    little less than 13.270."""
    got = routes(column_room(north_exit=True))
    assert ft(at_point(got, at(30, 5)).length) == pytest.approx(13.270, abs=TOL)
    assert at_point(got, at(30, 4.99)).length == pytest.approx(0.0, abs=1e-9)
    above = ft(at_point(got, at(30, 5.01)).length)
    assert 13.0 < above < 13.270


def test_6_two_exits_and_a_column_along_the_south_wall_both_routes_go_under_together():
    """By hand: from (x, 0) both routes take the tangent to the ring at (13, 3) on its south side and go round it
    until A's leaves on the tangent to its door centre (-0.25, 5): sqrt(d^2 - 1) + the arc between the two tangent
    points, d the distance to (13, 3): 16.547 at x = 29.2, 16.746 at 29.4. At 29.5, past where B's shortest way
    flips to over the column (x 29.422 to 29.426, the brute force's bracket), they part at the start: 0."""
    got = routes(column_room(north_exit=True))
    assert ft(at_point(got, at(29.2, 0)).length) == pytest.approx(16.547, abs=TOL)
    assert ft(at_point(got, at(29.4, 0)).length) == pytest.approx(16.746, abs=TOL)
    assert at_point(got, at(29.5, 0)).length == pytest.approx(0.0, abs=1e-9)


def test_6_two_exits_and_a_column_the_story_figure_is_between_its_bounds():
    """The greatest pointwise common path is 16.769 ft (16.767 to 16.772) at the flip on the south wall (the note's
    test 6, corrected 2026-11-21: it said at most 13.520). The story's figure bounds the law's greatest, never above
    the greatest sample plus 4.5 in: between 13.270 and 16.772 + 0.375 = 17.147."""
    got = story_figure(routes(column_room(north_exit=True)))
    assert 13.270 - TOL <= ft(got.figure) <= 17.147 + TOL


# --- the definition's parts ---------------------------------------------------------------------------------------

def _route(*pieces):
    return Route(0.0, list(pieces), ("x",), "X")               # shared() reads the pieces only


def test_a_stretch_where_two_routes_meet_again_after_parting_counts():
    """Two routes from (0, 0): one by (10, 0), one by (0, 10), meeting again at (10, 10) and parting there. The
    last shared point is (10, 10), 20 along each: the common path is 20, not 0 (where they first part)."""
    a = _route(("line", (0.0, 0.0), (10.0, 0.0)), ("line", (10.0, 0.0), (10.0, 10.0)), ("line", (10.0, 10.0), (20.0, 10.0)))
    b = _route(("line", (0.0, 0.0), (0.0, 10.0)), ("line", (0.0, 10.0), (10.0, 10.0)), ("line", (10.0, 10.0), (10.0, 20.0)))
    assert shared(a, b) == pytest.approx(20.0, abs=1e-9)


def test_two_routes_that_share_a_stretch_share_to_its_far_end():
    a = _route(("line", (0.0, 0.0), (10.0, 0.0)), ("line", (10.0, 0.0), (20.0, 5.0)))
    b = _route(("line", (0.0, 0.0), (4.0, 0.0)), ("line", (4.0, 0.0), (10.0, 0.0)), ("line", (10.0, 0.0), (20.0, -5.0)))
    assert shared(a, b) == pytest.approx(10.0, abs=1e-9)
    assert shared(a, _route(("line", (0.0, 0.0), (4.0, 0.0)))) == pytest.approx(4.0, abs=1e-9)   # its own end


def test_a_line_touching_a_ring_shares_the_point_it_touches():
    # the line y = 12 from x = -10 to 10 touches the circle of radius 12 about (0, 0) at (0, 12): 10 along the line,
    # 12 * pi / 2 = 18.850 along the arc from angle 0; the greater is taken
    a = _route(("line", (-10.0, 12.0), (10.0, 12.0)))
    b = _route(("arc", (0.0, 0.0), 12.0, 0.0, math.pi))
    assert shared(a, b) == pytest.approx(6 * math.pi, abs=1e-9)


def test_two_rings_24_in_apart_share_the_point_where_they_touch():
    # circles of radius 12 about (0, 0) and (24, 0) touch at (12, 0): each arc passes it halfway, 12 * pi / 2 along
    a = _route(("arc", (0.0, 0.0), 12.0, -math.pi / 2, math.pi))
    b = _route(("arc", (24.0, 0.0), 12.0, math.pi / 2, math.pi))
    assert shared(a, b) == pytest.approx(6 * math.pi, abs=1e-9)


def test_two_routes_round_one_ring_share_the_shorter_arc():
    # both round the circle of radius 12 about (0, 0) from angle 0, one 30 degrees, the other 90: 12 * pi / 6
    a = _route(("arc", (0.0, 0.0), 12.0, 0.0, math.pi / 6))
    b = _route(("arc", (0.0, 0.0), 12.0, 0.0, math.pi / 2))
    assert shared(a, b) == pytest.approx(2 * math.pi, abs=1e-9)


def third_exit():
    """Test 4's room on its corridor, with a third exit C: a door in its south wall centred at (10, -0.25)."""
    d = room_on_corridor()
    d["doors"].append(door("s", (10, -0.25), (1, 0), ("r", "outside"), exit_id="C"))
    return d


def test_the_least_over_the_pairs_of_distinct_exits_counts():
    # from (0, 0): A and B share to the corridor door (18.236), but C is seen directly, parting at the start: 0
    assert at_point(routes(third_exit()), at(0, 0)).length == pytest.approx(0.0, abs=1e-9)


def two_rooms_apart():
    """Two rooms with no door between them, each with its own exit: from a point in one, the other exit has no
    route."""
    return description([room("w", rect(0, 0, 10, 10), use="day_care"), room("e", rect(10.5, 0, 20, 10), use="day_care")],
                       [door("a", (-0.25, 5), (0, 1), ("w", "outside"), exit_id="A"),
                        door("b", (20.25, 5), (0, 1), ("e", "outside"), exit_id="B")])


def test_a_point_that_reaches_one_exit_has_its_travel_distance_as_its_common_path():
    # from (10, 5)... (9, 5): straight to (-0.25, 5), 9.25 ft, the jambs' rings 1.5 ft off the line
    got = at_point(routes(two_rooms_apart()), at(9, 5))
    assert ft(got.length) == pytest.approx(9.25, abs=TOL) and got.exits == ("A",)


def test_one_exit_on_the_story_its_common_path_is_the_travel_figure():
    one = description([room("r", rect(0, 0, 20, 10), use="day_care")],
                      [door("x", (-0.25, 5), (0, 1), ("r", "outside"), exit_id="A")])
    got = routes(one)
    assert story_figure(got).figure == farthest(got).figure
    assert ft(at_point(got, at(20, 0)).length) == pytest.approx(math.hypot(20.25, 5), abs=TOL)   # 20.858


def test_a_point_with_no_route_to_any_exit_stops():
    with pytest.raises(Stop) as stop:
        at_point(routes(two_rooms_apart()), at(30, 5))
    assert stop.value.key == "not_on_floor"


def test_a_stop_other_than_no_route_is_never_swallowed():
    with pytest.raises(Stop) as stop:
        at_point(routes(l_room()), at(20.5, 10.5))                 # within 12 in of the inside corner
    assert stop.value.key == "inside_ring"


def test_the_sampler_reads_only_the_rooms_asked_for():
    got = routes(two_rooms_apart())
    west = story_figure(got, rooms={"w"})
    assert ft(west.greatest) <= math.hypot(10.25, 5) + TOL           # 11.404: its far corners, never the east room's
    assert common_path._CommonPathSampler(got, {"w"}).story.rooms.keys() == {"w"}


@pytest.mark.parametrize("layout", [lambda: column_room(north_exit=True), l_room, third_exit])
def test_the_fast_tied_routes_are_the_slow_ones(layout):
    """common_path.tied reads a route's first leg from each zone's graph built once; on a 2-ft grid of every room it
    gives the same union of tied routes as paths.py's `tied` (the same length, to 1e-6 in, and the same pieces), and
    every route paths.py's `routes` lists lies wholly in it (decision 5, amended 2026-11-22), or the same reason for
    none."""
    got = routes(layout())
    for room_ in got.story.rooms.values():
        x0, y0, x1, y1 = room_.outline.bounds
        for i in range(0, int((x1 - x0) / FT) + 1, 2):
            for j in range(0, int((y1 - y0) / FT) + 1, 2):
                p = (x0 + i * FT, y0 + j * FT)
                for e in got.exits:
                    ways = []
                    for find in (lambda q, ex: got.tied(q, ex), lambda q, ex: common_path.tied(got, q, ex[0])):
                        try:
                            ways.append(find(p, [e]))
                        except Stop as s:
                            ways.append(s.key)
                    if isinstance(ways[0], str) or isinstance(ways[1], str):
                        assert ways[0] == ways[1], (p, e, ways)
                        continue
                    slow, fast = ways
                    assert fast.length == pytest.approx(slow.length, abs=1e-6), (p, e)
                    assert _within(fast, slow) and _within(slow, fast), (p, e)     # one union, however split
                    for listed in got.routes(p, [e]):
                        whole = Tied(listed.length, [(q, o) for q, o in zip(listed.pieces, _offsets(listed))], listed)
                        assert common_path.farthest_shared(whole, fast)[0] == pytest.approx(listed.length, abs=1e-6)


def _within(a, b) -> bool:
    """Every piece of the union a lies on the union b (checked at its ends and three points between), at the same
    travel distance (its offset)."""
    from model_measurement.routes.common_path import _along
    from model_measurement.routes.paths import _piece_length
    for q, o in a.pieces:
        for f in (0.0, 0.25, 0.5, 0.75, 1.0):
            x = _point(q, f)
            if not any((u := _along(r, x)) is not None and abs(o + f * _piece_length(q) - (o2 + u)) <= 1e-6
                       for r, o2 in b.pieces):
                return False
    return True


def _point(q, f):
    if q[0] == "line":
        return (q[1][0] + (q[2][0] - q[1][0]) * f, q[1][1] + (q[2][1] - q[1][1]) * f)
    _, c, r, a0, sweep = q
    return (c[0] + r * math.cos(a0 + sweep * f), c[1] + r * math.sin(a0 + sweep * f))


def _offsets(route) -> list:
    from model_measurement.routes.paths import _piece_length
    out, s = [], 0.0
    for q in route.pieces:
        out.append(s)
        s += _piece_length(q)
    return out


# --- tests 21 and 22: ties, all together (decision 5, amended 2026-11-22) ------------------------------------------

def row_of_columns():
    """Test 21: a corridor 0 to 60 by 0 to 10 with ten columns 1 ft square (x 6 + 5m to 7 + 5m, y 6 to 7), exits A
    (centre (-0.25, 5)) and B (centre (-0.25, 1.5)) in its west wall; a room 60.5 to 70.5 by 0 to 10 east of it, its
    one door centred at (60.25, 5)."""
    cols = [rect(6 + 5 * m, 6, 7 + 5 * m, 7) for m in range(10)]
    return description([room("c", rect(0, 0, 60, 10), holes=cols), room("e", rect(60.5, 0, 70.5, 10), use="day_care")],
                       [door("a", (-0.25, 5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("b", (-0.25, 1.5), (0, 1), ("c", "outside"), exit_id="B"),
                        door("d", (60.25, 5), (0, 1), ("c", "e"))])


def test_21_one_route_along_a_row_of_rings_is_one_route():
    """From (70, 5): 9.75 to the door centre, then along y = 5, exactly 12 in below the columns' 20 south corners
    (tangent to every ring), 60.5 to A: 70.25; to B straight from the door centre, sqrt(60.5^2 + 3.5^2) = 60.601:
    70.351. They part at the door centre: 9.75 shared. From (58, 5) they part at the start: 0. The listing found the
    one route to A once for each set of the tangent points it could be split at and stopped past 64.
    Amended 2026-11-29 (a dead end is one path): both exits are in the corridor's west wall, so all of it east of
    them is one dead end, and the two routes are in it until A's exit: the common path is the shorter route, 70.25
    (and 58.25 from (58, 5), straight west to A's door centre)."""
    got = routes(row_of_columns())
    assert ft(got.route(at(70, 5), ["A"]).length) == pytest.approx(70.25, abs=TOL)
    assert ft(got.route(at(70, 5), ["B"]).length) == pytest.approx(9.75 + math.hypot(60.5, 3.5), abs=TOL)
    p = at(70, 5)
    tied_a, tied_b = common_path.tied(got, p, "A"), common_path.tied(got, p, "B")
    length, where, _, _ = common_path.farthest_shared(tied_a, tied_b)
    assert ft(length) == pytest.approx(9.75, abs=TOL)                              # the routes' last shared point
    assert [round(ft(v), 6) for v in where] == [60.25, 5.0]                        # the door centre
    assert [round(ft(x.length), 3) for x in (tied_a.one, tied_b.one)] == [70.25, 70.351]
    here = at_point(got, p)
    assert ft(here.length) == pytest.approx(70.25, abs=TOL) and here.exits == ("A", "B")
    assert [round(ft(x.length), 3) for x in here.routes] == [70.25, 70.351]       # the two routes drawn
    assert ft(at_point(got, at(58, 5)).length) == pytest.approx(58.25, abs=TOL)


def diamonds(use="day_care"):
    """Test 22: a room 0 to 10 by 0 to 10; through door centres at x = 10.25 + 6m (m = 0 to 14), fourteen rooms 5.5
    ft long, then a room 94.5 to 114.5 by 0 to 10 with exits A (114.75, 7.5) and B (114.75, 2.5); at even m one door
    centred on y = 5, at odd m two, at y 2.5 and 7.5. The fourteen rooms and the last are of `use`: by default rooms
    an exit route may pass through, not corridors, so no dead end (dead_ends.py) bears on where the routes part."""
    through = use != "corridor"
    xs = [10.25 + 6 * m for m in range(15)]
    names = ["s"] + [f"r{m}" for m in range(14)] + ["f"]
    rooms = ([room("s", rect(0, 0, 10, 10), use="day_care")] +
             [room(f"r{m}", rect(xs[m] + 0.25, 0, xs[m + 1] - 0.25, 10), use=use, pass_through=through)
              for m in range(14)] +
             [room("f", rect(94.5, 0, 114.5, 10), use=use, pass_through=through)])
    doors = [door(f"d{m}_{y}", (xs[m], y), (0, 1), (names[m], names[m + 1]))
             for m in range(15) for y in ([5] if m % 2 == 0 else [2.5, 7.5])]
    doors += [door("a", (114.75, 7.5), (0, 1), ("f", "outside"), exit_id="A"),
              door("b", (114.75, 2.5), (0, 1), ("f", "outside"), exit_id="B")]
    return description(rooms, doors)


def test_22_128_tied_routes_are_never_listed():
    """From (1, 5): 9.25 to the first door, then seven pairs of rooms each crossed through either middle door, 6.5 ft
    a leg (sqrt(6^2 + 2.5^2)), 13 a pair: 2^7 = 128 tied routes to each exit, all reaching the last door (94.25, 5)
    at 100.25 ft, where they part: the common path is 100.25, the travel 100.25 + sqrt(20.5^2 + 2.5^2) = 120.902.
    Listing them stops past 64; the union never lists one."""
    got = routes(diamonds())
    here = at_point(got, at(1, 5))
    assert ft(here.length) == pytest.approx(100.25, abs=TOL)
    assert [round(ft(v), 6) for v in here.at] == [94.25, 5.0]
    for e in ("A", "B"):
        assert ft(got.route(at(1, 5), [e]).length) == pytest.approx(100.25 + math.hypot(20.5, 2.5), abs=TOL)
    with pytest.raises(Stop) as stop:
        got.routes(at(1, 5), ["A"])                                               # listing them: too many
    assert stop.value.key == "too_many_ties"


def test_22_as_corridors_one_dead_end_to_the_exits():
    """Test 22's rooms as corridors: every way out of the chain runs through each one-door wall (even m), so the
    corridors from the chain's far side to the last room's end wall, where both exits stand on its centre line, are
    one dead end (dead_ends.py, a lollipop, PR #334), and inside a dead end the routes haven't parted for good
    (decision 5, amended 2026-11-29): the common path runs on to the nearer exit, the whole travel 120.902, never the
    100.25 where they fan apart in the last room."""
    got = routes(diamonds(use="corridor"))
    here = at_point(got, at(1, 5))
    assert ft(here.length) == pytest.approx(100.25 + math.hypot(20.5, 2.5), abs=TOL)


# --- a dead end is one path (decision 5, amended 2026-11-29; the twelve-unit building's README finding 10) ------------
# Each layout with no clearance (r = 0): a route is straight lines bending at the floor's corners, so every figure is
# worked by hand from the coordinates. 202 COMMON PATH OF EGRESS TRAVEL: "...before two separate and distinct paths of
# egress travel to two exits are available"; in a dead end no second way is available, however the two shortest
# routes fan out across its width.

def dead_end(door_x=40.0, deep=20.0):
    """A corridor 0 to 60 by 0 to 5, exit A in its west wall (centre (-0.25, 2.5)), exit B in its north wall (centre
    (20, 5.25), a stair door): east of B a dead end 40 ft long. A room south of it, x door_x - 10 to door_x + 10, y
    -0.5 - deep to -0.5, its one door centred at (door_x, -0.25)."""
    return description(
        [room("c", rect(0, 0, 60, 5)),
         room("u", rect(door_x - 10, -0.5 - deep, door_x + 10, -0.5), use="day_care")],
        [door("a", (-0.25, 2.5), (0, 1), ("c", "outside"), exit_id="A"),
         door("b", (20, 5.25), (1, 0), ("c", "outside"), exit_id="B"),
         door("d", (door_x, -0.25), (1, 0), ("u", "c"))])


def _parted(got, p):
    """Where the two routes part, as Gordium measured it before the dead ends counted (farthest_shared alone)."""
    return ft(common_path.farthest_shared(common_path.tied(got, p, "A"), common_path.tied(got, p, "B"))[0])


def test_a_door_opening_into_a_dead_end_runs_the_common_path_on_to_where_it_ends():
    """From the room's far corner (50, -20.5): to its door (40, -0.25), sqrt(10^2 + 20.25^2) = 22.585; on to B's door
    centre (20, 5.25), sqrt(20^2 + 5.5^2) = 20.743 (at the door's west jamb, x 38.5, the line is 0.16 ft into the
    corridor: clear): 43.327. To A: round that jamb's corner (38.5, 0), sqrt(1.5^2 + 0.25^2) = 1.521, then
    sqrt(38.75^2 + 2.5^2) = 38.831 to (-0.25, 2.5): 62.936. The two routes part at the door centre (22.585,
    Gordium's figure before), both in the dead end; A's leaves it at x 20, about 42.6; B's reaches its exit there,
    43.327: the farther of the two, never past the shorter route's exit (B's)."""
    got = routes(dead_end(), clearance=0.0)
    p = at(50, -20.5)
    assert ft(got.route(p, ["B"]).length) == pytest.approx(math.hypot(10, 20.25) + math.hypot(20, 5.5), abs=TOL)
    assert ft(got.route(p, ["A"]).length) == pytest.approx(
        math.hypot(10, 20.25) + math.hypot(1.5, 0.25) + math.hypot(38.75, 2.5), abs=TOL)
    assert _parted(got, p) == pytest.approx(math.hypot(10, 20.25), abs=TOL)      # where they part: the door centre
    here = at_point(got, p)
    assert ft(here.length) == pytest.approx(math.hypot(10, 20.25) + math.hypot(20, 5.5), abs=TOL)   # 43.327
    assert [round(ft(v), 6) for v in here.at] == [20.0, 5.25]                   # B's exit, where the dead end ends
    assert ft(story_figure(got, rooms={"u"}).figure) >= 43.327 - TOL


def test_a_door_opening_outside_the_dead_end_parts_at_the_door():
    """The room's door at x 10, west of B: the corridor there goes two ways, to A and to B, so the routes part at the
    door centre for good: from (0, -20.5), sqrt(10^2 + 20.25^2) = 22.585."""
    got = routes(dead_end(door_x=10.0), clearance=0.0)
    assert ft(at_point(got, at(0, -20.5)).length) == pytest.approx(math.hypot(10, 20.25), abs=TOL)


def test_a_point_in_the_dead_end_itself_runs_on_to_where_it_ends():
    """From (60, 0), the dead end's far corner: to B (20, 5.25) straight, sqrt(40^2 + 5.25^2) = 40.343; to A,
    sqrt(60.25^2 + 2.5^2) = 60.302. They part at the start (0, before); both run in the dead end, B's to its exit:
    40.343."""
    got = routes(dead_end(), clearance=0.0)
    assert _parted(got, at(60, 0)) == 0.0
    assert ft(at_point(got, at(60, 0)).length) == pytest.approx(math.hypot(40, 5.25), abs=TOL)


def test_a_route_into_the_dead_end_across_where_it_opens_never_runs_the_common_path_on():
    """dead_end with its room's door at x 10 (west of B), and a room q routes may cross, 40 to 50 by 5.5 to 15.5, off
    the dead end (door centred at (45, 5.25)), with exit C in its north wall (centre (45, 15.75)). From (0, -20.5) the
    routes to B and to C both go east from the door, C's across where the dead end opens (x 20) and on through q: it
    never came in from the dead end's closed side, so that pair isn't run on (they part at the door: two ways)."""
    desc = dead_end(door_x=10.0)
    desc["rooms"].append(room("q", rect(40, 5.5, 50, 15.5), use="other", lockable=False, pass_through=True))
    desc["doors"] += [door("q", (45, 5.25), (1, 0), ("q", "c")),
                      door("x", (45, 15.75), (1, 0), ("q", "outside"), exit_id="C")]
    got = routes(desc, clearance=0.0)
    p = at(0, -20.5)
    b, c = common_path.tied(got, p, "B"), common_path.tied(got, p, "C")
    parted = common_path.farthest_shared(b, c)[0]
    assert ft(parted) == pytest.approx(math.hypot(10, 20.25), abs=TOL)
    assert common_path._past_dead_ends(got, p, b, c, parted) is None
    assert ft(at_point(got, p).length) == pytest.approx(math.hypot(10, 20.25), abs=TOL)
    # with the 12-in clearance: C's route rounds the rings of q's jambs inside the dead end, a piece beginning where
    # the last ended there, which is no way in either
    got = routes(desc)
    p = at(1, -19.5)
    b, c = common_path.tied(got, p, "B"), common_path.tied(got, p, "C")
    assert common_path._past_dead_ends(got, p, b, c, common_path.farthest_shared(b, c)[0]) is None
    (f,) = common_path.dead_end_floors(got)[0]
    on = common_path._inside(c, f)
    assert len(on) > 1 and not common_path._from_closed_side(p, f, on)       # in across the open edge, then on


def test_routes_reaching_two_exits_where_the_dead_end_opens_never_run_the_common_path_on():
    """dead_end with its room's door at x 10, and a second exit D in the corridor's south wall centred at (21, -0.25):
    the dead end now ends at x 21, and B's door (x 18.5 to 21.5) and D's (19.5 to 22.5) each straddle where it opens.
    From (0, -20.5) the routes to B and to D reach their doors from the west, onto the dead end's floor only through
    their own exits' openings: neither came in from its closed side, so they aren't run on."""
    desc = dead_end(door_x=10.0)
    desc["doors"].append(door("x", (21, -0.25), (1, 0), ("c", "outside"), exit_id="D"))
    got = routes(desc, clearance=0.0)
    p = at(0, -20.5)
    b, d = common_path.tied(got, p, "B"), common_path.tied(got, p, "D")
    assert all(common_path._inside(t, f) for t in (b, d) for f in common_path.dead_end_floors(got)[0])
    assert common_path._past_dead_ends(got, p, b, d, common_path.farthest_shared(b, d)[0]) is None


def branch_with_room():
    """The dead-end tests' test 3 branch (a corridor 0 to 60 by 0 to 8, an exit at each end, a branch x 20 to 28 up
    to y 24), with a room 20 to 28 by 24.5 to 34.5 beyond its end wall, its door centred at (24, 24.25)."""
    poly = [(0, 0), (60, 0), (60, 8), (28, 8), (28, 24), (20, 24), (20, 8), (0, 8)]
    return description([room("c", poly), room("u", rect(20, 24.5, 28, 34.5), use="day_care")],
                       [door("a", (-0.25, 4), (0, 1), ("c", "outside"), exit_id="A"),
                        door("b", (60.25, 4), (0, 1), ("c", "outside"), exit_id="B"),
                        door("d", (24, 24.25), (1, 0), ("u", "c"))])


def test_a_dead_end_branch_runs_the_common_path_on_to_the_crossing_corridor():
    """From (20, 34.5): to the door (24, 24.25), sqrt(4^2 + 10.25^2) = 11.003; down the branch to its corner on the
    crossing corridor's wall, (20, 8) for A and (28, 8) for B, sqrt(4^2 + 16.25^2) = 16.735 each: 27.738. There the
    two turn apart into the crossing corridor (its own floor, not the branch's): two ways. Before: 11.003, the door.
    (Leaving across the cut, the cut's own width, 1/16 in, is added back: 27.738 to 27.75.)"""
    got = routes(branch_with_room(), clearance=0.0)
    assert _parted(got, at(20, 34.5)) == pytest.approx(math.hypot(4, 10.25), abs=TOL)
    here = ft(at_point(got, at(20, 34.5)).length)
    assert math.hypot(4, 10.25) + math.hypot(4, 16.25) <= here <= math.hypot(4, 10.25) + math.hypot(4, 16.25) + 0.012


def one_way_corridor():
    """A corridor 0 to 40 by 0 to 5 whose only exit along it is A, in its west wall (centre (-0.25, 2.5)); a room q
    routes may cross, 30 to 40 by 5.5 to 15.5, opens off it (door centred at (35, 5.25)) and has exit B in its north
    wall (centre (35, 15.75)); a room u, 10 to 20 by -10.5 to -0.5, opens off it at (15, -0.25)."""
    return description(
        [room("c", rect(0, 0, 40, 5)),
         room("q", rect(30, 5.5, 40, 15.5), use="other", lockable=False, pass_through=True),
         room("u", rect(10, -10.5, 20, -0.5), use="day_care")],
        [door("a", (-0.25, 2.5), (0, 1), ("c", "outside"), exit_id="A"),
         door("q", (35, 5.25), (1, 0), ("q", "c")),
         door("b", (35, 15.75), (1, 0), ("q", "outside"), exit_id="B"),
         door("d", (15, -0.25), (1, 0), ("u", "c"))])


def test_a_corridor_with_no_two_ways_anywhere_needs_review():
    """No point of the corridor has routes along it in two directions to two exits (its dead end is unbounded: the
    dead-end rule itself leaves it to a person, a door into a room with another way out never ending one by its
    defined reading). From (20, -10.5) the routes part at the door, 11.404, one west to A, one east through q to B:
    whether the corridor is one dead end isn't known, so the common path stops (review round 2: taken as one dead
    end, the common path was the shorter route, 26.900, where the two may well be two ways)."""
    got = routes(one_way_corridor(), clearance=0.0)
    assert _parted(got, at(20, -10.5)) == pytest.approx(math.hypot(5, 10.25), abs=TOL)
    with pytest.raises(Stop) as stop:
        at_point(got, at(20, -10.5))
    assert stop.value.key == "common_path_dead_ends_unknown" and "no point of the corridors" in stop.value.reason


def test_a_dead_end_through_a_door_between_two_corridors_is_one_dead_end():
    """Review round 1: a corridor c1 0 to 30 by 0 to 5, closed at its west end, opens through a door (centre (30.25,
    2.5)) into c2, 30.5 to 80 by 0 to 5; exit A in c2's north wall (centre (60, 5.25)), exit B at its east end ((80.25,
    2.5)): the dead end runs from x 0 to A's door, through both corridors. A room 40 to 60 by -20.5 to -0.5 opens into
    c2 at (55, -0.25): from (40, -20.5), sqrt(15^2 + 20.25^2) = 25.200 to its door, where the routes part; on to A's
    door sqrt(5^2 + 5.5^2) = 7.433: 32.633 (the dead end's floor was c1's alone, so it stopped at 25.200)."""
    desc = description(
        [room("c1", rect(0, 0, 30, 5)), room("c2", rect(30.5, 0, 80, 5)),
         room("u", rect(40, -20.5, 60, -0.5), use="day_care")],
        [door("x", (30.25, 2.5), (0, 1), ("c1", "c2")),
         door("a", (60, 5.25), (1, 0), ("c2", "outside"), exit_id="A"),
         door("b", (80.25, 2.5), (0, 1), ("c2", "outside"), exit_id="B"),
         door("d", (55, -0.25), (1, 0), ("u", "c2"))])
    got = routes(desc, clearance=0.0)
    assert _parted(got, at(40, -20.5)) == pytest.approx(math.hypot(15, 20.25), abs=TOL)
    assert ft(at_point(got, at(40, -20.5)).length) == pytest.approx(math.hypot(15, 20.25) + math.hypot(5, 5.5),
                                                                     abs=TOL)


def test_the_outer_corner_of_a_dead_ends_turn_is_in_it():
    """Review round 1: an L corridor, (0, 0) (41, 0) (41, 40) (33, 40) (33, 8) (0, 8); exit A in its north leg's west
    wall (centre (32.75, 20)), exit B at its north end ((37, 40.25)): the dead end runs from the west end round the
    turn to A. A room 31 to 41 by -20.5 to -0.5 opens into the turn's outer corner at (39, -0.25): from (41, -20.5),
    sqrt(2^2 + 20.25^2) = 20.349 to its door; on to A's door centre straight (it crosses y 8 at x 36.45 and x 33 at
    y 19.19, in A's opening: clear), sqrt(6.25^2 + 20.25^2) = 21.193: 41.541. Before: 20.349 (the corner square was
    in neither leg's band, so the routes came in across "open floor")."""
    desc = description(
        [room("c", [(0, 0), (41, 0), (41, 40), (33, 40), (33, 8), (0, 8)]),
         room("u", rect(31, -20.5, 41, -0.5), use="day_care")],
        [door("a", (32.75, 20), (0, 1), ("c", "outside"), exit_id="A"),
         door("b", (37, 40.25), (1, 0), ("c", "outside"), exit_id="B"),
         door("d", (39, -0.25), (1, 0), ("u", "c"))])
    got = routes(desc, clearance=0.0)
    p = at(41, -20.5)
    assert _parted(got, p) == pytest.approx(math.hypot(2, 20.25), abs=TOL)
    assert ft(at_point(got, p).length) == pytest.approx(math.hypot(2, 20.25) + math.hypot(6.25, 20.25), abs=TOL)


def test_two_one_exit_wings_are_each_their_own_never_one():
    """Review round 1: two corridor wings, each with its one exit at its far end and no point with two ways (each
    unbounded), joined only through a lobby that isn't a corridor: each wing is held apart, so from the lobby the
    routes into the two wings part at the start (0), never "both in one dead end" nor a review."""
    desc = description(
        [room("w", rect(0, 0, 40, 5)), room("e", rect(60.5, 0, 100, 5)),
         room("l", rect(40.5, -5, 60, 10), use="other", lockable=False, pass_through=True)],
        [door("a", (-0.25, 2.5), (0, 1), ("w", "outside"), exit_id="A"),
         door("b", (100.25, 2.5), (0, 1), ("e", "outside"), exit_id="B"),
         door("lw", (40.25, 2.5), (0, 1), ("w", "l")), door("le", (60.25, 2.5), (0, 1), ("l", "e"))])
    got = routes(desc, clearance=0.0)
    unknown = common_path.dead_end_floors(got)[1]
    assert sorted(names for names, _, _ in unknown) == ["the corridor e", "the corridor w"]   # each wing alone
    assert at_point(got, at(50, 2.5)).length == pytest.approx(0.0, abs=1e-9)


def test_routes_along_a_corridor_whose_dead_ends_arent_worked_out_need_review():
    """A corridor 0 to 60 by 0 to 12, an exit at each end, round an island 20 by 4 ft (a hole, x 20 to 40, y 4 to 8:
    its dead ends need review, decision 6). From a room off its south wall, both routes go on along it: whether they
    are still in one dead end isn't known, so the common path stops, never a figure that may be short."""
    desc = description(
        [room("c", rect(0, 0, 60, 12), holes=[rect(20, 4, 40, 8)]),
         room("u", rect(45, -10.5, 55, -0.5), use="day_care")],
        [door("a", (-0.25, 6), (0, 1), ("c", "outside"), exit_id="A"),
         door("b", (60.25, 6), (0, 1), ("c", "outside"), exit_id="B"),
         door("d", (50, -0.25), (1, 0), ("u", "c"))])
    got = routes(desc, clearance=0.0)
    with pytest.raises(Stop) as stop:
        at_point(got, at(45, -10.5))
    assert stop.value.key == "common_path_dead_ends_unknown"
    with pytest.raises(Stop):
        story_figure(got, rooms={"u"})


def test_near_the_limit_the_r2_row_fails_where_the_routes_parting_gave_a_pass():
    """A building near Table 1006.2.1's 125 ft (Group R-2 with a 13R system: one exit access doorway from a space of
    20 or fewer whose common path is at most 125 ft): a long room, 30 to 40 by -115.5 to -0.5, off a dead end east of
    B (a corridor 0 to 40 by 0 to 5 as dead_end's). From its far corner (30, -115.5): to its door (35, -0.25),
    sqrt(5^2 + 115.25^2) = 115.358, where the routes part (before: a pass, under 125); on to B's door (20, 5.25),
    sqrt(15^2 + 5.5^2) = 15.977: 131.335, over 125. The rule fails it now."""
    from rule_format import parts
    from rule_format.place import place
    from rule_format.published import frozen
    from rule_format.rulebook import REPO, Context, joined_rulebook
    desc = description(
        [room("c", rect(0, 0, 40, 5)), room("u", rect(30, -115.5, 40, -0.5), use="day_care")],
        [door("a", (-0.25, 2.5), (0, 1), ("c", "outside"), exit_id="A"),
         door("b", (20, 5.25), (1, 0), ("c", "outside"), exit_id="B"),
         door("d", (35, -0.25), (1, 0), ("u", "c"))])
    got = routes(desc, clearance=0.0)
    p = at(30, -115.5)
    parted = _parted(got, p)
    assert parted == pytest.approx(math.hypot(5, 115.25), abs=TOL)
    assert ft(at_point(got, p).length) == pytest.approx(math.hypot(5, 115.25) + math.hypot(15, 5.5), abs=TOL)
    figure = float(ft(story_figure(got, rooms={"u"}).figure))     # the space's figure, as the parts give it
    assert figure >= 131.335 - TOL
    ithaca = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    folder, book = next((f, b) for f, b in place(ithaca).inherited_rulebooks() if f.name == "new_york_state_building")
    published = frozen(folder, book)                         # the rulebook the checker reads, and its measures' kinds
    assert not published["problems"], published["problems"]
    rule = next(r for r in joined_rulebook(book, published["book"])["rules"] if r["id"] == "general.bc_table_1006_2_1_r2")
    allowed = {**Context.for_jurisdiction(ithaca).allowed(), **published["kinds"]}
    values = {"occupancy_group": "R-2", "sprinklered_903_3_1_1": False, "sprinklered_903_3_1_2": True,
              "special_egress_spaces": False, "assembly_fixed_seating": False, "stages_or_platforms": False,
              "space_is_exit": False, "space_exit_count": 1, "space_occupant_load": 5,
              "space_assembly_seating_possible": False}
    assert parts.part_outcome(rule, {**values, "space_common_path": parted}, allowed) == "pass"     # the false pass
    assert parts.part_outcome(rule, {**values, "space_common_path": figure}, allowed) == "fail"


# --- review round 2 -------------------------------------------------------------------------------------------------

def _turned(desc, degrees):
    """The layout turned about the origin (rooms, holes, door centres and their along-vectors)."""
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    turn = lambda p: [p[0] * c - p[1] * s, p[0] * s + p[1] * c]
    for r in desc["rooms"]:
        r["floor"] = [turn(p) for p in r["floor"]]
        r["holes"] = [[turn(p) for p in h] for h in r.get("holes") or []]
    for d in desc["doors"]:
        d["plan"]["centre"] = turn(d["plan"]["centre"])
        d["plan"]["along"] = turn(d["plan"]["along"])
    return desc


@pytest.mark.parametrize("degrees", [0, 17, 30, 45, 137, 251])
def test_a_plan_drawn_at_any_angle_runs_on_through_its_dead_end(degrees):
    """Review round 2: dead_end turned. A stretch of a route of no length (a sliver cut at a jamb's corner) once
    matched itself as "the route going on", so at 17, 30 and 137 degrees the routes weren't taken as coming in from
    the closed side: 22.585, the door. Every angle: 43.327."""
    got = routes(_turned(dead_end(), degrees), clearance=0.0)
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    p = at(50 * c + 20.5 * s, 50 * s - 20.5 * c)
    assert ft(at_point(got, p).length) == pytest.approx(math.hypot(10, 20.25) + math.hypot(20, 5.5), abs=TOL)


@pytest.mark.parametrize("degrees", [0, 17, 30])
def test_a_branch_drawn_at_an_angle_is_cut_off_at_the_crossing_corridor(degrees):
    """Review round 2: branch_with_room turned 17 and 30 degrees once left a sliver at the corner of the branch's wall
    and the crossing corridor, so its floor wasn't cut off and the common path needed review: 27.738 at every angle
    (never under: the cut's own width is added back)."""
    got = routes(_turned(branch_with_room(), degrees), clearance=0.0)
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    p = at(20 * c - 34.5 * s, 20 * s + 34.5 * c)
    here, want = ft(at_point(got, p).length), math.hypot(4, 10.25) + math.hypot(4, 16.25)
    assert want <= here <= want + 0.012


def test_a_dead_end_ending_where_its_corridor_widens_is_never_cut_at_a_door_behind_it():
    """Review round 2: c1 0 to 30 by 0 to 5, closed west, opens through a door (centre (30.25, 2.5)) into c2, 30.5
    to 55 by 0 to 5 widening to 55 to 80 by 0 to 9; exit A in the south wall at (55, -0.25), where it widens; exit B
    at its east end (80.25, 4.5); a room 40 to 50 by -10.5 to -0.5, its door at (45, -0.25). The dead end runs from
    x 0 to A's door, ending on the widening's step; the step was taken for a door and the floor cut at the door
    behind (c1 alone). From (50, -10.5): sqrt(5^2 + 10.25^2) = 11.404 to the door; round its east jamb (46.5, 0),
    sqrt(1.5^2 + 0.25^2) = 1.521, along the wall 7 to A's west jamb (53.5, 0), 1.521 into A's centre: 21.446."""
    poly = [(30.5, 0), (80, 0), (80, 9), (55, 9), (55, 5), (30.5, 5)]
    desc = description(
        [room("c1", rect(0, 0, 30, 5)), room("c2", poly), room("u", rect(40, -10.5, 50, -0.5), use="day_care")],
        [door("x", (30.25, 2.5), (0, 1), ("c1", "c2")),
         door("a", (55, -0.25), (1, 0), ("c2", "outside"), exit_id="A"),
         door("b", (80.25, 4.5), (0, 1), ("c2", "outside"), exit_id="B"),
         door("d", (45, -0.25), (1, 0), ("u", "c2"))])
    got = routes(desc, clearance=0.0)
    want = math.hypot(5, 10.25) + 2 * math.hypot(1.5, 0.25) + 7
    assert ft(got.route(at(50, -10.5), ["A"]).length) == pytest.approx(want, abs=TOL)
    assert ft(at_point(got, at(50, -10.5)).length) == pytest.approx(want, abs=TOL)


def test_a_dead_end_ending_at_a_door_into_a_side_corridor_is_cut_across_that_door():
    """Review round 2: c1 0 to 60 by 0 to 5, exit A at its east end (60.25, 2.5); a door in its north wall (centre
    (40, 5.25)) into c2, 38 to 42 by 5.5 to 40, exit B at c2's north end (40, 40.25); a room 25 to 35 by -10.5 to
    -0.5, its door at (30, -0.25) into the dead end west of the side door. The dead end ends at that door's node, and
    is cut across it (else its floor would run on into c2 and need review): from (25, -10.5), sqrt(5^2 + 10.25^2) =
    11.404 to the door, then straight to the side door's centre, sqrt(10^2 + 5.5^2) = 11.413: 22.817... the route as
    measured (it rounds the room door's jamb), within 0.01 ft."""
    desc = description(
        [room("c1", rect(0, 0, 60, 5)), room("c2", rect(38, 5.5, 42, 40)),
         room("u", rect(25, -10.5, 35, -0.5), use="day_care")],
        [door("s", (40, 5.25), (1, 0), ("c1", "c2")),
         door("a", (60.25, 2.5), (0, 1), ("c1", "outside"), exit_id="A"),
         door("b", (40, 40.25), (1, 0), ("c2", "outside"), exit_id="B"),
         door("d", (30, -0.25), (1, 0), ("u", "c1"))])
    got = routes(desc, clearance=0.0)
    (de,) = [d for c in common_path.corridors_of(got).values() for d in c.dead_ends if d.length[dead_ends.WITHOUT] > 0]
    assert de.floor[dead_ends.WITHOUT] is not None                 # cut off across the side door
    p = at(25, -10.5)
    side = math.hypot(5, 10.25) + math.hypot(10, 5.5)
    assert ft(at_point(got, p).length) == pytest.approx(side, abs=0.02)


def test_a_dead_end_whose_floor_cant_be_cut_off_needs_review(monkeypatch):
    """A dead end whose floor can't be cut off where it ends: its corridors are unknown, so routes going on along them
    stop (never the routes' parting point)."""
    monkeypatch.setattr(dead_ends, "_dead_end_floor", lambda *a, **k: (None, None))
    got = routes(dead_end(), clearance=0.0)
    with pytest.raises(Stop) as stop:
        at_point(got, at(50, -20.5))
    assert stop.value.key == "common_path_dead_ends_unknown"


def test_two_corridors_not_worked_out_are_held_apart():
    """Review round 2: two corridors round islands (their dead ends need review), each with its own exit, joined only
    through a lobby: from the lobby the routes go into different corridors, so neither holds both: 0, not a review."""
    desc = description(
        [room("w", rect(0, 0, 40, 12), holes=[rect(10, 4, 30, 8)]),
         room("e", rect(60.5, 0, 100, 12), holes=[rect(70, 4, 90, 8)]),
         room("l", rect(40.5, 0, 60, 12), use="other", lockable=False, pass_through=True)],
        [door("a", (-0.25, 6), (0, 1), ("w", "outside"), exit_id="A"),
         door("b", (100.25, 6), (0, 1), ("e", "outside"), exit_id="B"),
         door("lw", (40.25, 6), (0, 1), ("w", "l")), door("le", (60.25, 6), (0, 1), ("l", "e"))])
    got = routes(desc, clearance=0.0)
    assert at_point(got, at(50, 6)).length == pytest.approx(0.0, abs=1e-9)


# --- review round 3 -------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("degrees", [0, 15, 90, 180, 270])
def test_a_route_along_a_wall_rounded_a_hair_off_the_floor_is_still_on_it(degrees):
    """Review round 3: the widening layout turned (no clearance): A's route runs along the corridor's wall between two
    jambs, and turned, rounding put that stretch a hair outside the dead end's floor, so the route's one stretch left
    on it began on A's own opening and the run-on was lost (12.925). Every angle: 21.446."""
    poly = [(30.5, 0), (80, 0), (80, 9), (55, 9), (55, 5), (30.5, 5)]
    desc = description(
        [room("c1", rect(0, 0, 30, 5)), room("c2", poly), room("u", rect(40, -10.5, 50, -0.5), use="day_care")],
        [door("x", (30.25, 2.5), (0, 1), ("c1", "c2")),
         door("a", (55, -0.25), (1, 0), ("c2", "outside"), exit_id="A"),
         door("b", (80.25, 4.5), (0, 1), ("c2", "outside"), exit_id="B"),
         door("d", (45, -0.25), (1, 0), ("u", "c2"))])
    got = routes(_turned(desc, degrees), clearance=0.0)
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    p = at(50 * c + 10.5 * s, 50 * s - 10.5 * c)
    want = math.hypot(5, 10.25) + 2 * math.hypot(1.5, 0.25) + 7
    assert ft(at_point(got, p).length) == pytest.approx(want, abs=0.02)


def test_a_rooms_own_exit_settles_its_common_path_whatever_the_corridor():
    """Review round 3: one_way_corridor (its dead end unbounded, so routes along it need review) with an exit C in
    room u's own east wall (centre (20.25, -5.5)): from (19, -6) the routes to C and to A part at the start, 0, and a
    pair whose corridor isn't known can only share more: 0, never a review."""
    desc = one_way_corridor()
    desc["doors"].append(door("cx", (20.25, -5.5), (0, 1), ("u", "outside"), exit_id="C"))
    got = routes(desc, clearance=0.0)
    assert at_point(got, at(19, -6)).length == pytest.approx(0.0, abs=1e-9)
    assert at_point(got, at(11, -10)).length == pytest.approx(0.0, abs=1e-9)


# --- review round 4 -------------------------------------------------------------------------------------------------

def test_an_unclear_pair_sharing_less_than_the_settled_least_still_stops_the_point(monkeypatch):
    """Review round 4: third_exit's room (from (0, 0) A and B share the walk to the corridor door, 18.236; C, in the
    room's own wall, is seen directly). With every pair holding C unclear (sharing only the start, 0), the settled
    pair (A, B) at 18.236 isn't the least for certain: the point stops, never 18.236."""
    real = common_path._past_dead_ends

    def unclear_c(routes_, p, a, b, length):
        if "C" in (a.one.exit_id, b.one.exit_id):
            raise Stop("common_path_dead_ends_unknown", name="the corridor c", why="test")
        return real(routes_, p, a, b, length)

    monkeypatch.setattr(common_path, "_past_dead_ends", unclear_c)
    with pytest.raises(Stop) as stop:
        at_point(routes(third_exit()), at(0, 0))
    assert stop.value.key == "common_path_dead_ends_unknown"


def test_an_error_cutting_a_dead_ends_floor_leaves_it_unknown_never_a_crash(monkeypatch):
    def broken(*a, **k):
        raise RuntimeError("a geometry error")

    monkeypatch.setattr(dead_ends, "_dead_end_floor", broken)
    with pytest.raises(Stop) as stop:
        at_point(routes(dead_end(), clearance=0.0), at(50, -20.5))
    assert stop.value.key == "common_path_dead_ends_unknown"



def test_a_dead_end_turning_onto_a_branch_to_point_c_keeps_its_own_hall_in_its_floor():
    """Review of the merge with main's dead-end widths (#343's layout, test_routes_dead_ends.py: m x 0 to 80, y 0 to
    10, an exit at each end; a 4 ft opening x 32 to 36 in a 6 in wall; a hall v x 10 to 60, y 10.5 to 20.5, closed at
    both ends; a branch s x 28 to 40 north to y 33.5). The dead end from v's west end walks v, turns down s's centre
    line and ends at point C in m: 34.5 ft. The cut carrying s's walls on to point C started at s's own stretch and
    sliced v at x 28, so the floor stopped 16.5 ft short and the common path from (11, 15.5) read 22.02 ft. Carried
    on only from where the walk joined s, v stays in its floor: the routes part only past the opening, 30.19 ft."""
    poly = [(0, 0), (80, 0), (80, 10), (36, 10), (36, 10.5), (60, 10.5), (60, 20.5), (40, 20.5), (40, 33.5),
            (28, 33.5), (28, 20.5), (10, 20.5), (10, 10.5), (32, 10.5), (32, 10), (0, 10)]
    got = routes(description([room("c", poly)], [door("a", (-0.25, 5), (0, 1), ("c", "outside"), exit_id="A"),
                                                 door("b", (80.25, 5), (0, 1), ("c", "outside"), exit_id="B")]))
    floors, unknown = common_path.dead_end_floors(got)
    assert not unknown and len(floors) == 3
    assert ft(at_point(got, at(11, 15.5)).length) == pytest.approx(30.19, abs=0.05)
