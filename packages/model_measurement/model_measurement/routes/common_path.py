"""Common path of egress travel (decision 5 of docs/decisions/2026-11-20_route_measurement.md), measured on the routes
themselves (paths.py), until those to two distinct exits part for good.

    shared(a, b)                          -> the travel distance from the start to the last point two routes share
    farthest_shared(tied_a, tied_b)       -> the same over every pair of tied routes, from their unions
    tied(story_routes, p, exit_id)        -> paths.Tied: every tied route to one exit, all together (fast)
    at_point(story_routes, p)             -> CommonPath(length, exits, routes, at)
    story_figure(story_routes, rooms=None) -> remote.Remote: decision 3's bound, with the common path as the value

IBC 2009 1002.1: "Paths that merge are common paths of travel." From a point clear of every ring, Gordium takes its
shortest route to each distinct exit (by `exit_id`, never by door). For two routes the common path is the travel
distance from the point to the **last point the two routes share** (a door centre, a ring, a stretch walked
together), so a stretch where they meet again after parting counts, and two routes that share only the start give 0.
Where routes to one exit are equally short (within 1e-6 ft), the pair that shares most is taken (the cautious side),
worked without listing them (decision 5, amended 2026-11-22): for each exit the union of its tied routes (paths.py's
`Tied`, every piece on some tied route with its travel distance), and the farthest point the two unions share
(`farthest_shared`): every pair passing that point shares the walk to it, and a pair's last shared point is such a
point. The point's common path is the least over the pairs of distinct exits it has routes to. One exit on the story
(or one the point reaches): the common path is the travel distance.

**A dead end is one path** (decision 5, amended 2026-11-29: `_past_dead_ends`). 202: "to that point where the
occupants have separate and distinct access to two exits"; in a dead end there is no second way, however the two
shortest routes fan out across its width. Where both routes of a pair come into one dead end (dead_ends.py, its
defined reading) from its closed side, the pair's figure runs on to the farther point where they leave it (or reach
their exit), never past the shorter route's exit. Both going on along a corridor whose dead ends aren't worked out:
needs review.

The story's figure is worked exactly as decision 3's (remote.farthest, the same samples, triangles and cluster
margins): the law's figure changes no faster than you walk, and Gordium's routes are one pair a person could take, so
its figure at a sample is never less than the law's. Lengths in inches.
"""

import heapq
import math
from dataclasses import dataclass, field
from itertools import combinations

import numpy as np
import shapely.prepared
from shapely.geometry import LineString, Point
from shapely.ops import substring, unary_union

from model_measurement.routes import dead_ends
from model_measurement.routes.floor import SAME
from model_measurement.routes.paths import (EPS, FIRST_RINGS, TIE, Route, StoryRoutes, Tied, Tight, _down,
                                            _piece_length, _ring_floors, _show, _tidy, exact)
from model_measurement.routes.remote import Remote, farthest
from model_measurement.routes.stops import Stop, plan_piece_words

TOL = EPS                      # in: two routes this close share the point (their pieces come from the same formulas)
UNREACHED = ("no_route", "too_narrow", "no_route_host_blocked", "no_route_via_host")   # a point with no route to
                                                                                   # this exit (it may have to others)


@dataclass
class CommonPath:
    length: float              # in
    exits: tuple               # the pair of exit ids that gave it (one, when the point reaches one exit)
    routes: list = field(default_factory=list)      # the two routes taken (tied ones through `at`)
    at: tuple | None = None    # where they part: the farthest point the two exits' tied routes share (None: one exit)


# --- where two routes meet -------------------------------------------------------------------------------------------

def _arc_ends(piece):
    _, c, r, a, s = piece
    return (c[0] + r * math.cos(a), c[1] + r * math.sin(a)), (c[0] + r * math.cos(a + s), c[1] + r * math.sin(a + s))


def _on_arc(piece, q) -> float | None:
    """How far along the arc q lies (in), or None if q isn't on it (within TOL)."""
    _, c, r, a0, sweep = piece
    if abs(math.dist(q, c) - r) > TOL:
        return None
    off = ((math.atan2(q[1] - c[1], q[0] - c[0]) - a0) * (1 if sweep >= 0 else -1)) % (2 * math.pi)
    slack = TOL / r
    if off <= abs(sweep) + slack:
        return min(off, abs(sweep)) * r
    if off >= 2 * math.pi - slack:
        return 0.0
    return None


def _on_line(piece, q) -> float | None:
    _, a, b = piece
    d = (b[0] - a[0], b[1] - a[1])
    n = math.hypot(*d)
    if n <= TOL:
        return 0.0 if math.dist(a, q) <= TOL else None
    t = ((q[0] - a[0]) * d[0] + (q[1] - a[1]) * d[1]) / n
    if t < -TOL or t > n + TOL:
        return None
    foot = (a[0] + d[0] * t / n, a[1] + d[1] * t / n)
    return min(max(t, 0.0), n) if math.dist(foot, q) <= TOL else None


def _along(piece, q):
    return _on_line(piece, q) if piece[0] == "line" else _on_arc(piece, q)


def _ends(piece):
    return (piece[1], piece[2]) if piece[0] == "line" else _arc_ends(piece)


def _line_line(p, q) -> list:
    (_, a1, b1), (_, a2, b2) = p, q
    d1, d2 = (b1[0] - a1[0], b1[1] - a1[1]), (b2[0] - a2[0], b2[1] - a2[1])
    cross = d1[0] * d2[1] - d1[1] * d2[0]
    n1, n2 = math.hypot(*d1), math.hypot(*d2)
    if abs(cross) <= 1e-12 * max(n1 * n2, 1e-300):
        return []                                    # parallel: any meeting is an end on the other (taken apart)
    w = (a2[0] - a1[0], a2[1] - a1[1])
    t = (w[0] * d2[1] - w[1] * d2[0]) / cross
    return [(a1[0] + d1[0] * t, a1[1] + d1[1] * t)]


