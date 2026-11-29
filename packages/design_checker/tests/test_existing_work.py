"""Work on an existing building (design_checker/existing_work.py; docs/decisions/2026-11-29_ny_existing_building_code.md,
part b): a new building's answers are untouched; work on an existing building lets no Building Code pass or fail stand
(the Existing Building Code governs: stricter limits on some subjects, the existing level of protection kept on every
other, 401.2, 404.1, 701.2, 704.1); a project that doesn't say keeps its fails, its passes need review, and one line
asks. Never a false pass."""

import pytest

from design_checker import code_scope, existing_work, present
from rule_format.rulebook import REPO, load

BC = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general.yaml"
TIGHT, LOOSE, FLAG = "general.bc_tight", "general.bc_loose", "general.bc_flag"
LAW = {"scope": "building_code", "rules": [{"id": TIGHT, "kind": "rule", "title": "Tight"},
                                           {"id": LOOSE, "kind": "rule", "title": "Loose"},
                                           {"id": FLAG, "kind": "flag", "title": "Flag"}]}


@pytest.fixture(autouse=True)
def tightened(monkeypatch):
    monkeypatch.setattr(existing_work, "tightened", lambda: {TIGHT: ["804.6.1.1"]})


def _item(rule, status):
    return {"id": f"{rule}@x", "rule": rule, "status": status, "mark": present.MARK[status], "reason": "BCNYS words",
            "detail": {"line": "BCNYS words"}}


def _run(given, law=LAW):
    items = [_item(TIGHT, present.COMPLIES), _item(LOOSE, present.COMPLIES), _item(LOOSE, present.FAILS),
             _item(FLAG, present.REVIEW)]
    rows = [{"rule": TIGHT, "outcome": "pass", "reason": "r", "line": "l"},
            {"rule": LOOSE, "outcome": "fail", "reason": "r", "line": "l"}]
    results = {TIGHT: "pass", LOOSE: "fail", FLAG: "needs_review"}
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    out = existing_work.apply(law, items, rows, results, given, own)
    return out, rows, results


def _status(out, rule):
    return [i["status"] for i in out if i.get("rule") == rule]


def test_a_new_building_keeps_every_answer():
    out, rows, results = _run({"existing_building_work": False})
    assert _status(out, TIGHT) == [present.COMPLIES] and _status(out, LOOSE) == [present.COMPLIES, present.FAILS]
    assert results == {TIGHT: "pass", LOOSE: "fail", FLAG: "needs_review"} and rows[0]["outcome"] == "pass"
    assert not [i for i in out if i["id"].startswith("existing_building.")]


def test_not_stated_asks_once_keeps_fails_and_reviews_every_pass():
    """Missing data (principle 4): the project may be a renovation, where no Building Code pass alone is the answer:
    a pass on a rule the Existing Building Code can tighten names its sections, any other the level of protection
    kept (review round 1, skeptic 2: a repair rebuilt to the Building Code's minimum below what the building had)."""
    out, rows, results = _run({})
    assert out[0]["id"] == existing_work.QUESTION_ID and out[0]["status"] == present.REVIEW
    assert "Tight" in out[0]["reason"] and "Loose" in out[0]["reason"]   # the rows it turned, by their titles
    assert _status(out, TIGHT) == [present.REVIEW] and results[TIGHT] == "needs_review"
    assert rows[0]["outcome"] == "needs_review" and "804.6.1.1" in rows[0]["reason"]
    assert _status(out, LOOSE) == [present.REVIEW, present.FAILS] and results[LOOSE] == "fail"   # fails stand
    assert "404.1" in [i for i in out if i.get("rule") == LOOSE][0]["reason"]
    assert rows[1]["outcome"] == "fail"


