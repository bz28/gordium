"""The routes kept across checks by their exact inputs (egress._routes_kept; docs/decisions/2026-12-06_check_speed.md,
speed-up 4): a worker's next check with the same inside, ground, story count and facts takes the routes as they were
measured (Check again, or an edit outside: the lot, the massing, a zoning fact). Never stale (any input different
to the bit or the type is measured again), never shared (each caller its own copy), never a stand-in kept."""

import copy
import pickle
import sys
from pathlib import Path

import pytest

import model_measurement.routes as routes_module
from design_checker import egress
from rule_format.rulebook import REPO

sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
from routes_layouts import description, door, rect, room  # noqa: E402


def interior():
    """A day-care room off a corridor with an exit at each end (feet)."""
    return description([room("c", rect(0, 0, 40, 5)), room("u", rect(10, -10.5, 20, -0.5), use="day_care")],
                       [door("a", (-0.25, 2.5), (0, 1), ("c", "outside"), exit_id="A"),
                        door("b", (40.25, 2.5), (0, 1), ("c", "outside"), exit_id="B"),
                        door("d", (15, -0.25), (1, 0), ("u", "c"))])


INPUTS = (None, (1, "{n}"), {"sprinkler_system": "none"})          # ground, stated stories, facts


@pytest.fixture
def measured(monkeypatch):
    """How many times the routes were really measured (their floor read: routes.read, once per measure)."""
    calls = []
    real = routes_module.read

    def counted(*a, **k):
        calls.append(1)
        return real(*a, **k)
    monkeypatch.setattr(routes_module, "read", counted)
    egress._ROUTES_KEPT.clear()
    yield calls
    egress._ROUTES_KEPT.clear()


def test_a_second_check_with_the_same_inputs_takes_the_routes_as_measured(measured):
    first = egress._routes_once({}, interior(), *INPUTS)              # a check: its own memo
    again = egress._routes_once({}, interior(), *INPUTS)              # the next check: a new memo
    assert len(measured) == 1
    assert pickle.dumps(again) == pickle.dumps(first)
    fresh = routes_module.measure(interior(), ground=INPUTS[0], stated_stories=INPUTS[1], facts=INPUTS[2])
    assert pickle.dumps(again) == pickle.dumps(fresh)                 # what a measuring from nothing gives
    assert first["parts"]["story"] and first["parts"]["space"]


def test_inputs_different_in_anything_are_measured_again(measured):
    egress._routes_once({}, interior(), *INPUTS)
    renamed = interior()
    renamed["rooms"][1]["name"] = "Room 2"
    moved = interior()
    moved["doors"][2]["plan"]["centre"][0] = 15.000000000000002      # the next float
    as_int = interior()
    as_int["rooms"][0]["floor_elevation"] = 0.0                       # 0.0, not 0
    for args in [(renamed, *INPUTS), (moved, *INPUTS), (as_int, *INPUTS),
                 (interior(), {"flat": 0.0}, *INPUTS[1:]),                        # the ground
                 (interior(), None, [1, "{n}"], INPUTS[2]),                       # a list, not a tuple
                 (interior(), None, (2, "{n}"), INPUTS[2]),                       # the story count
                 (interior(), None, INPUTS[1], {"sprinkler_system": "nfpa_13"}),  # the facts
                 (interior(), None, INPUTS[1], {"sprinkler_system": "none", "separated": False})]:
        egress._routes_once({}, *args)
    assert len(measured) == 9


def test_a_caller_editing_its_routes_never_reaches_the_next_check(measured):
    first = egress._routes_once({}, interior(), *INPUTS)
    first["parts"]["story"][0]["measures"]["egress_travel_distance"] = 0.0     # a law writes into its parts
    first["parts"]["space"].clear()
    again = egress._routes_once({}, interior(), *INPUTS)
    assert again["parts"]["space"] and again != first
    assert pickle.dumps(again) == pickle.dumps(egress._routes_once({}, interior(), *INPUTS))
    assert len(measured) == 1


def test_a_stand_in_for_the_routes_is_never_kept(monkeypatch):
    egress._ROUTES_KEPT.clear()
    monkeypatch.setattr(egress, "measure_routes", lambda *a, **k: {"parts": {}, "stand_in": True})
    egress._routes_once({}, interior(), *INPUTS)
    assert not egress._ROUTES_KEPT


def test_inputs_pickle_cant_take_are_measured_afresh_and_never_kept(measured):
    class Odd(dict):
        def __reduce__(self):
            raise TypeError("not this one")
    for _ in range(2):
        egress._routes_once({}, interior(), None, INPUTS[1], Odd(INPUTS[2]))
    assert len(measured) == 2 and not egress._ROUTES_KEPT


def test_what_is_kept_is_bounded(monkeypatch, measured):
    monkeypatch.setattr(egress, "_ROUTES_MOST", 2)
    for n in range(4):
        egress._routes_once({}, interior(), None, (n + 1, "{n}"), INPUTS[2])
    assert len(egress._ROUTES_KEPT) == 2
    egress._routes_once({}, interior(), None, (1, "{n}"), INPUTS[2])      # the oldest, let go: measured again
    egress._routes_once({}, interior(), None, (4, "{n}"), INPUTS[2])      # the newest, kept
    assert len(measured) == 5


def test_each_test_starts_with_nothing_kept():
    """conftest.py lets every kept route go before each test (a test's stand-in deeper in the routes code must never
    be answered from an earlier test's routes)."""
    assert not egress._ROUTES_KEPT
    egress._routes_once({}, interior(), *INPUTS)
    assert egress._ROUTES_KEPT


def test_and_the_next_test_too():
    assert not egress._ROUTES_KEPT


def test_nothing_a_test_kept_outlives_it():
    """Review round 1: the fixture lets the routes go after each test too, so a module- or session-scoped fixture
    (set up before any test's own) never reads routes an earlier test kept."""
    import importlib.util
    spec = importlib.util.spec_from_file_location("root_conftest", REPO / "conftest.py")
    root = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(root)
    steps = root.routes_afresh()
    next(steps)                                          # before the test: nothing kept
    egress._routes_once({}, interior(), *INPUTS)         # the test keeps routes
    assert egress._ROUTES_KEPT
    with pytest.raises(StopIteration):
        next(steps)                                      # after the test
    assert not egress._ROUTES_KEPT