def _line_circle(line, c, r) -> list:
    _, a, b = line
    d = (b[0] - a[0], b[1] - a[1])
    n = math.hypot(*d)
    if n <= TOL:
        return []
    u = (d[0] / n, d[1] / n)
    t = (c[0] - a[0]) * u[0] + (c[1] - a[1]) * u[1]
    foot = (a[0] + u[0] * t, a[1] + u[1] * t)
    h = math.dist(foot, c)
    if abs(h - r) <= TOL:
        return [foot]                                # a tangent: it touches the ring at its foot
    if h > r:
        return []
    k = math.sqrt(r * r - h * h)
    return [(foot[0] - u[0] * k, foot[1] - u[1] * k), (foot[0] + u[0] * k, foot[1] + u[1] * k)]


def _circle_circle(c1, r1, c2, r2) -> list:
    d = math.dist(c1, c2)
    if d <= TOL or d > r1 + r2 + TOL or d < abs(r1 - r2) - TOL:
        return []
    a = (d * d + r1 * r1 - r2 * r2) / (2 * d)
    h = math.sqrt(max(r1 * r1 - a * a, 0.0))
    m = (c1[0] + (c2[0] - c1[0]) * a / d, c1[1] + (c2[1] - c1[1]) * a / d)
    if h <= TOL:
        return [m]
    ox, oy = -(c2[1] - c1[1]) * h / d, (c2[0] - c1[0]) * h / d
    return [(m[0] + ox, m[1] + oy), (m[0] - ox, m[1] - oy)]


def _meetings(p, q) -> list:
    """Candidate points both pieces may hold: every end of each (an overlap's ends are among them), and where the two
    cross or touch. Each is kept only if it lies on both."""
    return list(_ends(p)) + list(_ends(q)) + _crossings(p, q)


def _crossings(p, q) -> list:
    """Where the two pieces cross or touch (`_meetings` less the pieces' ends)."""
    if p[0] == "line" and q[0] == "line":
        return _line_line(p, q)
    if p[0] == "line" or q[0] == "line":
        line, arc = (p, q) if p[0] == "line" else (q, p)
        return _line_circle(line, arc[1], arc[2])
    if math.dist(p[1], q[1]) > TOL or abs(p[2] - q[2]) > TOL:
        return _circle_circle(p[1], p[2], q[1], q[2])
    return []


def _starts(pieces) -> list:
    s, out = 0.0, []
    for q in pieces:
        out.append(s)
        s += math.dist(q[1], q[2]) if q[0] == "line" else abs(q[4]) * q[2]
    return out


def _box(piece) -> tuple:
    """(x0, y0, x1, y1) holding the piece (an arc: its whole circle)."""
    if piece[0] == "line":
        (x0, y0), (x1, y1) = piece[1], piece[2]
        return min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)
    (cx, cy), r = piece[1], piece[2]
    return cx - r, cy - r, cx + r, cy + r


def shared(a, b) -> float:
    """The travel distance (in) from the start of two routes from one point to the last point they share. Both are
    shortest routes from that point, so the stretch of each up to a shared point is as long as the other's; the
    greater of the two is taken (the cautious side)."""
    sa, sb = _starts(a.pieces), _starts(b.pieces)
    boxes_b = [_box(q) for q in b.pieces]
    best = 0.0
    for i, p in enumerate(a.pieces):
        bp = _box(p)
        for j, q in enumerate(b.pieces):
            bq = boxes_b[j]
            if bp[0] > bq[2] + TOL or bq[0] > bp[2] + TOL or bp[1] > bq[3] + TOL or bq[1] > bp[3] + TOL:
                continue                                 # pieces apart: nothing shared
            for x in _meetings(p, q):
                u, v = _along(p, x), _along(q, x)
                if u is not None and v is not None:
                    best = max(best, sa[i] + u, sb[j] + v)
    return best


