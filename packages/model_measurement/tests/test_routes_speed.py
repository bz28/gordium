"""The route measuring's speed-ups change how it computes, never what it returns (perf/route-measuring, 2026-11-23).
Each fast way is set here against the way it replaced (the old code, copied below as it was), exactly: the same
floats to the last bit and the same yes/no, on many cases, near the edges of each test too. Then the four-unit
apartment's route measures, timed, so the slowness can't come back unnoticed."""

import math
import random
import sys
import time
from pathlib import Path

import numpy as np
import pytest
import shapely
from shapely.geometry import LineString, Point, Polygon
from shapely.ops import unary_union

from model_measurement.routes import common_path, remote
from model_measurement.routes.paths import EPS, _piece_length, _reverse, _seg_dist
from model_measurement.routes.common_path import TOL, _box, _touching

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import (column_room, description, door, l_corridor, rect, room, routes,  # noqa: E402
                            table_room)


# --- the old code, as it was -----------------------------------------------------------------------------------------

def old_own_h(tri) -> float:
    a, b, c = (np.array(p, dtype=float) for p in tri)
    corners = (a, b, c)
    candidates = list(corners)
    d = 2 * (a[0] * (b[1] - c[1]) + b[0] * (c[1] - a[1]) + c[0] * (a[1] - b[1]))
    poly = Polygon(tri)
    if abs(d) > 0:
        ux = ((a @ a) * (b[1] - c[1]) + (b @ b) * (c[1] - a[1]) + (c @ c) * (a[1] - b[1])) / d
        uy = ((a @ a) * (c[0] - b[0]) + (b @ b) * (a[0] - c[0]) + (c @ c) * (b[0] - a[0])) / d
        if poly.buffer(1e-9).covers(Point(ux, uy)):
            candidates.append(np.array([ux, uy]))
    for p, q in ((a, b), (b, c), (c, a)):
        mid, n = (p + q) / 2, np.array([-(q - p)[1], (q - p)[0]])
        for s, e in ((a, b), (b, c), (c, a)):
            m = np.array([e - s, -n]).T
            if abs(np.linalg.det(m)) < 1e-12:
                continue
            u, _ = np.linalg.solve(m, mid - s)
            if -1e-12 <= u <= 1 + 1e-12:
                candidates.append(s + u * (e - s))
    return max(min(np.hypot(*(x - k)) for k in corners) for x in candidates)


def main_own_h(tri) -> float:
    """remote._own_h as it was before the arrays (main, 2026-12-21), to set the new one against."""
    a, b, c = (np.array(p, dtype=float) for p in tri)
    corners = (a, b, c)
    candidates = list(corners)
    d = 2 * (a[0] * (b[1] - c[1]) + b[0] * (c[1] - a[1]) + c[0] * (a[1] - b[1]))
    if abs(d) > 0:
        ux = ((a @ a) * (b[1] - c[1]) + (b @ b) * (c[1] - a[1]) + (c @ c) * (a[1] - b[1])) / d
        uy = ((a @ a) * (c[0] - b[0]) + (b @ b) * (a[0] - c[0]) + (c @ c) * (b[0] - a[0])) / d
        inside = remote._inside_by_far(tri, float(ux), float(uy))
        if inside is None:
            inside = Polygon(tri).buffer(1e-9).covers(Point(ux, uy))
        if inside:
            candidates.append(np.array([ux, uy]))
    sides = ((a, b), (b, c), (c, a))
    m = np.empty((9, 2, 2))
    rhs = np.empty((9, 2))
    for i, (p, q) in enumerate(sides):                 # each perpendicular bisector against each side
        mid, n = (p + q) / 2, np.array([-(q - p)[1], (q - p)[0]])
        for j, (s, e) in enumerate(sides):
            m[3 * i + j] = np.array([e - s, -n]).T
            rhs[3 * i + j] = mid - s
    solvable = np.flatnonzero(~(np.abs(np.linalg.det(m)) < 1e-12))
    if len(solvable):
        us = np.linalg.solve(m[solvable], rhs[solvable][:, :, None])[:, 0, 0]
        for k, u in zip(solvable, us):
            if -1e-12 <= u <= 1 + 1e-12:
                s, e = sides[k % 3]
                candidates.append(s + u * (e - s))
    return max(min(np.hypot(*(x - k)) for k in corners) for x in candidates)


def old_reached(tri, centres, r) -> bool:
    return bool((shapely.distance(Polygon(tri), shapely.points(centres)) < r - EPS).any())


def old_arc_clear(leg, k, c, a0, sweep) -> bool:
    from model_measurement.routes.paths import _circle_walls
    active = leg.rings
    r, slack = leg.r, EPS / leg.r
    if sweep <= slack:
        return True
    for j in range(len(active)):
        if j == k:
            continue
        d = math.dist(c, active[j])
        if d >= 2 * r - EPS:
            continue
        phi, beta = math.atan2(active[j][1] - c[1], active[j][0] - c[0]), math.acos(d / (2 * r))
        u = (phi - beta - a0) % (2 * math.pi)
        if u < sweep - slack or u + 2 * beta - 2 * math.pi > slack:
            return False
    cuts = sorted(x for x in _circle_walls(leg.walls, c, r, a0) if slack < x < sweep - slack)
    marks = [0.0, *cuts, sweep]
    for x0, x1 in zip(marks, marks[1:]):
        mid = a0 + (x0 + x1) / 2
        if not leg.cover.covers(Point(c[0] + r * math.cos(mid), c[1] + r * math.sin(mid))):
            return False
    return True


def old_clear(leg, a, b) -> bool:
    if math.dist(a, b) <= EPS:
        return True
    if not leg.cover.covers(LineString([a, b])):
        return False
    return not len(leg.rings) or _seg_dist(leg.rings, a, b).min() >= leg.r - EPS


