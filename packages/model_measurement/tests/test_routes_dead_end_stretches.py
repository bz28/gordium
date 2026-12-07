"""A route's stretches on a dead end's floor, worked once per piece (common_path._stretches): the story's common-path
figure samples thousands of points, and every one's routes run along the same graph pieces (only the first leg
differs), so each piece's crossing of a dead end's floor is the same for all of them (docs/decisions/
2026-12-06_check_speed.md, speed-up 3). Every stretch must be the one the old code worked, to the bit: the old
`_inside` is copied here as it was, and set against the new on every point of a grid over each layout."""

import math
import sys
from pathlib import Path

import numpy as np
import pytest
from shapely.geometry import Point
from shapely.ops import unary_union

from model_measurement.routes import common_path
from model_measurement.routes.common_path import TOL, _as_line, _box, _most_along
from model_measurement.routes.stops import Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import FT, at, door, rect, room, routes  # noqa: E402
from test_routes_common_path import branch_with_room, dead_end  # noqa: E402


def inside_before(t, f) -> list:
    """common_path._inside as it was before the stretches were kept (perf/routes-speed, dd2114c2), memo aside."""
    out = []
    x0, y0, x1, y1 = f.box
    for q, off in t.pieces:
        bx = _box(q)
        if bx[0] > x1 + TOL or x0 > bx[2] + TOL or bx[1] > y1 + TOL or y0 > bx[3] + TOL:
            continue
        line = _as_line(q)
        n = line.length
        if n <= 0:
            continue
        scale = _most_along(q) / n
        got = f.reach.intersection(line)
        for g in getattr(got, "geoms", [got]):
            if g.is_empty or g.geom_type != "LineString":
                continue
            ends = sorted((line.project(Point(c)) for c in (g.coords[0], g.coords[-1])))
            out.append((off + ends[0] * scale, line.interpolate(ends[0]).coords[0],
                        off + ends[1] * scale, line.interpolate(ends[1]).coords[0]))
    return out


def with_q():
    """dead_end with its room's door at x 10 and a room q routes may cross off the dead end, its exit C."""
    desc = dead_end(door_x=10.0)
    desc["rooms"].append(room("q", rect(40, 5.5, 50, 15.5), use="other", lockable=False, pass_through=True))
    desc["doors"] += [door("q", (45, 5.25), (1, 0), ("q", "c")),
                      door("x", (45, 15.75), (1, 0), ("q", "outside"), exit_id="C")]
    return desc


LAYOUTS = {"dead end": dead_end, "dead end, door west of B": lambda: dead_end(door_x=10.0),
           "dead end with q": with_q, "branch with room": branch_with_room}


@pytest.mark.parametrize("clearance", [0.0, None], ids=["no clearance", "12 in"])
@pytest.mark.parametrize("name", LAYOUTS)
def test_every_stretch_is_the_one_worked_before_to_the_bit(name, clearance):
    got = routes(LAYOUTS[name]()) if clearance is None else routes(LAYOUTS[name](), clearance=clearance)
    floors = common_path.dead_end_floors(got)[0]
    assert floors
    x0, y0, x1, y1 = (v / FT for v in unary_union([r.outline for r in got.story.rooms.values() if r]).bounds)
    compared = hits = 0
    for i in range(13):
        for j in range(13):
            p = at(x0 + (x1 - x0) * (i + 0.5) / 13, y0 + (y1 - y0) * (j + 0.5) / 13)
            for e in sorted(got.exits):
                try:
                    t = common_path.tied(got, p, e)
                except Stop:
                    continue
                for f in floors:
                    want = inside_before(t, f)
                    assert common_path._inside(t, f) == want
                    compared += 1
                    hits += bool(want)
    assert compared > 100 and hits > 20


def test_the_story_figure_is_the_same_with_the_stretches_kept_and_worked_afresh(monkeypatch):
    """The whole sampled figure (every point's common path, every bound) with the stretches kept, and with each
    one worked afresh as before: the same Remote, every number to the bit."""
    def figure():
        got = routes(with_q())
        return repr(common_path.story_figure(got, rooms={"u"}))
    kept = figure()
    monkeypatch.setattr(common_path, "_stretches", lambda q, f: common_path._stretches_now(q, f))
    assert figure() == kept


def test_each_piece_is_worked_once_per_floor_however_many_points_ask(monkeypatch):
    """The speed-up itself: a story's sampled points read their graph pieces' stretches from what was kept."""
    worked, asked = [], []
    real_now, real = common_path._stretches_now, common_path._stretches
    monkeypatch.setattr(common_path, "_stretches_now", lambda q, f: (worked.append(1), real_now(q, f))[1])
    monkeypatch.setattr(common_path, "_stretches", lambda q, f: (asked.append(1), real(q, f))[1])
    common_path.story_figure(routes(with_q()), rooms={"u"})
    assert len(asked) > 3 * len(worked) > 0


def test_two_pieces_share_a_kept_stretch_only_when_every_number_is_the_same_to_the_bit_and_type():
    got = routes(dead_end(), clearance=0.0)
    (f, *_), _ = common_path.dead_end_floors(got)
    line = ("line", (40.0 * 12, 0.0), (55.0 * 12, 30.0))
    common_path._stretches(line, f)
    for other in [("line", (40.0 * 12, -0.0), (55.0 * 12, 30.0)),                       # -0.0: its own key
                  ("line", (np.float64(40.0 * 12), 0.0), (55.0 * 12, 30.0)),             # a numpy float: its own key
                  ("line", (math.nextafter(480.0, 500.0), 0.0), (55.0 * 12, 30.0))]:     # the next float
        assert repr(other) not in f._stretches
        assert common_path._stretches(other, f) == common_path._stretches_now(other, f)
        assert repr(other) in f._stretches
    assert len(f._stretches) == 4
