"""The workbook's Check tab tags each state-law row by its own topic, as the Revit pane names it, never "Egress" (live
eval of four client models, 2026-12-08: 1,833 of 2,086 rows read "Egress · Needs review", smoke alarms, sprinklers and
interior finishes among them). Expected values come from the files the pane's names are kept in (rule_format/
check_sets.yaml, each law's sources.yaml), read here directly, never from the export's own output."""

import collections
import json
from pathlib import Path

import openpyxl
import pytest
import yaml

from design_checker import present
from design_checker.__main__ import answer
from design_checker.check import check_tab_rows

REPO = Path(__file__).resolve().parents[3]
NY = REPO / "regulations/jurisdictions/new_york"
REQUEST = REPO / "test_data/permit_models/288_linwood_ave/revit_request_after_setup.json"
SETS = {s["key"]: s["name"] for s in
        yaml.safe_load((REPO / "packages/rule_format/rule_format/check_sets.yaml").read_text(encoding="utf-8"))["sets"]}
RESULTS = {"Needs review", "Not applicable", "Complies", "Does not comply", "Complies or not applicable",
           "Architect review: not read by Gordium yet"}


def _book(folder: str) -> str:
    """A law's book's title in its own sources.yaml (its first document)."""
    return yaml.safe_load((NY / folder / "1_source_documents/sources.yaml").read_text(encoding="utf-8"))[
        "documents"][0]["title"]


def _item(item_id, name, status, **more):
    return {"id": item_id, "rule": more.pop("rule", None), "name": name, "status": status,
            "mark": present.MARK[status], "proposed": "", "required": "", "reason": "why",
            "detail": {"citation": "", "links": []}, **more}


def _law(item_id, name, status, check_set=None, short="Egress"):
    return _item(item_id, name, status, group=present.LAW_GROUP, law="Egress (NY State Building Code 2025)",
                 law_short=short, law_key="new_york/new_york_state_building", rule=item_id,
                 **({"check_set": check_set} if check_set else {}))


def _view(items):
    return {"items": items, "code_books": [{"key": "new_york/new_york_state_building",
                                            "title": "2025 Building Code of New York State (BCNYS)"}],
            "check_sets": {"sets": [{"key": k, "name": n} for k, n in SETS.items()], "presets": []}}


def test_a_smoke_alarm_row_is_tagged_by_its_topic_never_egress():
    """The smoke alarm's row says the pane's topic and its own result; a law line of no topic says its book; a
    zoning row is as it was; the building-wide rule's Item drops the law's short name."""
    items = [_law("alarm", "Egress · Smoke alarms interconnected (BCNYS 907.2.11.5)", present.REVIEW,
                  "alarms_and_standpipes"),
             _law("finish", "Egress · Interior wall finish class (BCNYS 803.13)", present.NOT_APPLICABLE,
                  "interior_finishes"),
             _law("scope", "Which code governs this building: can't tell yet", present.REVIEW),
             _item("height", "Height", present.REVIEW, group="building", check_set="zoning")]
    rows = {r[2]: r for r in check_tab_rows(_view(items))}
    assert rows["Smoke alarms interconnected (BCNYS 907.2.11.5)"][0] == \
        "Alarms, standpipes and smoke control · Needs review"
    assert rows["Interior wall finish class (BCNYS 803.13)"][0] == "Interior finishes · Not applicable"
    assert rows["Which code governs this building: can't tell yet"][0] == \
        _book("new_york_state_building") + " · Needs review"
    assert rows["Height"][0] == "Needs review"
    assert not any(str(r[0]).startswith("Egress") or str(r[2]).startswith("Egress") for r in rows.values())


def test_an_answer_with_no_catalog_keeps_the_laws_own_words():
    """An older answer (no check_sets, no code_books): the group's title as before, never a row without its result."""
    rows = check_tab_rows({"items": [_law("alarm", "Egress · Smoke alarms", present.REVIEW, "alarms_and_standpipes")]})
    assert rows[0][0] == "Egress · Needs review"