def old_tangents(leg, p, k, c):
    r = leg.r
    d = math.dist(p, c)
    if d < r - EPS:
        return []
    base = math.atan2(p[1] - c[1], p[0] - c[0])
    if d <= r + EPS:
        return [(base % (2 * math.pi), None, 0.0)]
    alpha, out = math.acos(r / d), []
    for ang in (base + alpha, base - alpha):
        q = (c[0] + r * math.cos(ang), c[1] + r * math.sin(ang))
        if old_clear(leg, p, q):
            out.append((ang % (2 * math.pi), q, math.dist(p, q)))
    return out


def old_graph(self, points):
    """`_Leg._graph` as it was."""
    r, rings = self.r, self.rings
    xy, adj = [], []

    def node(pt):
        xy.append((float(pt[0]), float(pt[1])))
        adj.append([])
        return len(xy) - 1

    def link(a, b, piece):
        w = _piece_length(piece)
        adj[a].append((b, w, piece))
        adj[b].append((a, w, _reverse(piece)))

    ids = [node(q) for q in points]
    on = [[] for _ in range(len(rings))]
    for i, a in enumerate(ids):
        for b in ids[i + 1:]:
            if old_clear(self, xy[a], xy[b]):
                link(a, b, ("line", xy[a], xy[b]))
    for k, c in enumerate(rings):
        c = (float(c[0]), float(c[1]))
        for a in ids:
            for ang, q, _ in old_tangents(self, xy[a], k, c):
                if q is None:
                    on[k].append((ang, a))
                else:
                    n = node(q)
                    on[k].append((ang, n))
                    link(a, n, ("line", xy[a], q))
    for i in range(len(rings)):
        ci = (float(rings[i][0]), float(rings[i][1]))
        for j in range(i + 1, len(rings)):
            cj = (float(rings[j][0]), float(rings[j][1]))
            d = math.dist(ci, cj)
            if d <= EPS:
                continue
            phi = math.atan2(cj[1] - ci[1], cj[0] - ci[0])
            pairs = [(phi + math.pi / 2, phi + math.pi / 2), (phi - math.pi / 2, phi - math.pi / 2)]
            if d > 2 * r + EPS:
                beta = math.acos(2 * r / d)
                pairs += [(phi + beta, phi + beta + math.pi), (phi - beta, phi - beta + math.pi)]
            for ai, aj in pairs:
                qi = (ci[0] + r * math.cos(ai), ci[1] + r * math.sin(ai))
                qj = (cj[0] + r * math.cos(aj), cj[1] + r * math.sin(aj))
                if old_clear(self, qi, qj):
                    ni, nj = node(qi), node(qj)
                    on[i].append((ai % (2 * math.pi), ni))
                    on[j].append((aj % (2 * math.pi), nj))
                    link(ni, nj, ("line", qi, qj))
    for k in range(len(rings)):
        c = (float(rings[k][0]), float(rings[k][1]))
        on[k].sort()
        ring = on[k]
        if len(ring) < 2:
            continue
        for m, (a0, n0) in enumerate(ring):
            a1, n1 = ring[(m + 1) % len(ring)]
            sweep = (a1 - a0) % (2 * math.pi)
            if old_arc_clear(self, k, c, a0, sweep):
                link(n0, n1, ("arc", c, r, a0, sweep))
    return xy, adj, on, ids


def old_clear_arcs(floor, rings, r, walls):
    """`remote._clear_arcs` as it was: every other ring read for every arc."""
    from model_measurement.routes.paths import _circle_walls
    cover = floor.buffer(EPS)
    shapely.prepare(cover)
    out = []
    for k, c in enumerate(rings):
        cuts = [x for x in _circle_walls(walls, c, r, 0.0)]
        for j, o in enumerate(rings):
            d = math.dist(c, o)
            if j != k and 0 < d < 2 * r:
                phi, beta = math.atan2(o[1] - c[1], o[0] - c[0]), math.acos(d / (2 * r))
                cuts += [(phi - beta) % (2 * math.pi), (phi + beta) % (2 * math.pi)]
        cuts = sorted(set(round(x, 12) for x in cuts)) or [0.0]
        for i, a0 in enumerate(cuts):
            sweep = (cuts[(i + 1) % len(cuts)] - a0) % (2 * math.pi) or 2 * math.pi
            mid = a0 + sweep / 2
            q = (c[0] + r * math.cos(mid), c[1] + r * math.sin(mid))
            if all(math.dist(q, o) >= r - EPS for j, o in enumerate(rings) if j != k) and cover.covers(Point(q)):
                out.append((k, a0, sweep))
    return out


def old_farthest_shared(a, b) -> tuple:
    best = (0.0, None, None, None)
    boxes = [_box(q) for q, _ in b.pieces]
    for p, op in a.pieces:
        bp = _box(p)
        for (q, oq), bq in zip(b.pieces, boxes):
            if bp[0] > bq[2] + TOL or bq[0] > bp[2] + TOL or bp[1] > bq[3] + TOL or bq[1] > bp[3] + TOL:
                continue
            for x in common_path._meetings(p, q):
                u, v = common_path._along(p, x), common_path._along(q, x)
                if u is not None and v is not None and max(op + u, oq + v) > best[0]:
                    best = (max(op + u, oq + v), x, (p, op), (q, oq))
    return best


def old_touching(a, b) -> list:
    out = []
    boxes = [_box(q) for q, _ in b]
    for i, (p, _) in enumerate(a):
        bp = _box(p)
        for j, bq in enumerate(boxes):
            if bp[0] > bq[2] + TOL or bq[0] > bp[2] + TOL or bp[1] > bq[3] + TOL or bq[1] > bp[3] + TOL:
                continue
            out.append((i, j))
    return out


# --- cases -----------------------------------------------------------------------------------------------------------