def farthest_shared(a: Tied, b: Tied, rows: dict | None = None) -> tuple:
    """The farthest point both unions of tied routes pass (decision 5, amended 2026-11-22): (its travel distance, the
    point, a's piece and offset there, b's). Every pair of a tied route to one exit and a tied route to the other
    shares the walk to such a point, and a pair's last shared point is one, so this is the greatest shared walk over
    every pair, found without listing a route. The start itself is shared (0). Of the two travel distances to the
    point (equal, within float, both routes being shortest there) the greater is taken (the cautious side)."""
    # Worked as one loop over the pairs (a's pieces, then b's, each pair's meetings in turn) keeping a meeting only
    # when it beats the best so far, so the answer is the FIRST meeting, in that order, whose distance is the
    # greatest, M. Found here in two passes with the same answer: M first, the pairs taken greatest bound first,
    # stopping at a bound that can't beat it; then that first meeting, in the old order, among the pairs whose bound
    # reaches M. A pair's bound is max(op + U(p), oq + U(q)), U a piece's greatest `_along` (its length, by the very
    # expressions `_along` caps at), never under a distance its meetings give (adding op rounds the same way).
    boxes_a, ends_a, reach_a = _union_arrays(a, rows)
    boxes_b, ends_b, reach_b = _union_arrays(b, rows)
    ii, jj = _touching_boxes(boxes_a, boxes_b)            # pieces apart share nothing: skipped
    if len(ii):                 # and pieces whose reach (every point `_along` takes as on them) is apart: no meeting
        ra, rb = reach_a[ii], reach_b[jj]
        near = ~((ra[:, 0] > rb[:, 2]) | (rb[:, 0] > ra[:, 2]) | (ra[:, 1] > rb[:, 3]) | (rb[:, 1] > ra[:, 3]))
        ii, jj = ii[near], jj[near]
    if not len(ii):
        return (0.0, None, None, None)
    bound = np.maximum(ends_a[ii], ends_b[jj])        # max(ends_a[i], ends_b[j]), each pair's, as floats are
    pairs, bounds = list(zip(ii.tolist(), jj.tolist())), bound.tolist()
    if np.isnan(bound).any():                         # never (lengths), but numpy and Python order NaN apart
        first = sorted(range(len(pairs)), key=lambda k: -bounds[k])
    else:                                             # the same order: greatest bound first, ties as listed
        first = np.argsort(-bound, kind="stable").tolist()

    own_a, own_b = {}, {}               # each piece's ends, and how far along itself each lies, worked once

    def own(pieces, memo, i):
        got = memo.get(i)
        if got is None:
            piece = pieces[i][0]
            ends = _ends(piece)
            got = memo[i] = (ends, [_along(piece, x) for x in ends])
        return got

    def meetings(i, j):
        """The pair's meetings, as `_meetings` lists the candidates and `_along` places them on both pieces (a
        candidate off one piece is dropped before it is placed on the other: the same meetings, in the same order)."""
        (p, op), (q, oq) = a.pieces[i], b.pieces[j]
        ends_p, along_p = own(a.pieces, own_a, i)
        ends_q, along_q = own(b.pieces, own_b, j)
        for x, u in zip(ends_p, along_p):
            if u is not None:
                v = _along(q, x)
                if v is not None:
                    yield max(op + u, oq + v), x, (p, op), (q, oq)
        for x, v in zip(ends_q, along_q):
            if v is not None:
                u = _along(p, x)
                if u is not None:
                    yield max(op + u, oq + v), x, (p, op), (q, oq)
        for x in _crossings(p, q):
            u = _along(p, x)
            if u is not None:
                v = _along(q, x)
                if v is not None:
                    yield max(op + u, oq + v), x, (p, op), (q, oq)

    most, seen = 0.0, {}                                  # seen: each pair's meetings the first pass worked out
    for k in first:
        if bounds[k] <= most:
            break
        seen[k] = list(meetings(*pairs[k]))
        for got in seen[k]:
            most = max(most, got[0])
    if not most > 0.0:
        return (0.0, None, None, None)
    for k, (i, j) in enumerate(pairs):
        if bounds[k] >= most:
            for got in (seen[k] if k in seen else meetings(i, j)):      # the same meetings, never worked twice
                if got[0] == most:
                    return got
    raise RuntimeError("the greatest meeting not found again")       # never: the same meetings, worked the same


REACH = 1e-4                    # in: what a piece's reach box is grown by, 100 times TOL (float error is far less)


def _union_arrays(t: Tied, rows: dict | None = None) -> tuple:
    """A union's pieces as arrays, worked once per union (a point's union to one exit is set against every other
    exit's): each piece's `_box`, its offset plus its greatest `_along`, and its reach box (`_reach_box`). Kept on the
    union itself, with the pieces list it was worked from (a Tied is never changed once made). `rows`: each piece's
    (box, greatest along, reach box), remembered by the piece (the story's routes keep one, for one measure() call:
    the pieces on from a door are the same at every point)."""
    got = t.__dict__.get("_shared_arrays")
    if got is None or got[0] is not t.pieces or got[1] != len(t.pieces):
        rows = {} if rows is None else rows
        if len(rows) > ROWS_MOST:
            rows.clear()
        mine = []
        for q, _ in t.pieces:
            row = rows.get(q)
            if row is None:
                row = rows[q] = (_box(q), _most_along(q), _reach_box(q))
            mine.append(row)
        boxes = np.array([row[0] for row in mine], dtype=float).reshape(-1, 4)
        ends = np.array([o + row[1] for (_, o), row in zip(t.pieces, mine)], dtype=float)
        reach = np.array([row[2] for row in mine], dtype=float).reshape(-1, 4)
        got = (t.pieces, len(t.pieces), boxes, ends, reach)
        t.__dict__["_shared_arrays"] = got
    return got[2:]


ROWS_MOST = 1 << 18             # pieces whose rows a story's routes remember, at most (then begun again)


def _reach_box(piece) -> tuple:
    """(x0, y0, x1, y1) holding every point `_along` takes as on the piece, grown by REACH: a line's box (its points
    are within TOL of it); an arc's over its own sweep only (`_box` takes its whole circle), with twice `_on_arc`'s
    TOL / r of slack at each end, TOL across, and every quarter point the sweep may hold. Only ever larger than that
    set, so a pair whose reach boxes are apart has no point on both: no meeting. A piece that can't be bounded gets
    the whole plane."""
    if piece[0] == "line":
        (x0, y0), (x1, y1) = piece[1], piece[2]
        return min(x0, x1) - REACH, min(y0, y1) - REACH, max(x0, x1) + REACH, max(y0, y1) + REACH
    _, (cx, cy), r, a0, sweep = piece
    whole = (-math.inf, -math.inf, math.inf, math.inf)
    if not all(map(math.isfinite, (cx, cy, r, a0, sweep))) or not r > 0:
        return whole
    slack = 2 * TOL / r + 1e-9
    lo, hi = (a0, a0 + sweep) if sweep >= 0 else (a0 + sweep, a0)
    lo, hi = lo - slack, hi + slack
    if hi - lo >= 2 * math.pi:
        return whole
    far, near = r + TOL, max(r - TOL, 0.0)
    xs = [cx + far * math.cos(lo), cx + far * math.cos(hi), cx + near * math.cos(lo), cx + near * math.cos(hi)]
    ys = [cy + far * math.sin(lo), cy + far * math.sin(hi), cy + near * math.sin(lo), cy + near * math.sin(hi)]
    for k, (dx, dy) in enumerate(((1, 0), (0, 1), (-1, 0), (0, -1))):
        q = k * math.pi / 2                            # the sweep holds this quarter point (widened: never missed)
        if math.floor((hi + 1e-9 - q) / (2 * math.pi)) >= math.ceil((lo - 1e-9 - q) / (2 * math.pi)):
            xs.append(cx + far * dx)
            ys.append(cy + far * dy)
    box = (min(xs) - REACH, min(ys) - REACH, max(xs) + REACH, max(ys) + REACH)
    return box if all(map(math.isfinite, box)) else whole