@pytest.fixture(scope="module")
def workbook(tmp_path_factory):
    """The real recording of a client model after Setup (an Ithaca stand-in for its place), replayed through the worker
    with a report path, as the add-in's Export to Excel asks for it."""
    request = json.loads(REQUEST.read_text(encoding="utf-8"))
    path = tmp_path_factory.mktemp("check_tab") / "check.xlsx"
    got = answer({**request, "report": str(path)})
    assert got.get("ok") is True and not got["result"].get("report_error"), str(got)[:500]
    return got["result"]["view"], openpyxl.load_workbook(path, read_only=True)


def _check_rows(wb):
    rows = list(wb["Check"].iter_rows(values_only=True))
    head = next(n for n, r in enumerate(rows) if r and r[0] == "Group")
    return [r for r in rows[head + 1:] if r and r[0]]


def test_on_a_real_model_every_law_row_says_its_topic_and_its_result(workbook):
    view, wb = workbook
    rows = _check_rows(wb)
    law = [i for i in view["items"] if i.get("group") == present.LAW_GROUP]
    assert len(rows) == len(view["items"]) and len(law) > 1000
    # the smoke alarms' rows (BCNYS 907.2.11, the Building Code's smoke alarms) are under the alarms topic
    alarms = [r for r in rows if str(r[7] or "").startswith("907.2.11")]
    assert alarms and all(r[0].startswith(SETS["alarms_and_standpipes"] + " · ") for r in alarms), alarms[:3]
    # no row is tagged by the law's short name, nor its Item led by it
    assert not [r for r in rows if r[0].startswith("Egress") or str(r[2]).startswith("Egress · ")]
    # each law row: a topic of the catalog file or a book's own title, then one of the results the groups say
    books = {_book(f) for f in ("new_york_state", "new_york_state_building", "new_york_state_existing_building")}
    tags = collections.Counter()
    for r in rows:
        topic, _, result = r[0].rpartition(" · ")
        if topic:
            assert (topic in SETS.values() or topic in books) and result in RESULTS, r[0]
            tags[topic] += 1
    assert len(tags) >= 10, tags          # the law's rows span the catalog's topics, not one


def test_on_a_real_model_each_rows_status_word_matches_its_item(workbook):
    """The tag's result is the item's own status, row for row (never changed by the topic)."""
    view, wb = workbook
    words = {present.REVIEW: {"Needs review", "Architect review: not read by Gordium yet"},
             present.NOT_APPLICABLE: {"Not applicable", "Complies or not applicable"},
             present.COMPLIES: {"Complies", "Complies or not applicable"}, present.FAILS: {"Does not comply"}}
    law_ids = [i for i in view["items"] if i.get("group") == present.LAW_GROUP]
    by_name = collections.defaultdict(list)
    for r in _check_rows(wb):
        by_name[r[2]].append(r[0])
    checked = 0
    for i in law_ids:
        name = i["name"].removeprefix(i["law_short"] + " · ") + (" · " + i["note"] if i.get("note") else "")
        tags = {t.rpartition(" · ")[2] for t in by_name[name]}
        if i["status"] in words and len(by_name[name]) == 1:
            assert tags <= words[i["status"]], (i["id"], i["status"], tags)
            checked += 1
    assert checked > 500


def test_on_a_real_model_the_codes_summary_names_each_book_by_its_title(workbook):
    """The Codes summary's law lines and its Code column name each book as its sources.yaml titles it, never
    "Egress (…)"."""
    _, wb = workbook
    first = collections.Counter(r[0] for r in wb["Codes summary"].iter_rows(values_only=True) if r and r[0])
    assert not [k for k in first if str(k).startswith("Egress")], first
    for folder in ("new_york_state", "new_york_state_building", "new_york_state_existing_building"):
        assert first[_book(folder)] >= 1, (folder, first.most_common(8))
