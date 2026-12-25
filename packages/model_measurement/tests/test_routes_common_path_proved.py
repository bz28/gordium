"""GOD-152: a space's common path goes to the rules only as what is proved of it, never as the sampled figure.

The sampled figure (decision 3's sampling over decision 5's common path) bounds a triangle by its corners plus its
own size, which holds for a value that grows no faster than you walk. A common path doesn't: toward a place where two
routes part it can climb, then fall to nothing, so a point between samples can beat the figure (review round 1 of
#597: the room below, 60.44 in, a point an inch off measuring 60.67 in). What is proved: a point's common path is
never longer than its travel distance to the nearest exit, and the space's own travel figure bounds that over its
floor. So with two exits or more the rules read space_common_path as "at most the space's travel figure"
(rule_format.parts.under_bounds: a pass only where every value up to it passes), the sampled figure kept in `more` and
said in the words. With one exit the common path is the travel distance itself, proved, and read as before. Each test
fails on main."""

import math
import sys
from pathlib import Path

from model_measurement.routes import OCCUPIED, PROVED, _ceiling_of, _story_common_proved, measure
from model_measurement.routes.common_path import _at_point, _CommonPathSampler
from model_measurement.routes.stops import Stop
from model_measurement.routes.stops import STOPS
from rule_format.parts import rows

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import FT, at, description, door, rect, room, routes  # noqa: E402

BEATEN_AT = (164.5, 78.05600477829068)     # in: a point of the room's clear floor past the sampled figure (main)


def obstructed_room():
    """Review round 1's room: 26 by 20 ft, an obstruction 3.3 by 1.2 ft, exit A in the north wall at x 5.99 ft and B in
    the west wall at y 14.84 ft. Its common path climbs toward BEATEN_AT, then falls to 0 an inch on (its two routes
    part there): main sampled 60.44 in from the clear floor, and BEATEN_AT measures 60.67 in."""
    o = [rect(9.806746482597047, 9.795263344726674, 13.131051706757685, 10.948967575544165)]
    return description([room("r", rect(0, 0, 26, 20), use="day_care", obstructions=o)],
                       [door("x", (5.986951338153774, 20.25), (1, 0), ("r", "outside"), exit_id="A"),
                        door("y", (-0.25, 14.842483339286177), (0, 1), ("r", "outside"), exit_id="B")])


def one_exit_room():
    """The same room with exit A alone: its common path is its travel distance, proved."""
    o = [rect(9.806746482597047, 9.795263344726674, 13.131051706757685, 10.948967575544165)]
    return description([room("r", rect(0, 0, 26, 20), use="day_care", obstructions=o)],
                       [door("x", (5.986951338153774, 20.25), (1, 0), ("r", "outside"), exit_id="A")])


def _space(desc):
    return {p["id"]: p for p in measure(desc)["parts"]["space"]}["r"]


def _rule(limit):
    return {"id": "synthetic.common_path", "kind": "rule", "topic": "egress", "title": "SYNTHETIC common path",
            "for_each": "space", "when_none": "not_applicable", "check": f"space_common_path <= {limit}"}


def _row(limit, part):
    [row] = [r for r in rows(_rule(limit), {"space": [part]}, {}, {}) if r.get("id") == part["id"]]
    return row


def test_the_rules_never_read_a_common_path_under_a_point_of_the_floor():
    """What the rules read of the common path (its value, or the most it can be) is never under the common path at a
    point of the floor (main gave them the sampled 5.04 ft, under the 5.06 ft at BEATEN_AT)."""
    point = _CommonPathSampler(routes(obstructed_room())).travel(BEATEN_AT) / FT
    space = _space(obstructed_room())
    read = space["measures"].get("space_common_path", (space.get("bounds") or {}).get("space_common_path",
                                                                                     {}).get("at_most"))
    assert read is not None and read >= point, (read, point)
    assert "space_common_path" not in space["measures"]
    sampled = space["more"]["space_common_path"]["figure"]
    assert sampled < point                                   # the sampled figure (shown) is beaten, as on main
    most = space["more"]["space_common_path"][PROVED]["at_most"]
    assert space["bounds"]["space_common_path"]["at_most"] == most and most >= point
    assert f"{sampled:.2f} ft" in space["not_measured"]["space_common_path"]          # both said, in words
    assert f"{most:.2f} ft" in space["not_measured"]["space_common_path"]