def _most_along(piece) -> float:
    """The greatest `_along` a piece can give: a line's length and an arc's, by the same expressions it caps at."""
    if piece[0] == "line":
        _, a, b = piece
        return math.hypot(*(b[0] - a[0], b[1] - a[1]))
    return abs(piece[4]) * piece[2]


CELLS = 1 << 20                 # box pairs set against each other in one numpy step, at most


def _touching(a, b):
    """Each pair (i, j) of a's piece i and b's piece j whose boxes (`_box`, grown by TOL) meet, in the order of the
    two loops over a then b: the same box test, `p0 > q2 + TOL or ...`, each float sum and comparison worked by numpy
    exactly as Python works it (IEEE doubles, one rounding each), a block of a's pieces at a time."""
    ii, jj = _touching_arrays(a, b)
    for i, j in zip(ii.tolist(), jj.tolist()):
        yield i, j


def _touching_arrays(a, b):
    """`_touching`'s pairs as two arrays (a's piece indices, b's), in the same order."""
    if not a or not b:
        return np.zeros(0, dtype=np.intp), np.zeros(0, dtype=np.intp)
    return _touching_boxes(np.array([_box(p) for p, _ in a], dtype=float).reshape(-1, 4),
                           np.array([_box(q) for q, _ in b], dtype=float).reshape(-1, 4))


