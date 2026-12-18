"""Dead ends and corridor widths, from the corridors' shape (decision 6 of docs/decisions/2026-11-20_route_measurement.md).

    corridors(story, uses, routes) -> {room id: Corridor(width, dead_ends, readings, stop, width_stop, ...)}

**The legs** (decision 6, amended 2026-11-22 for corridors that jog, widen, step or have alcoves). The corridors a
route may cross (rooms marked `corridor` with `lockable: false`, decision 1a) joined by passages make one floor,
turned square (a wall not at right angles: needs review). A recess, or a bump, shallower than 12 in (two equal sides
under 12 in, such as a door's recess) is filled to find the legs (a bump still narrows the width). The floor is cut
on every corner's x and y into cells; each maximal rectangle is looked at both ways: a side of it is a wall where no
floor lies beyond it, or only floor under 12 in deep; it is a leg along a way where both its sides that way are walls
for 12 in or more (its own stretch, `proper`) and where its centre line, somewhere along that stretch, is at least
half its width less 12 in from every wall (else a nearer wall lies between: the side of a wider floor). Both ways:
its longer side (a square: needs review). Every part of the floor lies in a leg or within 12 in of one. Legs along
one way that overlap with their walls within 12 in on each side are one leg, its walls the outermost (a wall
stepping by under 12 in moves no centre line). Legs at right angles cross where their centre lines do, also where
one ends within 12 in on the other's floor (its centre line runs on across); legs along one way whose walls differ
by 12 in or more (a widening, a narrowing, a jog) are joined by steps at right angles, at the ends of the stretch
both run and at each crossing in it (never inside a leg at right angles to both, nor where both end against one
wall). A centre line runs past its last crossing or step only with its own stretch there; an end with nothing
joined is a closed end only if walled across the leg's whole width. An island (a hole, or an obstruction clear of
the walls, longer than its leg is wide): needs review. One corridor has one centre line at each place (review round
1): a narrower leg's doesn't run inside a wider one it steps to; two side by side, neither inside the other, each
run to the middle of the stretch both run; two on one line are one; two parallel ones in one stretch, or a loop of
them round floor alone, need review; two edges between one pair of nodes are one (a loop of no floor, its two sides
never two ways).

**Where a dead end ends.** The centre lines make a graph. Reaching an exit means reaching, along it, a door of an
exit (`exit_kind`, by `exit_id`) in a corridor's wall (put on the centre line where it is nearest the door's centre),
or through a door between two such corridors (a straight line across it); a route through a room, or through a
corridor a route may not cross, never counts. A dead end runs along the centre lines from a closed end (an end of
the graph with no exit there) to the nearest point from which routes in two directions each reach a distinct exit
without coming back and without meeting (two routes sharing no point but where they start, so routes round a loop of
corridors that both leave it by one stretch are one way, review round 2 of EBCNYS 804.8): a point of a centre line
whose two sides so reach two distinct exits, a crossing two of whose ways do, or an exit door in the corridor itself.
A part of the corridors whose every route out runs through one point (a loop, or a stretch, beyond the one corridor
leading to it: the "lollipop") is a dead end too, from its farthest point along the centre lines (a closed end, or
the middle of a loop) to that nearest point. Where that point is a crossing, on to point C (NFPA 101 2012
A.7.5.1.5, "located at the centerline of the corridor"): along its own centre line, still out of its own stretch, to
the farthest centre line it crosses there of the crossing corridor (that leg and those joined to it by steps: a
widened corridor has two), never past an exit. No such point from a closed end: its dead end isn't bounded, needs
review.

**Open question 7.** A door into a room with another way out never ends a dead end. Where one would end it sooner,
each dead end has two named readings: without such doors (the defined value) and with them (a door into a room
whose other doors reach an exit, without coming back into these corridors, counts as a way to those exits).

**Widths.** A corridor's width is the narrowest clear width across its own legs' stretches in it: the leg's width
less what obstructions, columns and bumps block across it (each by its extent across the leg: the less favourable
side); where its floor needed a step, a leg made of several, or a centre line run on, it needs review (which
stretches give it, rather than its alcoves, isn't worked out). Each dead end is its own pair,
its length with its own least width: routes/__init__ gives the corridor one part per dead end until the branch's
`dead_end` part kind exists. A closed end is the farthest point of the real floor across the leg's whole width
(a recess filled to find the legs never moves it; walls only, so an obstruction never shortens a dead end). A dead
end's least width is one figure, the least of: the narrowest cross-section of the clear floor (the real floor less
every obstruction and hole, opened by 1/16 in so a hairline is no floor) across its legs' whole width, over its own
stretches and any recess at its closed end, cut at both ends of every slice between corner places (so a slanted or
rotated obstruction is measured at its widest); along its own stretches, at each corner, crossing or opening it
passes through, and at its mouth (where its walk last leaves a leg's own stretch before point C: none where point C
lies in one, an exit door in a corridor's wall), the true gap there: the shortest chain of free gaps from the walls
on one side of its walk to the walls on the other through the obstructions near it, the gaps added as a cut's clear
pieces are (so casework staggered on its two walls counts by the diagonal gap between; at a corner or crossing a cut
across the leg would end in open floor; never the crossing beyond its mouth, whose floor is the crossing
corridor's; where the two sides can't be told apart, the cut across the leg alone, as before this gap was
measured); at each step it walks, across the widths its two legs share there (a jog's throat); and the clear width
of each door between corridors it passes through, or by which alone it is left at its end (Gordium's reading,
docs/questions_for_architects.md 4.8; two side by side between the same places, or at its end, the narrower).
Lengths in inches.
"""

import heapq
import logging
import math
from dataclasses import dataclass, field, replace

import numpy as np
import shapely
from shapely.geometry import LineString, Point, Polygon, box
from shapely.geometry.polygon import orient
from shapely.ops import linemerge, polygonize, split, unary_union

from model_measurement.routes.floor import SAME, Story, region
from model_measurement.routes.paths import StoryRoutes, _Leg
from model_measurement.routes.stops import Stop

SHALLOW = 12.0                 # in: a recess (or a bump) shallower than this is ignored in finding the legs
MOUTH = 0.5                    # in: a dead end's gates keep the walls this far past point C's cut (its mouth's sides)
QUESTION = "door_ends_dead_end"    # open question 7: does a door into a room with another way out end a dead end?
WITHOUT, WITH = "without_door", "with_door"
# open question 13 (docs/questions_for_architects.md 4.12): a dead end round a column or an island, is its least width
# the two gaps added (Gordium's reading) or the narrower gap?
GAPS_QUESTION = "dead_end_gaps_width"
ADDED, NARROWER = "gaps_added", "narrower_gap"


@dataclass
class DeadEnd:
    start: tuple               # the closed end (plan, in)
    room: str                  # the corridor it starts in
    length: dict               # reading -> in
    width: dict                # reading -> in (the least clear width along it)
    line: dict                 # reading -> the centre line walked, [(x, y), ...] (plan, in)
    # reading -> the dead end's floor (plan, in; None: it can't be cut off where it ends): the corridors' floor cut
    # where it ends, the piece holding its closed end, with the halves of the exit doors on it (`_dead_end_floor`).
    # The common path reads it (common_path.py: two routes in one dead end haven't parted for good)
    floor: dict = field(default_factory=dict)
    # reading -> where that floor's edge is open floor (the corridor going on past where it ends), not a wall
    open_edge: dict = field(default_factory=dict)
    # the corridors' whole floor its centre lines reach (plan): the floor its own is cut from (_dead_end_floor)
    corridors_floor: object = None
    mouth: dict = field(default_factory=dict)   # reading -> where its own stretch opens onto point C's crossing
    # (plan, in), or None where it has none (point C in a corridor's own stretch): beyond, the crossing corridor's
    door: dict = field(default_factory=dict)    # reading -> whether a door between corridors' clear width is its
    # least width (Gordium's reading, docs/questions_for_architects.md 4.8: a rule failing on it needs review)
    # reading -> its least width by the narrower gap where a column or an island stands clear of both walls (each cut
    # across, each gap, by its narrowest free piece: _section_widths), in: the same as `width` where nothing does.
    # Which of the two is the law's "least width" is open (docs/questions_for_architects.md 4.12, open question 13)
    narrow: dict = field(default_factory=dict)


@dataclass
class Corridor:
    room: str
    width: float | None = None             # in, the least clear width over its legs
    width_stop: str | None = None
    dead_ends: list = field(default_factory=list)
    stop: str | None = None                # why its dead ends aren't worked out
    # the corridors joined with it (by passages, or through doors between corridors): room ids; the common path
    # holds a corridor whose dead ends aren't worked out together with these (common_path.dead_end_floors)
    group: frozenset = frozenset()
    centre_lines: list = field(default_factory=list)     # [((x, y), (x, y)), ...] plan, in

    def longest(self, reading) -> tuple:
        """The corridor's longest dead end's own pair under a reading (its length, its own least width); no dead end:
        (0, the corridor's width). Each dead end is its own pair (decision 6): routes/__init__ gives one corridor
        part per dead end."""
        mine = [d for d in self.dead_ends if d.room == self.room]
        if not mine:
            return 0.0, self.width
        top = max(mine, key=lambda d: d.length[reading])
        return top.length[reading], top.width[reading]


# --- turning a floor square -----------------------------------------------------------------------------------------

class _Frame:
    def __init__(self, angle):
        angle = (angle + math.pi / 4) % (math.pi / 2) - math.pi / 4     # a quarter turn changes nothing
        if abs(angle) <= 1e-12:
            angle = 0.0                                  # a plan drawn square stays exact (20'-0" is 20 ft)
        self.c, self.s = math.cos(angle), math.sin(angle)

    def to(self, p):
        return (p[0] * self.c + p[1] * self.s, -p[0] * self.s + p[1] * self.c)

    def back(self, p):
        return (p[0] * self.c - p[1] * self.s, p[0] * self.s + p[1] * self.c)


def _drop_collinear(pts):
    changed = True
    while changed and len(pts) > 3:
        changed = False
        for i in range(len(pts)):
            a, b, c = pts[i - 1], pts[i], pts[(i + 1) % len(pts)]
            if abs((b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])) <= 1e-9 * max(
                    math.dist(a, b) * math.dist(b, c), 1e-12) or math.dist(a, b) <= 1e-9:
                del pts[i]
                changed = True
                break
    return pts


def _square_ring(pts):
    """A ring (in the frame) made exactly square, or None: each side within 1/16 in of along x or along y, the
    sides alternating, every x and y within 1/16 in of another made one."""
    pts = _drop_collinear([tuple(p) for p in pts])
    n = len(pts)
    kinds = []
    for i in range(n):
        a, b = pts[i], pts[(i + 1) % n]
        dx, dy = abs(b[0] - a[0]), abs(b[1] - a[1])
        if dy <= SAME and dx > SAME:
            kinds.append("h")
        elif dx <= SAME and dy > SAME:
            kinds.append("v")
        else:
            return None
    merged_pts, merged_kinds = [], []
    for i in range(n):                                 # a side made of two pieces along one line: one side
        if kinds[i] == kinds[i - 1]:
            continue
        merged_pts.append(pts[i])
        merged_kinds.append(kinds[i])
    if len(merged_pts) < 4 or len(merged_pts) % 2:
        return None
    return merged_pts, merged_kinds


def _snap(values):
    values = sorted(values)
    out, group = {}, [values[0]]
    for v in values[1:]:
        if v - group[-1] <= SAME:
            group.append(v)
        else:
            for g in group:
                out[g] = sum(group) / len(group)
            group = [v]
    for g in group:
        out[g] = sum(group) / len(group)
    return out


def _square(poly, frame):
    """The polygon in the frame, exactly square (its rings' corners snapped), or None."""
    rings = []
    for ring in [poly.exterior, *poly.interiors]:
        got = _square_ring([frame.to(p) for p in list(ring.coords)[:-1]])
        if got is None:
            return None
        rings.append(got)
    xs = _snap([(p[0] + q[0]) / 2 for pts, kinds in rings for i, (p, k) in enumerate(zip(pts, kinds)) if k == "v"
                for q in [pts[(i + 1) % len(pts)]]])
    ys = _snap([(p[1] + q[1]) / 2 for pts, kinds in rings for i, (p, k) in enumerate(zip(pts, kinds)) if k == "h"
                for q in [pts[(i + 1) % len(pts)]]])
    out = []
    for pts, kinds in rings:
        n = len(pts)
        sides = []
        for i in range(n):
            p, q = pts[i], pts[(i + 1) % n]
            sides.append(("v", xs[(p[0] + q[0]) / 2]) if kinds[i] == "v" else ("h", ys[(p[1] + q[1]) / 2]))
        corners = []
        for i in range(n):                             # corner i: between side i - 1 and side i
            a, b = sides[i - 1], sides[i]
            x = a[1] if a[0] == "v" else b[1]
            y = a[1] if a[0] == "h" else b[1]
            corners.append((x, y))
        out.append(corners)
    got = Polygon(out[0], out[1:])
    return orient(got, 1.0) if got.is_valid and got.area > 0 else None


def _fill_shallow(poly):
    """The polygon with every recess and bump shallower than 12 in (two equal sides under 12 in) filled level."""
    def fill(pts):
        changed = True
        while changed and len(pts) > 4:
            changed = False
            n = len(pts)
            for i in range(n):
                v = [pts[(i + k) % n] for k in range(-1, 3)]           # v[0] .. v[3]: the sides v0v1, v1v2, v2v3
                a, b = math.dist(v[0], v[1]), math.dist(v[2], v[3])
                if a >= SHALLOW or b >= SHALLOW or abs(a - b) > SAME:
                    continue
                turn = [_turn(pts[(i + k - 1) % n], pts[(i + k) % n], pts[(i + k + 1) % n]) for k in range(-1, 3)]
                # v1, v2 turning the same way, v0 and v3 the other: a notch (recess or bump), its sides antiparallel
                if turn[1] * turn[2] > 0 and turn[0] * turn[1] < 0 and turn[3] * turn[2] < 0:
                    for idx in sorted([i % n, (i + 1) % n], reverse=True):
                        del pts[idx]
                    pts[:] = _drop_collinear(pts)
                    changed = True
                    break
        return pts

    ext = fill([tuple(p) for p in list(poly.exterior.coords)[:-1]])
    holes = [fill([tuple(p) for p in list(h.coords)[:-1]]) for h in poly.interiors]
    got = Polygon(ext, holes)
    return orient(got, 1.0)