def triangles(n_random=3000, n_cut=6, seed=7) -> list:
    """Random triangles of every size (slivers, near-degenerate ones among them), and squares cut as farthest()
    cuts them (longest side halved: right triangles, the circumcentre on the hypotenuse, the buffer test's edge)."""
    rng = random.Random(seed)
    out = []
    for _ in range(n_random):
        o = (rng.uniform(-2000, 2000), rng.uniform(-2000, 2000))
        s = rng.choice([1e-3, 1, 3, 24, 300])
        out.append(tuple((o[0] + rng.uniform(0, s), o[1] + rng.uniform(0, s)) for _ in range(3)))
    for _ in range(n_cut):
        x, y, w = rng.uniform(0, 900), rng.uniform(0, 900), rng.choice([24.0, 23.5, 17.25])
        stack = [((x, y), (x + w, y), (x, y + w)), ((x + w, y + w), (x, y + w), (x + w, y))]
        while stack:
            t = stack.pop()
            out.append(t)
            if remote._longest(t) > 3.0:
                stack += remote._split(t)
    out += [((0, 0), (1, 0), (2, 0)), ((0, 0), (0, 0), (1, 1)), ((0, 0), (4, 0), (2, 1)),
            ((0, 0), (3, 0), (1.5, 1.5 * math.sqrt(3))), ((0, 0), (1, 0), (0.5, 1e-13))]
    return out


def legs():
    """Each zone's leg (its graph built) of the test layouts, rings and walls and all."""
    out = []
    for layout in (l_corridor, column_room, table_room):
        got = routes(layout())
        for zone in got.story.zones:
            engine = got._engine(zone)
            engine.prepare([got.story.doors[d].centre for d in zone.doors])
            out.append(engine)
    return out


# --- the speed-ups against the old code ------------------------------------------------------------------------------

def test_own_h_is_the_old_code_to_the_last_bit():
    """The nine determinants and solves in one numpy call, and the circumcentre's buffer test skipped far from the
    edges: the same h, exactly (and the remembered one is the same again)."""
    for t in triangles():
        want = old_own_h(t)
        got = remote._own_h(tuple((float(x), float(y)) for x, y in t))
        assert got == want and type(got) is type(want), t
        assert remote.own_h(t) == want and remote.own_h(t) == want, t


def test_own_h_as_arrays_is_the_old_code_to_the_last_bit_on_many_triangles():
    """The nine matrices and the corner distances built as arrays, the circumcentre in plain floats: the same h to the
    last bit and of the same type, on triangles of every kind (far from the origin, thin, right, tiny, large)."""
    rng = random.Random(7)
    for _ in range(4000):
        far = rng.random() < 0.3
        ox, oy = (rng.uniform(-1e6, 1e6), rng.uniform(-1e6, 1e6)) if far else (rng.uniform(0, 3000), rng.uniform(0, 3000))
        size = rng.choice((1e-3, 0.5, 3.0, 24.0, 300.0))
        t = tuple((ox + rng.uniform(-size, size), oy + rng.uniform(-size, size)) for _ in range(3))
        if rng.random() < 0.2:                       # thin: a corner a hair off the middle of the side opposite
            t = (t[0], t[1], ((t[0][0] + t[1][0]) / 2 + rng.uniform(-1e-3, 1e-3), (t[0][1] + t[1][1]) / 2))
        if rng.random() < 0.1:                       # right-angled, axis-aligned (the floors' own triangles)
            t = ((ox, oy), (ox + size, oy), (ox, oy + size))
        want, got = old_own_h(t), remote._own_h(t)
        assert got == want and type(got) is type(want), t


def test_own_h_as_arrays_is_the_old_code_on_triangles_that_overflow_or_hold_no_number():
    """A corner at infinity, a NaN, coordinates whose squares overflow: the same h as the old code, NaN where it gave
    NaN (review round 1: numpy's min and max pass a NaN through where Python's may not)."""
    inf, nan = float("inf"), float("nan")
    tris = [((1e308, 0.0), (-1e308, 0.0), (0.0, 1e-308)), ((inf, 0.0), (0.0, 1.0), (1.0, 1.0)),
            ((nan, 0.0), (0.0, 1.0), (1.0, 1.0)), ((0.0, 0.0), (1.0, nan), (2.0, 0.0)),
            ((1e200, 1e200), (-1e200, 3e200), (2e200, -1e200)), ((-inf, inf), (0.0, 0.0), (1.0, 0.0))]
    rng = random.Random(11)
    for _ in range(300):
        t = [(rng.uniform(-10, 10), rng.uniform(-10, 10)) for _ in range(3)]
        i, j = rng.randrange(3), rng.randrange(2)
        t[i] = tuple(rng.choice((inf, -inf, nan)) if k == j else v for k, v in enumerate(t[i]))
        tris.append(tuple(t))
    with np.errstate(all="ignore"):
        for t in tris:
            try:
                want = main_own_h(t)
            except Exception as e:                       # shapely refuses some (a ring that can't close): so as ever
                with pytest.raises(type(e)):
                    remote._own_h(t)
                continue
            got = remote._own_h(t)
            assert (got == want or (math.isnan(got) and math.isnan(want))) and type(got) is type(want), t


def test_the_buffer_test_is_skipped_only_far_from_the_edges():
    tri = ((0.0, 0.0), (10.0, 0.0), (0.0, 10.0))
    assert remote._inside_by_far(tri, 1.0, 1.0) is True
    assert remote._inside_by_far(tri, -1.0, 1.0) is False
    assert remote._inside_by_far(tri, 5.0, 5.0) is None            # on the hypotenuse: shapely says
    assert remote._inside_by_far(tri, 5.0, 5.0 + 1e-7) is None
    assert remote._inside_by_far(((0, 0), (1, 0), (2, 0)), 0.5, 0.0) is None          # no area: shapely says
    for t in triangles(n_random=500, n_cut=2):
        g = ((t[0][0] + t[1][0] + t[2][0]) / 3, (t[0][1] + t[1][1] + t[2][1]) / 3)
        for x, y in (g, t[0], (g[0] + 1e-3, g[1] - 2.0), (t[1][0] + 1e-5, t[1][1])):
            said = remote._inside_by_far(t, x, y)
            if said is not None:
                assert said == Polygon(t).buffer(1e-9).covers(Point(x, y)), (t, x, y)


