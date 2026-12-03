"""BCNYS 1003.5's flag (changes in floor elevation) where the routes walked a change in level of 1/4 in or less as one
floor (model_measurement.routes LEVEL_READINGS, the add-in's InteriorReader.RaisedStep): it says where, as Gordium's
reading to confirm, and stays a person's check (a flag never passes)."""

import pytest

from design_checker import code_scope, egress, present
from model_measurement.routes import LEVEL_READINGS
from rule_format.rulebook import REPO

ITHACA = "regulations/jurisdictions/new_york/ithaca_city"
RULE = "general.bc_1003_5_elevation_change"
WHERE = ['New Dining (11): StructuralFoundation "4" Foundation Slab" stands 1/4" above its floor']


@pytest.fixture(scope="module")
def bcnys():
    found = egress.laws(ITHACA)
    return next(law for law in found["laws"] if law["scope"] == code_scope.BUILDING)


def _item(law, building):
    rule = next(r for r in law["rules"] if r["id"] == RULE)
    return egress._flag_item(law, rule, RULE, {}, law["kinds"], {}, set(), building)


def test_the_elevation_change_flag_says_where_a_quarter_inch_was_walked(bcnys):
    item = _item(bcnys, {"measures": {}, "not_measured": {}, "more": {LEVEL_READINGS: WHERE}})
    assert item["status"] == present.REVIEW
    assert "Gordium's reading, to confirm: a change in level of 1/4 in or less is walked as the same floor" in item["reason"]
    assert WHERE[0] in item["reason"] and "ICC A117.1 303.2" in item["reason"]


def test_without_one_the_flag_reads_as_before(bcnys):
    plain = _item(bcnys, {"measures": {}, "not_measured": {}, "more": {}})
    assert plain["status"] == present.REVIEW
    assert "Gordium's reading" not in plain["reason"]
    assert _item(bcnys, None)["reason"] == plain["reason"]


def test_another_flag_never_says_it(bcnys):
    other = next(r for r in bcnys["rules"] if r.get("kind") == "flag" and r["id"] != RULE and not r.get("for_each"))
    item = egress._flag_item(bcnys, other, other["id"], {}, bcnys["kinds"], {}, set(),
                             {"measures": {}, "not_measured": {}, "more": {LEVEL_READINGS: WHERE}})
    assert "1/4 in or less" not in item["reason"]


def test_the_figures_the_checker_adds_from_the_routes_hold_the_reading_too(monkeypatch):
    """The doors' occupant loads (from whose egress passes through them) are added after the routes are measured: the
    reading is said on them as well (round 2 of the quarter-inch PR). The checker works the confirm pass again after
    adding them, on the same parts and building, and the pass confirms a figure added late."""
    from model_measurement.routes import LEVEL_READING, confirm_level_changes
    from model_measurement.routes import __dict__ as routes_names
    said = LEVEL_READING.format(where=WHERE[0])
    building = {"measures": {}, "not_measured": {}, "more": {routes_names["LEVEL_SAID"]: {"L1": said}}}
    parts = {"means_of_egress_door": [{"id": "d", "within": "L1", "measures": {"moe_door_occupant_load": 30}},
                                      {"id": "e", "within": "L2", "measures": {"moe_door_occupant_load": 30}}],
             "space": [{"id": "s", "within": "L1", "measures": {"space_floor_area": 100.0, "space_occupant_load": 7}}]}
    confirm_level_changes(parts, building)
    confirm_level_changes(parts, building)                          # twice: said once
    assert parts["means_of_egress_door"][0]["confirm"] == {"moe_door_occupant_load": said}
    assert "confirm" not in parts["means_of_egress_door"][1]        # another story
    assert parts["space"][0]["confirm"] == {"space_occupant_load": said}   # the floor area never stands on it
    calls = []
    monkeypatch.setattr(egress, "confirm_level_changes", lambda p, b: calls.append((p, b)))
    ny = REPO / "regulations/jurisdictions/new_york"
    interior = {"format": "gordium.interior/1", "units": "ft", "levels": [], "rooms": [], "doors": []}
    egress._measured({"scope": code_scope.BUILDING, "folder": str(ny / "new_york_state_building"), "rules": []},
                     interior, {}, None, {})
    assert len(calls) == 1