def test_a_limit_between_the_sampled_figure_and_the_true_one_is_never_a_pass():
    """A limit of 5.045 ft lies between the sampled 5.036 ft and the 5.056 ft measured at BEATEN_AT: main passed it
    (a false pass); now it needs review. A limit over the space's travel figure passes (proved at every value up to
    it). A limit under the greatest point measured fails on Gordium's reading (GOD-159: that point's common path, on
    decision 5's cautious reading, is over it), said as a reading to confirm, never as a proof."""
    space = _space(obstructed_room())
    most = space["bounds"]["space_common_path"]["at_most"]
    assert _row(5.045, space)["outcome"] == "needs_review"
    assert _row(round(most + 0.5, 2), space)["outcome"] == "pass"
    assert "at any value up to the most it can be" in _row(round(most + 0.5, 2), space)["reason"]
    least = space["bounds"]["space_common_path"]["at_least"]
    assert least == space["more"]["space_common_path"]["greatest_sample"] and least <= most
    for limit in (1.0, round(least - 0.01, 2)):              # a fail on Gordium's reading, said as one, to confirm
        got = _row(limit, space)
        assert got["outcome"] == "fail" and got["reason"].startswith("fails on Gordium's reading, to confirm, as ")
        assert "can be longer than the law's own figure" in got["reason"] and "at any value" not in got["reason"]
        assert any("pair that shares the most walk" in c for c in got["confirm"])
        assert f"at least {math.floor(least * 100) / 100:.2f} ft" in got["reason"] and " ft)" in got["reason"]
        assert ": " not in got["reason"] and "; " not in got["reason"]     # one sentence: a printed line keeps it whole


def test_one_exit_its_common_path_is_its_travel_distance_and_read_as_ever():
    space = _space(one_exit_room())
    assert isinstance(space["measures"].get("space_common_path"), float)
    assert PROVED not in space["more"]["space_common_path"] and "bounds" not in space


def test_the_words_are_in_the_stop_table():
    for key in ("common_path_at_most_travel", "common_path_unproved"):
        assert key in STOPS


def sloped_room(slope):
    """Review round 1 of #606: a room 250 by 8 ft, sloped 1:20, its door to exit A at its east end, and a room q with
    exit B of its own (the story has two exits; r reaches A alone, so its common path is its travel)."""
    kw = {"floor_slope": slope} if slope else {}
    return description([room("r", rect(0, 0, 250, 8), use="other", lockable=False, **kw),
                        room("q", rect(0, 20, 10, 30), use="other", lockable=False)],
                       [door("x", (250.25, 4), (0, 1), ("r", "outside"), exit_id="A"),
                        door("y", (10.25, 25), (0, 1), ("q", "outside"), exit_id="B")])


def test_on_a_sloped_floor_the_most_it_can_be_is_lengthened_too():
    """The figures are lengthened for a sloped floor (√(1 + s²)); the most it can be was left flat, under a point's
    own sloped walk, and a limit between them passed (review round 1 of #606)."""
    space = {p["id"]: p for p in measure(sloped_room(1 / 20))["parts"]["space"]}["r"]
    shown = space["more"]["space_common_path"]
    most = space["bounds"]["space_common_path"]["at_most"]
    assert most >= shown["greatest_sample"]                  # never under a real point's walk
    assert most == shown[PROVED]["at_most"]
    flat = {p["id"]: p for p in measure(sloped_room(None))["parts"]["space"]}["r"]
    assert most > flat["bounds"]["space_common_path"]["at_most"]
    assert _row((shown["greatest_sample"] + flat["bounds"]["space_common_path"]["at_most"]) / 2,
                space)["outcome"] != "pass"


def test_the_storys_common_path_is_read_as_at_most_its_travel_figure_too():
    """A story's common path (Maine's rules read common_path_of_travel and its NFPA twin) is sampled the same way:
    with two exits the rules read it as at most the story's travel figure (review round 1 of #606)."""
    story = measure(obstructed_room())["parts"]["story"][0]
    assert "common_path_of_travel" not in story["measures"]
    most = story["bounds"]["common_path_of_travel"]["at_most"]
    assert most == story["measures"]["egress_travel_distance"]
    point = _CommonPathSampler(routes(obstructed_room())).travel(BEATEN_AT) / FT
    assert most >= point > story["more"]["common_path_of_travel"]["figure"]
    one = measure(one_exit_room())["parts"]["story"][0]               # one exit: the travel figure itself, proved
    assert one["measures"]["common_path_of_travel"] == one["measures"]["egress_travel_distance"]


def test_the_nfpa_twin_is_read_as_at_most_its_own_travel_figure():
    """common_path_of_travel_occupied (NFPA 101's, read by Maine's day-care rules) gets the same ceiling, its own
    travel figure over the rooms occupied (review round 2 of #606: dropping it from the step went unnoticed)."""
    story = measure(obstructed_room())["parts"]["story"][0]
    m, travel = OCCUPIED["common_path_of_travel"], OCCUPIED["egress_travel_distance"]
    assert m not in story["measures"]
    assert story["bounds"][m]["at_most"] == story["measures"][travel]


