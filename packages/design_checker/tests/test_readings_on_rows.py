"""Gordium's readings on the rows they decide (GOD-184): a state law's row and a zoning row carry each reading
that decides them in their detail, as one to confirm, and never in their status or reason."""

import copy
import sys

import pytest

from design_checker import code_scope, each_part, egress, present, set_aside
from rule_format.rulebook import REPO, load

ITHACA = "regulations/jurisdictions/new_york/ithaca_city"
BUILDING = next(law for law in egress.laws(ITHACA)["laws"] if law["scope"] == code_scope.BUILDING)
RULES = {r["id"]: r for r in BUILDING["rules"]}
TABLE = "general.bc_table_1017_2_a_e_f1_m_r_s1"
R13D = "general.bc_1006_2_2_6_r3_r4_nfpa_13d"
LINE = "yours to confirm: Only where the building is equipped with a 13D system"


def _values(system: str) -> dict:
    building = {"occupancy_groups": ["R-3"], "sprinkler_system": system, "special_egress_spaces": False,
                "assembly_fixed_seating": False, "assembly_spaces": False, "building_has_atrium": False,
                "egress_balcony_increase_taken": False}
    return {**code_scope.building_measures(building), set_aside.GIVEN: code_scope._given(building)[0]}


def _row(rule_id: str, system: str, travel: float):
    """The rule's row for one story of a Group R-3 with the stated sprinkler system and travel distance, as the
    pane gets it (egress._decorated)."""
    building = {"occupancy_groups": ["R-3"], "sprinkler_system": system, "special_egress_spaces": False,
                "assembly_fixed_seating": False, "assembly_spaces": False, "building_has_atrium": False,
                "egress_balcony_increase_taken": False}
    values = _values(system)
    story = {"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": travel,
                                                         "story_assembly_seating_possible": False}}
    got = each_part.check_parts([RULES[rule_id]], {"story": [copy.deepcopy(story)]}, values, BUILDING["kinds"])
    row, item = got["rows"][0], got["items"][0]
    return row, egress._decorated(item, BUILDING, RULES[rule_id])


def test_a_sprinklered_r3_s_travel_row_shows_the_13d_reading_it_rests_on():
    """The issue's pin: an R-3 with an NFPA 13 system and 200 ft of travel passes Table 1017.2's row at 250 ft. Read
    literally, 1006.2.2.6 would cap it at 125 ft; Gordium's reading (only where a 13D system is installed) is what
    lets it pass, so the row says so, in its detail: the reading 1006.2.2.6 holds, named by its section."""
    row, item = _row(TABLE, "nfpa_13", 200)
    assert row["outcome"] == "pass", row
    (shown,) = item["detail"]["readings"]
    assert shown["id"] == "nfpa_13d_installed" and shown["holder"] == R13D
    assert shown["text"] == f"Gordium's reading (1006.2.2.6) · {LINE}", shown
    assert "Gordium's reading" not in item["name"] and "Gordium's reading" not in (item.get("reason") or "")
    assert item["status"] == present.COMPLIES                        # the reading never moves the status
    # the reading decides it: with a 13D system installed the same 200 ft fails (125 ft)
    row13d, _ = _row(TABLE, "nfpa_13d", 200)
    assert row13d["outcome"] == "fail", row13d


def _not_applicable(rule_id: str) -> dict:
    """A rule's not-applicable row as the law gives it when it reads no part (egress._law_items: NOT_PER_PART),
    decorated as every row is."""
    item = each_part._item(f"{rule_id}@-", rule_id, RULES[rule_id]["title"], present.NOT_APPLICABLE, "")
    return egress._decorated(item, BUILDING, RULES[rule_id])


def test_the_rule_that_holds_the_reading_shows_it_where_it_does_not_apply():
    """1006.2.2.6 doesn't apply to an R-3 with an NFPA 13 system, by Gordium's reading (its rows: none per story):
    its not-applicable row says it, without a section (its own)."""
    from design_checker import each_part as ep
    got = ep.check_parts([RULES[R13D]], {"story": [{"id": "L1", "name": "Level 1",
                                                     "measures": {"egress_travel_distance": 200}}]},
                         _values("nfpa_13"), BUILDING["kinds"])
    assert got["results"][R13D] == "not_applicable", got
    item = _not_applicable(R13D)
    assert [r["text"] for r in item["detail"]["readings"]] == [f"Gordium's reading · {LINE}"]
    assert item["status"] == present.NOT_APPLICABLE


def test_a_row_no_reading_decides_has_none():
    assert "readings" not in _not_applicable("general.bc_table_1017_2_b")["detail"]


def test_a_zoning_row_shows_its_rules_reading_and_who_confirms_it():
    """A zoning rule's own reading (R-1b's lot coverage: parts wholly below ground don't count) is on its row's
    detail, confirmed with the City zoning office as its finding says; its status and reason are as before."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_measure import FACTS, RECT, box                # noqa: E402
    from model_measurement.places.ithaca_city.measure import measure
    rules = {r["id"]: r for r in load(REPO / ITHACA / "5_zoning_rules/R-1b.yaml")["rules"]}
    row = {"Rule id": "R-1b.lot_coverage", "Error": "PASS", "Short": "Lot coverage", "Requirement": "Lot coverage"}
    measured = measure({"units": "ft", "lot": RECT, "buildings": [box(10, 25, 35, 65)], "problems": []}, FACTS)
    v = present.view([row], [], rules, measured, {**FACTS, "jurisdiction": ITHACA, "zone": "R-1b"})
    (item,) = [i for i in v["items"] if i.get("rule") == "R-1b.lot_coverage"] or [v["items"][0]]
    texts = [r["text"] for r in item["detail"].get("readings") or []]
    assert any(t.startswith("Gordium's reading · confirm with the City zoning office: Parts wholly below ground")
               for t in texts), texts
    assert not any("Parts wholly below ground" in t for t in [item["name"], item.get("reason") or ""])