def _turn(a, b, c) -> float:
    return (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])


# --- the legs --------------------------------------------------------------------------------------------------------

@dataclass
class _LegShape:
    rect: tuple                # x0, x1, y0, y1 (frame)
    horizontal: bool           # runs along x
    proper: list               # along intervals where both its walls are walls
    kept: tuple = (0.0, 0.0)   # the along range its centre line keeps
    family: int = -1           # legs joined by steps (one corridor widening, narrowing or jogging) share it
    members: int = 1           # how many rectangles it was made of (walls stepping by under 12 in)
    running: list = field(default_factory=list)   # along intervals where its centre line runs
    gone: list = field(default_factory=list)   # along intervals where its centre line doesn't run (a wider leg's)
    frame: object = None

    @property
    def line(self) -> float:   # the centre line's across coordinate
        x0, x1, y0, y1 = self.rect
        return (y0 + y1) / 2 if self.horizontal else (x0 + x1) / 2

    @property
    def span(self) -> tuple:   # along
        x0, x1, y0, y1 = self.rect
        return (x0, x1) if self.horizontal else (y0, y1)

    @property
    def across(self) -> tuple:
        x0, x1, y0, y1 = self.rect
        return (y0, y1) if self.horizontal else (x0, x1)

    def point(self, u) -> tuple:
        return (u, self.line) if self.horizontal else (self.line, u)

    def along(self, p) -> float:
        return p[0] if self.horizontal else p[1]


def _own(inside, i0, i1, j0, j1, nx, ny, xs, ys, horizontal) -> list:
    """The along intervals of the rectangle (cells i0..i1, j0..j1) where both its sides along `horizontal` are walls
    (its own stretch): a side is a wall where no floor lies beyond it, or only floor less than 12 in deep (a wall
    stepping back by under 12 in, a door's recess)."""
    def shallow_beyond(i, j, step):            # the floor beyond cell (i, j), the way `step`, is under 12 in deep
        k = j
        while 0 <= k + step < (ny if horizontal else nx) and (inside[i, k + step] if horizontal else
                                                                inside[k + step, i]):
            k += step
        if k == j:
            return True
        marks = ys if horizontal else xs
        edge = marks[j] if step < 0 else marks[j + 1]
        far = marks[k] if step < 0 else marks[k + 1]
        return abs(edge - far) < SHALLOW

    if horizontal:
        ok = [shallow_beyond(i, j0, -1) and shallow_beyond(i, j1 - 1, 1) for i in range(i0, i1)]
        marks = xs[i0:i1 + 1]
    else:
        ok = [shallow_beyond(j, i0, -1) and shallow_beyond(j, i1 - 1, 1) for j in range(j0, j1)]
        marks = ys[j0:j1 + 1]
    proper = []
    for k, good in enumerate(ok):
        if not good:
            continue
        if proper and abs(proper[-1][1] - marks[k]) <= 1e-9:
            proper[-1] = (proper[-1][0], marks[k + 1])
        else:
            proper.append((marks[k], marks[k + 1]))
    return proper


def _legs(poly) -> list[_LegShape]:
    """The straight stretches of a square polygon: each maximal rectangle with a stretch where both its long sides are
    walls (its own stretch), a leg along its longer side; a square one with an own stretch both ways runs neither
    way (Stop). A maximal rectangle with no own stretch (two walls that never face each other across it) is no leg;
    every part of the floor must lie in some leg (else Stop). Then legs side by side whose walls differ by less than
    12 in on each side (a wall stepping in or out by under 12 in) are one leg: its walls the outermost, its own
    stretches theirs together."""
    xs = sorted({round(x, 9) for ring in [poly.exterior, *poly.interiors] for x, _ in ring.coords})
    ys = sorted({round(y, 9) for ring in [poly.exterior, *poly.interiors] for _, y in ring.coords})
    nx, ny = len(xs) - 1, len(ys) - 1
    cx = np.array([(xs[i] + xs[i + 1]) / 2 for i in range(nx)])
    cy = np.array([(ys[j] + ys[j + 1]) / 2 for j in range(ny)])
    gx, gy = np.meshgrid(cx, cy, indexing="ij")
    inside = shapely.contains_xy(poly, gx, gy)                  # inside[i, j]
    rects = []
    for j0 in range(ny):
        col = np.ones(nx, dtype=bool)
        for j1 in range(j0 + 1, ny + 1):
            col &= inside[:, j1 - 1]
            if not col.any():
                break
            i = 0
            while i < nx:
                if not col[i]:
                    i += 1
                    continue
                i0 = i
                while i < nx and col[i]:
                    i += 1
                i1 = i
                down = j0 > 0 and inside[i0:i1, j0 - 1].all()
                up = j1 < ny and inside[i0:i1, j1].all()
                if not (down or up):
                    rects.append((i0, i1, j0, j1))
    out, covered = [], np.zeros_like(inside)
    for i0, i1, j0, j1 in rects:
        x0, x1, y0, y1 = xs[i0], xs[i1], ys[j0], ys[j1]
        w, h = x1 - x0, y1 - y0
        # the way(s) its two walls face each other over 12 in or more (less is a door's lip or a wall's end), with no
        # nearer wall between them
        got = [_LegShape((x0, x1, y0, y1), hz, own) for hz in (True, False)
               for own in [_own(inside, i0, i1, j0, j1, nx, ny, xs, ys, hz)] if any(q - p >= SHALLOW for p, q in own)]
        got = [g for g in got if _faces(poly, g)]
        if len(got) == 2:
            if abs(w - h) <= SAME:
                raise Stop("corridor_not_legs", why=f"a part of it {_ft(w)} ft square runs neither way")
            got = [g for g in got if g.horizontal == (w > h)]
        if not got:
            continue                                        # no two walls face each other across it: no leg
        leg = got[0]
        covered[i0:i1, j0:j1] = True
        out.append(leg)
    if (inside & ~covered).any():                          # a corner of floor in no leg: within 12 in of one (a lip,
        near = unary_union([box(m.rect[0], m.rect[2], m.rect[1], m.rect[3]) for m in out]).buffer(
            SHALLOW, join_style=2)                         # a wall's end), else not worked out
        for i, j in zip(*np.nonzero(inside & ~covered)):
            if not near.covers(box(xs[i], ys[j], xs[i + 1], ys[j + 1])):
                raise Stop("corridor_not_legs", why="a part of it lies between no two walls facing each other")
    return _bundle(out)


def _islands(members, frame, legs) -> None:
    """A hole, or an obstruction clear of every wall, longer than the leg holding it is wide: the corridor runs round
    both sides of it, two passages the legs' centre lines don't follow (Stop). A column or a table narrower than
    that is in the way, never an island: it narrows the width."""
    for m in members:
        walls = m.outline.boundary
        for o in [*m.holes, *[o for o in m.obstructions if o.distance(walls) > SAME]]:
            x0, y0, x1, y1 = Polygon([frame.to(c) for c in o.exterior.coords]).bounds
            mid = ((x0 + x1) / 2, (y0 + y1) / 2)
            held = [leg for leg in legs if _in_rect(leg, mid)]
            if held and max(x1 - x0, y1 - y0) > min(leg.across[1] - leg.across[0] for leg in held) + SAME:
                raise Stop("corridor_not_legs", why="it runs round both sides of an island (a hole, or an obstruction "
                                                    "clear of the walls, longer than the corridor is wide)")


def _faces(poly, leg) -> bool:
    """Whether the leg's two walls face each other across it: somewhere along its own stretch its centre line is at
    least half its width, less 12 in, from every wall (else a nearer wall lies between them and the rectangle is the
    side of a wider floor, never a stretch of corridor)."""
    w0, w1 = leg.across
    need = (w1 - w0) / 2 - SHALLOW
    if need <= 0:
        return True
    near = poly.boundary.buffer(need, quad_segs=16)
    for p, q in leg.proper:
        line = LineString([leg.point(p), leg.point(q)])
        if line.difference(near).length > SAME:
            return True
    return False


def _bundle(legs) -> list[_LegShape]:
    """Legs along one line whose walls differ by less than 12 in on each side, overlapping along: one leg (a step in
    or out of a wall shallower than 12 in moves no centre line, as a recess under 12 in moves none)."""
    top = list(range(len(legs)))

    def find(k):
        while top[k] != k:
            top[k] = top[top[k]]
            k = top[k]
        return k

    for i, a in enumerate(legs):
        for j in range(i + 1, len(legs)):
            b = legs[j]
            if a.horizontal != b.horizontal:
                continue
            if min(a.span[1], b.span[1]) - max(a.span[0], b.span[0]) <= SAME:
                continue
            if abs(a.across[0] - b.across[0]) < SHALLOW and abs(a.across[1] - b.across[1]) < SHALLOW:
                top[find(i)] = find(j)
    groups = {}
    for k in range(len(legs)):
        groups.setdefault(find(k), []).append(legs[k])
    out = []
    for members in groups.values():
        if len(members) == 1:
            out.append(members[0])
            continue
        lo, hi = min(m.span[0] for m in members), max(m.span[1] for m in members)
        w0, w1 = min(m.across[0] for m in members), max(m.across[1] for m in members)
        if any(m.across[0] - w0 >= SHALLOW or w1 - m.across[1] >= SHALLOW for m in members):
            raise Stop("corridor_not_legs", why="the walls of one of its stretches step by 12 in or more in all")
        hz = members[0].horizontal
        rect = (lo, hi, w0, w1) if hz else (w0, w1, lo, hi)
        proper = []
        for p, q in sorted(iv for m in members for iv in m.proper):
            if proper and p <= proper[-1][1] + 1e-9:
                proper[-1] = (proper[-1][0], max(proper[-1][1], q))
            else:
                proper.append((p, q))
        out.append(_LegShape(rect, hz, proper, members=len(members)))
    return out


def _ft(x) -> str:
    return f"{x / 12:.2f}".rstrip("0").rstrip(".")


def _overlap(a: _LegShape, b: _LegShape) -> float:
    ax0, ax1, ay0, ay1 = a.rect
    bx0, bx1, by0, by1 = b.rect
    return max(0.0, min(ax1, bx1) - max(ax0, bx0)) * max(0.0, min(ay1, by1) - max(ay0, by0))


def _joins(legs, floor) -> tuple:
    """How the legs' centre lines meet. Crossings: (i, j, point) for two legs at right angles that overlap, their
    centre lines crossing there (Stop if they don't). Steps: (i, j, lo, hi) for two legs along one way that overlap
    or meet end to end (a widening, a narrowing or a jog): their centre lines are joined at right angles, at the ends
    of the stretch [lo, hi] where both run and at every crossing of either inside it."""
    crossings, steps = [], []
    for i, a in enumerate(legs):
        for j in range(i + 1, len(legs)):
            b = legs[j]
            if a.horizontal == b.horizontal:
                lo, hi = max(a.span[0], b.span[0]), min(a.span[1], b.span[1])
                touch = min(a.across[1], b.across[1]) - max(a.across[0], b.across[0])
                if hi - lo >= -SAME and touch > SAME and (hi - lo > SAME or touch > SAME):
                    steps.append((i, j, min(lo, hi), max(lo, hi)))
                continue
            h, v = (a, b) if a.horizontal else (b, a)
            x, y = v.line, h.line
            if _overlap(a, b) <= SAME * SAME:
                # an end opening, within 12 in (past a lip or a wall's end), on the other leg: its centre line runs on
                # straight across that floor to the other's
                for k, (p, q) in ((0, (v, h)), (1, (h, v))):
                    run = _run_on(floor, p, q)
                    if run is not None:
                        crossings.append((i, j, (x, y)))
                        break
                continue
            if not (h.span[0] - SAME <= x <= h.span[1] + SAME and v.span[0] - SAME <= y <= v.span[1] + SAME):
                raise Stop("corridor_not_legs", why="two of its stretches meet without their centre lines crossing")
            crossings.append((i, j, (x, y)))
    return crossings, steps


def _run_on(floor, p: _LegShape, q: _LegShape):
    """Where p's centre line, run on straight past an end of p's rectangle, crosses q's (q at right angles to p): only
    when that end opens on floor reaching q's rectangle within 12 in, q's span holds p's line, and the run lies on the
    floor; else None."""
    lo, hi = q.across                     # where q's rectangle lies along p
    if not (q.span[0] - SAME <= p.line <= q.span[1] + SAME):
        return None
    for end, way in ((0, -1), (1, 1)):
        u = p.span[end]
        gap = (lo - u) if way > 0 else (u - hi)
        if not (-SAME <= gap <= SHALLOW + SAME) or _walled(floor, p, u, way):
            continue
        target = q.line
        run = LineString([p.point(u), p.point(target)])
        if floor.buffer(SAME).covers(run):
            return target
    return None


def _find(top, k) -> int:
    while top[k] != k:
        top[k] = top[top[k]]
        k = top[k]
    return k


def _step_passes_none(g, a, b, scope) -> None:
    """A step from node a to node b passing a third place of this floor (within 1/16 in): needs review (it would join
    centre lines the step doesn't, or close a loop of no area)."""
    seg = LineString([g.xy[a], g.xy[b]])
    if any(n not in (a, b) and seg.distance(Point(g.xy[n])) <= SAME for n in scope):
        raise Stop("corridor_not_legs", why="a step between two of its centre lines passes a third")


def _every_place_on_a_line(g, scope) -> None:
    """Every place of this floor joined to anything lies on a centre line (an edge of some leg); one reached by steps
    or doors alone: needs review."""
    for n in scope:
        if g.adj[n] and not any(g.edges[k][3] is not None for k in g.adj[n]):
            raise Stop("corridor_not_legs", why="a step of its centre lines ends on none")


