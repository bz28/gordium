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
from model_measurement.routes.common_path import story_figure
from model_measurement.routes.remote import farthest

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import column_room, l_corridor, room_on_corridor, routes, table_room  # noqa: E402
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


def test_a_corridor_whose_common_path_is_a_clusters_samples_a_fraction(monkeypatch):
    """Test 19's corridor: its common path (0 almost everywhere: the two exits are either way) is set by a corner
    cluster's bound; without the seed no floor triangle can be dropped against a greatest sample of under an inch,
    so every one is cut to 3 in (the twelve-unit apartment's corridor: 23,636 samples, 58 s)."""
    old = _figure(corridor_two_exits, story_figure, False, monkeypatch)
    new = _figure(corridor_two_exits, story_figure, True, monkeypatch)
    assert old.part.startswith("the ring cluster") and new.figure == old.figure
    assert new.samples * 10 < old.samples


def test_the_clear_floors_bound_holds_every_triangle_dropped_for_the_seed(monkeypatch):
    """A triangle dropped only for the seed keeps its own bound in the clear floor's (else the bound shown would be
    the greatest sample alone, under an inch here, where the triangles dropped reach ten)."""
    dropped, last = [], {}
    real = remote.droppable

    def watch(tri, values, best):
        got = bool(real(tri, values, best))
        if got and last.get("tri") == tri and last.get("got") is False:     # the seed's test, after the old one's
            dropped.append(max(values) + remote.own_h(tri))
        last.update(tri=tri, got=got)
        return got

    monkeypatch.setattr(remote, "droppable", watch)
    new = _figure(corridor_two_exits, story_figure, True, monkeypatch)
    assert dropped
    assert new.floor_bound >= max(dropped) > new.greatest
    assert new.floor_bound <= new.figure
