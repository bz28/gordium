"""Decision 3's sampling (routes/remote.py's farthest) drops a floor triangle against the clusters' bounds too (the
`seed`), worked before the floor: a triangle whose own bound can't beat a part of the figure already proved can't
change the figure. Pinned here against the sampling without it (remote.SEED False: today's code before this
change) on the route note's layouts, travel and common path: the same figure, part, greatest sample, its place,
clusters and next-to-rings bound; never more samples; and the clear floor's bound shown stays a true bound (it
holds every triangle dropped for the seed, each at most the figure)."""

import sys
from pathlib import Path

import pytest

from model_measurement.routes import remote
from model_measurement.routes.common_path import _CommonPathSampler, story_figure
from model_measurement.routes.remote import farthest

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import (column_room, description, door, l_corridor, rect, room, room_on_corridor, routes,  # noqa: E402
                            table_room)
from test_routes_remote import corridor_two_exits, niche  # noqa: E402

LAYOUTS = [corridor_two_exits, niche, l_corridor, column_room, table_room, room_on_corridor]


def _figure(layout, work, seed, monkeypatch):
    monkeypatch.setattr(remote, "SEED", seed)
    remote._H_SEEN.clear()
    remote._REACH.clear()
    return work(routes(layout()))


def _shown(g):
    return (g.figure, g.part, g.greatest, g.at, g.near_rings_bound,
            [(c.rings, c.edge_greatest, c.edge_at, c.margin, c.how, c.bound) for c in g.clusters])


@pytest.mark.parametrize("work", [farthest, story_figure], ids=["travel", "common_path"])
@pytest.mark.parametrize("layout", LAYOUTS)
def test_the_seed_changes_no_figure_and_never_adds_a_sample(layout, work, monkeypatch):
    old = _figure(layout, work, False, monkeypatch)
    new = _figure(layout, work, True, monkeypatch)
    assert _shown(new) == _shown(old)                     # every number shown but the samples and the floor's bound
    assert new.samples <= old.samples
    assert new.greatest <= new.floor_bound <= new.figure


def obstructed_room():
    """Review round 1's room: 26 by 20 ft, a 3.3 by 1.2 ft obstruction, exit A on the north wall, B on the west. Its
    common path climbs faster than you walk towards (164.1, 78.1) in, then falls to 0 an inch on (the two routes
    part there): with the seed it came out 58.41 in from a cluster, under the 60.35 in measured at that point."""
    o = [rect(9.806746482597047, 9.795263344726674, 13.131051706757685, 10.948967575544165)]
    return description([room("r", rect(0, 0, 26, 20), use="day_care", obstructions=o)],
                       [door("x", (5.986951338153774, 20.25), (1, 0), ("r", "outside"), exit_id="A"),
                        door("y", (-0.25, 14.842483339286177), (0, 1), ("r", "outside"), exit_id="B")])


def test_the_common_path_is_never_seeded(monkeypatch):
    """The seed is a travel distance's only (it grows no faster than you walk); the common path doesn't, so its
    figure is the very same with or without it, and never under a value measured on its clear floor."""
    old = _figure(obstructed_room, story_figure, False, monkeypatch)
    new = _figure(obstructed_room, story_figure, True, monkeypatch)
    assert _shown(new) == _shown(old) and new.samples == old.samples and new.floor_bound == old.floor_bound
    assert new.figure >= _CommonPathSampler(routes(obstructed_room())).travel((164.138, 78.056))


def test_a_travel_figure_set_by_a_cluster_samples_less(monkeypatch):
    """A room whose travel figure is a cluster's bound (test 19's corridor, from its middle): the seed drops floor
    triangles there, the figure the same."""
    old = _figure(corridor_two_exits, farthest, False, monkeypatch)
    new = _figure(corridor_two_exits, farthest, True, monkeypatch)
    assert new.figure == old.figure and new.samples <= old.samples