def _less(intervals, out) -> list:
    """The intervals with every interval of `out` taken away (pieces under 1/16 in dropped)."""
    got = []
    for a, b in intervals:
        pieces = [(a, b)]
        for c, d in out:
            pieces = [q for x, y in pieces for q in ((x, min(y, c)), (max(x, d), y)) if q[1] - q[0] > SAME]
        got += pieces
    return got


def _in_rect(leg, p) -> bool:
    x0, x1, y0, y1 = leg.rect
    return x0 - SAME <= p[0] <= x1 + SAME and y0 - SAME <= p[1] <= y1 + SAME


def _proper_in(leg, a, b) -> float:
    return sum(max(0.0, min(b, q) - max(a, p)) for p, q in leg.proper)


# --- the graph -------------------------------------------------------------------------------------------------------

class _Graph:
    def __init__(self):
        self.xy, self.edges, self.adj = [], [], []     # edges: (u, v, length, leg index or None, (a, b) along)
        self.steps = {}                                # edge id -> (leg i, leg j, along): a step between two legs
        self.doors = {}                                # edge id -> clear width (in): a door between two corridors
        self.door_mid = {}                             # edge id -> the door's centre (plan, in)
        self.door_ids = {}                             # edge id -> [ids of the doors between two corridors it crosses]

    def node(self, p) -> int:
        for k, q in enumerate(self.xy):
            if math.dist(p, q) <= SAME:
                return k
        self.xy.append(tuple(p))
        self.adj.append([])
        return len(self.xy) - 1

    def edge(self, u, v, leg, along) -> bool:
        """Join u and v (False, and nothing added, where they are one node or already joined: two edges between one
        pair of nodes would be a loop of no floor, its two sides read as two ways)."""
        if u == v or any(v in self.edges[k][:2] for k in self.adj[u]):
            return False
        k = len(self.edges)
        self.edges.append((u, v, math.dist(self.xy[u], self.xy[v]), leg, along))
        self.adj[u].append(k)
        self.adj[v].append(k)
        return True

    def component(self, start) -> set:
        seen, stack = {start}, [start]
        while stack:
            n = stack.pop()
            for k in self.adj[n]:
                u, v = self.edges[k][:2]
                w = v if u == n else u
                if w not in seen:
                    seen.add(w)
                    stack.append(w)
        return seen


def _apart(g: _Graph, att: dict, from_node=None, from_edge=None) -> bool:
    """Whether two routes, sharing no point but where they start, reach two distinct exits: from a node (each door at
    it one way), or from a point inside an edge (one route by each of its ends). A flow of two, each point of the
    centre lines and each door used once, each exit once (Menger: two such routes exist exactly where no one point,
    or one exit, lies on every route out)."""
    n_nodes = len(g.xy)
    doors = [(x, frozenset(s)) for x in range(n_nodes) for s in att.get(x, []) if s]
    exits = sorted({e for _, s in doors for e in s}, key=str)
    # nodes: x_in = 2x, x_out = 2x + 1; then the doors, the exits, the source and the sink
    d0 = 2 * n_nodes
    e0 = d0 + len(doors)
    src, sink = e0 + len(exits), e0 + len(exits) + 1
    cap = {}
    graph = [[] for _ in range(sink + 1)]

    def arc(a, b, c=1):
        if (a, b) not in cap:
            cap[(a, b)] = 0
            cap.setdefault((b, a), 0)
            graph[a].append(b)
            graph[b].append(a)
        cap[(a, b)] += c
    for x in range(n_nodes):
        arc(2 * x, 2 * x + 1, 2 if x == from_node else 1)
    for k, (u, v, *_) in enumerate(g.edges):
        if k == from_edge or u == v:
            continue
        arc(2 * u + 1, 2 * v)
        arc(2 * v + 1, 2 * u)
    exit_at = {e: e0 + i for i, e in enumerate(exits)}
    for i, (x, s) in enumerate(doors):
        arc(2 * x + 1, d0 + i)
        for e in s:
            arc(d0 + i, exit_at[e])
    for e in exits:
        arc(exit_at[e], sink)
    if from_node is not None:
        arc(src, 2 * from_node, 2)
    else:
        u, v = g.edges[from_edge][:2]
        if u == v:
            return False
        arc(src, 2 * u)
        arc(src, 2 * v)
    flow = 0
    while flow < 2:
        came, queue = {src: None}, [src]
        for a in queue:
            for b in graph[a]:
                if b not in came and cap[(a, b)] > 0:
                    came[b] = a
                    queue.append(b)
            if sink in came:
                break
        if sink not in came:
            return False
        b = sink
        while came[b] is not None:
            a = came[b]
            cap[(a, b)] -= 1
            cap[(b, a)] += 1
            b = a
        flow += 1
    return True


def ends_of(g: _Graph, att: dict) -> tuple:
    """(node_end, edge_end): where a dead end may end (_apart) under these attachments."""
    return ([_apart(g, att, from_node=n) for n in range(len(g.xy))],
            [_apart(g, att, from_edge=k) for k in range(len(g.edges))])


def _farthest_points(g: _Graph, att: dict) -> list:
    """Where a dead end starts that is no closed end: each place beyond the points where a dead end may end at which
    the shortest routes back to them meet (the far side of a loop reached by one stretch, the lollipop's head: inside
    an edge, which is cut in two there, or at a node all of whose ways lead back), every loop's own, never only the
    farthest of a part (review round 1: a narrow loop beside a longer, wider branch was missed). And, for a part of
    the corridors from which no point is reached where a dead end may end, and which has no closed end (a loop with
    one exit, or none), one of its nodes: its dead end is unbounded (needs review), never none. A tree of corridors
    gives none: its farthest points are its closed ends, already measured from."""
    node_end, edge_end = ends_of(g, att)
    sources = {n for n in range(len(g.xy)) if node_end[n]}
    sources |= {n for k, (u, v, *_) in enumerate(g.edges) if edge_end[k] for n in (u, v)}
    dist = {n: 0.0 for n in sources}
    heap = [(0.0, n) for n in sources]
    while heap:
        d, n = heapq.heappop(heap)
        if d > dist[n]:
            continue
        for k in g.adj[n]:
            u, v, w = g.edges[k][:3]
            m = v if u == n else u
            if d + w < dist.get(m, math.inf):
                dist[m] = d + w
                heapq.heappush(heap, (d + w, m))
    out, seen = [], set(sources)
    for n in range(len(g.xy)):                   # a part reaching no end: unbounded where it has no closed end
        if n in seen or n in dist:
            continue
        stack, mine = [n], {n}
        seen.add(n)
        while stack:
            x = stack.pop()
            for k in g.adj[x]:
                u, v = g.edges[k][:2]
                y = v if u == x else u
                if y not in seen:
                    seen.add(y)
                    mine.add(y)
                    stack.append(y)
        if not any(len(g.adj[x]) == 1 and not att.get(x) for x in mine):   # no closed end (an exit's is none)
            out.append((min(mine), 0.0))
    cuts = []
    for k, (u, v, w, *_) in enumerate(g.edges):  # the shortest routes back meet inside it
        if u in dist and v in dist and u != v and abs(dist[u] - dist[v]) < w - SAME and not edge_end[k]:
            cuts.append((k, (dist[u] + dist[v] + w) / 2 - dist[u]))
    for n in dist:                               # the shortest routes back meet at a node: two or more lead back
        if n in sources or len(g.adj[n]) < 2:   # from it, a branch on beyond it or not (rounds 2 and 3)
            continue
        back = [k for k in g.adj[n] if (m := g.edges[k][1] if g.edges[k][0] == n else g.edges[k][0]) in dist
                and abs(dist[m] + g.edges[k][2] - dist[n]) <= SAME]
        if len(back) >= 2:
            out.append((n, 0.0))
    for k, along in cuts:
        u, v, w, leg = g.edges[k][:4]
        if leg is None and k not in g.steps:     # inside a door between two corridors: on no floor; its farther end
            far = u if dist[u] >= dist[v] else v     # (review round 2), with the rest of the way to the door's
            out.append((far, (dist[u] + dist[v] + w) / 2 - dist[far]))   # middle, the true far point (round 3)
            continue
        t = along / w
        p = tuple(g.xy[u][i] + t * (g.xy[v][i] - g.xy[u][i]) for i in range(2))
        out.append((_split(g, k, p, t), 0.0))
    return out


def _other_way(g: _Graph, start: int, first: int, node_end, edge_end) -> list:
    """From a loop's far point, the edges of the shortest way back to where a dead end may end that leaves it by the
    edge `first` (and never comes back through it): one side of the loop, [] where there is none (a branch)."""
    ends = {n for n in range(len(g.xy)) if node_end[n]} | {
        n for k, (u, v, *_) in enumerate(g.edges) if edge_end[k] for n in (u, v)}
    dist, came, heap = {start: 0.0}, {start: None}, [(0.0, start)]
    while heap:
        d, n = heapq.heappop(heap)
        if d > dist[n]:
            continue
        if n in ends:
            out = []
            while came[n] is not None:
                k = came[n]
                out.append(k)
                u, v = g.edges[k][:2]
                n = u if v == n else v
            return out
        for k in g.adj[n]:
            if n == start and k != first:
                continue
            u, v, w = g.edges[k][:3]
            m = v if u == n else u
            if d + w < dist.get(m, math.inf):
                dist[m], came[m] = d + w, k
                heapq.heappush(heap, (d + w, m))
    return []


def _split(g: _Graph, k: int, p, t) -> int:
    """Edge k cut in two at p (a fraction t from its first node), its leg and along range shared out: the new node."""
    u, v, w, leg, (a, b) = g.edges[k]
    n = len(g.xy)
    g.xy.append(tuple(p))
    g.adj.append([])
    g.edges[k] = (u, n, w * t, leg, (a, a + t * (b - a)))
    g.adj[v].remove(k)
    g.adj[n].append(k)
    j = len(g.edges)
    g.edges.append((n, v, w * (1 - t), leg, (a + t * (b - a), b)))
    g.adj[n].append(j)
    g.adj[v].append(j)
    if k in g.steps:
        g.steps[j] = g.steps[k]
    return n


def _dead_ends(g: _Graph, att: dict, starts=None) -> dict:
    """{start node: (length, [edge ids walked]) or None (no point from it ends it)} under these attachments: each
    closed end, and each of `starts` (_farthest_points: a loop's farthest point)."""
    ends, starts = {}, starts or {}
    node_end, edge_end = ends_of(g, att)
    for leaf in range(len(g.xy)):
        if leaf not in starts and (len(g.adj[leaf]) != 1 or att.get(leaf)):
            continue
        dist, came = {leaf: 0.0}, {leaf: None}
        heap = [(0.0, leaf)]
        while heap:
            d, n = heapq.heappop(heap)
            if d > dist[n]:
                continue
            for k in g.adj[n]:
                u, v, w = g.edges[k][:3]
                m = v if u == n else u
                if d + w < dist.get(m, math.inf):
                    dist[m], came[m] = d + w, k
                    heapq.heappush(heap, (d + w, m))
        best = None
        for n, d in dist.items():
            if node_end[n] and (best is None or d < best[0]):
                best = (d, n)
        for k, (u, v, *_) in enumerate(g.edges):
            if edge_end[k]:
                for n in (u, v):
                    if n in dist and (best is None or dist[n] < best[0]):
                        best = (dist[n], n)
        if best is None:
            ends[leaf] = None
            continue
        walked, n = [], best[1]
        while came[n] is not None:
            k = came[n]
            walked.append(k)
            u, v = g.edges[k][:2]
            n = u if v == n else v
        ends[leaf] = (best[0] + starts.get(leaf, 0.0), list(reversed(walked)))
        if leaf in starts and len(g.adj[leaf]) >= 2 and walked:
            # a loop's far point: every other way back from it too, so the least width is the whole loop's (review
            # rounds 1 and 3: where three ways meet, each)
            others = [k for first in g.adj[leaf] if first != walked[-1]
                      for k in _other_way(g, leaf, first, node_end, edge_end)]
            ends[leaf] = ends[leaf] + (others,)
    return ends


# --- widths ---------------------------------------------------------------------------------------------------------

def _clear(leg: _LegShape, a, b, blocks) -> float:
    """The least clear width across the leg between along a and b: its width less what the blocks cover across it
    there (each block by its extent across the leg, the less favourable side)."""
    w0, w1 = leg.across
    mine = []
    for x0, y0, x1, y1 in blocks:
        u0, u1, v0, v1 = (x0, x1, y0, y1) if leg.horizontal else (y0, y1, x0, x1)
        v0, v1 = max(v0, w0), min(v1, w1)
        if u1 > a and u0 < b and v1 > v0:
            mine.append((max(u0, a), min(u1, b), v0, v1))
    if not mine:
        return w1 - w0
    marks = sorted({a, b, *[m[0] for m in mine], *[m[1] for m in mine]})
    least = w1 - w0
    for p, q in zip(marks, marks[1:]):
        if q - p <= 1e-9:
            continue
        spans = sorted((v0, v1) for u0, u1, v0, v1 in mine if u0 < q and u1 > p)
        blocked, end = 0.0, w0
        for v0, v1 in spans:
            if v0 - end < SAME:            # a hairline gap (to a wall or between blocks) is no floor
                v0 = min(v0, end)
            if v1 > end:
                blocked += v1 - max(v0, end)
                end = v1
        if 0 < w1 - end < SAME:
            blocked += w1 - end
        least = min(least, w1 - w0 - blocked)
    return least


def _section_width(clear, leg, a, b) -> float:
    """The narrowest cross-section of the clear floor (the real floor less every obstruction and hole) across the
    leg's whole width between along a and b: sliced between each pair of corner places along the axis (of the
    walls, the recesses, the obstructions and the holes there), each slice's clear width across (its free pieces
    added), the least of them."""
    return _section_widths(clear, leg, a, b)[0]