def test_a_story_whose_travel_figure_isnt_measured_gets_no_ceiling():
    """Its sampled common path measured, its travel figure not: nothing proves it, so not measured, said why."""
    p = {"measures": {"common_path_of_travel": 40.0}, "not_measured": {},
         "more": {"common_path_of_travel": {"figure": 40.0, "greatest_sample": 39.5}}}
    _story_common_proved(p, "common_path_of_travel", "egress_travel_distance")
    _ceiling_of(p, "common_path_of_travel", "the story's travel distance")
    assert "common_path_of_travel" not in p["measures"] and "bounds" not in p
    assert "isn't measured" in p["not_measured"]["common_path_of_travel"]


def test_a_ceiling_under_a_point_measured_is_never_sent():
    """A travel figure under the common path's greatest sample (a real point's) can't be its bound: not measured."""
    p = {"measures": {"space_common_path": 40.0}, "not_measured": {},
         "more": {"space_common_path": {"figure": 40.0, "greatest_sample": 39.5, PROVED: {"at_most": 39.0}}}}
    _ceiling_of(p, "space_common_path", "this space's travel distance")
    assert "bounds" not in p and "under a point measured" in p["not_measured"]["space_common_path"]


def test_a_travel_figure_that_isnt_finite_sends_no_ceiling():
    """An infinite travel figure bounds nothing: not measured, said why (review round 4 of #606)."""
    p = {"measures": {"space_common_path": 40.0}, "not_measured": {},
         "more": {"space_common_path": {"figure": 40.0, "greatest_sample": 39.5, PROVED: {"at_most": float("inf")}}}}
    _ceiling_of(p, "space_common_path", "this space's travel distance")
    assert "bounds" not in p and "isn't a finite number" in p["not_measured"]["space_common_path"]


def test_on_a_sloped_floor_there_is_no_least():
    """The figures lengthened for a sloped floor (a plan walk times the steepest slope's factor) may be more than a
    point's own walk: no least is sent there, a limit under the greatest sample needs review, never a fail on it."""
    space = {p["id"]: p for p in measure(sloped_room(1 / 20))["parts"]["space"]}["r"]
    assert "at_least" not in space["bounds"]["space_common_path"]
    flat = {p["id"]: p for p in measure(sloped_room(None))["parts"]["space"]}["r"]
    assert "at_least" in flat["bounds"]["space_common_path"]


def test_the_storys_common_path_has_its_least_too():
    story = measure(obstructed_room())["parts"]["story"][0]
    b = story["bounds"]["common_path_of_travel"]
    assert b["at_least"] == story["more"]["common_path_of_travel"]["greatest_sample"] <= b["at_most"]
    assert "pair that shares the most walk" in b["least_reading"]


def two_rooms():
    """Review of #606 (at 9b1f165ed and 96b72cc03): rooms r1 and r2 side by side, joined by a passage along x = 20 ft,
    each with a door to a corridor c along their north side; exit A at the corridor's east end, exit B r1's own door
    out. A point on the passage line is in both rooms: its common path was worked across the two at once (each exit's
    routes from whichever room's were longer, an exit one room can't reach dropped for both), and at (20, 5) ft it was
    57.90 ft against a travel distance of 23.95 ft, breaking the proof that the travel figure bounds it."""
    return description(
        [room("r1", rect(0, 0, 20, 10), use="day_care"), room("r2", rect(20, 0, 40, 10), use="day_care"),
         room("c", rect(0, 10.5, 40, 18.5))],
        [door("d1", (2, 10.25), (1, 0), ("r1", "c")), door("d2", (38, 10.25), (1, 0), ("r2", "c")),
         door("xa", (40.25, 14.5), (0, 1), ("c", "outside"), exit_id="A"),
         door("xb", (18, -0.25), (1, 0), ("r1", "outside"), exit_id="B")],
        passages=[(("r1", "r2"), [(20, 0), (20, 10)])])


