"""The story's travel figure (decision 3 of docs/decisions/2026-11-20_route_measurement.md): an upper bound, proved,
on the greatest route length over the whole floor, from samples.

    farthest(story_routes) -> Remote(figure, greatest, at, floor_bound, near_rings_bound, clusters, part, samples)

Two parts, the figure the greater:

- **The clear floor F** (at least 12 in from every corner, where routes are defined). Each room's floor is cut into
  triangles, every corner of the floor among theirs, every triangle corner in F a sample. A route can't grow faster
  than you walk, so in a triangle no ring reaches every point is within h (its farthest from all three corners) of a
  corner by a straight line inside it: its bound is its greatest corner plus its own h. Such a triangle is dropped
  only when that bound can't beat the best sample found so far, or a cluster's bound (below: worked before the
  floor, from E alone, it is already a part of the figure; the triangle's own bound is kept in the clear floor's),
  else cut (longest side halved) down to 3 in. A
  triangle a ring reaches is never dropped: it is cut to 3 in, every clear corner taken, and its clear points are
  bounded through E (below): 3 in to E, then 1.5 in along it, so the greatest E sample plus 4.5 in.
- **The clusters** (one ring, or rings that overlap), for the points inside them, where no route is defined. E, the
  rings' clear edges (each ring's circle on the floor and clear of every other ring), is found exactly from the
  circles and sampled at most 3 in apart along each arc, ends included. A cluster's bound is its greatest edge
  sample, plus 1.5 in, plus its margin: 12 in for a lone ring whose floor is all in sight of its corner (every floor
  edge meeting the ring passes through its corner), else the greatest sampled walk on the floor (no clearance) out
  to its edge samples, over the corners of 3-in triangles covering it, plus 3 in.

- **The pieces drawn in plan alone** (a fixture with no 3D body, its outline worked out from its plan lines: walked
  round, but maybe floor a person stands on, a rug or a curbless shower: round 4 of the plan-symbol PR), and so too
  what stands off the floor over open floor, with nothing reaching the floor under it (a wall-hung sink: the reader
  sends that part of it `hung`, GOD-14): a person may stand under it, and may not walk through it. Where they
  are cut into faces by each other's edges (every ring's, a hole's too; a piece over a face where it holds most of it;
  any part of a piece wider than 1/16 in that no face it is over holds stops the figure, `plan_piece_faces`), each set
  of pieces over a face is taken as floor, every other piece solid,
  and that room's figure worked the same way in that world (`floor.with_floor`): a part of the figure. A route with
  more floor is never longer (floor.region rings every corner under a piece, so a route with a piece solid keeps clear
  of every corner it would have as floor), so for a point of that face, in any world where it is floor, that figure
  bounds its route. Common path isn't so (more floor may join two ways out later): a room with such a piece stops it
  (`plan_piece_common_path`).
- **The pockets** (clear floor shut in by rings: a route there exists only with no clearance). Their samples are
  left out of the two parts above and bounded through the clusters round them: those clusters' greatest routed
  edge sample, plus 1.5 in, plus the greatest sampled walk out of the pocket and the rings, plus 3 in. Not so with a
  piece drawn in plan alone anywhere on the story, or in a world's own call: there any pocket stops the figure
  (`plan_piece_pocket`), since that piece taken as floor may open the pocket onto a longer route.

Any other sample with no route, or a pocket or cluster with no routed clear edge round it, stops the figure (needs
review), the reason named; every edge arc is sampled at its ends at least, so a pocket shut in by rings is found from
its own arcs. Lengths in inches.
"""

import heapq
import itertools
import math
from dataclasses import dataclass, field

import numpy as np
import shapely
from shapely.geometry import LineString, Point, Polygon
from shapely.geometry.polygon import orient
from shapely.ops import unary_union

from model_measurement.routes.floor import SAME, _reflex, with_floor
from model_measurement.routes.paths import (BINS, EPS, NEIGHBOUR_SLACK, StoryRoutes, _circle_walls, _Leg, _show, exact,
                                           ring_index)
from model_measurement.routes.stops import Stop, plan_piece_words

START = 24.0          # in: the triangles' longest side to begin with
FINE = 3.0            # in: the longest side they are cut to
SPACING = 3.0         # in: the most between E's samples along an arc
NEAR = FINE + SPACING / 2     # in: a clear point of a triangle a ring reaches, to E and along it
SIDES = 64            # the polygons that cover a cluster's rings for its walk-out samples
PLAN_WORLDS_MOST = 6  # sets of pieces drawn in plan alone a room is measured again with, taken as floor: more needs
                      # review (each is a measure of its own: a check stays within seconds)
SEED = True          # the floor's triangles dropped against the clusters' bounds too (farthest's `seed`); False only
                     # in the tests that set the figure against the old sampling
SHUT = "too_narrow"   # a point with a route only with no clearance: in a pocket shut in by rings