def _section_widths(clear, leg, a, b) -> tuple:
    """(_section_width, the same with each cut's narrowest free piece instead of its pieces added): where a column
    or an island stands clear of both walls, a cut across has two free pieces, and which counts as the dead end's
    least width, the two gaps added or the narrower gap, is open (docs/questions_for_architects.md 4.12, open
    question 13 of docs/decisions/2026-11-20_route_measurement.md: RT-15, a 20 ft dead end round a 2 ft column read
    18 ft, and passed exception 3 at 44 ft by that reading alone). A cut of one piece gives the same either way."""
    w0, w1 = leg.across
    lo, hi = min(a, b), max(a, b)
    if hi - lo <= 1e-9:
        return math.inf, math.inf
    band = box(lo, w0, hi, w1) if leg.horizontal else box(w0, lo, w1, hi)
    piece = clear.intersection(band)
    marks = {lo, hi}
    for g in getattr(piece, "geoms", [piece]):
        if g.is_empty or not hasattr(g, "exterior"):
            continue
        for ring in [g.exterior, *g.interiors]:
            marks |= {leg.along(c) for c in ring.coords if lo <= leg.along(c) <= hi}
    marks = sorted(marks)
    least = narrow = math.inf
    for p, q in zip(marks, marks[1:]):
        if q - p <= 1e-9:
            continue
        # within a slice every edge is straight, so the clear width changes linearly along it and is least at one of
        # its ends: cut just inside each end (a cut exactly on a mark can run along an edge), and at the middle
        # (each free piece's length is linear along the slice too: the narrowest piece is least at an end as well)
        d = min(1e-6, (q - p) / 4)
        for m in (p + d, (p + q) / 2, q - d):
            cut = LineString([(m, w0 - 1), (m, w1 + 1)] if leg.horizontal else [(w0 - 1, m), (w1 + 1, m)])
            got = cut.intersection(piece)
            least = min(least, got.length)
            lines = [g for g in getattr(got, "geoms", [got]) if g.length > 1e-9]
            if len(lines) > 1:                          # (pieces end to end, split only at a vertex: one piece)
                merged = linemerge(lines)
                lines = [g for g in getattr(merged, "geoms", [merged]) if g.length > 1e-9]
            lengths = [g.length for g in lines if g.length > SAME]   # (a hairline is no floor)
            narrow = min(narrow, min(lengths) if lengths else got.length)
    return least, narrow


def _dead_end_stretches(leg, a, b) -> list:
    """The along ranges of a walked edge measured by a cut across the leg's width: the leg's own stretch (both walls
    walls), and any part beyond the leg's rectangle (a recess at the closed end)."""
    lo, hi = min(a, b), max(a, b)
    out = [(max(lo, p), min(hi, q)) for p, q in leg.proper]
    s0, s1 = leg.span
    out += [(lo, min(hi, s0)), (max(lo, s1), hi)]
    return [(p, q) for p, q in out if q - p > 1e-9]


def _open_parts(leg, a, b) -> list:
    """The along ranges of a walked edge inside the leg's rectangle where a wall of it is missing: a corner, a crossing
    or an opening the dead end passes through (casework standing there narrows it, review round 1 of 2026-11-29),
    measured by _gate: a cut across the leg's width there ends in open floor, not at a wall (review round 2: a table in
    a crossing the dead end passes through narrowed it by its own width, a false fail)."""
    lo, hi = max(min(a, b), leg.span[0]), min(max(a, b), leg.span[1])
    return _less([(lo, hi)], leg.proper) if hi - lo > SAME else []


def _beyond(end, way, across, length):
    """The floor past `end` the way `way` (a unit vector along x or y in the frame) for `length`: across `across` (a
    band: lo, hi), or everything (None)."""
    horizontal = abs(way[0]) > 0.5
    t, c = (end[0], end[1]) if horizontal else (end[1], end[0])
    a, b = sorted((t, t + (way[0] if horizontal else way[1]) * length))
    lo, hi = across if across is not None else (c - length, c + length)
    return box(a, lo, b, hi) if horizontal else box(lo, a, hi, b)


def _gate(floor, leg, p, q, path, ends) -> tuple | None:
    """_gate_of, its geometry's errors (a GEOS overlay that can't be worked out) as None: the cut across instead.
    (the gap, its narrowest free link: question 4.12's two readings)"""
    try:
        return _gate_of(floor, leg, p, q, path, ends)
    except shapely.errors.GEOSException:
        return None


def _gate_of(floor, leg, p, q, path, ends) -> tuple | None:
    """The true gap through a corner, crossing or opening a dead end walks through (along p to q of its leg, review
    round 2 of 2026-11-29, and along its own stretches, round 3): the shortest chain of free gaps from the walls
    on one side of its walk to the walls on the other, through the obstructions and holes near it (each gap
    straight across clear floor, the gaps added as a cut's clear pieces are). The walls are the real floor's,
    within the leg's width of the place (and of each obstruction there); the walk (`path`, its points on this
    floor in order, in the frame) tells the two sides apart. `ends`: what lies past each end of the path, cut
    away so that neither side runs round it: at a closed end, its end wall (the across band of its leg, beyond it
    no floor but a recess's); at point C (the path cut where the last leg's own stretch ends, or point C itself
    in a corridor's own stretch), everything beyond: the dead end's floor ends there; "door" where it leaves this
    floor by a door between corridors (the path run on along the door's line to the floor's edge, cut there: the
    door's wall is on neither side); None elsewhere (a loop's far point: nothing cut). None where the sides can't
    be told apart there (such an end near the place, the walk running through a wall or a wall's corner, turning
    back past a cut, or a branch behind a closed end): the caller keeps the cut across the leg's width alone (as
    before the gap was measured: it can read wider than the gap where casework is staggered, review round 3)."""
    w = leg.across[1] - leg.across[0]
    x0, x1, y0, y1 = (p, q, *leg.across) if leg.horizontal else (*leg.across, p, q)
    place = box(x0, y0, x1, y1)
    near = place.buffer(w, join_style=2)
    blocked = floor.floor.difference(floor.clear)
    obs = [o for o in getattr(blocked, "geoms", [blocked])
           if not o.is_empty and o.area > SAME * SAME and o.intersects(near)]
    window = unary_union([near] + [o.buffer(w, join_style=2) for o in obs])
    if window.geom_type != "Polygon":
        return None
    pts = []
    for c in path:
        if not pts or math.dist(pts[-1], c) > SAME:
            pts.append(tuple(c))
    # its floor here: the window's floor the walk is on; floor the window can't reach from it (a hall behind the
    # closed end's wall, round 4) lies beyond a wall, and is wall here
    route = LineString(pts) if len(pts) >= 2 else Point(pts[0]) if pts else None
    pieces = floor.floor.intersection(window)
    grown = pieces.buffer(SAME, join_style=2)          # (a hairline crack, float noise, never parts its floor)
    mine = unary_union([f for f in getattr(grown, "geoms", [grown]) if route is not None and f.intersects(route)])
    parted = [f for f in getattr(pieces, "geoms", [pieces]) if not f.is_empty]
    here = unary_union([f for f in parted if not mine.is_empty and f.intersects(mine)])
    away = unary_union([f for f in parted if mine.is_empty or not f.intersects(mine)])
    if here.is_empty:
        return None
    pts = []
    for c in path:
        if not pts or math.dist(pts[-1], c) > SAME:
            pts.append(tuple(c))
    if len(pts) < 2:
        return None
    bx0, by0, bx1, by1 = window.bounds
    reach = 2 * (bx1 - bx0 + by1 - by0)
    line, cuts = list(pts), []
    for first, (end, prev, cut) in ((True, (pts[0], pts[1], ends[0])), (False, (pts[-1], pts[-2], ends[1]))):
        d = (end[0] - prev[0], end[1] - prev[1])
        n = math.hypot(*d)
        way = (d[0] / n, d[1] / n)
        if min(abs(way[0]), abs(way[1])) > 1e-6:          # the walk's ends run along a leg: square in the frame
            return None
        if cut is None:
            if window.distance(Point(end)) <= SAME:      # it leaves this floor (a door) at the place
                return None
        else:                                          # past point C: from just beyond it (the walls meeting the
            # past point C from just beyond it (the walls meeting the mouth line kept); a closed end's and a door's
            # from a hair inside the floor (round 4: float noise left a hairline of wall across the end, joining the
            # two sides, and the gap gave up)
            at = ((end[0] + way[0] * MOUTH, end[1] + way[1] * MOUTH) if cut == "all"
                  else (end[0] - way[0] * SAME, end[1] - way[1] * SAME))
            bands = cut[1] if isinstance(cut, tuple) and cut and cut[0] == "doors" else [None if cut == "all" else cut]
            gone = unary_union([_beyond(at, way, b, reach) for b in bands])
            inner = gone.buffer(-2 * SAME)
            if any(inner.contains(Point(c)) for c in pts) or inner.intersection(place).area > SAME * SAME:
                return None                              # the walk turns back past the cut, or the place runs past it
            if cut != "all":                             # a closed end, a door: past its wall (and a recess), no floor
                deep = (end[0] + way[0] * (SHALLOW + SAME), end[1] + way[1] * (SHALLOW + SAME))
                if unary_union([_beyond(deep, way, b, reach) for b in bands]).intersection(window).intersection(
                        here).area > SAME * SAME:
                    return None
            cuts.append(gone)
        far = (end[0] + way[0] * reach, end[1] + way[1] * reach)
        if first:
            line.insert(0, far)
        else:
            line.append(far)
    for gone in cuts:
        window = window.difference(gone)
    if window.geom_type != "Polygon":
        return None
    walk = LineString(line)
    walls = window.difference(floor.floor)             # (the floor unclipped: no hairline left at the window's edge)
    if not away.is_empty:                              # (cut as the window is)
        walls = unary_union([walls, away.intersection(window)])
    if walk.intersection(walls.buffer(-SAME, join_style=2)).length > SAME:   # its centre lines run through a wall
        return None                                    # (along a wall's face is no crossing: a jog's step)
    parts = [g for g in getattr(split(window, walk), "geoms", []) if g.area > SAME * SAME]
    if len(parts) != 2:
        return None
    sides = [walls.intersection(part) for part in parts]
    sides = [unary_union([g for g in getattr(s, "geoms", [s]) if g.area > SAME * SAME]) for s in sides]
    # (only a side's walls with area: where the walk runs along a wall's face, the face line alone falls on the far side)
    if any(s.is_empty or s.area <= SAME * SAME for s in sides) or sides[0].distance(sides[1]) <= SAME:
        return None                                    # one side has no wall, or the walk runs through a corner
    pieces = sides + [o for o in (o.intersection(window) for o in obs) if not o.is_empty]
    best, done, heap, prev = {0: 0.0}, set(), [(0.0, 0)], {}
    while heap:
        d, i = heapq.heappop(heap)
        if i in done:
            continue
        if i == 1:                                     # and its narrowest free gap: the chain's least link that is
            links, k = [], 1                           # floor (an obstruction against a wall or another is no gap;
            while k in prev:                           # question 4.12's other reading, as _section_widths)
                links.append(pieces[prev[k]].distance(pieces[k]))
                k = prev[k]
            gaps = [x for x in links if x > SAME]
            return d, (min(gaps) if gaps else d)
        done.add(i)
        for j in range(len(pieces)):
            if j not in done:
                nd = d + pieces[i].distance(pieces[j])
                if nd < best.get(j, math.inf):
                    best[j] = nd
                    prev[j] = i
                    heapq.heappush(heap, (nd, j))
    return None


def _turn_gap(la, lb, g, nodes, next_edge, clear) -> float:
    """Where a dead end turns from leg la into leg lb (at right angles, one frame): the gap from the corner square's
    inner corner (the one between the two legs' ways on) to the nearest obstruction or hole in the square (review
    round 1: casework in a corner's outer quarter, past both centre lines, was in no cut); inf where there is none,
    or the legs aren't at right angles in one frame. Kept only where a gate couldn't be worked out (_gate: None)."""
    if la.horizontal == lb.horizontal or la.frame is not lb.frame:
        return math.inf
    xa, ya = (lb.across, la.across) if la.horizontal else (la.across, lb.across)
    square = box(xa[0], ya[0], xa[1], ya[1])
    blocked = square.difference(clear).buffer(-SAME / 2, join_style=2).buffer(SAME / 2, join_style=2)
    if blocked.is_empty or blocked.area <= 1e-6:       # (a hairline sliver is no obstruction: round 4)
        return math.inf
    came, turn = nodes
    u, v = g.edges[next_edge][:2]
    on = v if u == turn else u
    pa, pb = la.frame.to(g.xy[came]), la.frame.to(g.xy[on])
    corners = [(xa[i], ya[j]) for i in (0, 1) for j in (0, 1)]
    inner = min(corners, key=lambda c: math.dist(c, pa) + math.dist(c, pb))
    return Point(inner).distance(blocked)


def _floor_of_edge(g, k, floor_of):
    """The floor an edge lies on: its leg's, a step's first leg's; None for a door between corridors."""
    li = g.edges[k][3]
    if li is not None:
        return floor_of.get(li)
    if k in g.steps:
        return floor_of.get(g.steps[k][0])
    return None