def two_rooms_both_ways_out():
    """Two rooms joined along x = 20 ft, each with a door to a corridor that has an exit at each end (the second
    layout the review of #606 tried): every point reaches both exits from either room."""
    return description([room("e1", rect(0, 0, 20, 15), use="workroom", lockable=True),
                        room("e2", rect(20, 0, 40, 15), use="workroom", lockable=True),
                        room("c", rect(0, 15.5, 40, 23.5))],
                       [door("da", (2, 15.25), (1, 0), ("e1", "c")), door("db", (38, 15.25), (1, 0), ("e2", "c")),
                        door("w", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("e", (40.25, 19.5), (0, 1), ("c", "outside"), exit_id="B")],
                       passages=[(("e1", "e2"), [(20, 0), (20, 15)])])


def _never_over_travel(r, xs_ft, ys_ft):
    """Every point given (ft) that both figures measure: its common path is never over its travel distance. Returns
    how many were measured."""
    measured = 0
    for x in xs_ft:
        for y in ys_ft:
            p = at(x, y)
            try:
                travel, common = r.travel(p), _at_point(r, p, drawn=False).length
            except Stop:
                continue
            measured += 1
            assert common <= travel + 1e-6, ((x, y), common / FT, travel / FT)
    return measured


def test_at_a_point_in_two_rooms_the_common_path_is_never_over_its_travel_distance():
    """The proof behind the ceiling (a point's common path is never longer than its travel distance) holds on the line
    between two rooms too: there the common path is the greatest of each room's own, as the travel distance is the
    greatest of each room's own (review of #606: 57.90 ft against 23.95 ft at (20, 5) ft before)."""
    r = routes(two_rooms())
    assert len(r.rooms_at(at(20, 5))) == 2
    assert _at_point(r, at(20, 5), drawn=False).length <= r.travel(at(20, 5)) + 1e-6
    assert _at_point(r, at(20, 3), drawn=False).length <= r.travel(at(20, 3)) + 1e-6
    assert _never_over_travel(r, [20.0], [k / 4 for k in range(1, 40)]) >= 30         # the whole line, measured
    assert _never_over_travel(r, [19.5, 20.5], [1.5, 5.0, 8.5]) == 6                  # and either side of it
    both = routes(two_rooms_both_ways_out())
    assert _never_over_travel(both, [20.0], [k / 2 for k in range(1, 30)]) >= 20


def test_a_point_in_two_rooms_takes_the_greater_of_each_rooms_own_common_path():
    """Each side of the line: the point's common path is at least each side's a hair off the line (a room's own, as a
    start in it alone), never a mix of the two rooms' routes."""
    r = routes(two_rooms())
    on = _at_point(r, at(20, 5), drawn=False).length
    left, right = (_at_point(r, at(x, 5), drawn=False).length for x in (19.999, 20.001))
    assert on >= max(left, right) - 0.01 * FT and on <= max(left, right) + 0.01 * FT


def test_the_two_rooms_common_path_reaches_the_rules_as_at_most_its_travel_figure():
    """With the line's points bounded, r1's sampled common path is under its travel figure, so the rules read it as at
    most that figure (before: the sampled 60.63 ft was over the 26.68 ft travel figure, so nothing was proved)."""
    space = {p["id"]: p for p in measure(two_rooms())["parts"]["space"]}["r1"]
    shown = space["more"]["space_common_path"]
    most = space["bounds"]["space_common_path"]["at_most"]
    assert most == shown[PROVED]["at_most"] and shown["greatest_sample"] <= most and shown["figure"] <= most + 1e-9


def test_the_nfpa_twins_words_name_the_travel_distance_over_the_occupied_rooms():
    """Review of #606 (a wording point): the words said "the story's (over the rooms occupied) travel distance"."""
    story = measure(obstructed_room())["parts"]["story"][0]
    why = story["bounds"][OCCUPIED["common_path_of_travel"]]["why"]
    assert "no longer than the travel distance over the story's occupied rooms, " in why
    assert "no longer than the story's travel distance, " in story["bounds"]["common_path_of_travel"]["why"]


def test_a_spaces_least_is_its_own_rooms_walk_never_the_next_rooms():
    """#628's review (confirmed by two skeptics): a point on the line between rooms takes the greatest of each room's
    own common path (#606), so r1's greatest sample at (20, 0.866) ft was r2's walk, 25.36 ft, and as r1's least it
    failed `space_common_path <= 20` though r1 has its own exit B. The least is r1's own room's walk at that point: never
    over r1's own interior points' greatest, and the row isn't a fail. The ceiling keeps the greatest across rooms."""
    r = routes(two_rooms())
    space = {p["id"]: p for p in measure(two_rooms())["parts"]["space"]}["r1"]
    shown, bound = space["more"]["space_common_path"], space["bounds"]["space_common_path"]
    own = []
    xs = [x / 4 for x in range(1, 80)] + [19.99, 19.999]           # r1's own floor, every quarter foot inside it,
    for x in xs:                                                    # and a hair off the line with r2
        for y in [y / 4 for y in range(1, 40)] + [0.866]:
            try:
                own.append(_at_point(r, at(x, y), drawn=False).length / FT)
            except Stop:                                            # (within 12 in of a corner: no route defined)
                continue
    own = max(own)
    # (r1's own walk at the sample's point, 0.07 ft, a point near the corner the grid can't start from: within 0.1 ft)
    assert bound.get("at_least", 0.0) <= own + 0.1, (bound.get("at_least"), own)
    assert shown["greatest_sample"] > own + 1                       # the greatest sample is still the next room's
    assert bound["at_most"] == shown[PROVED]["at_most"]             # and the ceiling as before
    assert _row(20, space)["outcome"] != "fail"