def test_the_ring_reach_test_is_the_old_one():
    """A ring centre is measured by shapely only when it may reach the triangle: the same answer, centres at
    exactly r - EPS and just either side of it among them."""
    rng = random.Random(3)
    r = 12.0
    for t in triangles(n_random=1500, n_cut=2):
        g = ((t[0][0] + t[1][0] + t[2][0]) / 3, (t[0][1] + t[1][1] + t[2][1]) / 3)
        centres = [(g[0] + rng.uniform(-60, 60), g[1] + rng.uniform(-60, 60)) for _ in range(6)]
        a, b = t[0], t[1]                                  # on a side's normal, at r - EPS and either side of it
        n = math.hypot(b[0] - a[0], b[1] - a[1]) or 1.0
        mid, nn = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2), (-(b[1] - a[1]) / n, (b[0] - a[0]) / n)
        for off in (r - EPS, r - EPS - 1e-9, r - EPS + 1e-9, -(r - EPS)):
            centres.append((mid[0] + nn[0] * off, mid[1] + nn[1] * off))
        centres = np.array(centres)
        assert remote._reached(t, centres, shapely.points(centres), r) == old_reached(t, centres, r), t


def test_arc_clear_is_the_old_one_on_every_ring():
    """The other rings' angles and the wall crossings worked once per ring: the same yes or no for arcs from
    every angle, of every sweep, on every ring of the layouts."""
    rng = random.Random(5)
    seen = 0
    for leg in legs():
        for k in range(len(leg.rings)):
            c = (float(leg.rings[k][0]), float(leg.rings[k][1]))
            for _ in range(400):
                a0, sweep = rng.uniform(0, 2 * math.pi), rng.choice([1e-9, 0.01, 0.3, 1.5, 3.0, 2 * math.pi])
                assert leg._arc_clear(k, c, a0, sweep) == old_arc_clear(leg, k, c, a0, sweep), (k, a0, sweep)
                seen += 1
            for _, on in ((None, leg._base[1][k]),):          # the graph's own arcs, between its ring nodes
                for m, (a0, _) in enumerate(on):
                    a1 = on[(m + 1) % len(on)][0]
                    sweep = (a1 - a0) % (2 * math.pi)
                    assert leg._arc_clear(k, c, a0, sweep) == old_arc_clear(leg, k, c, a0, sweep)
    assert seen > 1000                                   # every layout ring, many arcs each


def test_the_tangents_and_clear_lines_are_the_old_ones():
    rng = random.Random(9)
    for leg in legs():
        x0, y0, x1, y1 = leg.floor.bounds
        for _ in range(60):
            p = (rng.uniform(x0, x1), rng.uniform(y0, y1))
            ks = list(range(len(leg.rings)))
            assert leg.tangents_to(p, ks) == {k: leg._tangents(p, k, (float(leg.rings[k][0]),
                                                                       float(leg.rings[k][1]))) for k in ks}
            ends = [(rng.uniform(x0, x1), rng.uniform(y0, y1)) for _ in range(8)] + [p, (p[0] + 1e-7, p[1])]
            assert leg.clear_from(p, ends) == [bool(old_clear(leg, p, b)) for b in ends]
            assert [bool(x) for x in leg.clear_from(p, ends)] == [bool(leg.clear(p, b)) for b in ends]


def test_the_box_pairs_are_the_old_loops_in_the_old_order():
    rng = random.Random(11)
    for _ in range(40):
        def piece():
            if rng.random() < 0.5:
                a = (rng.uniform(0, 100), rng.uniform(0, 100))
                return ("line", a, (a[0] + rng.uniform(-20, 20), a[1] + rng.uniform(-20, 20)))
            return ("arc", (rng.uniform(0, 100), rng.uniform(0, 100)), 12.0, 0.0, 1.0)
        a = [(piece(), 0.0) for _ in range(rng.randint(0, 30))]
        b = [(piece(), 0.0) for _ in range(rng.randint(0, 30))]
        b += [(("line", (a[0][0][1][0] + 2 * 12.0 + TOL, 0.0), (500.0, 0.0)), 0.0)] if a and a[0][0][0] == "arc" else []
        assert list(_touching(a, b)) == old_touching(a, b)
    old = common_path.CELLS
    try:                                                   # cut into blocks of a's pieces: the same pairs
        common_path.CELLS = 7
        assert list(_touching(a, b)) == old_touching(a, b)
    finally:
        common_path.CELLS = old


def test_rooms_at_is_each_rooms_own_covers_test():
    got = routes(column_room())
    got.rooms_at((0.0, 0.0))
    for x in np.linspace(-20, 400, 37):
        for y in np.linspace(-20, 300, 23):
            p = (float(x), float(y))
            assert got.rooms_at(p) == [r for r, g in got._grown if g.covers(Point(p))]


def test_the_reach_tests_own_distance_is_within_far_of_shapelys():
    """`_tri_dist` decides the reach test only more than FAR (1e-6 in) from its line: it is within 1e-9 in of
    shapely's distance, on every kind of triangle, centres inside, on and outside it."""
    rng = random.Random(13)
    for t in triangles(n_random=800, n_cut=1):
        g = ((t[0][0] + t[1][0] + t[2][0]) / 3, (t[0][1] + t[1][1] + t[2][1]) / 3)
        for x, y in [g, t[0], ((t[0][0] + t[1][0]) / 2, (t[0][1] + t[1][1]) / 2)] +                 [(g[0] + rng.uniform(-40, 40), g[1] + rng.uniform(-40, 40)) for _ in range(4)]:
            assert abs(remote._tri_dist(t, x, y) - Polygon(t).distance(Point(x, y))) < 1e-9, (t, x, y)


def old_ways_from(leg, p) -> list:
    """`_ways_from` as it was: each ring's tangents, then round it each way to the first node met."""
    import bisect
    _, on, _, bend_ids, _, _, _ = leg._base
    ways = [(math.dist(p, b), n) for b, n in zip(leg.bends, bend_ids) if old_clear(leg, p, b)]
    for k in range(len(leg.rings)):
        ring = on[k]
        if not ring:
            continue
        c = (float(leg.rings[k][0]), float(leg.rings[k][1]))
        angles = [a for a, _ in ring]
        for ang, _, length in leg._tangents(p, k, c):
            i = bisect.bisect_left(angles, ang)
            after, before = ring[i % len(ring)], ring[(i - 1) % len(ring)]
            for (a1, n1), a0, sweep in ((after, ang, (after[0] - ang) % (2 * math.pi)),
                                        (before, before[0], (ang - before[0]) % (2 * math.pi))):
                if old_arc_clear(leg, k, c, a0, sweep):
                    ways.append((length + leg.r * sweep, n1))
    return ways