def _mouth(legs, g, walked, nodes) -> tuple:
    """(the edges past the mouth, the mouth: (index in walked, leg, along, toward), (index, None, None, None) where
    the walk enters point C's corridor through a door, or None). The mouth is where the walk enters the corridor
    point C lies in, the crossing corridor (round 1 of the least width: its floor is that corridor's, an obstruction
    there no narrowing of the dead end): the rectangles of the legs at right angles to the walk's last that cross
    there (and those stepping from them), or, where the walk runs along that corridor to point C, of its own last leg
    (round 2). None where point C lies in the last leg's own stretch with nothing crossing there (an exit door in a
    corridor's wall, a point of its centre line): the whole run its own (round 2: a run along a corridor to an exit
    door in its wall was left out). Everything the walk passes before it is the dead end's own, a hall it crosses and
    an opening on the way included (round 4: the floor from the last own stretch to point C was all left out)."""
    if nodes is None or not walked:
        return set(), None
    li_last = g.edges[walked[-1]][3]
    if li_last is None:                                # it ends through a door: nothing past it but the door's
        return set(), (len(walked) - 1, None, None, None) if walked[-1] in g.doors else None
    leg_c = legs[li_last]
    end = leg_c.frame.to(g.xy[nodes[-1]])
    families = _crosses_at(g, legs, nodes[-1], li_last)
    if not families:                                   # nothing crosses at point C (an exit door, a door into a
        return set(), None                             # corridor): no mouth, all of the walk its own (a skeptic after
        # round 4: taking its last leg as point C's corridor dropped its own walk along it, a false pass)
    rects = [box(x0, y0, x1, y1) for x0, x1, y0, y1 in
             (lg.rect for lg in legs if lg.family in families and lg.frame is leg_c.frame)]
    if not rects:
        return set(), None
    inside = unary_union(rects).buffer(SAME, join_style=2)
    final = set()
    for j in range(len(walked) - 1, -1, -1):
        k = walked[j]
        li = g.edges[k][3]
        if li is None:                                 # a door or a step
            if k in g.steps:
                p0 = leg_c.frame.to(g.xy[nodes[j]])
                if inside.covers(Point(p0)):
                    final.add(k)
                    continue
            return final, (j, None, None, None)        # the corridor entered by it: up to it, the door counted
        leg = legs[li]
        if leg.frame is not leg_c.frame:
            return final, (j, None, None, None)
        p0, p1 = (leg.frame.to(g.xy[n]) for n in (nodes[j], nodes[j + 1]))
        if inside.covers(Point(p0)):
            final.add(k)
            continue
        a0, a1 = leg.along(p0), leg.along(p1)
        toward = 1 if a1 >= a0 else -1
        part = LineString([p0, p1]).intersection(inside)
        pieces = [s for s in getattr(part, "geoms", [part]) if s.geom_type == "LineString" and s.length > SAME]
        if not pieces:
            return final, (j, li, a1, toward)
        m = min((leg.along(c) for s in pieces for c in s.coords), key=lambda v: toward * v)
        return final, (j, li, m, toward)
    return set(), None                                 # all of it inside the corridor: no mouth, all its own


def _mouth_point(legs, g, walked, floors, floor_of, start_node):
    """Where the dead end's own stretch opens onto point C's crossing (_mouth), in plan; None where it has none."""
    nodes = [start_node]
    for k in walked:
        u, v = g.edges[k][:2]
        nodes.append(v if u == nodes[-1] else u if v == nodes[-1] else None)
    _, mouth = _mouth(legs, g, walked, None if None in nodes else nodes)
    if mouth is None:
        return None
    j, li, m, _ = mouth
    if li is None:                                     # through a door: where the walk reaches it, on its own floor
        return g.xy[nodes[j]]
    return floors[floor_of[li]].frame.back(legs[li].point(m))


def _least_width(legs, g, walked, floors, floor_of, start_floor, start, start_node=None, extra=(),
                 exits=None, whole=False) -> float:
    """A dead end's least width (one function, review round 5): the narrowest cross-section of the clear floor within
    the dead end's band, over its own stretches from its closed end (recess included) to its mouth, each leg with
    its own floor; the true gap along its own stretches, through each corner, crossing or opening it passes
    through and through its mouth (_gate), never the crossing beyond its mouth (point C's); the clear width of
    each door between corridors it passes through. Its mouth: where its walk last leaves a leg's own stretch,
    before point C (none where point C lies in one: an exit door in a corridor's wall, a point of its centre
    line). `walked`: its edges in order from `start_node`; `extra`: edges off that walk whose floor is its too (a
    loop's every other way back from its far point), each cut across its leg's whole width. A dead end of no
    length (or walked only in crossings): the leg it starts in. Returns it, and whether a door between corridors'
    clear width is it, and its least width by question 4.12's other reading (each cut's and gap's narrowest free
    piece: _section_widths; never more than the first)."""
    widths, exits, doors, narrow = [], exits or {}, [], []

    def cut(clear, leg, p, q):                         # a cut across: its pieces added, and its narrowest piece
        w, n = _section_widths(clear, leg, p, q)
        widths.append(w)
        narrow.append(n)
        return w

    def gap(got):                                      # a gate: (its gap, its narrowest link) or None
        if got is None:
            return None
        widths.append(got[0])
        narrow.append(got[1])
        return got[0]
    nodes = [start_node]                               # the walk's nodes, in order
    for k in walked:
        u, v = g.edges[k][:2]
        nodes.append(v if u == nodes[-1] else u if v == nodes[-1] else None)
    if None in nodes:
        nodes = None
    final, mouth = (set(), None) if whole else _mouth(legs, g, walked, nodes)   # whole: no mouth, the walk all its own

    def run(i):
        """The walk's points on edge i's floor (in its frame), up to its mouth, and what is cut past each end."""
        key = _floor_of_edge(g, walked[i], floor_of)
        lo = i
        while lo > 0 and _floor_of_edge(g, walked[lo - 1], floor_of) == key:
            lo -= 1
        hi = i
        while hi + 1 < len(walked) and _floor_of_edge(g, walked[hi + 1], floor_of) == key:
            hi += 1
        frame = floors[key].frame
        at_c = hi == len(walked) - 1
        if mouth is not None and mouth[1] is not None and mouth[0] <= hi:   # the run ends at the mouth
            j, li, m, _ = mouth
            pts = [frame.to(g.xy[n]) for n in nodes[lo:j + 1]] + [legs[li].point(m)]
            at_c = True
        else:
            pts = [frame.to(g.xy[n]) for n in nodes[lo:hi + 2]]
        first_leg = g.edges[walked[0]][3]
        start_cut = (legs[first_leg].across if lo == 0 and first_leg is not None and len(g.adj[nodes[0]]) == 1
                     else None)                        # a closed end: its end wall across its leg
        if not at_c and walked[hi + 1] in g.doors:     # it leaves this floor by a door between corridors: on along
            a, b = pts[-1], frame.to(g.xy[nodes[hi + 2]])   # the door's line to the floor's edge (its wall's face),
            d = (b[0] - a[0], b[1] - a[1])
            slant = min(abs(d[0]), abs(d[1])) > SAME   # joined to it slantwise (a door off its centre line)
            out = LineString([a, b]).intersection(floors[key].floor)   # cut there: past it the door's wall and the
            piece = next((s for s in getattr(out, "geoms", [out])          # next corridor (review round 3)
                          if s.geom_type == "LineString" and Point(a).distance(s) <= SAME), None)
            if piece is not None:                      # (none: the door's node is on the wall's face already)
                far = max(piece.coords, key=lambda c: math.dist(c, a))
                if math.dist(far, a) > SAME:
                    if slant:                          # a slant through the floor: the sides not told apart
                        return pts, (start_cut, None)
                    pts.append(tuple(far))
            if slant and len(pts) >= 2:                # on the wall's face: on along its last stretch, into the door
                d = (pts[-1][0] - pts[-2][0], pts[-1][1] - pts[-2][1])
            k = walked[hi + 1]                         # across the door's own clear width only, where it stands
            half = g.doors[k] / 2                      # (round 4: the whole side wall cut away left one side with no
            mid = frame.to(g.door_mid[k]) if k in g.door_mid else pts[-1]   # wall)
            across = 0 if abs(d[1]) >= abs(d[0]) else 1
            if abs(mid[across] - pts[-1][across]) > half:   # the walk's line misses the doorway: not told apart
                return pts, (start_cut, None)
            return pts, (start_cut, (mid[across] - half, mid[across] + half))
        if at_c and mouth is None and len(pts) >= 2:   # it ends on the wall's face, left only through doors there
            k_out = [k for k in g.adj[nodes[-1]] if k in g.doors and k != walked[-1]]   # (not walked, round 5):
            d = (pts[-1][0] - pts[-2][0], pts[-1][1] - pts[-2][1])      # past it, those doorways only
            if k_out and min(abs(d[0]), abs(d[1])) <= SAME:
                across = 0 if abs(d[1]) >= abs(d[0]) else 1
                bands = []
                for k in k_out:
                    mid = frame.to(g.door_mid[k]) if k in g.door_mid else pts[-1]
                    bands.append((mid[across] - g.doors[k] / 2, mid[across] + g.doors[k] / 2))
                if any(lo - SAME <= pts[-1][across] <= hi + SAME for lo, hi in bands):
                    return pts, (start_cut, ("doors", bands))
        return pts, (start_cut, "all" if at_c else None)

    fell_back, turns = False, []
    for i, k in enumerate(walked):
        if k in final:                                 # past the mouth: the crossing corridor's floor
            continue
        u, v, _, li, (a, b) = g.edges[k]
        if nodes is not None and li is not None and k not in g.steps and i + 1 < len(walked):
            nxt = g.edges[walked[i + 1]][3]
            if nxt is not None and nxt != li and walked[i + 1] not in g.steps:
                turns.append(_turn_gap(legs[li], legs[nxt], g, (nodes[i], nodes[i + 1]), walked[i + 1],
                                       floors[floor_of[li]].clear))
        if li is None and k in g.doors:                # a door between two corridors: its clear width (Gordium's
            widths.append(g.doors[k])                  # reading, docs/questions_for_architects.md 4.8)
            doors.append(g.doors[k])
            continue
        if k in g.steps:                                 # a step walked: the part of the two widths they share there
            _throat(legs, floors, floor_of, g.steps[k], cut)
            continue
        if li is None:
            continue
        leg, floor = legs[li], floors[floor_of[li]]
        if mouth is not None and mouth[1] is not None and i == mouth[0]:   # the mouth's edge: up to the mouth
            m, toward = mouth[2], mouth[3]
            lo, hi = min(a, b), max(a, b)
            lo, hi = (lo, min(hi, m)) if toward > 0 else (max(lo, m), hi)
            if hi - lo <= 1e-9:
                continue
            a, b = lo, hi
        own = _dead_end_stretches(leg, a, b)
        opened = _open_parts(leg, a, b)
        here = run(i) if nodes is not None and floor.floor is not None else None
        for p, q in own:                               # its own stretch: the cut across, and the gap there too (review
            cut(floor.clear, leg, p, q)                # round 3: casework staggered on its two walls leaves a
            if here is not None:                       # diagonal gap narrower than either cut), whichever is narrower
                gap(_gate(floor, leg, p, q, *here))
        for p, q in opened:
            gate = gap(_gate(floor, leg, p, q, *here)) if here is not None else None
            if gate is None:                           # the sides not told apart: the cut across the leg's width
                fell_back = True
                cut(floor.clear, leg, p, q)
    if fell_back or nodes is None:
        widths += turns
    if nodes is not None and walked:                   # left only through doors between corridors past its end
        region, todo, out = {nodes[-1]}, [nodes[-1]], set()   # (rounds 3 and 4: two doors onto one corridor, side
        while todo:                                    # by side or along its wall, ended it at its wall, no door
            n = todo.pop()                             # counted): what its end reaches without a door holds no exit,
            for k in g.adj[n]:                         # so every way out passes one: the narrower door (as for two
                if k == walked[-1]:                    # doors side by side: stricter, never a false pass)
                    continue
                if k in g.doors:
                    out.add(k)
                    continue
                u, v = g.edges[k][:2]
                w = v if u == n else u
                if w not in region:
                    region.add(w)
                    todo.append(w)
        if out and not any(exits.get(n) for n in region):
            widths.append(min(g.doors[k] for k in out))
            doors.append(widths[-1])
    if mouth is not None and mouth[1] is not None:     # the opening at the mouth (review round 2: a dead end wider
        j, li, m, toward = mouth                       # than the opening it leaves by was read at its own width)
        leg, floor = legs[li], floors[floor_of[li]]
        here = run(j) if floor.floor is not None else None
        p, q = sorted((m, m - toward * MOUTH))
        gate = gap(_gate(floor, leg, p, q, *here)) if here is not None else None
        if gate is None:                               # the sides not told apart: its leg cut on to the walk's end
            end = leg.along(leg.frame.to(g.xy[nodes[-1]]))
            if abs(end - m) > 1e-9:
                cut(floor.clear, leg, *sorted((m, end)))
    for k in extra:                                    # off the walk: each edge cut across its leg's whole width
        u, v, _, li, (a, b) = g.edges[k]
        if li is None and k in g.doors:
            widths.append(g.doors[k])
            doors.append(g.doors[k])
        elif k in g.steps:
            _throat(legs, floors, floor_of, g.steps[k], cut)
        elif li is not None and abs(b - a) > 1e-9:
            cut(floors[floor_of[li]].clear, legs[li], min(a, b), max(a, b))
    if not widths:
        floor = floors[start_floor]
        for li in floor.legs:
            leg = legs[li]
            x0, x1, y0, y1 = leg.rect
            if x0 - SAME <= start[0] <= x1 + SAME and y0 - SAME <= start[1] <= y1 + SAME:
                for p, q in leg.proper:
                    cut(floor.clear, leg, p, q)
    widths = [w for w in widths if math.isfinite(w)]
    least = min(widths) if widths else 0.0
    narrow = [w for w in narrow if math.isfinite(w)]
    return least, any(d <= least + SAME for d in doors), min([least, *narrow])


def _throat(legs, floors, floor_of, step, cut=None) -> float:
    """A step walked (a jog, a widening): the part of its two legs' widths they share there (`cut`: _least_width's,
    which keeps both of question 4.12's readings)."""
    i0, j0, s = step
    w0, w1 = max(legs[i0].across[0], legs[j0].across[0]), min(legs[i0].across[1], legs[j0].across[1])
    throat = _LegShape(legs[i0].rect, legs[i0].horizontal, [])
    throat.rect = (s - SAME, s + SAME, w0, w1) if legs[i0].horizontal else (w0, w1, s - SAME, s + SAME)
    return (cut or _section_width)(floors[floor_of[i0]].clear, throat, s - SAME, s + SAME)


# --- the whole story -------------------------------------------------------------------------------------------------