@dataclass
class Cluster:
    rings: list               # the ring centres
    edge_greatest: float      # the greatest route over its clear edge's samples
    edge_at: tuple
    margin: float             # the walk out to that edge, at most
    how: str                  # "lone ring in sight of its corner" or "walk out sampled"
    bound: float              # edge_greatest + 1.5 in + margin


@dataclass
class Remote:
    figure: float             # the rules' figure: the greatest bound
    greatest: float           # the greatest sample
    at: tuple                 # where
    floor_bound: float        # the clear floor's triangles no ring reaches
    near_rings_bound: float | None    # the clear points of triangles a ring reaches (greatest E sample + 4.5 in)
    clusters: list = field(default_factory=list)
    part: str = ""            # which part gave the figure
    samples: int = 0


def _longest(tri) -> float:
    a, b, c = tri
    return max(math.dist(a, b), math.dist(b, c), math.dist(c, a))


_H_MOST = 1 << 17     # own_h's remembered triangles (a story's farthest() calls meet the same ones again)
_H_SEEN: dict = {}


def own_h(tri) -> float:
    """The greatest distance from any point of the triangle to its nearest corner. It is reached at the circumcentre
    (when that is inside) or where a side's perpendicular bisector meets another side.

    Worked once per triangle (by its corners, exactly) and remembered: farthest() asks for a triangle's h when it is
    pushed, popped and kept, and every room's farthest() on a story cuts the same triangles."""
    key = tuple((float(p[0]), float(p[1])) for p in tri)
    got = _H_SEEN.get(key)
    if got is None:
        if len(_H_SEEN) >= _H_MOST:
            _H_SEEN.clear()
        got = _H_SEEN[key] = _own_h(key)
    return got


def _inside_by_far(tri, x, y):
    """Whether (x, y) is inside the triangle by more than 1e-6 in (True), outside it by more than 1e-6 in (False),
    or too near its edge to say (None). Each side's signed distance is worked to far better than 1e-6 in (its float
    error is about 1e-16 of the coordinates' size): a point more than 1e-6 in outside one side's line is more than
    1e-6 in from the triangle, so never in its 1e-9-in buffer; one more than 1e-6 in inside every side is in it."""
    (ax, ay), (bx, by), (cx, cy) = tri
    area2 = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
    if not area2 or not all(map(math.isfinite, (area2, x, y))):
        return None
    sign, least = (1.0 if area2 > 0 else -1.0), math.inf
    for (px, py), (qx, qy) in (((ax, ay), (bx, by)), ((bx, by), (cx, cy)), ((cx, cy), (ax, ay))):
        n = math.hypot(qx - px, qy - py)
        if not n:
            return None
        least = min(least, sign * ((qx - px) * (y - py) - (qy - py) * (x - px)) / n)
    if least > 1e-6:
        return True
    if least < -1e-6:
        return False
    return None


def _own_h(tri) -> float:
    """own_h, worked: the same float operations as ever (the circumcentre; each perpendicular bisector against each
    side, its 2x2 determinant and solve through numpy's LAPACK, all nine in one call, which works each matrix exactly
    as one call per matrix does), so the same h to the last bit (test_routes_speed pins it on many triangles against
    the old one-at-a-time code). The circumcentre's buffer test is shapely's only near the triangle's edges."""
    a, b, c = (np.array(p, dtype=float) for p in tri)
    corners = (a, b, c)
    candidates = list(corners)
    d = 2 * (a[0] * (b[1] - c[1]) + b[0] * (c[1] - a[1]) + c[0] * (a[1] - b[1]))
    if abs(d) > 0:
        ux = ((a @ a) * (b[1] - c[1]) + (b @ b) * (c[1] - a[1]) + (c @ c) * (a[1] - b[1])) / d
        uy = ((a @ a) * (c[0] - b[0]) + (b @ b) * (a[0] - c[0]) + (c @ c) * (b[0] - a[0])) / d
        inside = _inside_by_far(tri, float(ux), float(uy))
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


FAR = 1e-6           # in: a distance this far from the reach test's line is sure (its float error is ~1e-12 in)


def _seg_far(px, py, ax, ay, bx, by) -> float:
    """The distance from (px, py) to the segment ab, in plain floats (within ~1e-12 in of the true one)."""
    dx, dy = bx - ax, by - ay
    wx, wy = px - ax, py - ay
    length2 = dx * dx + dy * dy
    t = 0.0 if length2 == 0 else min(1.0, max(0.0, (wx * dx + wy * dy) / length2))
    return math.hypot(wx - t * dx, wy - t * dy)