def test_the_remembered_ways_and_lines_are_the_old_ones():
    """Each point's ways onto a zone's graph (`ring_ways`, read by travel and the common path) and its lines to
    the door centres (`clear_to`), worked once and remembered: the same as the old code works them, asked once or
    twice."""
    rng = random.Random(17)
    for leg in legs():
        x0, y0, x1, y1 = leg.floor.bounds
        targets = leg._base[0]
        for _ in range(40):
            p = (rng.uniform(x0, x1), rng.uniform(y0, y1))
            want = old_ways_from(leg, p)
            assert leg._ways_from(p) == want
            leg._ways = None
            assert leg._ways_from(p) == want                     # from the remembered ring ways
            for t in targets:
                assert bool(leg.clear_to(p, t)) == bool(old_clear(leg, p, t)) == bool(leg.clear_to(p, t))


def test_the_story_figure_reads_the_same_common_path_length():
    """The story's figure asks each sample's common path without drawing its two routes: the same length."""
    rng, pairs = random.Random(19), 0
    from model_measurement.routes.stops import Stop
    two_exits = description([room("c", rect(0, 0, 40, 6))],                 # test 19's corridor, an exit each end
                            [door("a", (-0.25, 3), (0, 1), ("c", "outside"), exit_id="A"),
                             door("b", (40.25, 3), (0, 1), ("c", "outside"), exit_id="B")])
    for desc in (two_exits, l_corridor(), column_room(north_exit=True), table_room()):
        got = routes(desc)
        x0, y0, x1, y1 = unary_union([r.outline for r in got.story.rooms.values() if r is not None]).bounds
        for _ in range(25):
            p = (rng.uniform(x0, x1), rng.uniform(y0, y1))
            try:
                want = common_path.at_point(got, p)
            except Stop as s:
                with pytest.raises(Stop) as again:
                    common_path._at_point(got, p, drawn=False)
                assert again.value.reason == s.reason
                continue
            fast = common_path._at_point(got, p, drawn=False)
            assert (fast.length, fast.exits, fast.at) == (want.length, want.exits, want.at)
            pairs += len(want.exits) == 2
    assert pairs > 10                                    # points with two exits' routes among them


def test_a_zones_graph_is_the_old_one_node_for_node():
    """The graph's lines tested many at a time: the same nodes, in the same order, the same links and pieces."""
    rng = random.Random(23)
    for leg in legs():
        x0, y0, x1, y1 = leg.floor.bounds
        for _ in range(4):
            points = leg._base[0] + [(rng.uniform(x0, x1), rng.uniform(y0, y1)) for _ in range(3)]
            assert leg._graph(points) == old_graph(leg, points)


def test_the_walk_out_is_the_old_one():
    """`_Walk` (no clearance) with its lines to every node tested in one shapely call: the same walk."""
    rng = random.Random(29)
    for leg in legs():
        walk = remote._Walk(leg.floor, leg._base[0])
        x0, y0, x1, y1 = leg.floor.bounds
        for _ in range(30):
            p = (rng.uniform(x0, x1), rng.uniform(y0, y1))
            want = min((math.dist(p, n) + d for n, d in zip(walk.nodes, walk.dist)
                        if math.isfinite(d) and old_clear(walk.leg, p, n)), default=math.inf)
            assert walk(p) == want


def test_the_farthest_shared_point_is_the_old_ones():
    """Two passes (the greatest first, by each pair's bound; then the first meeting reaching it, in the old order):
    the same distance, point and pieces as the old single loop, on real unions of tied routes and on made-up ones
    full of equal distances (the first of them kept, as ever)."""
    from model_measurement.routes.paths import Tied
    from model_measurement.routes.stops import Stop
    two_exits = description([room("c", rect(0, 0, 40, 6))],
                            [door("a", (-0.25, 3), (0, 1), ("c", "outside"), exit_id="A"),
                             door("b", (40.25, 3), (0, 1), ("c", "outside"), exit_id="B")])
    rng, seen = random.Random(31), 0
    for desc in (two_exits, column_room(north_exit=True)):
        got = routes(desc)
        x0, y0, x1, y1 = unary_union([r.outline for r in got.story.rooms.values() if r is not None]).bounds
        for _ in range(30):
            p = (rng.uniform(x0, x1), rng.uniform(y0, y1))
            try:
                unions = [common_path.tied(got, p, e) for e in sorted(got.exits)]
            except Stop:
                continue
            for a in unions:
                for b in unions:
                    assert common_path.farthest_shared(a, b) == old_farthest_shared(a, b)
                    seen += 1
    assert seen > 20
    for _ in range(60):                                   # made-up unions: lines on a grid, many equal distances
        def union():
            pieces = []
            for _ in range(rng.randint(0, 12)):
                a = (float(rng.randint(0, 6)), float(rng.randint(0, 6)))
                b = (a[0] + rng.choice([-2.0, 0.0, 2.0]), a[1] + rng.choice([-2.0, 2.0]))
                pieces.append((("line", a, b), float(rng.randint(0, 4))))
                if rng.random() < 0.2:
                    pieces.append((("arc", a, 2.0, 0.0, rng.choice([1.0, -1.0])), float(rng.randint(0, 4))))
            return Tied(0.0, pieces, None)
        a, b = union(), union()
        assert common_path.farthest_shared(a, b) == old_farthest_shared(a, b)


