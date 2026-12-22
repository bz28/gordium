"""From a point in a room, out one door, to the first place a person has two ways to go (Gordium Documentation, Step 06:
2025 BCNYS Section 202, "common path of egress travel").

Nothing here measures: every length is the route engine's own (docs/decisions/2026-11-20_route_measurement.md). This
file only asks it two questions and cuts the answer for drawing:

    story_routes(description)        -> paths.StoryRoutes of a one-story description, or Stop with the reasons
    to_decision_point(routes, point) -> Path: common_path.at_point's figure, and its line cut where it ends
    room_alone(room, doors)          -> a description of one room whose doors are each a way out, so that
                                        remote.farthest gives the greatest walk to the nearest door and
                                        StoryRoutes.travel the walk to one door

The ways out are the caller's: a door it marks with an `exit_kind` and its own `exit_id`. Step 06 marks every door that
leaves the corridors (to a stair, to outside, to a space with no room), so the figure ends where the routes to two of
them part: a place to choose, which the architect then confirms leads to two different exits. Lengths in inches.
"""

from dataclasses import dataclass, field

from shapely.geometry import LineString
from shapely.ops import substring

from model_measurement.routes import common_path, floor
from model_measurement.routes.paths import StoryRoutes, _polyline
from model_measurement.routes.stops import Stop

LEVEL = "L"
WAY = 72.0                    # in: how much of each way on is handed back, for the drawing's two arrows
AWAY = "exterior_at_discharge"    # the engine's kind for a door that leaves the floor measured


@dataclass
class Path:
    length: float                                  # in: the engine's common path from the point
    stop: tuple | None                             # where the two ways part (None: only one way out is reached)
    exits: tuple                                   # the ways out that gave it
    line: list = field(default_factory=list)       # the walk from the point to where it ends, as points
    ways: list = field(default_factory=list)       # the first stretch of each way on, as points
    back: float | None = None                      # in: how far the two whole ways on come back toward each other after
                                                   # parting (see _back); None when there aren't two


def description(rooms: list, doors: list, passages=()) -> dict:
    """One story in the engine's own format (gordium.interior/1), in feet."""
    return {"format": "gordium.interior/1", "units": "ft", "levels": [{"id": LEVEL, "name": "the floor", "elevation": 0}],
            "rooms": rooms, "doors": doors, "passages": list(passages), "story_outlines": []}


def story_routes(desc: dict) -> StoryRoutes:
    got = floor.read(desc)
    if got.stops:
        raise Stop("story_not_measured", reasons="; ".join(got.stops))
    return StoryRoutes(got.stories[LEVEL])           # raises Stop with the story's own reasons


def room_alone(room: dict, doors: list) -> dict:
    """The room by itself, each of its doors a way out of its own: the walk inside the room and nothing else."""
    out = []
    for d in doors:
        sides = [s if s == room["id"] else floor.OUTSIDE for s in d["sides"]]
        out.append({**d, "sides": sides, "exit_kind": AWAY, "exit_id": d["id"]})
    return description([room], out)


def _points(pieces) -> LineString | None:
    return _polyline(pieces)


def _drawn(cut) -> list:
    """A cut of a route as the points to draw it by: its arcs as chords within a quarter inch (drawing only)."""
    return [tuple(c) for c in (cut.simplify(0.25) if cut.geom_type == "LineString" else cut).coords]


def to_decision_point(routes: StoryRoutes, point) -> Path:
    """The engine's common path from the point (common_path.at_point), with the line it runs along cut at its end."""
    got = common_path.at_point(routes, point)
    lines = [ln for ln in (_points(r.pieces) for r in got.routes) if ln is not None]
    line, ways, rest = [], [], []
    if lines:
        first = lines[0]
        line = _drawn(substring(first, 0.0, min(got.length, first.length)))
        if got.at is not None:
            for ln in lines[:2]:
                if ln.length > got.length + 1e-6:
                    ways.append(_drawn(substring(ln, got.length, min(got.length + WAY, ln.length))))
                    rest.append(substring(ln, got.length, ln.length))
    return Path(got.length, got.at, tuple(got.exits), line, ways, _back(*rest) if len(rest) == 2 else None)


STEP = 3.0                    # in: how often the gap between the two ways on is read along them


def _back(a, b) -> float:
    """How far two ways on from one point come back toward each other (in): each is walked whole, to its exit, the gap
    to the other read every 3 in; the answer is the most that gap falls below what it had reached earlier on that way.
    0 for two ways that only ever draw apart; about the island's width for two that go round either side of an island
    and then run on side by side up one hall (there they may stay a foot or two apart, each keeping to its own side,
    which is why a least gap alone doesn't tell). A way with no length (the exit is at the point) says nothing; the
    other is still walked. Reads the routes the engine found; it measures nothing of the plan."""
    worst = 0.0
    for one, other in ((a, b), (b, a)):
        if one.length <= 0:
            continue
        most, n = 0.0, max(1, int(one.length // STEP))
        for i in range(n + 1):
            gap = one.interpolate(one.length * i / n).distance(other)
            most = max(most, gap)
            worst = max(worst, most - gap)
    return worst
