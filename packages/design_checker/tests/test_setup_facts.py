"""Which Setup facts can still settle a row (design_checker/setup_facts.py), the answer's `setup_facts`: on the
four-unit apartment as the Revit add-in recorded it (the needs-review audit, docs/audits/2026-11-29_needs_review_audit.md),
with only the always-asked facts stated, the facts that settle nothing drop out and every fact the audit found settles
rows stays; a stated fact is never asked again; and, the property, every fact left out truly settles nothing: stating
it, either way, moves no row of the check."""

import copy
import json

import pytest

from design_checker import setup_facts
from design_checker.__main__ import answer
from rule_format.rulebook import REPO

REQUEST = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json"
LOT = {"dwelling_units": 4, "rooms_let_for_profit": 0, "conversion": False, "primary_buildings": 1, "stories": 2,
       "corner_lot": False, "accessory_dwelling_unit": False, "home_occupation": False, "stream_near_lot": False,
       "abuts_r1_district": False, "primary_buildings_same_use": True}
CORE = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 2,
        "existing_building_work": False}
# the audit's "settle nothing for a four-unit R-2" (its distinct-questions paragraph), the building facts among them
NOTHING = ("care_facility", "townhouse_units", "service_corridors", "separate_means_of_egress",
           "other_level_egress_into_corridors", "occupant_load_increased", "merchandise_pads",
           "corridors_within_dwelling_units")
# the audit's facts that settle rows here (each its count of rows as the last one left), the building facts
SETTLES = ("assembly_fixed_seating", "assembly_spaces", "special_egress_spaces", "high_rise_building",
           "aircraft_related_occupancy", "underground_building", "stages_or_platforms", "nfpa_13r_heights_within",
           "ambulatory_care_facility", "occupied_outdoor_areas", "emergency_voice_alarm_system", "building_has_atrium",
           "standpipe_system", "mezzanines", "loads_not_by_area", "r2_sleeping_units", "egress_balcony_increase_taken")


def _ask(building):
    r = json.loads(REQUEST.read_text(encoding="utf-8"))
    r["facts"].update(LOT)
    r["interior"]["building"] = building
    got = answer(r)
    assert got.get("ok"), str(got)[:500]
    return got["result"]


@pytest.fixture(scope="module")
def core():
    return _ask(dict(CORE))


def test_the_apartment_asks_only_the_facts_that_can_settle_a_row(core):
    asked = set(core["setup_facts"])
    assert not asked & set(NOTHING), asked & set(NOTHING)
    assert set(SETTLES) <= asked, set(SETTLES) - asked
    # 907.2.9.1's flag (Group R-2's manual fire alarm system) is set aside on a Yes: so it is asked
    assert "manual_fire_alarm_system" in asked
    assert not asked & set(setup_facts.CORE)                   # the form asks those whatever this says


def test_a_stated_fact_is_never_asked_again(core):
    stated = {**CORE, "mezzanines": False, "assembly_spaces": False}
    asked = set(_ask(stated)["setup_facts"])
    assert "mezzanines" not in asked and "assembly_spaces" not in asked


@pytest.mark.parametrize("fact", NOTHING)
def test_each_fact_left_out_moves_no_row_stated_either_way(core, fact):
    """The property behind leaving a fact out: stated Yes or No, the check's every result is the same as with it
    blank (whole checks run again, never the module's own reading)."""
    base = core["egress"]["results"]
    for v in (True, False):
        now = _ask({**CORE, fact: v})["egress"]["results"]
        moved = {k: (base[k], now.get(k)) for k in base if base[k] != now.get(k)}
        assert not moved, (fact, v, moved)


def test_the_property_catches_a_fact_that_moves_a_row(core):
    """The oracle above, on a fact the module keeps: stating it moves a row (so a module that dropped it would be
    caught)."""
    base = core["egress"]["results"]
    now = _ask({**CORE, "mezzanines": False, "loads_not_by_area": False, "occupied_outdoor_areas": False})
    assert any(base[k] != now["egress"]["results"].get(k) for k in base)
    now = _ask({**CORE, "assembly_spaces": False, "assembly_fixed_seating": False})["egress"]["results"]
    assert any(base[k] != now.get(k) for k in base)
