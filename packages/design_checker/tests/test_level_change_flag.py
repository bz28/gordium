"""BCNYS 1003.5's flag (changes in floor elevation) where the routes walked a change in level of 1/4 in or less as one
floor (model_measurement.routes LEVEL_READINGS, the add-in's InteriorReader.RaisedStep): it says where, as Gordium's
reading to confirm, and stays a person's check (a flag never passes)."""

import pytest

from design_checker import code_scope, egress, present
from model_measurement.routes import LEVEL_READINGS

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