def test_equal_bounds_pop_in_the_order_pushed_never_by_address():
    """farthest()'s heap breaks a tie between equal bounds by the order the triangles were pushed (0, 1, 2 ... in
    each room), never by their id(): that was their place in memory, so the same model could give a sample count
    one apart from one run to the next (seen on the Odyssey's rooms, 1323 or 1324 samples, every figure the same)."""
    import heapq
    pushed = []

    class Spy:
        heappop, heapify = staticmethod(heapq.heappop), staticmethod(heapq.heapify)

        @staticmethod
        def heappush(heap, entry):
            pushed.append(entry[1])
            heapq.heappush(heap, entry)

    old, remote.heapq = remote.heapq, Spy
    try:
        want = farthest_of(column_room)
    finally:
        remote.heapq = old
    assert pushed and all(type(k) is int for k in pushed)
    assert all(b == a + 1 or b == 0 for a, b in zip(pushed, pushed[1:])) and pushed[0] == 0
    assert farthest_of(column_room) == want


def farthest_of(layout):
    got = remote.farthest(routes(layout()))
    return got.samples, got.figure, got.greatest, got.at


# --- many rings: a dining room's chairs (Europa, 2026-12-02) ---------------------------------------------------------

def chairs(n_x=4, n_y=3, gap=1.6, size=0.75, sides=8):
    """A room 0 to 12 by 0 to 10 ft, a grid of round chairs (each a polygon of `sides` corners, `size` ft across from
    its middle), close enough that their 12-in rings overlap many deep: Europa's dining room in small (781 pieces,
    1,416 rings), where most of a ring's circle and most lines between two rings lie inside other rings."""
    seats = []
    for i in range(n_x):
        for j in range(n_y):
            cx, cy = 3 + i * gap + (0.4 if j % 2 else 0.0), 2.5 + j * gap
            seats.append([(cx + size * math.cos(2 * math.pi * (k + 0.5) / sides),
                           cy + size * math.sin(2 * math.pi * (k + 0.5) / sides)) for k in range(sides)])
    return description([room("r", rect(0, 0, 12, 10), obstructions=seats)],
                       [door("x", (6, 10.25), (1, 0), ("r", "outside"), exit_id="A")])


def chair_legs():
    out = []
    for layout in (chairs, lambda: chairs(3, 2, gap=2.2, size=0.5, sides=6), lambda: chairs(4, 3, gap=1.2, sides=12)):
        got = routes(layout())
        for zone in got.story.zones:
            engine = got._engine(zone)
            engine.prepare([got.story.doors[d].centre for d in zone.doors])
            out.append(engine)
    return out


def test_the_lines_between_rings_are_the_old_ones_among_many_rings():
    """The lines common to two rings, each pair's end tested first against the ring covering that stretch of its
    circle and worked once per leg: the same graph, node for node, as the old loop over every pair (and the same
    again from the lines kept), where rings overlap as thickly as a dining room's chairs make them."""
    rng = random.Random(41)
    seen = 0
    for leg in chair_legs():
        assert len(leg.rings) >= 30
        x0, y0, x1, y1 = leg.floor.bounds
        for _ in range(3):
            points = leg._base[0] + [(rng.uniform(x0, x1), rng.uniform(y0, y1)) for _ in range(3)]
            assert leg._graph(points) == old_graph(leg, points)
            seen += 1
        assert leg._common is not None and len(leg._common) > 0      # worked once, and kept
    assert seen >= 9


def test_a_line_is_left_out_only_where_a_ring_surely_blocks_it():
    """A third ring set at r - EPS from a common line's end, a hair either side of it and SURE inside it: the lines
    kept are exactly those the old test holds, so the margin never drops a clear line (a line the old test keeps
    while the end touches a ring at r - EPS exactly, as a tangent line does)."""
    from model_measurement.routes import paths
    r = 12.0
    floor = Polygon([(-200, -200), (400, -200), (400, 200), (-200, 200)])
    checked = 0
    for d in (30.0, 24.0 + 2e-6, 23.0, 60.0):
        ci, cj = (0.0, 0.0), (d, 0.0)
        phi = 0.0
        ends = [phi + math.pi / 2, phi - math.pi / 2]
        for a in ends:
            q = (ci[0] + r * math.cos(a), ci[1] + r * math.sin(a))
            out = (math.cos(a), math.sin(a))           # away from ring i, along its radius through the end
            for off in (r - EPS, r - EPS + 1e-9, r - EPS - 1e-9, r - EPS - 2 * paths.SURE, r - EPS - 0.5, r + 1.0):
                cm = (q[0] + out[0] * off * math.cos(0.3) - out[1] * off * math.sin(0.3),
                      q[1] + out[1] * off * math.cos(0.3) + out[0] * off * math.sin(0.3))
                leg = paths._Leg(floor, [ci, cj, cm], [], r)
                want = []
                for i in range(3):
                    for j in range(i + 1, 3):
                        a_, b_ = leg.rings[i], leg.rings[j]
                        c1, c2 = (float(a_[0]), float(a_[1])), (float(b_[0]), float(b_[1]))
                        dd = math.dist(c1, c2)
                        if dd <= EPS:
                            continue
                        ph = math.atan2(c2[1] - c1[1], c2[0] - c1[0])
                        pairs = [(ph + math.pi / 2, ph + math.pi / 2), (ph - math.pi / 2, ph - math.pi / 2)]
                        if dd > 2 * r + EPS:
                            be = math.acos(2 * r / dd)
                            pairs += [(ph + be, ph + be + math.pi), (ph - be, ph - be + math.pi)]
                        for ai, aj in pairs:
                            qi = (c1[0] + r * math.cos(ai), c1[1] + r * math.sin(ai))
                            qj = (c2[0] + r * math.cos(aj), c2[1] + r * math.sin(aj))
                            if old_clear(leg, qi, qj):
                                want.append((i, j, ai, aj, qi, qj))
                assert leg._common_lines() == want, (d, a, off)
                checked += 1
    assert checked == 48


