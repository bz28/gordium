"""GOD-264's invariant (coordinator, 2026-12-26: rather than finding the uncited passes one place at a time): on every
real Revit request we keep (the four- and twelve-unit test buildings, the permit models the goldens check), stated
Group R-3 beside twelve dwelling units (a contradiction the check holds on, GOD-259), checked twice from the same
facts: with the architect's confirmation (the stamp model_shows' card gives) and without it (the groups held, unread).
Every result the confirmation changes (a pane line's status, or a row's outcome, words or figures) must say it rests
on the confirmation, or be one of the two lines that are the confirmation's own (the code decision's, the groups'
line). A pane line says it with `groups_confirmed` and the CONFIRMED_ROW sentence; a row says it with
`groups_confirmed` (egress._cite_confirmation marks every row of a rule that reads the groups, the not-applicable
ones folded away included). A row that changes and names nothing fails here, wherever
the groups reached it (a formula, a measure, the routes, Chapter 10...)."""
import copy
import json

import pytest

from design_checker import code_scope
from design_checker.__main__ import answer
from rule_format.rulebook import REPO

SITES = REPO / "test_data/test_sites/new_york/ithaca_city"
PERMITS = REPO / "test_data/permit_models"
WHO, DAY = "A. Architect", "2026-12-26"
# the stated facts that contradict Group R-3 (BCNYS 310.3, 310.4): a multiple family dwelling of twelve units
CONTRADICTION = {"use": "multiple_family", "dwelling_units": 12}
WORK = {"existing_building_work": True, "existing_building_method": "work_area", "alteration_level": "level_2"}
CHANGE = {**WORK, "change_of_occupancy": True, "previous_occupancy_groups": ["S-2"]}
CASES = {
    "twelve_unit": (SITES / "twelve_unit_apartment/revit_check_site_request.json", {}),
    "twelve_unit_existing_work": (SITES / "twelve_unit_apartment/revit_check_site_request.json", WORK),
    "twelve_unit_change_of_occupancy": (SITES / "twelve_unit_apartment/revit_check_site_request.json", CHANGE),
    "four_unit": (SITES / "four_unit_apartment/revit_check_site_request.json", {}),
    "365_connecticut_round_3": (PERMITS / "365_connecticut/revit_request_round_3.json", {}),
    "288_linwood_ave": (PERMITS / "288_linwood_ave/revit_request_after_setup.json", {}),
    "385_rhode_island": (PERMITS / "385_rhode_island/revit_request_after_setup.json", {}),
    "422_auburn_ave": (PERMITS / "422_auburn_ave/revit_request_after_setup.json", {}),
}
# the confirmation's own lines: the code decision's (its why says whose confirmation) and the groups' line
OWN = (".code_scope", ".groups_confirmed")


def _ask(request):
    got = answer(copy.deepcopy(request))
    assert got["ok"], got.get("error")
    return got["result"]


def _runs(path, building_facts):
    request = json.loads(path.read_text(encoding="utf-8"))
    interior = request.setdefault("interior", {"format": "gordium.interior/1", "units": "ft"})
    block = interior.setdefault("building", {})
    block.update({"occupancy_groups": ["R-3"], **building_facts})
    block.pop(code_scope.GROUPS_CONFIRMED, None)
    request["facts"].update(CONTRADICTION)
    shown = answer({"cmd": "model_shows", "id": 1, "protocol": "1.0", "interior": interior,
                    "facts": request["facts"]})
    assert shown["ok"], shown.get("error")
    card = shown["result"]["shown"].get("contradiction")
    assert card and card["confirmable"], card
    stamped = copy.deepcopy(request)
    stamped["interior"]["building"][code_scope.GROUPS_CONFIRMED] = json.dumps(
        {"format": card["format"], "key": card["key"], "groups": card["groups"], "against": card["against"],
         "by": WHO, "at": DAY})
    return _ask(request), _ask(stamped)


def _row_key(row):
    return row["rule"], row["part"], row["id"]


def _row_seen(row):
    return row.get("outcome"), row.get("line"), json.dumps(row.get("values"), sort_keys=True, default=repr)


