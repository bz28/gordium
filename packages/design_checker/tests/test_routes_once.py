"""The routes measured once per check (perf/routes-speed, 2026-12-02): the Building Code and the Existing Building
Code both read the routes, and Europa's check measured them twice (85 s each). egress._routes_once keeps the result
for the check, keyed on a hash of all four of measure_routes' inputs, and gives each law its own copy."""

import copy

from design_checker import egress
from rule_format.rulebook import REPO


def _counting(monkeypatch):
    calls = []

    def fake(interior, ground=None, stated_stories=None, facts=None):
        calls.append((copy.deepcopy(interior), ground, stated_stories, facts))
        return {"parts": {"story": [{"id": "L1", "measures": {"egress_travel_distance": 50.0}}]}, "n": len(calls)}

    monkeypatch.setattr(egress, "measure_routes", fake)
    return calls


def test_the_same_inputs_are_measured_once_and_each_law_gets_its_own_copy(monkeypatch):
    calls = _counting(monkeypatch)
    memo, interior = {}, {"rooms": [{"id": "a", "name": "Bar (18)"}], "units": "ft"}
    first = egress._routes_once(memo, interior, {"flat": 0.0}, (2, "{n}"), {"sprinklered": False})
    first["parts"]["story"][0]["measures"]["egress_travel_distance"] = 999.0     # a law writes into its parts
    again = egress._routes_once(memo, interior, {"flat": 0.0}, (2, "{n}"), {"sprinklered": False})
    assert len(calls) == 1
    assert again["parts"]["story"][0]["measures"]["egress_travel_distance"] == 50.0   # never the first law's edit
    assert again is not first


def test_inputs_that_differ_in_anything_are_measured_apart(monkeypatch):
    calls = _counting(monkeypatch)
    memo = {}
    base = ({"rooms": [{"id": "a", "name": "Bar (18)"}], "units": "ft"}, {"flat": 0.0}, (2, "{n}"),
            {"sprinklered": False})
    egress._routes_once(memo, *base)
    changed = [({"rooms": [{"id": "a", "name": "Bar (19)"}], "units": "ft"}, *base[1:]),   # the description
               (base[0], {"flat": 1.0}, *base[2:]),                                       # the ground
               (base[0], None, *base[2:]),                                                # no ground stated
               (base[0], base[1], (3, "{n}"), base[3]),                                   # the stories
               (base[0], base[1], None, base[3]),
               (*base[:3], {"sprinklered": True}),                                        # the building's facts
               (*base[:3], {"sprinklered": 0})]                                           # False and 0 told apart
    for n, inputs in enumerate(changed, 2):
        egress._routes_once(memo, *inputs)
        assert len(calls) == n, inputs
    egress._routes_once(memo, *base)                                    # the first again: kept
    assert len(calls) == len(changed) + 1


def test_no_memo_measures_afresh(monkeypatch):
    calls = _counting(monkeypatch)
    interior = {"rooms": [], "units": "ft"}
    egress._routes_once(None, interior, None, None, {})
    egress._routes_once(None, interior, None, None, {})
    assert len(calls) == 2


def test_a_check_with_two_laws_reading_the_routes_measures_them_once(monkeypatch):
    """_measured for two route laws of one check (the Building Code's and the Existing Building Code's kinds of
    reading differ, so each measures): one measure_routes call between them."""
    calls = []
    real = egress.measure_routes

    def counted(*a, **k):
        calls.append(1)
        return real(*a, **k)

    monkeypatch.setattr(egress, "measure_routes", counted)
    interior = {"format": "gordium.interior/1", "units": "ft", "levels": [], "rooms": [], "doors": []}
    ny = REPO / "regulations/jurisdictions/new_york"
    readings, memo = {}, {}
    monkeypatch.setattr(egress, "_reads_interior", lambda law: False)
    monkeypatch.setattr(egress, "_reads_escape", lambda law: law.get("runs_for") is not None)
    for law in ({"scope": egress.code_scope.BUILDING, "folder": str(ny / "new_york_state_building"), "rules": []},
                {"runs_for": ["existing"], "folder": str(ny / "new_york_state_existing_building"), "rules": []}):
        egress._measured(law, interior, readings, None, {}, memo)
    assert len(readings) == 2 and len(calls) == 1
    egress._measured({"scope": egress.code_scope.BUILDING, "folder": str(ny / "new_york_state_building"),
                      "rules": []}, interior, {}, {"flat": 0.0}, {}, memo)     # another ground: measured again
    assert len(calls) == 2


def test_inputs_json_cant_key_are_measured_afresh(monkeypatch):
    """A description with keys of mixed kinds (which sorting can't order): measured afresh each time, never shared,
    never a crash the old call wouldn't have had."""
    calls = _counting(monkeypatch)
    memo, odd = {}, {"rooms": [], 1: "one", "units": "ft"}
    egress._routes_once(memo, odd, None, None, {})
    egress._routes_once(memo, odd, None, None, {})
    assert len(calls) == 2 and memo == {}