@pytest.mark.parametrize("method", [None, "prescriptive", "work_area"])
def test_existing_work_lets_no_building_code_answer_stand(method):
    """Whatever the method: repairs keep the existing level of protection under every one (301.2, 404.1), so no
    pass stands; a fail may be what the existing building keeps (101.4.2) or the Existing Building Code relaxes."""
    given = {"existing_building_work": True, **({"existing_building_method": method} if method else {})}
    out, rows, results = _run(given)
    assert out[0]["id"] == existing_work.GOVERNS_ID and "101.2.2" in out[0]["reason"]
    assert _status(out, TIGHT) == [present.REVIEW]
    assert _status(out, LOOSE) == [present.REVIEW, present.REVIEW]
    assert results == {TIGHT: "needs_review", LOOSE: "needs_review", FLAG: "needs_review"}
    assert [r["outcome"] for r in rows] == ["needs_review", "needs_review"]


def test_the_performance_method_lets_no_building_code_pass_stand():
    out, _, results = _run({"existing_building_work": True, "existing_building_method": "performance"})
    assert _status(out, TIGHT) == [present.REVIEW] and _status(out, LOOSE) == [present.REVIEW, present.REVIEW]
    assert not [i for i in out if i["status"] == present.COMPLIES]


def test_no_guarded_answer_is_ever_kinder():
    """Over every statement, an answer is the same or needs review: never a review turned into a pass, never a fail
    into a pass, and a flag untouched."""
    base, _, _ = _run({"existing_building_work": False})
    for given in ({}, {"existing_building_work": True}, {"existing_building_work": True,
                                                         "existing_building_method": "performance"}):
        out, _, _ = _run(given)
        mine = [i for i in out if i.get("rule")]
        assert len(mine) == len(base)
        for a, b in zip(base, mine):
            assert b["status"] in (a["status"], present.REVIEW)
        assert _status(out, FLAG) == [present.REVIEW]


def test_another_law_is_never_guarded():
    house = {**LAW, "scope": "residential_code"}
    out, _, results = _run({"existing_building_work": True}, law=house)
    assert results[LOOSE] == "fail" and not [i for i in out if i["id"].startswith("existing_building.")]


def test_the_facts_read_as_stated_and_a_wrong_word_is_said():
    got, bad = code_scope._given({"existing_building_work": True, "existing_building_method": "work_area"})
    assert got == {"existing_building_work": True, "existing_building_method": "work_area"} and not bad
    got, bad = code_scope._given({"existing_building_work": "yes", "existing_building_method": "work area"})
    assert got == {} and len(bad) == 2 and "Gordium: Project work" in bad[0]
    assert existing_work.facts({"existing_building_method": "bogus"}) == (None, None)


def test_the_walk_covers_every_building_code_rule_once():
    """The records' walk names every rule of the Building Code that can pass (kind rule) exactly once, each with a
    verdict, and a stricter one with the Existing Building Code's sections and words."""
    records = load(existing_work.RECORDS)
    walked = [r["id"] for r in records["rules"]]
    rules = [r["id"] for r in load(BC)["rules"] if r["kind"] == "rule"]
    assert sorted(walked) == sorted(rules) and len(set(walked)) == len(walked)
    for r in records["rules"]:
        assert r["verdict"] in ("stricter", "not_stricter"), r["id"]
        assert r["why"].strip() and r["quote"].strip(), r["id"]
        if r["verdict"] == "stricter":
            assert r["ebcnys"], r["id"]


def test_a_guarded_row_names_its_cause_for_the_pane():
    """The pane sorts what a row needs (panel_data.causes): not stated, the Setup question is a fact the architect
    states (its field), never a person's check; stated work on an existing building, a person checks it."""
    from design_checker import panel_data
    rule = {"id": TIGHT, "kind": "rule", "for_each": "story", "check": "story_exit_count >= 2"}
    _, rows, _ = _run({})
    [c] = panel_data.causes(rule, rows[0], None, None, None, None, {}, {}, ())
    assert c["kind"] == panel_data.MARK and c["field"] == "building.existing_building_work"
    _, rows, _ = _run({"existing_building_work": True})
    [c] = panel_data.causes(rule, rows[0], None, None, None, None, {}, {}, ())
    assert c["kind"] == panel_data.DECIDE
    _, rows, _ = _run({"existing_building_work": False})
    assert existing_work.ROW_KEY not in rows[0] and rows[0]["outcome"] == "pass"