@pytest.mark.parametrize("case", CASES)
def test_every_result_the_confirmation_changes_says_it_rests_on_it(case):
    held, confirmed = _runs(*CASES[case])
    assert held["which_code"]["code"] is None and held["which_code"]["ask_headline"] in code_scope.GROUP_CONFLICTS
    assert confirmed["which_code"].get("confirmed"), confirmed["which_code"]
    items = confirmed["view"]["items"]
    before = {i["id"]: i for i in held["view"]["items"]}
    said = f"as {WHO} confirmed on {DAY}"
    uncited = []
    for i in items:
        if i.get("groups_confirmed"):
            assert said in (i.get("reason") or ""), i["id"]
            continue
        if i["id"].endswith(OWN) and said in (i.get("reason") or ""):
            continue
        o = before.get(i["id"])
        if o is None or o.get("status") != i.get("status"):
            uncited.append(("line", i["id"], o and o.get("status"), i.get("status")))
    # and every row whose outcome, words or figures changed: its pane line cites it
    cited_rules = {i.get("rule") for i in items if i.get("groups_confirmed")}
    old = {_row_key(r): _row_seen(r) for r in held["egress"]["rows"]}
    for r in confirmed["egress"]["rows"]:
        if old.get(_row_key(r)) == _row_seen(r):
            continue
        if r.get("groups_confirmed") or r["rule"] in cited_rules:
            continue
        uncited.append(("row", r["rule"], r["part"], r["id"], (old.get(_row_key(r)) or (None,))[0], r.get("outcome")))
    assert not uncited, f"{len(uncited)} results changed by the confirmation name nothing: {uncited[:12]}"


def test_a_row_is_marked_only_by_its_own_laws_rules_never_by_a_rule_of_the_same_id_in_another_law(monkeypatch):
    """rows gathers every law's rows, and one rule id can be in two laws: a row is marked by the rule of its own
    law (review of d304a94ea). On the four-unit building with existing-building work, where the confirmed check runs
    the Building Code and then the Existing Building Code: a row among the Building Code's, of a rule id only the
    later law reads the groups with, stays unmarked."""
    from design_checker import egress
    runs, plant, real = {}, {}, egress._law_items

    def law_items(law, measured, values, allowed, rows, results, stated=frozenset()):
        out = real(law, measured, values, allowed, rows, results, stated)
        runs.setdefault(id(rows), []).append(law)            # each check's laws, in order
        if plant and law["key"] == plant["law"]:
            rows.append({k: v for k, v in plant.items() if k != "law"})
        return out
    monkeypatch.setattr(egress, "_law_items", law_items)
    case = (CASES["four_unit"][0], WORK)
    _runs(*case)
    laws = list(runs.values())[-1]                            # the confirmed check's
    assert len(laws) >= 2, [law["key"] for law in laws]
    mine = {r["id"] for r in laws[0]["rules"] if isinstance(r, dict)}
    other = next(r["id"] for law in laws[1:] for r in law["rules"] if isinstance(r, dict)
                 and isinstance(r.get("id"), str) and r["id"] not in mine and egress._reads_groups(r, egress.GROUP_MEASURES))
    plant.update({"law": laws[0]["key"], "rule": other, "part": "planted", "id": "planted", "within": None,
                  "outcome": "needs_review"})
    _, confirmed = _runs(*case)
    planted = [r for r in confirmed["egress"]["rows"] if r["id"] == "planted"]
    assert planted and not planted[0].get("groups_confirmed"), planted
    assert any(r.get("groups_confirmed") for r in confirmed["egress"]["rows"])     # the laws' own rows are


def test_the_confirmation_sentence_names_the_groups_as_the_groups_line_does_and_never_runs_on():
    from design_checker import egress
    sure = {"groups": ["R-3"], "by": WHO, "at": DAY, "mark": "Gordium: Groups confirmed as stated", "reads": {"occupancy_group"}}
    law = {"rules": [{"id": "x.r", "applies_when": 'occupancy_group in ["R-3"]', "check": "true"}]}
    items = [{"rule": "x.r", "reason": "Level 1: needs review", "detail": {"line": "Level 1: needs review"}},
             {"rule": "x.r", "reason": "Complies.", "detail": {"line": "(see R311.7)"}},
             {"rule": "x.r", "reason": "Asks: ", "detail": {"line": "Passes (R311.7.)"}}]
    got = egress._cite_confirmation(items, law, sure)
    said = f"It reads the occupancy groups as stated (Group R-3), as {WHO} confirmed on {DAY}"
    assert [i["reason"].split(" It reads")[0] for i in got] == ["Level 1: needs review.", "Complies.", "Asks."]
    assert [i["detail"]["line"].split(" It reads")[0] for i in got] == ["Level 1: needs review.", "(see R311.7).",
                                                                       "Passes (R311.7.)"]
    assert all(said in i["reason"] and said in i["detail"]["line"] for i in got)
    assert all(".." not in i["reason"] and ". ." not in i["detail"]["line"] for i in got)
    two = egress._cite_confirmation([dict(items[1])], law, {**sure, "groups": ["R-2", "R-3"]})
    assert "as stated (Groups R-2 and R-3)" in two[0]["reason"]