def test_rings_nearly_on_each_other_keep_their_short_lines():
    """Two rings a hair over EPS apart, both deep inside a third (so buried, and their lines' ends inside it): their
    outer lines are no longer than about EPS, which the old test holds without asking any ring; the same lines are
    kept (`clear` keeps a line of EPS or less, whatever rings stand round it)."""
    from model_measurement.routes import paths
    r = 12.0
    floor = Polygon([(-200, -200), (400, -200), (400, 300), (-200, 300)])
    short = 0
    for base in ((0.0, 0.0), (123.4567, 89.01)):
        x = EPS
        for _ in range(40):                       # a hair over EPS apart, where a line of theirs may round to EPS
            x = math.nextafter(x, 1.0)
            for ang in (0.0, 0.3, 1.1):
                c0, c1 = base, (base[0] + x * math.cos(ang), base[1] + x * math.sin(ang))
                rings = [c0, c1] + [(base[0] + dx, base[1] + dy) for dx, dy in ((3, 0), (-3, 0), (0, 3), (0, -3))]
                leg = paths._Leg(floor, rings, [], r)
                want = _old_common(leg)
                assert leg._common_lines() == want, (base, x, ang)
                short += any(i == 0 and j == 1 for i, j, *_ in want)
    for gap in (EPS * 1.5, 2 * EPS, 1e-4):
        rings = [(0.0, 0.0), (gap, 0.0), (3.0, 0.0), (-3.0, 0.0), (0.0, 3.0), (0.0, -3.0)]
        leg = paths._Leg(floor, rings, [], r)
        assert leg._common_lines() == _old_common(leg), gap
    assert short > 0                              # the old test kept some such short line among buried rings


def test_far_from_the_origin_the_sure_margins_hold():
    """Rings as far out as the reader allows (6e8 in: a float's last bit there is ~1e-7 in, over the first margin
    tried, 1e-9 in): a ring nearly on another, inside three more, is told buried or not as the old tests tell it, its
    tangents and its lines the old ones (the cold reviewer of #429's case), and a chairs' leg moved out there too."""
    from model_measurement.routes import paths
    rings = [(604216089.5673959, 558714932.0585597), (604216089.5673957, 558714932.0585585),
             (604216084.3987635, 558714935.1057289), (604216095.5669634, 558714931.9865195),
             (604216090.6801556, 558714937.9544706)]
    p = (604216110.7772226, 558714896.084357)
    x, y = rings[0]
    floor = Polygon([(x - 200, y - 200), (x + 200, y - 200), (x + 200, y + 200), (x - 200, y + 200)])
    leg = paths._Leg(floor, rings, [], 12.0)
    ks = list(range(len(rings)))
    assert leg.tangents_to(p, ks) == {k: old_tangents(leg, p, k, (float(leg.rings[k][0]), float(leg.rings[k][1])))
                                      for k in ks}
    assert leg.tangents_to(p, [0])[0]                       # main keeps a tangent line to ring 0 here
    assert leg._common_lines() == _old_common(leg)
    for shift in (1e7, 6e8):
        near = routes(chairs(3, 2, gap=2.2, size=0.5, sides=6))
        zone = near.story.zones[0]
        moved = Polygon([(a + shift, b + shift) for a, b in zone.floor.exterior.coords],
                        [[(a + shift, b + shift) for a, b in h.coords] for h in zone.floor.interiors])
        far = paths._Leg(moved, [(a + shift, b + shift) for a, b in zone.rings], [], 12.0)
        x0, y0, x1, y1 = moved.bounds
        points = [((x0 + x1) / 2, y1 - 1.0), (x0 + 13.0, y0 + 13.0)]
        assert far._graph(points) == old_graph(far, points), shift


def test_the_clear_arcs_are_the_old_ones_among_many_rings():
    """Each ring's circle clear of the others, read only against its neighbours and each arc's middle asked of its
    stretch's covering ring first: the same arcs, in the same order, as reading every ring."""
    from model_measurement.routes.paths import neighbours
    seen = 0
    for layout in (chairs, lambda: chairs(4, 3, gap=1.2, sides=12), table_room, column_room):
        got = routes(layout())
        for room_ in got.story.rooms.values():
            floor, rings, _, _, walls, arcs = remote._room_shapes(got, room_, got.r)
            assert arcs == old_clear_arcs(floor, rings, got.r, walls)
            assert all(sorted(n) == n for n in neighbours(rings, got.r))
            seen += len(arcs)
    assert seen > 50


def test_the_farthest_point_is_the_same_among_many_rings():
    """The travel figure of the chairs' room, its samples and where: the same as with every ring read (worked with
    the old clear arcs and the old lines put back)."""
    from model_measurement.routes import paths
    small = lambda: chairs(3, 2, gap=2.2, size=0.5, sides=6)
    fast = farthest_of(small)
    old_arcs, old_common = remote._clear_arcs, paths._Leg._common_lines
    try:
        remote._clear_arcs = old_clear_arcs
        paths._Leg._common_lines = _old_common
        slow = farthest_of(small)
    finally:
        remote._clear_arcs, paths._Leg._common_lines = old_arcs, old_common
    assert fast == slow


def old_groups(rings, r) -> list:
    top = list(range(len(rings)))

    def find(i):
        while top[i] != i:
            i = top[i]
        return i

    for i in range(len(rings)):
        for j in range(i + 1, len(rings)):
            if math.dist(rings[i], rings[j]) < 2 * r - EPS:
                top[find(i)] = find(j)
    out = {}
    for i in range(len(rings)):
        out.setdefault(find(i), []).append(i)
    return list(out.values())


def test_the_ring_clusters_are_the_old_ones():
    """Rings joined in clusters asking only each ring's neighbours: the same clusters, in the same order, as every
    pair asked; rings set at 2r - EPS apart and a hair either side of it among them."""
    rng = random.Random(53)
    r = 12.0
    for n in (0, 1, 2, 5, 40, 300):
        for spread in (30.0, 120.0, 600.0):
            rings = [(rng.uniform(0, spread), rng.uniform(0, spread)) for _ in range(n)]
            if n >= 2:
                x, y = rings[0]
                for k, off in enumerate((2 * r - EPS, 2 * r - EPS - 1e-9, 2 * r - EPS + 1e-9, 2 * r + 0.5)):
                    if k + 1 < n:
                        rings[k + 1] = (x + off, y)
            assert remote._groups(rings, r) == old_groups(rings, r), (n, spread)