@dataclass
class _Floor:
    """One floor of corridors joined by passages, turned square."""
    rooms: list
    frame: _Frame
    legs: list                 # indices into the story's legs
    blocks: list               # (x0, y0, x1, y1) in the frame: what narrows its width (the corridor's width)
    clear: object = None       # the real floor less every obstruction and hole, in the frame (the dead ends' width)
    plain: bool = True         # straight legs at right angles only (no step, no group of legs, no centre line run on)
    floor: object = None       # the real floor, in the frame (its walls: what bounds a dead end's gates)


def corridors(story: Story, uses: dict, routes: StoryRoutes | None, untraced=frozenset()) -> dict:
    """Every corridor room on the story (a room marked `corridor`, read): its width and dead ends, or why not. Never
    raises out of the story: anything unexpected becomes each corridor's needs-review reason (and is logged)."""
    try:
        return _corridors(story, uses, routes, untraced)
    except Exception as e:                                 # never a crash of the whole story
        if isinstance(e, Stop):
            why = e.reason
        else:
            logging.getLogger(__name__).exception("dead ends not worked out")
            why = Stop("corridor_not_legs", why=f"working them out failed: {type(e).__name__}: {e}").reason
        out = {}
        every = frozenset(k for k, r in story.rooms.items() if r is not None and uses.get(k) == "corridor")
        for k in every:                                    # nothing worked out: every corridor held together
            out[k] = Corridor(k, stop=why, width_stop=why, group=every)
        return out


def _corridors(story: Story, uses: dict, routes: StoryRoutes | None, untraced=frozenset()) -> dict:
    """Every corridor room on the story (a room marked `corridor`, read): its width and dead ends, or why not.
    `routes` (the story's StoryRoutes) is needed for the dead ends; without it, only the widths."""
    rooms = {k: r for k, r in story.rooms.items() if r is not None and uses.get(k) == "corridor"}
    out = {k: Corridor(k) for k in rooms}
    if not rooms:
        return out
    if story.stops:
        why = Stop("story_not_measured", reasons="; ".join(story.stops)).reason
        for c in out.values():
            c.stop = c.width_stop = why
            c.group = frozenset(rooms)
        return out
    top = {k: k for k in rooms}

    def find(k):
        while top[k] != k:
            k = top[k]
        return k

    for a, b, _ in story.passages:           # crossable corridors joined by passages make one floor
        if a in top and b in top and rooms[a].crossable and rooms[b].crossable:
            top[find(a)] = find(b)
    groups = {}
    for k in sorted(rooms):
        groups.setdefault(find(k), []).append(k)

    g, legs, floors, floor_of = _Graph(), [], {}, {}
    for key, members in groups.items():
        crossable = rooms[members[0]].crossable
        if not crossable:
            out[members[0]].stop = Stop("corridor_end_only", name=rooms[members[0]].name,
                                        why=rooms[members[0]].end_only_why).reason
        try:
            # a corridor a route can't cross: its width from its own floor, never on the dead ends' graph
            floor = _group(story, [rooms[m] for m in members], g if crossable else _Graph(), legs)
        except Stop as s:
            for m in members:
                out[m].width_stop = s.reason
                out[m].stop = out[m].stop or s.reason
            continue
        for m in members:
            _width(out[m], rooms[m], floor, legs, g if crossable else None)
        if crossable:
            floors[key] = floor
            for li in floor.legs:
                floor_of[li] = key
    if not floors or routes is None:
        _groups(out, groups, g, {}, floors, {})
        return out
    in_floor = {m: key for key, f in floors.items() for m in f.rooms}
    try:
        ways_out = _ways_out(story, routes, set(in_floor), untraced)
    except Stop as s:
        for m in in_floor:
            out[m].stop = out[m].stop or s.reason
        _groups(out, groups, g, {}, floors, {})
        return out
    att = {WITHOUT: {}, WITH: {}}
    for door in story.doors.values():
        mine = [k for k in door.face if k in in_floor]
        if not mine:
            continue
        nodes = [_attach(g, legs, floor_of, in_floor[k], floors[in_floor[k]].frame, door) for k in mine]
        if any(n is None for n in nodes):
            for k in mine:
                out[k].stop = out[k].stop or Stop("door_off_legs", name=door.name).reason
            continue
        if door.exit_kind and door.exit_id in untraced:   # a stair not traced to its door out: no end of a dead
            why = Stop("exits_not_traced", names=story.rooms[door.exit_id].name if story.rooms.get(door.exit_id) is not None else door.exit_id).reason   # end (it closed one at 0 ft), nor measured
            for k in in_floor:                             # past it (a skeptic: a fail where it isn't known, the
                out[k].stop = out[k].stop or why           # stair perhaps an exit after all): its corridors' dead
            continue                                       # ends aren't worked out
        if door.exit_kind:
            for reading in att.values():
                reading.setdefault(nodes[0], []).append({door.exit_id})
        elif len(nodes) == 2:                            # a door between two corridors: straight across it
            k = len(g.edges)
            if g.edge(nodes[0], nodes[1], None, (0.0, 0.0)):
                g.doors[k] = door.width                  # its clear width: the dead end's least width there
                g.door_mid[k] = door.centre
                g.door_ids[k] = [door.id]                # the dead end's floor is cut across it (_doors_on)
            elif nodes[0] != nodes[1]:                   # two doors side by side between the same two places: one
                k = next((e for e in g.adj[nodes[0]] if nodes[1] in g.edges[e][:2]), None)   # edge, the narrower
                if k in g.doors:                         # door's width (stricter: never a false pass, round 2)
                    g.doors[k] = min(g.doors[k], door.width)
                    g.door_ids[k].append(door.id)        # and both doors cut across (_doors_on)
        else:
            other = next((s for s in door.sides if s not in in_floor), None)
            ways = ways_out.get((door.id, other), set())
            if ways:
                att[WITH].setdefault(nodes[0], []).append(ways)
    starts = {}                                          # the lollipop's head: measured from its farthest point
    for n, extra in _farthest_points(g, att[WITHOUT]):
        starts[n] = max(starts.get(n, 0.0), extra)
    found = {reading: _dead_ends(g, a, starts) for reading, a in att.items()}
    owner = {n: _owner(g, n, floor_of) for n in range(len(g.xy))}
    opened = _open_rooms(story, g, legs, att[WITHOUT], in_floor, floors)
    for leaf, got in found[WITHOUT].items():
        key = owner[leaf]
        if key is None:                                    # a closed end on no leg: never a guess
            why = Stop("corridor_not_legs", why="a closed end of its centre lines lies on no stretch").reason
            for n in g.component(leaf):
                for m in (floors[owner[n]].rooms if owner[n] is not None else []):
                    out[m].stop = out[m].stop or why
            for m in in_floor:
                if in_floor[m] in {owner[n] for n in g.component(leaf)}:
                    out[m].stop = out[m].stop or why
            continue
        floor = floors[key]
        start = g.xy[leaf]
        # the room holding the closed end (a point on the leg's axis, which may lie off the floor beside a recess
        # in the end wall: then the nearest of the floor's rooms, within the 12 in a recess can reach)
        near = min(floor.rooms, key=lambda m: rooms[m].outline.distance(Point(start)))
        room = near if rooms[near].outline.distance(Point(start)) <= SHALLOW + 2 * SAME else None
        if got is None or room is None:
            why = (Stop("dead_end_unbounded", x=_show(start)[0], y=_show(start)[1]).reason if got is None else
                   Stop("door_off_legs", name="at one of its closed ends").reason)
            for n in g.component(leaf):
                if owner[n] is not None:
                    for m in floors[owner[n]].rooms:
                        out[m].stop = out[m].stop or why
            continue
        de = DeadEnd(start, room, {}, {}, {})
        for reading in (WITHOUT, WITH):
            res = got if reading == WITHOUT else (found[WITH].get(leaf) or (0.0, []))
            length, walked = res[:2]
            other = res[2] if len(res) > 2 else []
            length, walked = _to_point_c(g, legs, leaf, length, walked, att[reading])
            length, line = _to_gone_lines(g, legs, leaf, length, walked, _walked_line(g, leaf, walked))
            de.length[reading] = length
            args = (legs, g, walked, floors, floor_of, key, floor.frame.to(start), leaf,
                    [k for k in other if k not in walked], att[reading])
            cut, whole = _least_width(*args), _least_width(*args, whole=True)
            # never wider than the walk read whole to point C (a skeptic on the throat fix, fuzz seed 52867: a
            # widening of the crossing corridor drawn in the dead end's own room, its casework past the mouth, read
            # 7 ft; 3.25 on main, 3.90 true): the mouth only spares a crossing's obstructions where that is no wider
            de.width[reading], de.door[reading] = min(cut, whole, key=lambda r: (r[0] is None, r[0] if r[0] is not None
                                                                                 else 0.0))[:2]
            # question 4.12's other reading (the narrower gap round a column or an island): never wider than the
            # first, the least of both reads' narrowest pieces
            de.narrow[reading] = min(x for x in (de.width[reading], cut[2], whole[2]) if x is not None)
            de.line[reading] = line
            de.mouth[reading] = _mouth_point(legs, g, walked, floors, floor_of, leaf)
            comp = {m for n in g.component(leaf) if owner[n] is not None for m in floors[owner[n]].rooms}
            de.corridors_floor = de.corridors_floor or _component_floor(story, rooms, comp)
            try:                                           # an error cutting one: that one's floor unknown only
                de.floor[reading], de.open_edge[reading] = _dead_end_floor(
                    story, legs, line, [g.edges[k][3] for k in walked if g.edges[k][3] is not None and k not in g.steps],
                    de.corridors_floor, _doors_on(story, g, leaf, walked, line))
            except Exception:
                logging.getLogger(__name__).exception("a dead end's floor not cut off")
                de.floor[reading], de.open_edge[reading] = None, None
        if leaf in opened:                             # a room open onto it: its length isn't known (a skeptic on
            out[room].stop = out[room].stop or Stop("dead_end_open_room", via=opened[leaf][0],      # #344: read as
                                                    name=opened[leaf][1]).reason
            continue                                   # a wall, a lobby beyond its closed end, 20 ft, went unmeasured)
        out[room].dead_ends.append(de)
    _groups(out, groups, g, owner, floors, in_floor)
    return out


def _open_rooms(story, g, legs, att, in_floor, floors) -> dict:
    """{node: (the corridor's name, the name of a room open onto it) along its dead end}: for each passage (a room separation line: no wall, no door)
    between the corridors' floor and a room outside it (a lobby, any room not marked corridor, a corridor that can't be
    crossed), where it lies on a stretch of the centre lines from which a dead end can't end (no routes to two distinct
    exits, under the reading without the rooms' own exits: the most dead), within half that stretch's width plus 12 in
    of it (and, round its nodes not on a route to two exits, 1.41 times that: a turn's outer corner),
    every node of that dead stretch (its closed ends, a loop's farthest point). The floor stops at such a line, read as
    a wall; the dead end may run on into the room, or through it, so its length isn't known (never a closed end
    guessed). Review: the passage tested only against the walked line missed a loop's other half and a corridor beyond
    a door; a corridor that can't be crossed was skipped as having its own dead ends."""
    corridor_rooms = set(in_floor)
    lines = [(a, b, seg) for a, b, seg in story.passages if (a in corridor_rooms) != (b in corridor_rooms)]
    if not lines:
        return {}
    node_end, edge_end = ends_of(g, att)
    widest = max((lg.across[1] - lg.across[0]) / 2 for lg in legs) if legs else 0.0
    out = {}
    live = [k for k, e in enumerate(g.edges) if e[0] != e[1]]   # (an edge split for a door is left as u == v)
    degree = [sum(1 for k in g.adj[n] if g.edges[k][0] != g.edges[k][1]) for n in range(len(g.xy))]

    def flood(k, hit):
        """Every node of the dead stretch holding edge k: dead edges, never past a live node."""
        name = tuple(story.rooms[r].name if story.rooms.get(r) is not None else r for r in hit)   # (corridor, room)
        stack, seen = list(g.edges[k][:2]), set(g.edges[k][:2])
        while stack:
            n = stack.pop()
            out.setdefault(n, name)
            if node_end[n]:
                continue
            for k2 in g.adj[n]:
                if edge_end[k2]:
                    continue
                for m in g.edges[k2][:2]:
                    if m not in seen:
                        seen.add(m)
                        stack.append(m)

    def half(k):
        return (legs[g.edges[k][3]].across[1] - legs[g.edges[k][3]].across[0]) / 2
    for k in live:
        u, v, _w, li, _al = g.edges[k]
        if edge_end[k]:
            continue
        if li is not None:                                 # a door or a step between legs: its neighbours' widths
            width = half(k)                                # (round 3: the story's widest reached past them)
        else:
            beside = [half(k2) for n in (u, v) for k2 in g.adj[n] if g.edges[k2][3] is not None]
            width = max(beside) if beside else widest
        reach = width + SHALLOW
        near = [Point(g.xy[n]).buffer((reach * math.sqrt(2) if degree[n] > 1 else reach) + SAME)   # a turn's outer
                for n in (u, v) if not node_end[n]]        # corner (round 2: 1.41 times half the width from its node,
        if g.xy[u] != g.xy[v]:                             # at any angle); a closed end's recess (round 3: no further)
            near.append(LineString([g.xy[u], g.xy[v]]).buffer(reach, cap_style=2))
        floor = unary_union(near)
        hit = next(((a, b) if a in corridor_rooms else (b, a) for a, b, seg in lines if seg.intersects(floor)), None)
        if hit is not None:
            flood(k, hit)
    stretch = {k: LineString([g.xy[g.edges[k][0]], g.xy[g.edges[k][1]]]) for k in live if g.edges[k][3] is not None
               and g.xy[g.edges[k][0]] != g.xy[g.edges[k][1]]}
    for a, b, seg in lines:                                # round 4: and each passage's nearest stretch, however far
        own = a if a in corridor_rooms else b              # (shallow recesses filled one in another, deeper than 12
        fl = floors.get(in_floor[own])                     # in), seen across its corridor's own floor (round 5: a live
        mid = seg.interpolate(0.5, normalized=True)        # one beyond a wall was nearer and won)
        seen_from = []
        for k, line in stretch.items():
            near = line.interpolate(line.project(mid))
            if fl is None or fl.floor is None or LineString([fl.frame.to((mid.x, mid.y)), fl.frame.to(
                    (near.x, near.y))]).within(fl.floor.buffer(2 * SAME)):
                seen_from.append(k)
        if seen_from:                                      # every one tied nearest (round 5: the lower-numbered
            least = min(seg.distance(stretch[k]) for k in seen_from)   # won, and a mirrored plan read otherwise)
            for k in seen_from:
                if seg.distance(stretch[k]) <= least + SAME and not edge_end[k]:
                    flood(k, (a, b) if a in corridor_rooms else (b, a))
    return out


