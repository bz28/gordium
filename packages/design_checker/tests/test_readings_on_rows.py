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
LINE = ("yours to confirm: 1006.2.2.6's travel limits (125 ft for R-3, 75 ft for R-4) apply only where the building "
        "is equipped with a 13D system")


def _values(system: str, group="R-3") -> dict:
    building = {"occupancy_groups": group if isinstance(group, list) else [group], "sprinkler_system": system, "special_egress_spaces": False,
                "assembly_fixed_seating": False, "assembly_spaces": False, "building_has_atrium": False,
                "egress_balcony_increase_taken": False}
    return {**code_scope.building_measures(building), set_aside.GIVEN: code_scope._given(building)[0]}


def _items(rule_ids, system: str, travel: float, group: str = "R-3") -> dict:
    """{rule id: (its outcome, its rows as the pane gets them)} for one story of a building of this group, with this
    sprinkler system and travel distance, as the law checks it (egress._law_items: each part's row decorated with its
    own values, so another rule's reading shows on the rows it settles only)."""
    # the reading's own rule is always in the law, as it is in the real rulebook (a reading is the rulebook's)
    law = {**BUILDING, "rules": [RULES[r] for r in dict.fromkeys([*rule_ids, R13D])], "problems": []}
    story = {"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": travel,
                                                         "story_assembly_seating_possible": False}}
    measured = {"parts": {"story": [copy.deepcopy(story)]}, "problems": [], "not_checked": []}
    rows, results = [], {}
    items = egress._law_items(law, measured, _values(system, group), BUILDING["kinds"], rows, results)
    return {r: (results.get(r), [i for i in items if i.get("rule") == r]) for r in rule_ids}


def _texts(item) -> list[str]:
    return [r["text"] for r in item["detail"].get("readings") or []]


def test_a_sprinklered_r3_s_travel_row_shows_the_13d_reading_it_rests_on():
    """The issue's pin: an R-3 with an NFPA 13 system and 200 ft of travel passes Table 1017.2's row at 250 ft. Read
    literally, 1006.2.2.6 would cap it at 125 ft; Gordium's reading (only where a 13D system is installed) is what
    lets it pass, so the row says so, in its detail: the reading 1006.2.2.6 holds, named by its section."""
    got = _items([TABLE, R13D], "nfpa_13", 200)
    outcome, (item,) = got[TABLE]
    assert outcome == "pass"
    (shown,) = item["detail"]["readings"]
    assert shown["id"] == "nfpa_13d_installed" and shown["holder"] == R13D
    assert shown["text"] == f"Gordium's reading (1006.2.2.6) · {LINE}", shown
    assert "Gordium's reading" not in item["name"] and "Gordium's reading" not in (item.get("reason") or "")
    assert item["status"] == present.COMPLIES                        # the reading never moves the status
    # 1006.2.2.6 itself, by the reading, doesn't apply: no row of its own on the story (its reading is on Table
    # 1017.2's row instead, the row it settles)
    assert got[R13D][0] == "not_applicable" and got[R13D][1] == []


@pytest.mark.parametrize("group, system, travel", [
    ("R-3", "nfpa_13r", 200),
    # review round 2: read literally, 1006.2.2.6 caps every R-3 at 125 ft (903.2.8.1 permits 13D in every R-3),
    # unsprinklered too, so an unsprinklered R-3's 150 ft passes Table 1017.2's 200 ft on the reading
    ("R-3", "none", 150),
    ("R-4", "none", 100),             # R-4 Condition 1: 75 ft literally (903.2.8.2); its condition is never stated
    ("R-4", "nfpa_13", 100),
    # review round 3: two or more groups, R-3 among them: the person checking the R-3 part is told the reading
    (["R-3", "B"], "nfpa_13", 200),
    (["R-4", "M"], "none", 100),
])
def test_every_r3_or_r4_without_13d_rests_on_it_too(group, system, travel):
    outcome, (item,) = _items([TABLE], system, travel, group)[TABLE]
    assert _texts(item) == [f"Gordium's reading (1006.2.2.6) · {LINE}"], outcome