def test_a_buried_ring_is_inside_others_all_round():
    """A ring is buried only where every point of its circle is inside another ring by more than EPS: one ring
    alone, two that overlap (each has a clear arc), and one in the middle of six round it (all of its circle
    covered) are told apart; and no buried ring of the chairs' rooms has a clear arc by the old test."""
    from model_measurement.routes import paths
    r = 12.0
    w, buried = paths.witnesses([(0.0, 0.0)], r, [[]])
    assert not buried[0]
    two = [(0.0, 0.0), (10.0, 0.0)]
    assert not paths.witnesses(two, r, paths.neighbours(two, r))[1].any()
    flower = [(0.0, 0.0)] + [(9 * math.cos(k * math.pi / 3), 9 * math.sin(k * math.pi / 3)) for k in range(6)]
    got = paths.witnesses(flower, r, paths.neighbours(flower, r))[1]
    assert got[0] and not got[1:].any()
    seen = 0
    for layout in (chairs, lambda: chairs(4, 3, gap=1.2, sides=12)):
        got = routes(layout())
        for room_ in got.story.rooms.values():
            floor, rings, _, _, walls, _ = remote._room_shapes(got, room_, got.r)
            _, buried = paths.ring_index(rings, got.r)[1:]
            arcs = old_clear_arcs(floor, rings, got.r, walls)
            assert not any(buried[k] for k, _, _ in arcs)
            seen += int(buried.sum())
    assert seen > 50


def test_points_kept_apart_are_the_old_ones():
    """The grid of 1-in cells finds a point within SAME as reading every point kept: the same points kept, in the same
    order, with points a hair either side of SAME apart, on and across the cells' edges, and one not finite."""
    from model_measurement.routes.floor import SAME, Kept
    rng = random.Random(61)
    for trial in range(40):
        pts = []
        for _ in range(300):
            x, y = rng.choice([0.0, 1.0, -1.0, 2.5]) + rng.uniform(-0.2, 0.2), rng.uniform(-3, 3)
            pts.append((x, y))
            if rng.random() < 0.3:
                a = rng.uniform(0, 2 * math.pi)
                d = rng.choice([SAME, SAME - 1e-12, SAME + 1e-12, SAME / 2, 0.0])
                pts.append((x + d * math.cos(a), y + d * math.sin(a)))
        if trial == 7:
            pts.append((math.nan, 0.0))
        old, new, kept = [], [], Kept()
        for c in pts:
            if all(math.dist(c, q) > SAME for q in old):
                old.append(c)
            if not kept.near(c, new):
                new.append(c)
                kept.add(c)
        assert new == old or (trial == 7 and str(new) == str(old))


def _old_common(self):
    """Every pair's common lines the old test holds, in the old order (no witnesses)."""
    r, rings, out = self.r, self.rings, []
    for i in range(len(rings)):
        ci = (float(rings[i][0]), float(rings[i][1]))
        for j in range(i + 1, len(rings)):
            cj = (float(rings[j][0]), float(rings[j][1]))
            d = math.dist(ci, cj)
            if d <= EPS:
                continue
            phi = math.atan2(cj[1] - ci[1], cj[0] - ci[0])
            pairs = [(phi + math.pi / 2, phi + math.pi / 2), (phi - math.pi / 2, phi - math.pi / 2)]
            if d > 2 * r + EPS:
                beta = math.acos(2 * r / d)
                pairs += [(phi + beta, phi + beta + math.pi), (phi - beta, phi - beta + math.pi)]
            for ai, aj in pairs:
                qi = (ci[0] + r * math.cos(ai), ci[1] + r * math.sin(ai))
                qj = (cj[0] + r * math.cos(aj), cj[1] + r * math.sin(aj))
                if old_clear(self, qi, qj):
                    out.append((i, j, ai, aj, qi, qj))
    return out


# --- the apartment, timed --------------------------------------------------------------------------------------------

def test_the_four_unit_apartments_route_measures_do_a_tenth_of_the_work(monkeypatch):
    """The four-unit apartment (test_data/test_sites/new_york/ithaca_city/four_unit_apartment), its route measures
    counted, not timed (a count is the same on every machine and under any load): the 2x2 solves (own_h's, one
    call per triangle worked once; main called 383,192, nine per own_h asked) and the shapely covers and distance
    calls (main 411,412; the lines and points now tested many to a call, the reach test asked only near its line).
    This branch makes 4,178 and 86,112. The bounds sit far between, so a speed-up taken out fails here. In time,
    on Ben's laptop: main about 22-29 s of CPU, this branch about 4-7 s; the 60-s check below is only a sanity
    check, far too generous to fail on a busy machine."""
    import numpy
    from rule_format.rulebook import REPO
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    interior = build.interior_of()
    counts = {"solve": 0, "shapely": 0}

    def counted(f, key):
        def call(*a, **k):
            counts[key] += 1
            return f(*a, **k)
        return call

    monkeypatch.setattr(numpy.linalg, "solve", counted(numpy.linalg.solve, "solve"))
    monkeypatch.setattr(shapely, "covers", counted(shapely.covers, "shapely"))
    monkeypatch.setattr(shapely, "distance", counted(shapely.distance, "shapely"))
    for memo in ("_H_SEEN", "_REACH"):                    # nothing remembered from the tests before this one
        getattr(remote, memo, {}).clear()
    start = time.process_time()
    got = measure(interior, ground={"flat": 0.0})  # the eval's stated ground (flat at 0): its stairs' doors out derived (merge train 2)
    took = time.process_time() - start
    assert [s["id"] for s in got["parts"]["story"]] == ["L1", "L2"]
    assert all("egress_travel_distance" in s["measures"] for s in got["parts"]["story"])
    assert counts["solve"] <= 10_000, counts                 # main: 383,192; this branch: 4,178
    assert counts["shapely"] <= 150_000, counts              # main: 411,412; this branch: 86,112
    assert took < 60, f"{took:.1f} s of CPU"


if __name__ == "__main__":
    pytest.main([__file__, "-q"])