def _tri_dist(tri, x, y) -> float:
    """(x, y)'s distance to the closed triangle, worked here in floats: 0 inside it, else the least distance to its
    three sides. Not shapely's figure to the bit, but within ~1e-12 in of the true distance (coordinates of a few
    thousand inches), so far within FAR."""
    (ax, ay), (bx, by), (cx, cy) = tri
    s1 = (bx - ax) * (y - ay) - (by - ay) * (x - ax)
    s2 = (cx - bx) * (y - by) - (cy - by) * (x - bx)
    s3 = (ax - cx) * (y - cy) - (ay - cy) * (x - cx)
    if (s1 > 0 and s2 > 0 and s3 > 0) or (s1 < 0 and s2 < 0 and s3 < 0):
        return 0.0
    return min(_seg_far(x, y, ax, ay, bx, by), _seg_far(x, y, bx, by, cx, cy), _seg_far(x, y, cx, cy, ax, ay))


def _reached(tri, centres, ring_points, r) -> bool:
    """Whether a ring reaches the triangle: some centre closer than r - EPS to it by shapely's distance, exactly as
    ever, with shapely asked only where its answer could differ from a sure one. A centre farther than R + r - EPS
    + FAR from the triangle's centroid (R: its farthest corner from it) is surely farther than r - EPS from the
    triangle. Each other centre's distance is worked here to within ~1e-12 in (`_tri_dist`): one more than FAR under
    r - EPS is surely under it by shapely's figure too (the triangle reached); with none, those more than FAR over
    it surely aren't, and only the centres within FAR of the line are measured by shapely (test_routes_speed sets
    this against shapely's distance on every centre)."""
    (ax, ay), (bx, by), (cx, cy) = tri
    gx, gy = (ax + bx + cx) / 3, (ay + by + cy) / 3
    big = max(math.hypot(ax - gx, ay - gy), math.hypot(bx - gx, by - gy), math.hypot(cx - gx, cy - gy))
    line = r - EPS
    near = np.flatnonzero(np.hypot(centres[:, 0] - gx, centres[:, 1] - gy) <= big + line + FAR)
    unsure = []
    for k in near:
        d = _tri_dist(tri, float(centres[k, 0]), float(centres[k, 1]))
        if d < line - FAR:
            return True
        if abs(d - line) <= FAR:
            unsure.append(k)
    if not unsure:
        return False
    return bool((shapely.distance(Polygon(tri), ring_points[unsure]) < line).any())


_REACH_MOST = 1 << 17   # triangles whose ring reach is remembered, per set of rings
_REACH: dict = {}


def _reach_memo(centres, r) -> dict:
    """The reach answers remembered for these rings (by their centres, exactly, and r): every farthest() over a
    story's rooms cuts the same triangles against the same rings."""
    key = (centres.tobytes(), r)
    got = _REACH.get(key)
    if got is None or len(got) >= _REACH_MOST:
        if len(_REACH) >= 64:
            _REACH.clear()
        got = _REACH[key] = {}
    return got


def droppable(tri, values, best) -> bool:
    """Decision 3: a triangle no ring reaches is dropped only when its greatest corner value plus its own h can't
    beat the best found so far (test 19)."""
    return max(values) + own_h(tri) <= best


def _split(tri):
    a, b, c = tri
    sides = [(math.dist(a, b), (a, b, c)), (math.dist(b, c), (b, c, a)), (math.dist(c, a), (c, a, b))]
    _, (p, q, o) = max(sides, key=lambda x: x[0])
    m = ((p[0] + q[0]) / 2, (p[1] + q[1]) / 2)
    return [(p, m, o), (m, q, o)]


def _triangles(region, longest) -> list:
    out = []
    for g in getattr(shapely.constrained_delaunay_triangles(region), "geoms", []):
        if g.area <= 0:
            continue
        stack = [tuple(map(tuple, list(g.exterior.coords)[:3]))]
        while stack:
            t = stack.pop()
            if _longest(t) > longest:
                stack += _split(t)
            else:
                out.append(t)
    return out


