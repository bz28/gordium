"""A sampled point's rings that can't give its shortest route are left out (paths.py `least_to`, common_path.py
`_Prepared._near_firsts`): a ring's every way is at least the straight distance to its circle plus the least from
its nodes on, so a ring surely longer than a way already found is never worked. Pinned here against the old code (the
least over every ring) on every clear point of a fine grid over the route note's layouts: the very same float, and
the very same tied curves, piece for piece; and fewer rings worked."""

import math
import random
import sys
from pathlib import Path

import numpy as np
import pytest

from model_measurement.routes import common_path, remote
from model_measurement.routes.common_path import _Prepared, story_figure
from model_measurement.routes import paths
from model_measurement.routes.paths import _Leg
from model_measurement.routes.stops import Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import column_room, l_corridor, room_on_corridor, routes, table_room  # noqa: E402
from test_routes_remote import corridor_two_exits  # noqa: E402

LAYOUTS = [l_corridor, column_room, table_room, room_on_corridor, corridor_two_exits]


def _zones(layout):
    """Each zone's leg, its graph built for its doors, and the clear points of a 4-in grid on its floor."""
    got = routes(layout())
    out = []
    for zone in got.story.zones:
        engine = got._engine(zone)
        centres = [tuple(map(float, got.story.doors[d].centre)) for d in zone.doors]
        engine.prepare(centres)
        x0, y0, x1, y1 = engine.floor.bounds
        points = [(x0 + i * 4.0 + 0.37, y0 + j * 4.0 + 0.21) for i in range(int((x1 - x0) / 4) + 1)
                  for j in range(int((y1 - y0) / 4) + 1)]
        points += _on_rings(engine)
        points = [p for p in points if engine.covers(p) and not engine.inside(p)]
        out.append((got, zone, engine, centres, points))
    return out


TURN = (-4e-7, -2e-7, -1e-7, 1e-7, 2e-7, 4e-7)    # rad, round each ring's circle from a node (review round 2)
OFF = (-1e-6, -5e-7, 0.0, 5e-7, 1e-6, 1.0000001e-6, 2e-6, 1e-3, 0.05)   # in, off a ring's circle (review round 1)


def _on_rings(engine) -> list:
    """Points on and just off each ring's circle at each of its nodes' angles: where a way is as short as the ring's
    lower figure allows (its tangent nil or a hair long, its arc nil), so a figure too high by a thousandth of an
    inch is caught (review round 1: the grid alone let one ten inches too high through)."""
    out = []
    for k, ring in enumerate(engine._base[1]):
        c = engine.rings[k]
        for ang, _ in ring:
            for off in OFF:
                d = engine.r + off
                out.append((float(c[0]) + d * math.cos(ang), float(c[1]) + d * math.sin(ang)))
            for turn in TURN:                    # on the circle a hair round from the node: a way round the ring
                a = ang + turn                   # within the tie (1e-6 ft) of the straight line (round 2)
                out.append((float(c[0]) + engine.r * math.cos(a), float(c[1]) + engine.r * math.sin(a)))
    return out


def test_the_least_over_the_doors_is_the_old_expressions_to_the_last_bit():
    rng = random.Random(3)
    tried = 0
    for layout in LAYOUTS:
        for _, _, engine, centres, points in _zones(layout):
            for p in points:
                goals = [(c, rng.choice((0.0, rng.uniform(0, 600)))) for c in centres if rng.random() < 0.8]
                old = min((engine.dist(p, t) + extra for t, extra in goals), default=math.inf)
                assert engine.least_to(p, goals) == old, (layout.__name__, p)
                tried += 1
    assert tried > 1000


def test_the_tied_curves_are_the_old_ones_piece_for_piece(monkeypatch):
    tried = 0
    for layout in LAYOUTS:
        for _, _, engine, centres, points in _zones(layout):
            prepared = _Prepared(engine, centres)
            for p in points[::3]:
                for t in centres:
                    new = prepared._tight(p, t)
                    with monkeypatch.context() as m:         # the old code: every ring's ways
                        m.setattr(_Prepared, "_near_firsts", lambda self, p, t, D, straight: self.firsts(p))
                        old = prepared._tight(p, t)
                    assert (new is None) == (old is None)
                    if new is not None:
                        assert (new.length, new.pieces, new.one) == (old.length, old.pieces, old.one), (p, t)
                    tried += 1
    assert tried > 300