@pytest.mark.parametrize("group, system", [
    ("M", "nfpa_13"),            # a store: 1006.2.2.6 is about R-3 and R-4 only (review round 1)
    ("A-2", "nfpa_13"),
    ("M", "none"),
    ("R-3", "nfpa_13d"),         # 13D installed: 125 ft under either reading (1006.2.2.6's own row says it)
    ("R-4", "nfpa_13d"),
])
def test_a_row_the_13d_reading_does_not_settle_never_shows_it(group, system):
    outcome, items = _items([TABLE], system, 200, group)[TABLE]
    assert items, outcome
    for item in items:
        assert not any("1006.2.2.6" in t for t in _texts(item)), (group, system, _texts(item))


def test_with_a_13d_system_1006_2_2_6_s_own_row_shows_its_reading():
    """With a 13D system the 125 ft applies: 1006.2.2.6's own row fails 200 ft and shows its reading without a
    section (its own); Table 1017.2's row isn't settled by it (13D isn't 903.3.1.1 or .2), so it shows none."""
    got = _items([TABLE, R13D], "nfpa_13d", 200)
    outcome, (item,) = got[R13D]
    assert outcome == "fail" and item["status"] == present.FAILS
    assert _texts(item) == [f"Gordium's reading · {LINE}"]
    assert not any("1006.2.2.6" in t for i in got[TABLE][1] for t in _texts(i))


def test_a_row_no_reading_decides_has_none():
    outcome, items = _items(["general.bc_table_1017_2_b"], "nfpa_13", 200, "B")["general.bc_table_1017_2_b"]
    assert items, outcome
    assert all("readings" not in i["detail"] for i in items)


def test_a_row_without_values_shows_another_rule_s_reading_never_misses_it():
    """A row the law gives without a part's values (a rule not written per part, an existing building's guard):
    the condition can't be answered, so the reading is shown (once too often, never missed)."""
    item = each_part._item(f"{TABLE}@-", TABLE, RULES[TABLE]["title"], present.REVIEW, "")
    assert _texts(egress._decorated(item, BUILDING, RULES[TABLE])) == [f"Gordium's reading (1006.2.2.6) · {LINE}"]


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


def test_a_when_on_a_parts_own_measure_is_worked_out_on_the_row():
    """Review round 5: the detail's `when` is worked out with the part's own measures described (parts.yaml), so a row
    whose own figure rules it out doesn't show the reading (it was shown on every row: the measure undescribed)."""
    holder = copy.deepcopy(RULES[R13D])
    f = next(x for x in holder["findings"] if x.get("id") == "nfpa_13d_installed")
    f["also_decides"] = [{"rule": TABLE, "when": "egress_travel_distance > 125"}]
    saved = RULES[R13D]
    RULES[R13D] = holder
    try:
        assert _texts(_items([TABLE], "nfpa_13", 100, "M")[TABLE][1][0]) == []
        assert _texts(_items([TABLE], "nfpa_13", 200, "M")[TABLE][1][0]) != []
    finally:
        RULES[R13D] = saved


def test_the_reports_readings_column_names_another_rules_section(monkeypatch):
    """Review round 5: the project report's readings column names the section of another rule's reading, as the
    pane's detail does ("Gordium's reading (§…) · …"); its own reading names none."""
    from project_report import report
    real = report.joined_rulebook

    def also(book):
        book = copy.deepcopy(book)
        for r in book.get("rules") or []:
            for f in r.get("findings") or []:
                if f.get("id") == "below_ground_not_counted":
                    f["also_decides"] = ["R-1b.height"]
        return book
    monkeypatch.setattr(report, "joined_rulebook", lambda book, files: also(real(book, files)))
    monkeypatch.setattr(report, "sections_lookup", lambda j: lambda file, page, line: "§325-8A")
    cols = report.OUTPUT_HEADERS + report.OUTPUT_EXTRA
    t = report.tables(REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd/spreadsheet_design.yaml")
    row = {r[cols.index("Rule id")]: r for r in t["output"] + t["not_applicable"]}
    assert row["R-1b.height"][cols.index(report.READINGS)].startswith("Gordium's reading (§325-8A) · confirm with")
    assert row["R-1b.lot_coverage"][cols.index(report.READINGS)].startswith("Gordium's reading · confirm with")