def _groups(out, groups, g, owner, floors, in_floor) -> None:
    """Each corridor's `group`: the corridors of its floor (joined by passages) and of every floor its centre lines
    reach through a door between corridors."""
    for members in groups.values():
        for m in members:
            out[m].group = frozenset(members)
    seen = set()
    for n in range(len(g.xy)):
        if n in seen or owner.get(n) is None:
            continue
        comp = g.component(n)
        seen |= comp
        rooms = frozenset(m for k in comp if owner.get(k) is not None for m in floors[owner[k]].rooms)
        for m in rooms:
            if m in in_floor:
                out[m].group = out[m].group | rooms


def _component_floor(story, rooms, ids) -> object:
    """The corridors' floor (plan): these rooms inside their walls, the passages between them, and the openings of the
    doors between two of them (both halves: a route walks straight across)."""
    lines = [seg.buffer(SAME, cap_style="flat") for a, b, seg in story.passages if a in ids and b in ids]
    halves = [d.half(k) for d in story.doors.values() if not d.exit_kind and all(s in ids for s in d.sides)
              for k in d.sides]
    return unary_union([rooms[m].outline for m in ids] + lines + halves).buffer(0)


def _doors_on(story, g, leaf, walked, line) -> list:
    """The doors between two corridors that the centre lines cross at the dead end's end (its end a node with an edge
    across a door: a way on from there), each to be cut across where the end is."""
    if not walked or len(line) != len(walked) + 1:
        return []                                       # it ends past its nodes (point C run on): no door there
    n = leaf
    for k in walked:
        u, v = g.edges[k][:2]
        n = v if u == n else u
    return [story.doors[d] for k in g.adj[n] if k in g.door_ids and k not in walked for d in g.door_ids[k]]


def _dead_end_floor(story, legs, line, walked_legs, whole, doors=()) -> tuple:
    """A dead end's floor (plan): the corridors' floor (`whole`, every corridor its centre lines reach: across a door
    between two corridors, round a turn or a jog, every recess and branch on its closed side) cut where it ends, the
    piece holding its closed end, with the halves of the exit doors whose openings lie on it (a route ends at the
    door's centre). The cut: across the last leg's whole width (and 12 in beyond each wall) at the dead end's end;
    where it ends past the leg's own stretch, inside a crossing corridor (point C), also along the leg's two walls
    carried on from where they end to that point, so the crossing corridor's floor beside it is never the dead end's.
    And where the floor's edge is that cut (open floor: the corridor going on), not a wall. (None, None) where it
    can't be cut off so (the floor runs on round the cut): the common path through it then needs review."""
    if len(line) < 2 or not walked_legs:
        return None, None
    leg = legs[walked_legs[-1]]
    frame = leg.frame
    end = frame.to(line[-1])
    u = leg.along(end)
    before = next((frame.to(p) for p in reversed(line[:-1]) if math.dist(p, line[-1]) > SAME), None)
    if before is None:
        return None, None
    way = 1 if u >= leg.along(before) else -1
    w0, w1 = leg.across
    def at(along, across):                     # a frame point by along and across, back in plan
        return frame.back((along, across) if leg.horizontal else (across, along))

    own = [(p, q) for p, q in leg.proper if p - SAME <= u <= q + SAME]
    if own:                                    # it ends inside the leg's own stretch: one cut across it
        cuts = [LineString([at(u, w0 - SHALLOW), at(u, w1 + SHALLOW)])]
    else:                                      # past it, in a crossing corridor: across, and along the walls carried on
        backs = [q if way > 0 else p for p, q in leg.proper if (q <= u if way > 0 else p >= u)]
        if not backs:
            return None, None
        # the walls carried on only from where the walk joined this leg: a dead end that turned onto it from
        # another corridor never has that corridor cut away (its floor runs on to point C: review of the merge with
        # main's dead-end widths, a hall and an opening between a dead end and point C)
        joined = leg.along(before)
        wall_end = max(max(backs), joined) if way > 0 else min(min(backs), joined)
        cuts = [LineString([at(u, w0), at(u, w1)]),
                LineString([at(wall_end, w0), at(u + way * SAME, w0)]),
                LineString([at(wall_end, w1), at(u + way * SAME, w1)])]
    for d in doors:                            # a way on across a door between corridors there: cut it too
        (cx, cy), (ax, ay), w = d.centre, d.along, d.width / 2 + SHALLOW
        cuts.append(LineString([(cx - ax * w, cy - ay * w), (cx + ax * w, cy + ay * w)]))
    cut = unary_union([c.buffer(SAME / 2, cap_style="square") for c in cuts])   # square: corners closed, any turn
    pieces = whole.difference(cut)
    pieces = [p for p in getattr(pieces, "geoms", [pieces]) if p.area > 0]
    if not pieces:
        return None, None
    start = Point(line[0])
    floor = min(pieces, key=lambda p: p.distance(start))
    if floor.distance(start) > SHALLOW + 2 * SAME:
        return None, None
    past = Point(at(u + way * 4 * SAME, leg.line))
    if floor.buffer(SAME).covers(past):
        return None, None                      # the cut doesn't close it off: never a guess at where it ends
    # the centre line walked on the corridors' floor lies on its floor: one cut short of it would end the common path
    # early (toward a false pass), so it can't be drawn (needs review); an end alcove off the corridors' floor aside
    if LineString(line).intersection(whole).difference(floor.buffer(SAME)).length > SAME:
        return None, None
    open_edge = floor.boundary.intersection(cut.buffer(2 * SAME))
    ids = {m for m in story.rooms if story.rooms[m] is not None and story.rooms[m].outline.intersects(floor)}
    return _with_exit_halves(story, floor, ids), open_edge


def _with_exit_halves(story, floor, ids):
    """The floor with the halves (wall's middle to the room's face) of the exit doors in these rooms' walls whose
    openings lie on it: a route ends at the door's centre."""
    halves = [d.half(k) for d in story.doors.values() if d.exit_kind for k in d.face if k in ids]
    halves = [h for h in halves if h.intersects(floor.buffer(SAME))]
    return unary_union([floor, *halves]) if halves else floor


def _to_point_c(g, legs, leaf, length, walked, att) -> tuple:
    """A dead end that ends where its own centre line crosses another's runs on, along its own centre line and still
    out of its own stretch (inside the crossing corridor's floor), to the farthest centre line at right angles to it
    that it crosses there: NFPA 101 A.7.5.1.5 measures to "point C, located at the centerline of the corridor", and
    where the crossing corridor widens or its walls step, it has more than one; the farthest is the cautious one
    (open question 2). It never runs past an exit."""
    if not walked:
        return length, walked
    n = leaf
    for k in walked:
        u, v = g.edges[k][:2]
        n = v if u == n else u
    li = g.edges[walked[-1]][3]
    if li is None or not _crosses_at(g, legs, n, li):
        return length, walked
    families = _crosses_at(g, legs, n, li)             # the crossing corridor: its legs, and those stepping from them
    best, run, came, extra = (length, list(walked)), list(walked), walked[-1], 0.0
    while not att.get(n):
        nxt = [k for k in g.adj[n] if k != came and g.edges[k][3] == li]
        if not nxt:
            break
        k = nxt[0]
        u, v, w, _, (m0, m1) = g.edges[k]
        if _proper_in(legs[li], min(m0, m1), max(m0, m1)) > SAME:
            break                                          # its own walls again: past the crossing corridor
        n, came, extra = (v if u == n else u), k, extra + w
        run.append(k)
        if _crosses_at(g, legs, n, li) & families:
            best = (length + extra, list(run))
    return best


def _to_gone_lines(g, legs, leaf, length, walked, line) -> tuple:
    """Point C on a centre line that doesn't run where the dead end crosses it (the crossing corridor's own centre
    line, running on both sides of a widening in it: one corridor has one centre line at each place, the widened
    stretch's): the dead end runs on, straight along its own centre line and still out of its own stretch, to the farthest such line of
    the crossing corridor (its family) that its leg's rectangle reaches. (length, the line walked)."""
    if not walked:
        return length, line
    li = g.edges[walked[-1]][3]
    if li is None:
        return length, line
    d = legs[li]
    end = d.frame.to(line[-1])
    u0, before = d.along(end), d.along(d.frame.to(line[-2]))
    way = 1 if u0 >= before else -1
    families = _crosses_at(g, legs, _node_at(g, line[-1]), li)
    best = 0.0
    for m in legs:
        if m.family not in families or m.horizontal == d.horizontal or m.frame is not d.frame:
            continue
        # a widening in its middle: its centre line runs on both sides (never past its end into a wider stretch)
        if not any(a - SAME <= d.line <= b + SAME and m.kept[0] < a - SAME and b + SAME < m.kept[1] for a, b in m.gone):
            continue
        c = m.line
        if way * (c - u0) <= SAME or not (d.span[0] - SAME <= c <= d.span[1] + SAME):
            continue
        if _proper_in(d, min(u0, c), max(u0, c)) > SAME:
            continue
        best = max(best, abs(c - u0))
    if best <= 0:
        return length, line
    return length + best, line + [d.frame.back(d.point(u0 + way * best))]


def _node_at(g, p) -> int:
    return min(range(len(g.xy)), key=lambda k: math.dist(g.xy[k], p))


def _crosses_at(g, legs, n, li) -> set:
    """The families (legs joined by steps) of the legs at right angles to leg li whose centre lines pass through n."""
    return {legs[g.edges[k][3]].family for k in g.adj[n]
            if g.edges[k][3] is not None and legs[g.edges[k][3]].horizontal != legs[li].horizontal}


def _show(p):
    return round(p[0] / 12, 3) + 0.0, round(p[1] / 12, 3) + 0.0


def _walked_line(g, leaf, walked) -> list:
    pts, n = [g.xy[leaf]], leaf
    for k in walked:
        u, v = g.edges[k][:2]
        n = v if u == n else u
        pts.append(g.xy[n])
    return pts


def _owner(g, n, floor_of):
    for k in g.adj[n]:
        li = g.edges[k][3]
        if li is not None:
            return floor_of.get(li)
    for k in g.adj[n]:                 # a point inside a step (a loop's routes meeting there): its first leg's floor
        if k in g.steps:
            return floor_of.get(g.steps[k][0])
    return None


def _width(corridor: Corridor, room, floor: _Floor, legs, g) -> None:
    """The least clear width over the legs' own stretches in this room, and the centre lines drawn in it. Where the
    corridors' floor isn't plain straight legs at right angles (a wall stepping, a widening, a jog, a centre line run
    on past a lip): needs review (decision 6, amended 2026-11-22)."""
    if g is not None:
        corridor.centre_lines = [(g.xy[u], g.xy[v]) for u, v, _, li, _ in g.edges
                                 if li in floor.legs and u != v
                                 and room.outline.buffer(2 * SAME).covers(LineString([g.xy[u], g.xy[v]]).centroid)]
    if not floor.plain:
        corridor.width_stop = Stop("corridor_width_stepped").reason
        return
    widths = []
    for li in floor.legs:
        leg = legs[li]
        for p, q in leg.proper:
            piece = _rect_back(floor.frame, leg, p, q).intersection(room.outline)
            if piece.area <= SAME * SAME:
                continue
            lo, hi = _along_bounds(floor.frame, leg, piece)
            if min(hi, q) - max(lo, p) > 1e-9:
                widths.append(_clear(leg, max(lo, p), min(hi, q), floor.blocks))
    if widths:
        corridor.width = min(widths)
    else:
        corridor.width_stop = Stop("corridor_not_legs", why="none of its legs' own stretches is in it").reason


def _rect_back(frame, leg, p, q) -> Polygon:
    w0, w1 = leg.across
    corners = [(p, w0), (q, w0), (q, w1), (p, w1)] if leg.horizontal else [(w0, p), (w1, p), (w1, q), (w0, q)]
    return Polygon([frame.back(c) for c in corners])


def _along_bounds(frame, leg, piece) -> tuple:
    vals = [leg.along(frame.to(c)) for part in getattr(piece, "geoms", [piece]) if hasattr(part, "exterior")
            for c in part.exterior.coords]
    return min(vals), max(vals)


def _group(story, members, g, legs_all) -> _Floor:
    """One floor of corridors joined by passages: its legs (added to legs_all) and centre lines (added to g, in plan).
    One that can't be worked out (Stop) leaves nothing behind on g or legs_all: another corridor's floor, sharing g,
    is never touched by its leftovers."""
    mark = (len(g.xy), len(g.edges), len(legs_all))
    try:
        return _group_on(story, members, g, legs_all)
    except Stop:
        _roll_back(g, legs_all, mark)
        raise


def _roll_back(g, legs_all, mark) -> None:
    n_xy, n_edges, n_legs = mark
    del g.xy[n_xy:], g.adj[n_xy:], g.edges[n_edges:], legs_all[n_legs:]
    for n in range(n_xy):
        g.adj[n] = [k for k in g.adj[n] if k < n_edges]
    for k in [k for k in g.steps if k >= n_edges]:
        del g.steps[k]