def test_the_story_figures_are_the_old_ones_and_fewer_rings_are_worked(monkeypatch):
    """The table room (a ring at every chair and table corner): travel and common path, the same figures, every
    number, with far fewer rings' tangents worked."""
    counted = {"rings": 0}
    real = _Leg.tangents_to

    def counting(self, p, ks):
        ks = list(ks)
        counted["rings"] += len(ks)
        return real(self, p, ks)

    def figures():
        remote._H_SEEN.clear()
        remote._REACH.clear()
        counted["rings"] = 0
        got = routes(table_room())
        travel, common = remote.farthest(got), story_figure(got)
        return [(g.figure, g.greatest, g.at, g.part, g.floor_bound, g.samples) for g in (travel, common)], counted["rings"]

    monkeypatch.setattr(_Leg, "tangents_to", counting)
    new, new_rings = figures()
    with monkeypatch.context() as m:                         # the old code: every ring, every point
        m.setattr(_Leg, "least_to", lambda self, p, goals: min(self.dist(p, t) + x for t, x in goals))
        m.setattr(_Prepared, "_near_firsts", lambda self, p, t, D, straight: self.firsts(p))
        old, old_rings = figures()
    assert new == old
    assert new_rings * 3 < old_rings * 2, (new_rings, old_rings)     # 2,249 against 4,248


@pytest.mark.parametrize("slack", [None, 0.0])
def test_a_ring_is_left_out_only_when_surely_longer(slack, monkeypatch):
    """`low_ways` is under every way's length by the ring: on each zone's points, every way a ring gives (worked
    whole) is longer than its figure; with no slack at all too (review round 2: a point a hair off a ring's circle
    is on it, its way nil long, so the reach is taken EPS short; without that this fails)."""
    if slack is not None:
        monkeypatch.setattr(paths, "PRUNE_SLACK", slack)
    tried = 0
    for layout in (l_corridor, room_on_corridor, corridor_two_exits):    # (a room on its own has no zone: round 2)
        for _, _, engine, centres, points in _zones(layout):
            on = engine._base[1]
            for p in points[::2] + [q for q in _on_rings(engine) if engine.covers(q) and not engine.inside(q)]:
                for t in centres:
                    D = engine._base[2][t]
                    low = engine.low_ways(p, engine.ring_floors(t))
                    for k, ways in engine.ways_by_ring(p, on, [k for k in range(len(on)) if on[k]]).items():
                        for length, n, *_ in ways:
                            assert length + D[n] > low[k], (p, t, k)
                            tried += 1
    assert tried > 10000


def test_a_point_with_no_straight_line_out_works_the_nearest_rings_first(monkeypatch):
    """Out of sight of every door the rings are worked nearest first, FIRST_RINGS at a time, then every ring that may
    still beat the best: the least is the old one at every such point, one ring at a time too (review round 3: with
    only the first batch worked, this held at the one point it tried)."""
    monkeypatch.setattr(paths, "FIRST_RINGS", 1)
    tried = 0
    for layout in (l_corridor, room_on_corridor, corridor_two_exits):
        for _, _, engine, centres, points in _zones(layout):
            for p in points:
                if all(not engine.clear_to(p, t) for t in centres):
                    goals = [(t, 0.0) for t in centres]
                    assert engine.least_to(p, goals) == min(engine.dist(p, t) for t in centres), p
                    tried += 1
    assert tried > 20, tried


def test_the_tied_curves_read_their_own_graphs_floors(monkeypatch):
    """A zone's prepared graph keeps its own distances; the engine prepared again for other targets afterwards changes
    nothing it gives (review round 1: it read the engine's current graph)."""
    tried = 0
    for layout in (l_corridor, room_on_corridor, corridor_two_exits):
        for _, _, engine, centres, points in _zones(layout):
            if len(centres) < 2:
                continue
            prepared = _Prepared(engine, centres)
            engine.prepare(centres[1:])                          # the engine's graph now for other targets
            for p in points[::5]:
                t = centres[0]
                new = prepared._tight(p, t)
                with monkeypatch.context() as m:
                    m.setattr(_Prepared, "_near_firsts", lambda self, p, t, D, straight: self.firsts(p))
                    old = prepared._tight(p, t)
                assert (new is None) == (old is None)
                if new is not None:
                    assert (new.length, new.pieces, new.one) == (old.length, old.pieces, old.one), p
                tried += 1
    assert tried > 10


def test_a_point_a_hair_off_a_rings_circle_has_a_way_of_no_length(monkeypatch):
    """A point within EPS outside a ring's circle is on it: its way round the ring starts with no tangent at all, so
    the ring's lower figure must allow nothing for the reach there, whatever PRUNE_SLACK is (review round 2: without
    the reach taken EPS short this holds only while PRUNE_SLACK is EPS exactly)."""
    monkeypatch.setattr(paths, "PRUNE_SLACK", 0.0)
    for _, _, engine, centres, _ in _zones(l_corridor):
        if not len(engine.rings):
            continue
        c = engine.rings[0]
        p = (float(c[0]) + engine.r + paths.EPS / 2, float(c[1]))
        low = engine.low_ways(p, np.zeros(len(engine.rings)))
        assert low[0] <= 0.0, low[0]
        return
    raise AssertionError("no zone with a ring")