def _touching_boxes(all_a, boxes_b):
    """`_touching_arrays` from the pieces' boxes (`_box`, one row each)."""
    if not len(all_a) or not len(boxes_b):
        return np.zeros(0, dtype=np.intp), np.zeros(0, dtype=np.intp)
    rows = max(1, CELLS // len(boxes_b))
    found_i, found_j = [], []
    for start in range(0, len(all_a), rows):
        boxes_a = all_a[start:start + rows]
        pa, pb = boxes_a[:, None, :], boxes_b[None, :, :]
        apart = ((pa[..., 0] > pb[..., 2] + TOL) | (pb[..., 0] > pa[..., 2] + TOL) |
                 (pa[..., 1] > pb[..., 3] + TOL) | (pb[..., 1] > pa[..., 3] + TOL))
        i, j = np.nonzero(~apart)
        found_i.append(i + start)
        found_j.append(j)
    return np.concatenate(found_i), np.concatenate(found_j)


SLACK = 1e-4                   # in: how far apart two pieces' meeting ends, and their offsets, may be (float error)


def _through(t: Tied, piece, offset, start) -> Route:
    """One tied route through this piece of the union (to draw the two routes the common path took): walked back to
    the start and on to the end, piece by piece, each joined end to end with offsets adding up. Where none is found
    (never, as every piece of the union lies on a tied route): the union's own `one`."""
    ends = [(_ends(q), q, o) for q, o in t.pieces if _piece_length(q) > EPS * 1e-3]
    back, (s, _), o = [], _ends(piece), offset
    while o > SLACK:
        got = next(((q, oq) for (a, e), q, oq in ends if math.dist(e, s) <= SLACK and
                    abs(oq + _piece_length(q) - o) <= SLACK and oq < o - EPS * 1e-3), None)
        if got is None:
            return t.one
        back.append(got[0])
        s, o = _ends(got[0])[0], got[1]
    if math.dist(s, start) > SLACK:
        return t.one
    on, e, o = [], _ends(piece)[1], offset + _piece_length(piece)
    while o < t.length - SLACK:
        got = next(((q, oq) for (a, _e), q, oq in ends if math.dist(a, e) <= SLACK and abs(oq - o) <= SLACK
                    and _piece_length(q) > 0), None)
        if got is None:
            return t.one
        on.append(got[0])
        e, o = _ends(got[0])[1], got[1] + _piece_length(got[0])
    whole = _tidy(list(reversed(back)) + [piece] + on)
    return Route(sum(_piece_length(q) for q in whole), whole, (), t.one.exit_id)


# --- every tied route, fast -----------------------------------------------------------------------------------------

class _Prepared:
    """A zone's graph among its rings and door centres, built once, with each door centre's distance to every node:
    the same graph paths.py's `travel` uses, kept here with its pieces so a route's first leg is read from it."""

    def __init__(self, engine, centres):
        self.engine = engine
        engine.prepare(centres)                          # the zone's one graph (paths.py builds it for the chain)
        self.targets, self.on, self.dist, _, self.xy, self.adj, self.ids = engine._base
        self._last = None
        self._tights = (None, {})        # the last point's curves, by target: every exit's routes read the same ones

    def firsts(self, p) -> list:
        """Every way a curve from p (clear of every ring) can reach the graph: by a tangent to a ring and round it to
        the first node there, each way (length, pieces, node). Worked once per point, for every target."""
        return self.firsts_of(p, [k for k in range(len(self.on)) if self.on[k]])

    def firsts_of(self, p, ks) -> list:
        """`firsts`' ways by the rings ks alone, in the order `firsts` lists them (ring by ring, in index order), each
        ring's worked once per point (`_Leg.ways_by_ring`), whichever targets ask."""
        if self._last is None or self._last[0] != p:
            self._last = (p, {})
        memo = self._last[1]
        todo = [k for k in ks if k not in memo]
        if todo:
            e, r = self.engine, self.engine.r
            for k, ways in e.ways_by_ring(p, self.on, todo).items():
                c = (float(e.rings[k][0]), float(e.rings[k][1]))
                memo[k] = [(length, ([("line", p, q)] if q is not None else []) + [("arc", c, r, ang, sweep)], n1)
                           for length, n1, _, q, ang, sweep in ways]
        return [w for k in sorted(ks) for w in memo[k]]

    def _floors(self, t) -> np.ndarray:
        """Each ring's least distance to t from its nodes, from this graph's own copy (the one `_tight` walks;
        review round 1: never another graph the engine may be prepared with later)."""
        memo = self.__dict__.setdefault("_ring_floors", {})
        if t not in memo:
            memo[t] = _ring_floors(self.on, self.dist[t])
        return memo[t]

    def _near_firsts(self, p, t, D, straight) -> list:
        """`firsts(p)` less the rings none of whose ways can be tied for the shortest to t: a ring whose every way
        is surely longer (`_Leg.low_ways`) than a way already found plus TIE can't hold a tied one, and `_tight`
        reads no way longer than the shortest plus TIE. Rings are worked nearest first."""
        e = self.engine
        low = e.low_ways(p, self._floors(t))
        open_ = [k for k in np.argsort(low, kind="stable").tolist() if self.on[k] and math.isfinite(low[k])]
        bar, worked = straight, []
        while open_ and low[open_[0]] <= bar + TIE:
            take = [k for k in open_ if low[k] <= bar + TIE] if math.isfinite(bar) else open_[:FIRST_RINGS]
            worked += take
            taken = set(take)
            open_ = [k for k in open_ if k not in taken]
            bar = min([bar] + [length + D[n] for length, _, n in self.firsts_of(p, take)])
        return self.firsts_of(p, sorted(worked))

    def tight(self, p, t) -> Tight | None:
        """Every tied shortest curve from p (clear of every ring) to the target t, all together, as `_Leg.dist`
        measures it: straight to t, or by a tangent to a ring and round it to the first node there and on along the
        graph. Only the nodes on a tied curve are walked (each node's distance from p plus its distance to t, known
        for every node, adds up to the shortest), so a point costs what its tied curves hold, never the graph.
        Worked once per point and target: the routes to each exit ask for the same door centres from the same point
        (only the last point's are kept; a Tight is never changed once made)."""
        if self._tights[0] != exact(p):
            self._tights = (exact(p), {})
        memo, key = self._tights[1], exact(t)
        if key not in memo:
            memo[key] = self._tight(p, t)
        return memo[key]

    def _tight(self, p, t) -> Tight | None:
        D, goal = self.dist[t], self.ids[t]
        straight = math.dist(p, t) if self.engine.clear_to(p, t) else math.inf
        cands = [(lead_len + D[n], lead_len, lead, n) for lead_len, lead, n in self._near_firsts(p, t, D, straight)
                 if math.isfinite(D[n])]
        length = min([c[0] for c in cands] + [straight])
        if not math.isfinite(length):
            return None
        top = length + TIE
        pieces, seeds = [], {}
        if straight <= top and straight > EPS * 1e-3:
            pieces.append((("line", p, t), 0.0))
        for total, lead_len, lead, n in cands:
            if total > top:
                continue
            off = 0.0
            for q in lead:
                if _piece_length(q) > EPS * 1e-3:
                    pieces.append((q, off))
                off += _piece_length(q)
            seeds[n] = min(seeds.get(n, math.inf), lead_len)
        best, done = dict(seeds), set()
        heap = [(d, n) for n, d in seeds.items()]
        heapq.heapify(heap)
        while heap:
            d, u = heapq.heappop(heap)
            if u in done or d > best[u]:
                continue
            done.add(u)
            for v, w, piece in self.adj[u]:
                if d + w + D[v] > top:
                    continue
                if w > EPS * 1e-3:
                    pieces.append((piece, d))
                if d + w < best.get(v, math.inf):
                    best[v] = d + w
                    heapq.heappush(heap, (d + w, v))
        if straight <= min((c[0] for c in cands), default=math.inf):
            one = [("line", p, t)] if straight > EPS * 1e-3 else []
        else:
            _, _, lead, n = min(cands, key=lambda c: c[0])
            one = _tidy(lead + _down(self.adj, n, goal, D))
        return Tight(length, pieces, one)


def tied(routes: StoryRoutes, point, exit_id) -> Tied:
    """Every tied shortest route from a point to one exit, all together, as `routes.tied(point, [exit_id])` gives
    them, its first leg read from the zone's graph built once (the slow way where a start is joined beyond its
    passages, or sits on the line between two rooms, or opens only into the room it serves, or the clearance is
    0)."""
    p = (float(point[0]), float(point[1]))
    rooms = routes.rooms_at(p)
    if routes.r <= 0 or len(rooms) != 1 or not routes.simple(rooms[0]):
        return routes.tied(p, [exit_id])
    room, at = rooms[0], _show(p)
    wanted = routes._wanted([exit_id])
    dist, _, _ = routes._chain(wanted)
    routes._check_start(room, p, at)
    zone = routes._starts(room)[0][0]
    engine = routes._engine(zone)
    if not engine.covers(p):
        raise Stop("not_on_floor", x=at[0], y=at[1])
    cache = routes.__dict__.setdefault("_common_prepared", {})
    if zone.rooms not in cache:
        cache[zone.rooms] = _Prepared(engine, [routes.story.doors[d].centre for d in zone.doors])
    prepared = cache[zone.rooms]
    legs = []
    for d in zone.doors:
        if not math.isfinite(dist.get(d, math.inf)):
            continue
        leg = prepared.tight(p, tuple(map(float, routes.story.doors[d].centre)))
        if leg is not None:
            legs.append((leg.length + dist[d], leg, d))
    got = routes.join(legs, wanted)
    if got is None:
        raise routes._no_route(p, at, [exit_id], wanted, room)
    return got


# --- a point ---------------------------------------------------------------------------------------------------------

def at_point(routes: StoryRoutes, point) -> CommonPath:
    """The common path from a point clear of every ring (decision 5): for each pair of distinct exits, the farthest
    point the unions of their tied routes share; the least over the pairs."""
    return _at_point(routes, point, drawn=True)


def _tied_in(routes: StoryRoutes, p, exit_id, room) -> Tied:
    """`tied` for a start in this one room only (a point on the line between rooms, `_at_point`): the union of every
    tied route from p as a start in that room, as `routes.tied` works each of the point's rooms."""
    at = _show(p)
    wanted = routes._wanted([exit_id])
    dist, _, _ = routes._chain(wanted)
    routes._check_start(room, p, at)
    got = routes._tied_from_room(room, p, wanted, dist, at)
    if got is None:
        raise routes._no_route(p, at, [exit_id], wanted, room)
    return got


def _at_point(routes: StoryRoutes, point, drawn: bool) -> CommonPath:
    """`at_point`; with drawn False, without the two routes through the point where they part (`routes` left
    empty), for the story's figure, which reads the length alone: the same length, worked the same way.

    A point on the line between rooms (in two rooms or more): each room's own common path, from a start in that room
    alone, and the greatest of them (the cautious side), as `paths.travel` takes the greatest of each room's travel
    distance. Each room's is never longer than its own travel distance (its routes to the exits it reaches, never past
    the nearer), so the point's is never longer than its travel distance, which the travel figure bounds (GOD-152's
    proof). Worked across the rooms at once (each exit's tied routes taken from whichever room's are longer, an exit
    one room can't reach dropped for both), it could be: review of #606, a point in two rooms with a common path of
    57.90 ft and a travel distance of 23.95 ft (the routes from one room to the exit the other room can't reach)."""
    p = (float(point[0]), float(point[1]))
    rooms = routes.rooms_at(p)
    if len(rooms) < 2:
        return _at_point_in(routes, p, drawn, None)
    best = None
    for room in rooms:                                   # every room's stop is raised (a start in either may need it)
        got = _at_point_in(routes, p, drawn, room)
        if best is None or got.length > best.length:
            best = got
    return best


def _at_point_in(routes: StoryRoutes, p, drawn: bool, room) -> CommonPath:
    """`_at_point` from a start in this room alone (room None: in the point's only room, or none)."""
    unions, first = {}, None
    for e in sorted(routes.exits):
        try:
            unions[e] = tied(routes, p, e) if room is None else _tied_in(routes, p, e, room)
        except Stop as s:
            if s.key not in UNREACHED:
                raise
            first = first or s
    if not unions:
        raise first if first is not None else Stop("no_route", x=_show(p)[0], y=_show(p)[1], exits="any exit")
    if len(unions) == 1:                                 # one exit: the common path is the travel distance
        (e, got), = unions.items()
        return CommonPath(got.one.length, (e,), [got.one], None)
    best, rows = None, routes.__dict__.setdefault("_piece_rows", {})     # each piece's rows, for this measure()
    unclear = []                       # (what the pair's routes share, the stop): its figure is never less than that
    for e1, e2 in combinations(sorted(unions), 2):
        length, x, a, b = farthest_shared(unions[e1], unions[e2], rows)
        try:
            on = _past_dead_ends(routes, p, unions[e1], unions[e2], length if x is not None else 0.0)
        except Stop as s:
            unclear.append((length if x is not None else 0.0, s))
            continue
        if on is not None:                               # a dead end runs it on (the routes drawn whole)
            length, x, a, b = on[0], on[1], None, None
        if best is None or length < best[0]:
            best = (length, (e1, e2), x, a, b)
    # a pair whose dead ends aren't known may still not be the least: it stops the point only where no settled pair
    # is at or under what its routes share (its own figure can only be more, never less)
    for shared_at_least, s in unclear:
        if best is None or shared_at_least < best[0]:
            raise s
    length, pair, x, a, b = best
    if not drawn:
        return CommonPath(0.0 if x is None else length, pair, [], p if x is None else x)
    if x is None:                                        # they share only the start
        return CommonPath(0.0, pair, [unions[pair[0]].one, unions[pair[1]].one], p)
    if a is None:                                        # run on to the end of a dead end: the routes themselves
        return CommonPath(length, pair, [unions[pair[0]].one, unions[pair[1]].one], x)
    return CommonPath(length, pair, [_through(unions[pair[0]], a[0], a[1], p),
                                     _through(unions[pair[1]], b[0], b[1], p)], x)


# --- a dead end is one path ------------------------------------------------------------------------------------------

READING = dead_ends.WITHOUT     # the dead ends' defined reading (open question 7): a door into a room never ends one
ARC_STEP = 0.1                  # in: an arc is read against a dead end's floor as chords at most this far off it
DEAD_END_FLOOR_UNKNOWN = ("where one of its dead ends ends can't be drawn across its floor (its floor runs on "
                          "round the cut)")


@dataclass
class _DeadEndFloor:
    name: str                  # the corridor's
    floor: object              # shapely: the dead end's floor (dead_ends.DeadEnd.floor), exit doors' halves in
    open_edge: object          # where its edge is open floor
    exits: object              # the exit doors' halves on it (a route ends there, never comes in)
    box: tuple
    reach: object = None       # the floor grown by a hair (1e-6 in): a route along a wall, rounded off it, is on it

    def __post_init__(self):
        if self.reach is None:
            self.reach = self.floor.buffer(1e-6)


def dead_end_floors(routes: StoryRoutes) -> tuple:
    """The story's dead ends' floors, and what isn't worked out: [(the corridors' names, why, their floor prepared)],
    one entry per group of corridors joined together (dead_ends.Corridor.group) holding a corridor whose dead ends
    aren't worked out (dead_end_unbounded among them: a corridor none of whose points has routes along it in two
    directions, which the dead-end rule itself leaves to a person), or a dead end whose floor can't be cut off. From
    dead_ends.corridors, worked once per story's routes (routes/__init__ reads it too)."""
    got = routes.__dict__.get("_dead_end_floors")
    if got is None:
        found = corridors_of(routes)
        story = routes.story
        halves = [d.half(k) for d in story.doors.values() if d.exit_kind for k in d.face if k in story.rooms]
        floors, open_groups = [], {}

        def add(name, f, open_edge):
            near = [h for h in halves if h.intersects(f)]
            floors.append(_DeadEndFloor(name, f, open_edge, unary_union(near) if near else None, f.bounds))

        for c in found.values():
            room = story.rooms.get(c.room)
            name = room.name if room is not None else c.room
            group = c.group or frozenset([c.room])
            if c.stop and room is not None:
                open_groups.setdefault(group, c.stop)
            for d in c.dead_ends:
                f = d.floor.get(READING)
                if f is not None and not f.is_empty:
                    add(name, f, d.open_edge.get(READING))
                elif d.length.get(READING, 0.0) > 0:     # its floor can't be cut off: its corridors unknown
                    open_groups.setdefault(group, DEAD_END_FLOOR_UNKNOWN)
        unknown = []
        for group, why in open_groups.items():
            shapes = [story.rooms[m].outline for m in group if story.rooms.get(m) is not None]
            shapes += [d.half(k) for d in story.doors.values() if not d.exit_kind and all(x in group for x in d.sides)
                       for k in d.sides]
            listed = sorted(story.rooms[m].name for m in group if story.rooms.get(m) is not None)
            names = ("the corridor " if len(listed) == 1 else "the corridors ") + ", ".join(listed)
            unknown.append((names, why, shapely.prepared.prep(unary_union(shapes).buffer(SAME))))
        got = routes.__dict__["_dead_end_floors"] = (floors, unknown)
    return got


def corridors_of(routes: StoryRoutes) -> dict:
    """dead_ends.corridors for the story's routes, the rooms' own uses: worked once (routes/__init__ reads it too)."""
    got = routes.__dict__.get("_corridors")
    if got is None:
        story = routes.story
        uses = {k: r.use for k, r in story.rooms.items() if r is not None}
        got = routes.__dict__["_corridors"] = dead_ends.corridors(story, uses, routes)
    return got


def _past_dead_ends(routes, p, a: Tied, b: Tied, length) -> tuple | None:
    """Decision 5, amended 2026-11-29: a dead end is one path. Where both routes come into one dead end from its
    closed side (start in it, or come in through a door in its walls, never through where it opens on), they haven't
    parted for good until both are out of it: the common path runs on to the farther of the two points where they
    leave it (or reach their exit), never past the shorter route's exit. (length, the point it ends at), or None
    where no dead end runs it on. Two routes that both go on along a corridor whose dead ends aren't worked out stop
    (needs review): whether they part for good inside a dead end there isn't known."""
    floors, unknown = dead_end_floors(routes)
    for name, why, prepared in unknown:
        if _beyond(a, prepared, length) and _beyond(b, prepared, length):
            raise Stop("common_path_dead_ends_unknown", name=name, why=why)
    best = None
    for f in floors:
        ins = [_inside(t, f) for t in (a, b)]
        if not all(ins) or not all(_from_closed_side(p, f, got) for got in ins):
            continue
        top = max((max(ins[0], key=lambda s: s[2]), max(ins[1], key=lambda s: s[2])), key=lambda s: s[2])
        end, at = top[2] + 2 * SAME, top[3]          # 1/8 in: the cut's width (1/16 in) and the chords: never short
        short = min(a.length, b.length)
        if end > short:
            one = (a if a.length <= b.length else b).one
            end, at = short, (_ends(one.pieces[-1])[1] if one.pieces else at)
        if end > length + TOL and (best is None or end > best[0]):
            best = (end, at)
    return best


def _beyond(t: Tied, prepared, length) -> bool:
    """Whether some route of the union passes over this floor farther than `length` from the start (each piece taken
    from that far on only)."""
    for q, off in t.pieces:
        most = _most_along(q)
        if off + most <= length + TOL:
            continue
        line = _as_line(q)
        if off < length:                                 # the piece from `length` on
            line = substring(line, (length - off) * line.length / most if most > 0 else 0.0, line.length)
        if prepared.intersects(line):
            return True
    return False


def _from_closed_side(p, f: _DeadEndFloor, got) -> bool:
    """Whether a route comes onto a dead end's floor from its closed side: it starts on it, or one of its stretches
    there begins on the floor's edge away from where it opens on (through a door in its walls). A stretch going on
    from where another ended (the next piece of the route) is no way in, nor is one begun on an exit door's half (the
    route reaching its exit from outside the dead end)."""
    for i, (d0, q0, _, _) in enumerate(got):
        if d0 <= TOL:
            return True
        if any(j != i and abs(d1 - d0) <= SLACK and math.dist(q1, q0) <= SLACK for j, (_, _, d1, q1) in enumerate(got)):
            continue                                     # the route going on, piece to piece (never itself)
        where = Point(q0)
        if f.exits is not None and f.exits.distance(where) <= 2 * SAME:
            continue
        if f.open_edge is None or f.open_edge.is_empty or f.open_edge.distance(where) > 2 * SAME:
            return True
    return False


def _inside(t: Tied, f: _DeadEndFloor) -> list:
    """The union's stretches on a dead end's floor: [(travel in, point in, travel out, point out), ...]."""
    memo = t.__dict__.setdefault("_on_dead_ends", {})
    key = id(f)
    if key in memo:
        return memo[key][1]
    out = []
    for q, off in t.pieces:
        for a, pa, b, pb in _stretches(q, f):
            out.append((off + a, pa, off + b, pb))
    memo[key] = (f, out)                       # f kept: its id is never reused while the memo holds it
    return out


def _stretches(q, f: _DeadEndFloor) -> list:
    """One piece's stretches on a dead end's floor, each end's travel measured from the piece's own start: [(travel
    in, point in, travel out, point out), ...], `off + travel` giving the route's (the very sum _inside worked
    before, off + ends[k] * scale, Python working the product first). Worked once per piece and floor: the graph's
    pieces are the same for every point the story's figure samples (only the first leg differs), so a story's
    thousands of points read each of them once. Keyed by the piece's repr: every number to the bit, with its sign
    and its type, so two pieces share a key only when they are the same piece."""
    memo = f.__dict__.setdefault("_stretches", {})
    key = repr(q)
    got = memo.get(key)
    if got is None:
        got = memo[key] = _stretches_now(q, f)
    return got


def _stretches_now(q, f: _DeadEndFloor) -> list:
    out = []
    x0, y0, x1, y1 = f.box
    bx = _box(q)
    if bx[0] > x1 + TOL or x0 > bx[2] + TOL or bx[1] > y1 + TOL or y0 > bx[3] + TOL:
        return out
    line = _as_line(q)
    n = line.length
    if n <= 0:
        return out
    scale = _most_along(q) / n
    got = f.reach.intersection(line)
    for g in getattr(got, "geoms", [got]):
        if g.is_empty or g.geom_type != "LineString":
            continue
        ends = sorted((line.project(Point(c)) for c in (g.coords[0], g.coords[-1])))
        out.append((ends[0] * scale, line.interpolate(ends[0]).coords[0],
                    ends[1] * scale, line.interpolate(ends[1]).coords[0]))
    return out


def _as_line(piece) -> LineString:
    if piece[0] == "line":
        return LineString([piece[1], piece[2]])
    _, c, r, a0, sweep = piece
    step = 2 * math.acos(max(-1.0, 1 - ARC_STEP / r)) if r > ARC_STEP else math.pi / 2
    n = max(2, int(math.ceil(abs(sweep) / step)) + 1)
    return LineString([(c[0] + r * math.cos(a0 + sweep * k / (n - 1)), c[1] + r * math.sin(a0 + sweep * k / (n - 1)))
                       for k in range(n)])


# --- the story's figure ----------------------------------------------------------------------------------------------

class _Rooms:
    """The rooms farthest() walks, in an order that finds a large figure early (rooms a route can't cross first,
    the largest first; corridors and other crossable rooms last), so the triangles that can't beat it are dropped
    sooner. The order changes nothing else: every triangle is dropped only on its own proved bound."""

    def __init__(self, story, rooms):
        got = [(k, v) for k, v in story.rooms.items() if (rooms is None or k in rooms) and v is not None]
        got.sort(key=lambda kv: (kv[1].crossable, -kv[1].outline.area, kv[0]))
        self.rooms = dict(got)


class _CommonPathSampler:
    """What remote.farthest reads (`r`, `story.rooms`, `rings_for`, `travel`), with the common path as the value."""

    def __init__(self, routes: StoryRoutes, rooms=None):
        self.r, self._routes = routes.r, routes
        self.story = _Rooms(routes.story, rooms)

    def rings_for(self, room):
        return self._routes.rings_for(room)

    def plan_world(self, rid, pieces):
        """The common path isn't bounded with a piece drawn in plan alone taken as floor (remote.py)."""
        raise Stop("plan_piece_common_path",
                   **plan_piece_words([self._routes.story.rooms.get(rid)], {id(p) for p in pieces}))

    def travel(self, point, exit_ids=None):
        cache = self._routes.__dict__.setdefault("_common_values", {})
        key = (round(point[0], 9), round(point[1], 9))
        if key not in cache:
            cache[key] = _at_point(self._routes, point, drawn=False).length
        return cache[key]


def story_figure(routes: StoryRoutes, rooms=None) -> Remote:
    """The greatest common path over the story's floor (or these rooms' only), as decision 3's bound: the clear floor's
    greatest sample plus 3 in (4.5 in next to the rings), each ring cluster's greatest clear-edge sample plus 1.5 in
    plus its margin (the walk out is shared by both routes). One exit on the story: the travel figure itself."""
    if len(routes.exits) < 2:
        return farthest(_TravelOnly(routes, rooms) if rooms is not None else routes)
    if any(x is not None and getattr(x, "plan_pieces", None) for x in routes.story.rooms.values()):
        raise Stop("plan_piece_common_path",         # a piece drawn in plan alone anywhere the routes may run (its
                   **plan_piece_words(routes.story.rooms.values()))
    return farthest(_CommonPathSampler(routes, rooms))   # skeptic: a rug in an alcove the routes cross)


class _TravelOnly(_CommonPathSampler):
    def travel(self, point, exit_ids=None):
        return self._routes.travel(point, exit_ids)

    def plan_world(self, rid, pieces):
        """That room with those pieces drawn in plan alone taken as floor (remote.py)."""
        from model_measurement.routes.remote import _OneRoom, plan_routes
        return _OneRoom(plan_routes(self._routes, rid, pieces), rid)
