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