def _group_on(story, members, g, legs_all) -> _Floor:
    ids = {m.id for m in members}
    lines = [seg for a, b, seg in story.passages if a in ids and b in ids]
    whole = unary_union([m.outline for m in members] + [seg.buffer(SAME, cap_style="flat") for seg in lines])
    # slivers thinner than 1/16 in (a hairline gap in a wall) are no floor: they neither lengthen nor narrow anything
    whole = whole.buffer(-SAME / 2, join_style=2).buffer(SAME / 2, join_style=2)
    if whole.geom_type != "Polygon":
        raise Stop("corridor_not_legs", why="its rooms joined by passages don't make one floor")
    edges = list(zip(whole.exterior.coords[:-1], whole.exterior.coords[1:]))
    a, b = max(edges, key=lambda e: math.dist(*e))
    frame = _Frame(math.atan2(b[1] - a[1], b[0] - a[0]))
    square = _square(whole, frame)
    if square is None:
        raise Stop("corridor_not_legs", why="its walls don't all meet at right angles")
    filled = _fill_shallow(square)
    legs = _legs(filled)
    _islands(members, frame, legs)
    crossings, steps = _joins(legs, filled)
    # plain: straight legs at right angles, as decision 6 first had them (else the corridor's width needs review)
    plain = all(leg.members == 1 for leg in legs) and not any(
        _overlap(legs[i], legs[j]) <= SAME * SAME for i, j, _ in crossings)
    base = len(legs_all)
    # each leg's centre line, cut at its crossings and steps, its ends past the last cut kept only with its own stretch
    at = {i: [] for i in range(len(legs))}
    for i, j, p in crossings:
        at[i].append(legs[i].along(p))
        at[j].append(legs[j].along(p))
    step_at, fam = [], list(range(len(legs)))
    gone = {i: [] for i in range(len(legs))}           # along intervals where a leg's centre line doesn't run
    for i, j, lo, hi in steps:
        # an end of the stretch where both legs end against one wall: each a closed end there, never joined
        ends = {u for u in (lo, hi) if not all(any(abs(u - e) <= SAME and _walled(filled, legs[k], e, way)
                                                   for e, way in ((legs[k].span[0], -1), (legs[k].span[1], 1)))
                                               for k in (i, j))}
        where = ends | {u for u in at[i] + at[j] if lo - SAME <= u <= hi + SAME}
        if all(any(leg.horizontal != legs[i].horizontal and _in_rect(leg, legs[i].point(u))
                   and _in_rect(leg, legs[j].point(u)) for leg in legs) for u in (lo, (lo + hi) / 2, hi)):
            continue                                       # side by side inside a leg at right angles: it joins them
        if hi - lo > SAME:
            # one corridor has one centre line at each place: where a narrower leg runs inside a wider one (a
            # widening, a narrowing), the wider's alone; where two run side by side, neither inside the other (a
            # jog that overlaps), each to the middle of the stretch both run, joined there
            (a0, a1), (b0, b1) = legs[i].across, legs[j].across
            inner = i if a0 >= b0 - SAME and a1 <= b1 + SAME else j if b0 >= a0 - SAME and b1 <= a1 + SAME else None
            if inner is not None:
                gone[inner].append((lo, hi))
                where = ends
            else:
                m = (lo + hi) / 2
                for k in (i, j):
                    low = legs[k].span[0] < lo - SAME
                    if low == (legs[k].span[1] > hi + SAME):
                        raise Stop("corridor_not_legs", why="two of its stretches run side by side")
                    gone[k].append((m, hi) if low else (lo, m))
                where = {m}
        # never inside a leg at right angles to the two: its centre line joins them there
        where = {u for u in where if not any(leg.horizontal != legs[i].horizontal and _in_rect(leg, legs[i].point(u))
                                             and _in_rect(leg, legs[j].point(u)) for leg in legs)}
        step_at.append((i, j, sorted(where)))
        if where:
            fam[_find(fam, i)] = _find(fam, j)
        at[i] += where
        at[j] += where
    # a crossing where either centre line doesn't run is no crossing: the cuts made again from the rest
    at = {i: [] for i in range(len(legs))}
    for i, j, p in crossings:
        if not any(any(a + SAME < legs[k].along(p) < b - SAME for a, b in _less(gone[k], legs[k].proper))
                   for k in (i, j)):
            at[i].append(legs[i].along(p))
            at[j].append(legs[j].along(p))
    for i, j, where in step_at:
        at[i] += where
        at[j] += where
    mine, runs, first = [], [], len(g.xy)
    for i, leg in enumerate(legs):
        lo, hi = leg.span
        cuts = sorted(at[i])
        if cuts:
            if _proper_in(leg, lo, cuts[0]) <= SAME:
                lo = cuts[0]
            if _proper_in(leg, cuts[-1], hi) <= SAME:
                hi = cuts[-1]
        # an end kept at its rectangle's end with no cut there: a closed end (the floor beyond it walled across the
        # leg's whole width), run on to the real floor's end (a recess under 12 in was filled to find the legs, never
        # to move a closed end); floor beyond an end no other centre line reaches: not worked out
        for end, way in ((0, -1), (1, 1)):
            u = (lo, hi)[end]
            if abs(u - leg.span[end]) > 1e-9 or any(abs(c - u) <= SAME for c in cuts):
                continue
            if not _walled(filled, leg, u, way):
                raise Stop("corridor_not_legs", why="one of its stretches ends on floor no other stretch's centre "
                                                    "line reaches")
            if end == 0:
                lo = _to_real_end(square, leg, lo, -1)
            else:
                hi = _to_real_end(square, leg, hi, 1)
        leg.kept = (lo, hi)
        leg.family = base + _find(fam, i)
        leg.gone = _less(gone[i], leg.proper)
        leg.frame = frame
        legs_all.append(leg)
        # never a second centre line on the same line: what an earlier leg's already runs along is its
        same = [(a, b) for hz, line, _, a, b in runs if hz == leg.horizontal and abs(line - leg.line) <= SAME]
        pieces = _less(_less([(lo, hi)], leg.gone), same)
        # nor one beside another in the same stretch (their widths overlapping): two parallel centre lines in one
        # corridor make a loop, whose two sides would be read as two ways
        for hz, line, across, a, b in runs:
            if hz != leg.horizontal or abs(line - leg.line) <= SAME:
                continue
            if min(across[1], leg.across[1]) - max(across[0], leg.across[0]) <= SAME:
                continue
            if any(min(b, d) - max(a, c) > SAME for c, d in pieces):
                raise Stop("corridor_not_legs", why="two of its centre lines run side by side in one stretch")
        runs += [(leg.horizontal, leg.line, leg.across, a, b) for a, b in pieces]
        leg.running = pieces                               # where its centre line runs (gone and doubled taken away)
        for a, b in pieces:
            marks = sorted({a, b, *[c for c in cuts if a <= c <= b]})
            nodes = [g.node(frame.back(leg.point(u))) for u in marks]
            mine += nodes
            for (u, v), (m0, m1) in zip(zip(nodes, nodes[1:]), zip(marks, marks[1:])):
                g.edge(u, v, base + i, (m0, m1))
    for i, j, where in step_at:                            # the steps: straight across, at right angles
        for u in where:
            if not (legs[i].kept[0] - SAME <= u <= legs[i].kept[1] + SAME and
                    legs[j].kept[0] - SAME <= u <= legs[j].kept[1] + SAME):
                continue
            if not all(any(a - SAME <= u <= b + SAME for a, b in legs[k].running) for k in (i, j)):
                continue                                   # a step only between two centre lines that run there
            a, b = g.node(frame.back(legs[i].point(u))), g.node(frame.back(legs[j].point(u)))
            _step_passes_none(g, a, b, range(first, len(g.xy)))
            k = len(g.edges)
            if g.edge(a, b, None, (0.0, 0.0)):
                g.steps[k] = (base + i, base + j, u)
            plain = False
    if mine and not set(mine) <= g.component(mine[0]):
        raise Stop("corridor_not_legs", why="its legs' centre lines don't all meet")
    _every_place_on_a_line(g, range(first, len(g.xy)))
    # a loop of centre lines round floor alone (no wall inside it) would be read as two ways: never one corridor's
    mine_edges = [LineString([g.xy[u], g.xy[v]]) for u, v, _, li, _ in g.edges
                  if u != v and (u in mine or v in mine)]
    whole_floor = Polygon([frame.back(c) for c in filled.exterior.coords],
                          [[frame.back(c) for c in r.coords] for r in filled.interiors]).buffer(SAME)
    for face in getattr(polygonize(unary_union(mine_edges)), "geoms", []):
        if face.area > SAME * SAME and whole_floor.covers(face):
            raise Stop("corridor_not_legs", why="two of its centre lines run round floor with no wall inside")
    # what narrows the width: obstructions, columns, and the bumps filled in finding the legs
    blocks = []
    for m in members:
        for o in m.obstructions + m.holes:
            blocks.append(Polygon([frame.to(c) for c in o.exterior.coords]).bounds)
    bumps = filled.difference(square)
    for piece in getattr(bumps, "geoms", [bumps]):
        if not piece.is_empty and piece.area > SAME * SAME:
            blocks.append(piece.bounds)
    cut = [Polygon([frame.to(c) for c in o.exterior.coords]) for m in members for o in m.obstructions + m.holes]
    clear = square.difference(unary_union(cut)) if cut else square
    # opened by 1/16 in as the walls were: a hairline between an obstruction and a wall is no floor (opening only
    # removes floor, so a width can only come out narrower)
    clear = clear.buffer(-SAME / 2, join_style=2).buffer(SAME / 2, join_style=2).intersection(square)
    return _Floor(sorted(ids), frame, list(range(base, base + len(legs))), blocks, clear, plain, square)


def _walled(filled, leg, u, way) -> bool:
    """Whether the floor ends at u, the way `way`, across the leg's whole width (no floor in a strip 1/16 in deep
    beyond it)."""
    w0, w1 = leg.across
    lo, hi = sorted((u, u + way * SAME))
    strip = box(lo, w0 + SAME, hi, w1 - SAME) if leg.horizontal else box(w0 + SAME, lo, w1 - SAME, hi)
    return filled.intersection(strip).area <= SAME * SAME


def _to_real_end(square, leg, u, way) -> float:
    """A closed end's place on the leg's axis: the farthest point of the real (unfilled) floor beyond u, the way
    `way`, within the leg's whole width (a recess under 12 in filled to find the legs, wherever it is in the end
    wall, counts: it is part of the dead end), or u itself. Walls only: an obstruction never shortens a dead end. A
    sliver thinner than 1/16 in is no floor (the floor was opened by 1/16 in)."""
    w0, w1 = leg.across
    reach = SHALLOW + 2 * SAME
    lo_, hi_ = sorted((u, u + way * reach))
    band = box(lo_, w0, hi_, w1) if leg.horizontal else box(w0, lo_, w1, hi_)
    got = band.intersection(square)
    best = u
    for part in getattr(got, "geoms", [got]):
        if part.is_empty or part.area <= 0:
            continue
        ends = [leg.along(c) for c in part.exterior.coords]
        if min(abs(e - u) for e in ends) > SAME:              # floor not opening off the end wall
            continue
        far = max(ends, key=lambda e: way * e)
        if way * far > way * best:
            best = far
    return best


def _attach(g, legs, floor_of, key, frame, door):
    """The node where a door in a corridor's wall meets the centre lines: the nearest point of the kept centre line
    of a leg whose rectangle (grown by half the wall) holds the door's centre."""
    c = frame.to(door.centre)
    reach = door.thickness / 2 + SAME
    best = None
    for li, leg in enumerate(legs):
        if floor_of.get(li) != key:
            continue
        x0, x1, y0, y1 = leg.rect
        if not (x0 - reach <= c[0] <= x1 + reach and y0 - reach <= c[1] <= y1 + reach):
            continue
        u = min(max(leg.along(c), leg.kept[0]), leg.kept[1])
        if any(a + SAME < u < b - SAME for a, b in leg.gone):
            continue                                       # its centre line doesn't run there: a wider leg's does
        d = math.dist(leg.point(u), c)
        if best is None or d < best[0]:
            best = (d, li, u)
    if best is None:
        return None
    _, li, u = best
    p = frame.back(legs[li].point(u))
    for n, q in enumerate(g.xy):
        if math.dist(p, q) <= SAME:
            return n
    for k, (a, b, w, eli, (m0, m1)) in enumerate(g.edges):      # split the edge of that leg holding it
        if eli == li and a != b and min(m0, m1) - SAME <= u <= max(m0, m1) + SAME:
            n = g.node(p)
            g.adj[a].remove(k)
            g.adj[b].remove(k)
            g.edges[k] = (a, a, 0.0, None, (0.0, 0.0))            # retired
            g.edge(a, n, eli, (m0, u))
            g.edge(n, b, eli, (u, m1))
            return n
    return None


def _ways_out(story: Story, routes: StoryRoutes, corridor_ids: set, untraced=frozenset()) -> dict:
    """{(door id, room id): the exit ids its room reaches by its other doors, without coming back into these
    corridors} for each door from one of them into a room (open question 7's other reading). Only routes that
    exist count (the rings kept): a way out missed only makes this reading longer, never a pass it shouldn't be."""
    keep = [z for z in story.zones if not set(z.rooms) & corridor_ids]
    sub = replace(story, zones=keep, zone_of={k: z for k, z in story.zone_of.items() if z in keep})
    other = StoryRoutes(sub, routes.r)
    other._engines = routes._engines                  # the zones' graphs, built once
    chains = {e: other._chain(frozenset([e]))[0] for e in other.exits if e not in untraced}
    out = {}
    for door in story.doors.values():
        if door.exit_kind or not any(k in corridor_ids for k in door.face):
            continue
        for rid in door.face:
            if rid in corridor_ids:
                continue
            room = story.rooms[rid]
            if room.crossable:
                ways = {e for e, dist in chains.items() if math.isfinite(dist.get(door.id, math.inf))}
            else:
                own = region(story, [rid])
                leg = _Leg(own.floor, own.rings if routes.r > 0 else [], own.corners, routes.r)
                ways = set()
                for d in own.doors:
                    if d == door.id or any(k in corridor_ids for k in story.doors[d].face):
                        continue
                    reached = ({story.doors[d].exit_id} - set(untraced) if story.doors[d].exit_kind else
                               {e for e, dist in chains.items() if math.isfinite(dist.get(d, math.inf))})
                    if reached and leg.tight(door.centre, story.doors[d].centre) is not None:
                        ways |= reached
            out[(door.id, rid)] = ways
    return out