def _clear_arcs(floor, rings, r, walls):
    """Each ring's circle on the floor and clear of every other ring: [(ring index, start angle, sweep)]. Only the
    rings near each (`neighbours`) are read: one farther can't meet its circle nor reach a point on it, so the same
    cuts and the same answers as reading every ring (a dining room's 1,416 rings: 26 s to about 2). Each arc's
    middle is first asked of the ring `witnesses` names for its stretch of the circle: inside that one, it is in a
    ring, as the loop over every ring would find. A ring whose centre is more than r + 1 in from the floor (a zone's
    ring beyond this room) has no point of its circle within EPS of the floor (its points are r from its centre, to
    a few of their last bits, as shapely's distance is): none of its arcs is on the floor, so it is passed over."""
    cover = floor.buffer(EPS)
    shapely.prepare(cover)
    out = []
    if not rings:
        return out
    centres = np.asarray(rings, dtype=float).reshape(-1, 2)
    onto = {int(k) for k in np.flatnonzero(~(shapely.distance(floor, shapely.points(centres)) > r + NEIGHBOUR_SLACK))}
    near, first, buried = ring_index(rings, r)
    stretch = 2 * math.pi / BINS
    for k, c in enumerate(rings):
        if k not in onto or buried[k]:               # beyond the floor, or every point of it inside another ring
            continue
        cuts = [x for x in _circle_walls(walls, c, r, 0.0)]
        others = [rings[j] for j in near[k]]
        for o in others:
            d = math.dist(c, o)
            if 0 < d < 2 * r:
                phi, beta = math.atan2(o[1] - c[1], o[0] - c[0]), math.acos(d / (2 * r))
                cuts += [(phi - beta) % (2 * math.pi), (phi + beta) % (2 * math.pi)]
        cuts = sorted(set(round(x, 12) % round(2 * math.pi, 12) for x in cuts)) or [0.0]   # 2 pi is 0 (a full
                                                     # arc cut at both, inside another ring: its skeptic)
        for i, a0 in enumerate(cuts):
            sweep = (cuts[(i + 1) % len(cuts)] - a0) % (2 * math.pi) or 2 * math.pi
            mid = a0 + sweep / 2
            q = (c[0] + r * math.cos(mid), c[1] + r * math.sin(mid))
            # the ring covering that stretch of the circle asked first: inside it, the arc is in a ring (the same
            # test, the same floats, as the loop over every ring below, which settles every other arc)
            w = int(first[k, int((mid % (2 * math.pi)) // stretch) % BINS])
            if w >= 0 and math.dist(q, rings[w]) < r - EPS:
                continue
            if all(math.dist(q, o) >= r - EPS for o in others) and cover.covers(Point(q)):
                out.append((k, a0, sweep))
    return out


def _groups(rings, r) -> list[list[int]]:
    """The rings that overlap (closer than 2r - EPS by math.dist), joined in clusters: each cluster its rings in order,
    the clusters in the order of their first ring (as the old loop over every pair gave them). Only each ring's
    neighbours (paths.neighbours: every ring within 2r + 1 in) are asked: a ring farther can't overlap it."""
    top = list(range(len(rings)))

    def find(i):
        while top[i] != i:
            i = top[i]
        return i

    near = ring_index(rings, r)[0] if len(rings) else []
    for i in range(len(rings)):
        for j in near[i]:
            if j > i and math.dist(rings[i], rings[j]) < 2 * r - EPS:
                top[find(i)] = find(j)
    out = {}
    for i in range(len(rings)):
        out.setdefault(find(i), []).append(i)
    return list(out.values())


def _walls(floor):
    segs = []
    for poly in getattr(floor, "geoms", [floor]):
        for ring in [poly.exterior, *poly.interiors]:
            pts = list(ring.coords)
            segs += [(*pts[i], *pts[i + 1]) for i in range(len(pts) - 1)]
    return np.array(segs, dtype=float).reshape(-1, 4)


def _in_sight(c, walls, r) -> bool:
    """Whether every floor edge meeting the ring at c passes through c (its floor all in sight of its corner)."""
    from model_measurement.routes.paths import _seg_dist
    centre = np.array([c])
    for x0, y0, x1, y1 in walls:
        d = _seg_dist(centre, (x0, y0), (x1, y1))[0]
        if d < r - EPS and d > 1e-6:
            return False
    return True


class _Walk:
    """The shortest walk on a floor, with no clearance, from a point to the nearest of some targets."""

    def __init__(self, floor, targets):
        polys = [orient(p, 1.0) for p in getattr(floor, "geoms", [floor])]
        corners = [v for p in polys for v in _reflex(p)]
        self.leg = _Leg(floor, [], corners, 0.0)
        self.nodes = [tuple(t) for t in targets] + corners
        xy, adj, _, ids = self.leg._graph(self.nodes)
        dist = [math.inf] * len(adj)
        heap = []
        for n in ids[:len(targets)]:
            dist[n] = 0.0
            heap.append((0.0, n))
        heapq.heapify(heap)
        while heap:
            d, v = heapq.heappop(heap)
            if d > dist[v]:
                continue
            for u, w, _ in adj[v]:
                if d + w < dist[u]:
                    dist[u] = d + w
                    heapq.heappush(heap, (d + w, u))
        self.dist = [dist[n] for n in ids]

    def __call__(self, p) -> float:
        """The least of (straight to a node, clear) + that node's walk on: each node's line tested as `clear` tests
        it, all of them in one shapely call (`clear_from`)."""
        reach = [(n, d) for n, d in zip(self.nodes, self.dist) if math.isfinite(d)]
        clear = self.leg.clear_from(p, [n for n, _ in reach])
        return min((math.dist(p, n) + d for (n, d), ok in zip(reach, clear) if ok), default=math.inf)


def farthest(routes: StoryRoutes, exit_ids=None, at_least=-math.inf, worlds=True, focus=None) -> Remote:
    """The story's travel figure (decision 3). A sample with a route only with no clearance is in a pocket, bounded
    through its clusters; Stop when any other sample has no route, or a pocket or cluster has no routed edge, or there
    is any pocket at all with a piece drawn in plan alone on the story or in a world's own call (`plan_piece_pocket`:
    the piece taken as floor may open it onto a longer route). Each
    piece drawn in plan alone is bounded taken as floor too (`worlds`, the module's docstring); `at_least`: a figure
    already found, a triangle that can't beat it dropped, and `focus`: the floor sampled only there (such a world's
    own call: elsewhere its floor is the solid world's, and more floor never lengthens a route)."""
    r = routes.r
    whole = _story_of(routes)
    plan_on = any(x is not None and getattr(x, "plan_pieces", None)
                  for x in (whole.story if whole is not None else routes.story).rooms.values())
    if worlds:                                       # too many sets of pieces drawn in plan alone: before any work
        for room in [x for x in routes.story.rooms.values() if x is not None and getattr(x, "plan_pieces", None)]:
            n = len(_cover_sets(room))
            if n > PLAN_WORLDS_MOST:
                raise Stop("plan_piece_many", name=room.name, n=n, most=PLAN_WORLDS_MOST,
                           **plan_piece_words([room], plural=True))
    cache = {}
    found = {"best": -math.inf, "at": None}

    def value(p):
        """The route's length from a clear point, or None for a point shut in by rings (a route exists with no
        clearance): a pocket, bounded through the cluster that shuts it in (below)."""
        key = (round(p[0], 9), round(p[1], 9))
        if key not in cache:
            try:
                got = routes.travel(p, exit_ids)
            except Stop as s:
                if s.key != SHUT:
                    raise
                cache[key] = None
                shut.append((p, s))
                return None
            cache[key] = got
            if got > found["best"]:
                found.update(best=got, at=p)
        return cache[key]

    floor_bound, near, clusters, shut = -math.inf, None, [], []
    seeded = -math.inf          # the greatest bound of a floor triangle dropped only for a cluster's (`seed`)
    shapes = _shapes_memo(routes)
    for room in [x for x in routes.story.rooms.values() if x is not None]:
        got = shapes.get((room.id, focus is not None)) if shapes is not None else None
        if got is None:
            got = _room_shapes(routes, room, r, focus)
            if shapes is not None:
                shapes[(room.id, focus is not None)] = got
        floor, rings, centres, ring_points, walls, arcs = got
        if floor is None:
            continue
        reach = _reach_memo(centres, r)
        edge = {k: [] for k in range(len(rings))}
        shut_before = len(shut)
        for k, a0, sweep in arcs:
            c = rings[k]
            n = max(1, math.ceil(r * sweep / SPACING))
            for i in range(n + 1):
                ang = a0 + sweep * i / n
                p = (c[0] + r * math.cos(ang), c[1] + r * math.sin(ang))
                got = value(p)
                if got is not None:                  # an arc facing a pocket has no route: not the routed edge
                    edge[k].append((got, p))
        edge_best = max((v for got in edge.values() for v, _ in got), default=-math.inf)

        # the clusters' bounds, worked before the floor (they read only the edge samples above): a part of the figure
        # already proved, so a floor triangle whose bound can't beat it can't change the figure (`seed`). A stop is
        # raised where it always was, after the floor (the same stop, the same order); none is skipped (_room_clusters)
        try:
            room_clusters, room_stop = _room_clusters(routes, room, floor, rings, r, walls, edge), None
        except Stop as s:
            room_clusters, room_stop = [], s
        seed = max([c.bound for c in clusters + room_clusters] + ([near] if near is not None else []),
                   default=-math.inf) if SEED and getattr(routes, "walked", True) else -math.inf

        # the clear floor
        heap, kept = [], []
        pushed = itertools.count()                  # equal bounds pop in the order pushed (never by address)

        def push(tri):
            reached = False
            if len(centres):
                reached = reach.get(tri)
                if reached is None:
                    reached = reach[tri] = _reached(tri, centres, ring_points, r)
            if reached:
                if _longest(tri) > FINE:
                    for t in _split(tri):
                        push(t)
                    return
                clear = [p for p in tri if not len(centres) or np.hypot(*(centres - p).T).min() >= r - EPS]
                for p in clear:
                    value(p)
                nonlocal_near.append(tri)
                return
            values = [value(p) for p in tri]
            if any(v is None for v in values):       # in a pocket: bounded through its cluster
                return
            heapq.heappush(heap, (-(max(values) + own_h(tri)), next(pushed), tri, values))

        nonlocal_near = []
        for tri in _triangles(floor, START):
            push(tri)
        while heap:
            _, _, tri, values = heapq.heappop(heap)
            if droppable(tri, values, max(found["best"], at_least)):
                continue
            if droppable(tri, values, seed):         # can't beat a cluster's bound: the figure is that or more
                seeded = max(seeded, max(values) + own_h(tri))   # its own bound, kept: the clear floor's stays true
                continue
            if _longest(tri) <= FINE:
                kept.append(max(values) + own_h(tri))
                continue
            for t in _split(tri):
                push(t)
        floor_bound = max(floor_bound, max(kept, default=-math.inf))
        if nonlocal_near and math.isfinite(edge_best):
            near = max(near if near is not None else -math.inf, edge_best + NEAR)

        # the pockets: clear floor shut in by rings, each bounded through the clusters round it
        if len(shut) > shut_before and (not worlds or plan_on):
            # a pocket (a way out only through a gap too narrow for the clearance) is bounded by its walk out, which a
            # piece drawn in plan alone taken as floor may open onto a longer route (its skeptic: a rug closing a
            # partition's end, 10.6 ft short): with such a piece on the story, needs review
            raise Stop("plan_piece_pocket", **plan_piece_words(
                (whole.story if whole is not None else routes.story).rooms.values()))
        pockets = _pockets(floor, rings, r, [p for p, _ in shut[shut_before:]]) if len(shut) > shut_before else []
        # the clusters (worked above, before the floor; their stop raised here, where it always was)
        if room_stop is not None:
            raise room_stop
        clusters += room_clusters
        for pocket, first in pockets:
            clusters.append(_pocket_bound(floor, pocket, first, rings, r, edge, _groups(rings, r)))
    if not math.isfinite(found["best"]):
        raise Stop("nothing_to_sample")
    parts = [("the clear floor", max(floor_bound, found["best"]))]
    if near is not None:
        parts.append(("the clear floor next to the rings", near))
    parts += [(f"the ring cluster at {_show(c.rings[0])}", c.bound) for c in clusters]
    part, figure = max(parts, key=lambda x: x[1])
    if worlds:
        for name, got in _plan_worlds(routes, exit_ids, figure):
            parts.append((name, got))
        part, figure = max(parts, key=lambda x: x[1])
    # the clear floor's bound as shown: every triangle's, those dropped for a cluster's bound too (each at most that
    # bound, so never the figure's part over the cluster's: the parts above leave them out)
    return Remote(figure, found["best"], found["at"], max(floor_bound, found["best"], seeded), near, clusters, part,
                  len(cache))


def _room_clusters(routes, room, floor, rings, r, walls, edge) -> list:
    """Each ring cluster of a room on its floor, bounded (the module's docstring), from its clear edge's samples:
    [Cluster]. Reads nothing the floor's sampling finds (only the edge samples and the room's shapes), so it is the
    same whether worked before the floor or after it. Stop: a cluster with no routed edge, or its walk out shut."""
    out = []
    for group in _groups(rings, r):
        disks = unary_union([Point(rings[k]).buffer(r, 64) for k in group])
        if disks.intersection(floor).area <= 1e-6:
            continue
        samples = [(v, p) for k in group for v, p in edge[k]]
        if not samples:
            c = rings[group[0]]
            raise Stop("cluster_shut", x=_show(c)[0], y=_show(c)[1])
        top_v, top_p = max(samples)
        if len(group) == 1 and _in_sight(rings[group[0]], walls, r):
            margin, how = r, "lone ring in sight of its corner"
        else:
            margin, how = _walk_margin_memo(routes, room, floor, [rings[k] for k in group], r,
                                            [p for _, p in samples]), "walk out sampled"
        out.append(Cluster([rings[k] for k in group], top_v, top_p, margin, how, top_v + SPACING / 2 + margin))
    return out


def _plan_worlds(routes, exit_ids, figure) -> list:
    """[(part, figure)]: each set of pieces drawn in plan alone over some face of a room sampled, taken as floor (the
    module's docstring)."""
    out = []
    for room in [x for x in routes.story.rooms.values() if x is not None and getattr(x, "plan_pieces", None)]:
        for names, pieces in _cover_sets(room):
            world = _world(routes, room.id, pieces)
            best = max([figure] + [f for _, f in out])
            out.append((f"the {names}, taken as floor", _world_figure(world, room.id, pieces,
                                                                                         exit_ids, best, routes.r)))
    return out


def _world_figure(world, rid, pieces, exit_ids, best, r) -> float:
    """farthest() over that world near those pieces (worlds=False), remembered on the world's routes: a figure worked
    with a lower `at_least` (pruned less) serves any call with a higher one."""
    base = _story_of(world)
    memo = base.__dict__.setdefault("_world_figures", {}) if base is not None else {}
    key = (type(world).__name__, rid, None if exit_ids is None else tuple(sorted(exit_ids)))
    for at, figure in memo.get(key, []):
        if at <= best:
            return figure
    near = unary_union(pieces).buffer(3 * r) if r > 0 else unary_union(pieces).buffer(SPACING)
    figure = farthest(world, exit_ids, at_least=best, worlds=False, focus=near).figure
    memo.setdefault(key, []).append((best, figure))
    return figure


def _cover_sets(room) -> list:
    """[(names, pieces)]: each set of the room's pieces drawn in plan alone over some face they cut each other into
    (a 2D chair under a 2D table: the chair and the table, and the table alone), once."""
    pieces = room.plan_pieces
    if len(pieces) == 1:
        faces = [pieces[0][1]]
    else:
        # every ring noded, its holes' too (GOD-14 review round 2: an island countertop over its base, a piece with a
        # hole, noded by its outline alone gave one face whose middle point fell in the hole: no piece over it, so the
        # countertop was never taken as floor, the floor under its overhang never sampled, 3.5 ft short)
        noded = unary_union([p.boundary for _, p in pieces])
        faces = list(shapely.polygonize(list(getattr(noded, "geoms", [noded]))).geoms)
    out, seen = [], set()
    taken = {id(p): [] for _, p in pieces}
    for face in faces:
        if face.area <= EPS:
            continue
        # a piece is over a face where it holds most of it (review round 3: a point of a hair-thin face, where two
        # pieces' edges nearly meet in a turned building, could lie on its edge and name the wrong piece)
        over = [(n, p) for n, p in pieces if p.intersection(face).area > face.area / 2]
        for _, p in over:
            taken[id(p)].append(face)
        key = frozenset(id(p) for _, p in over)
        if over and key not in seen:
            seen.add(key)
            out.append((" and the ".join(dict.fromkeys(n for n, _ in over)), [p for _, p in over]))
    # every piece wholly within the faces it is taken as floor over: what of a piece no such face holds, wider than
    # 1/16 in anywhere (a strip a person may stand in, never a hair between edges that nearly meet), stops the figure,
    # never left solid in every world
    for _, p in pieces:
        left = p.difference(unary_union(taken[id(p)])) if taken[id(p)] else p
        if not left.is_empty and not left.buffer(-SAME / 2, join_style=2).is_empty:
            raise Stop("plan_piece_faces", name=room.name)
    return out


class _OneRoom:
    """What farthest() reads, sampling one room of these routes."""

    def __init__(self, routes, rid):
        self.r, self._routes = routes.r, routes
        self.story = type("rooms", (), {"rooms": {rid: routes.story.rooms[rid]}})

    def rings_for(self, room):
        return self._routes.rings_for(room)

    def travel(self, point, exit_ids=None):
        return self._routes.travel(point, exit_ids)


def plan_routes(base: StoryRoutes, rid, pieces) -> StoryRoutes:
    """The story's routes with these pieces of the room drawn in plan alone taken as floor, made once."""
    memo = base.__dict__.setdefault("_plan_worlds", {})
    key = (rid, frozenset(id(p) for p in pieces))
    if key not in memo:
        memo[key] = StoryRoutes(with_floor(base.story, rid, pieces), base.r)
    return memo[key]


def _world(routes, rid, pieces):
    """The sampler of that room with those pieces taken as floor, for this sampler (the story's routes, a room's or
    the occupied rooms', a sleeping room's own: `plan_world`); Stop for any other (the common path's)."""
    if isinstance(routes, StoryRoutes):
        return _OneRoom(plan_routes(routes, rid, pieces), rid)
    hook = getattr(routes, "plan_world", None)
    if hook is None:
        raise Stop("plan_piece_unbounded", **plan_piece_words([routes.story.rooms.get(rid)], {id(p) for p in pieces}))
    return hook(rid, pieces)


def _story_of(routes):
    """The StoryRoutes a farthest() samples (itself, or the one a common-path or room sampler reads), or None (a
    sampler of its own, such as a sleeping room's)."""
    base = routes if isinstance(routes, StoryRoutes) else getattr(routes, "_routes", None)
    return base if isinstance(base, StoryRoutes) else None


def _shapes_memo(routes) -> dict | None:
    """Each room's floor, rings and clear arcs, kept on the story's routes (so for one measure() call only, never
    another building's): the story's farthest(), each room's and the occupied rooms' cut the same floors. None for a
    sampler of its own (worked afresh, as before)."""
    base = _story_of(routes)
    return None if base is None else base.__dict__.setdefault("_farthest_shapes", {})


def _room_shapes(routes, room, r, focus=None) -> tuple:
    """(floor, rings, centres, ring points, walls, clear arcs) for one room, as farthest() works them; floor None
    where the room has no floor left."""
    cut = room.holes + room.obstructions
    floor = room.outline.difference(unary_union(cut)) if cut else room.outline
    if focus is not None:
        floor = floor.intersection(focus)
        polys = [g for g in getattr(floor, "geoms", [floor]) if g.geom_type == "Polygon" and g.area > 0]
        floor = unary_union(polys) if polys else Polygon()
    if floor.is_empty:
        return (None,) * 6
    rings = [tuple(map(float, c)) for c in routes.rings_for(room)] if r > 0 else []
    centres = np.array(rings, dtype=float).reshape(-1, 2)
    ring_points = shapely.points(centres) if len(centres) else None       # made once per room, not per triangle
    walls = _walls(floor)
    arcs = _clear_arcs(floor, rings, r, walls) if rings else []
    return floor, rings, centres, ring_points, walls, arcs


def _walk_margin_memo(routes, room, floor, rings, r, targets) -> float:
    """_walk_margin, worked once per room, rings and edge samples on the story's routes (its stop too)."""
    base = _story_of(routes)
    if base is None:
        return _walk_margin(floor, rings, r, targets)
    memo = base.__dict__.setdefault("_farthest_margins", {})
    key = (room.id, tuple(exact(c) for c in rings), r, tuple(exact(p) for p in targets))
    if key not in memo:
        try:
            memo[key] = (_walk_margin(floor, rings, r, targets), None)
        except Stop as s:
            memo[key] = (None, s)
    got, stop = memo[key]
    if stop is not None:
        raise stop
    return got


def _pockets(floor, rings, r, shut_points) -> list:
    """The pockets holding these shut-in points: each a piece of the floor less the rings (the rings taken as
    polygons inside their circles, so a piece holds all of its clear floor), [(piece, a point in it)]."""
    inner = unary_union([Polygon([(c[0] + r * math.cos(2 * math.pi * i / SIDES), c[1] + r * math.sin(2 * math.pi * i
                                                                                                     / SIDES))
                                  for i in range(SIDES)]) for c in rings])
    rest = floor.difference(inner)
    pieces = [g for g in getattr(rest, "geoms", [rest]) if g.area > 0]
    out = []
    for p in shut_points:
        piece = next((g for g in pieces if g.buffer(EPS).covers(Point(p))), None)
        if piece is None:
            raise Stop("walk_shut", x=_show(p)[0], y=_show(p)[1])
        if all(q is not piece for q, _ in out):
            out.append((piece, p))
    return out


def _pocket_bound(floor, pocket, first, rings, r, edge, groups) -> Cluster:
    """A pocket's bound: the greatest route on the routed clear edge of the clusters round it, plus 1.5 in, plus the
    greatest walk on the floor with no clearance from any point of the pocket or of those clusters' rings to that
    edge (sampled over 3-in triangles, plus 3 in). An upper bound on the figure Gordium gives a pocket's points
    (the walk out, then that edge point's route: open question 10). No routed edge round it: Stop (shut in)."""
    near = [g for g in groups if any(Point(rings[k]).buffer(r + EPS, 64).intersects(pocket) for k in g)]
    samples = [(v, p) for g in near for k in g for v, p in edge[k]]
    if not samples:
        raise Stop("cluster_shut", x=_show(first)[0], y=_show(first)[1])
    top_v, top_p = max(samples)
    cover = unary_union([pocket] + [Point(rings[k]).buffer(r / math.cos(math.pi / SIDES), SIDES // 4)
                                    for g in near for k in g]).intersection(floor)
    walk = _Walk(floor, [p for _, p in samples])
    points = {(round(p[0], 9), round(p[1], 9)): p for t in _triangles(cover, FINE) for p in t}
    if not points:
        raise Stop("walk_shut", x=_show(first)[0], y=_show(first)[1])
    worst = 0.0
    for p in points.values():
        w = walk(p)
        if not math.isfinite(w):
            raise Stop("walk_shut", x=_show(p)[0], y=_show(p)[1])
        worst = max(worst, w)
    margin = worst + FINE
    return Cluster([rings[k] for g in near for k in g], top_v, top_p, margin, "pocket shut in by rings",
                   top_v + SPACING / 2 + margin)


def _walk_margin(floor, rings, r, targets) -> float:
    """The greatest walk on the floor, with no clearance, from a point inside these rings to the nearest of their
    edge samples, over the corners of 3-in triangles covering them, plus 3 in (a walk can't grow faster than you
    walk, and every point of a triangle is within 3 in of a corner by a straight line inside it)."""
    R = r / math.cos(math.pi / SIDES)
    cover = unary_union([Polygon([(c[0] + R * math.cos(2 * math.pi * i / SIDES), c[1] + R * math.sin(2 * math.pi * i
                                                                                                      / SIDES))
                                  for i in range(SIDES)]) for c in rings]).intersection(floor)
    walk = _Walk(floor, targets)
    points = {(round(p[0], 9), round(p[1], 9)): p for t in _triangles(cover, FINE) for p in t}
    if not points:                                   # nothing sampled is never a margin of 3 in
        raise Stop("walk_shut", x=_show(rings[0])[0], y=_show(rings[0])[1])
    worst = 0.0
    for p in points.values():
        w = walk(p)
        if not math.isfinite(w):
            raise Stop("walk_shut", x=_show(p)[0], y=_show(p)[1])
        worst = max(worst, w)
    return worst + FINE
