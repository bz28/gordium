"""Work on an existing building (design_checker/existing_work.py; docs/decisions/2026-11-29_ny_existing_building_code.md,
part b): a new building's answers are untouched; work on an existing building lets no Building Code pass or fail stand
(the Existing Building Code governs: stricter limits on some subjects, the existing level of protection kept on every
other, 401.2, 404.1, 701.2, 704.1); a project that doesn't say keeps its fails, its passes need review, and one line
asks. Never a false pass."""

import copy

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
    zoning = {**LAW, "scope": None}
    out, _, results = _run({"existing_building_work": True}, law=zoning)
    assert results == {TIGHT: "pass", LOOSE: "fail", FLAG: "needs_review"}
    assert not [i for i in out if i["id"].startswith(("existing_building.", "existing_house."))]


# ---- a house: the Residential Code's guard (Appendix BO governs work on an existing house) -------------------------
RC = REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml"
HEADROOM, DOOR = "general.r318_7_2_stair_headroom", "general.r318_2_egress_door_clear_width"
HOUSE_LAW = {"scope": "residential_code", "rules": [{"id": HEADROOM, "kind": "rule", "title": "Headroom"},
                                                    {"id": DOOR, "kind": "rule", "title": "Door"},
                                                    {"id": FLAG, "kind": "flag", "title": "Flag"}]}


def _run_house(given, values=None):
    items = [_item(HEADROOM, present.COMPLIES), _item(DOOR, present.COMPLIES), _item(HEADROOM, present.FAILS),
             _item(FLAG, present.REVIEW)]
    rows = [{"rule": HEADROOM, "outcome": "pass", "reason": "r", "line": "l"},
            {"rule": DOOR, "outcome": "pass", "reason": "r", "line": "l"}]
    results = {HEADROOM: "pass", DOOR: "pass", FLAG: "needs_review"}
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    return existing_work.apply(HOUSE_LAW, items, rows, results, given, own, values), rows, results


def test_a_new_house_keeps_every_answer():
    out, rows, results = _run_house({"existing_building_work": False})
    assert [i["status"] for i in out] == [present.COMPLIES, present.COMPLIES, present.FAILS, present.REVIEW]
    assert results == {HEADROOM: "pass", DOOR: "pass", FLAG: "needs_review"}
    assert [r["outcome"] for r in rows] == ["pass", "pass"]


def test_an_existing_house_passes_nothing_appendix_bo_can_make_stricter():
    """Stated existing: Appendix BO governs (R102.6.1). A stair headroom pass needs review (BO105.10.2: an altered
    basement stair keeps the headroom it had), naming the section; a door's pass stands (BO holds new work to the code,
    BO105.2, and only relaxes a replacement door, BO105.2.2); fails stand; one line says Appendix BO governs."""
    out, rows, results = _run_house({"existing_building_work": True})
    assert out[0]["id"] == existing_work.HOUSE_GOVERNS_ID and out[0]["status"] == present.REVIEW
    assert "Appendix BO" in out[0]["reason"] and "Headroom" in out[0]["reason"] and "BO105.8" in out[0]["reason"]
    head = [i for i in out if i.get("rule") == HEADROOM]
    assert [i["status"] for i in head] == [present.REVIEW, present.FAILS]
    assert "BO105.10.2" in head[0]["reason"] and "existing house" in head[0]["reason"]
    assert _status(out, DOOR) == [present.COMPLIES]
    assert results == {HEADROOM: "needs_review", DOOR: "pass", FLAG: "needs_review"}
    assert [r["outcome"] for r in rows] == ["needs_review", "pass"] and "BO105.10.2" in rows[0]["reason"]
    [c] = head[0]["causes"]
    assert c["kind"] == "confirm" and c["topic"] == existing_work.HOUSE_CONFIRM_TOPIC


def test_a_house_not_stated_new_asks_and_passes_nothing_appendix_bo_can_make_stricter():
    """Not stated (missing data, principle 4): the house may be existing work; the same passes need review, one line
    asks the question, naming the rows it turned; stated in a word Gordium can't read, said so."""
    out, rows, results = _run_house({})
    assert out[0]["id"] == existing_work.HOUSE_QUESTION_ID and "Headroom" in out[0]["reason"]
    assert out[0]["causes"][0]["field"] == "building.existing_building_work"
    assert _status(out, HEADROOM) == [present.REVIEW, present.FAILS] and _status(out, DOOR) == [present.COMPLIES]
    assert results[HEADROOM] == "needs_review" and rows[0]["outcome"] == "needs_review"
    out, _, _ = _run_house({"existing_building_work": "yes"})
    assert out[0]["id"] == existing_work.HOUSE_QUESTION_ID and "Can't be read" in out[0]["reason"]
    assert _status(out, HEADROOM)[0] == present.REVIEW
    out, _, _ = _run_house({"existing_building_work": True}, {"existing_building_work": False})   # two ways: neither
    assert out[0]["id"] == existing_work.HOUSE_QUESTION_ID and _status(out, HEADROOM)[0] == present.REVIEW


def test_no_house_answer_is_ever_kinder():
    base, _, _ = _run_house({"existing_building_work": False})
    for given in ({}, {"existing_building_work": True}, {"existing_building_work": "maybe"}):
        out, _, _ = _run_house(given)
        mine = [i for i in out if i.get("rule")]
        assert len(mine) == len(base)
        for a, b in zip(base, mine):
            assert b["status"] in (a["status"], present.REVIEW)


def test_the_house_walk_covers_every_residential_code_rule_once():
    """The records' walk names every Residential Code rule that can pass (kind rule) exactly once, each with a
    verdict, its Appendix BO words and why; a stricter one with its sections. And the sections the walk found can be
    stricter (BO105.9, BO105.10.2 to BO105.10.4, BO105.10.7, BO108.4) each reach at least one rule, so none is dropped
    unnoticed."""
    records = load(existing_work.HOUSE_RECORDS)
    walked = [r["id"] for r in records["rules"]]
    rules = [r["id"] for r in load(RC)["rules"] if r["kind"] == "rule"]
    assert sorted(walked) == sorted(rules) and len(set(walked)) == len(walked)
    for r in records["rules"]:
        assert r["verdict"] in ("stricter", "not_stricter", existing_work.HOUSE_OWN), r["id"]
        assert r["why"].strip() and r["quote"].strip(), r["id"]
        assert bool(r["bo"]) == (r["verdict"] in ("stricter", existing_work.HOUSE_OWN)), r["id"]
    # Appendix BO's own: the finished basement bedroom's ceiling height (R313.1.2, BO105.9) and the change of
    # occupancy's, every room's (BO107.2.3), nothing else yet
    assert existing_work.house_own() == {"general.r313_1_2_work_area_room_ceiling_height": ["BO105.9"],
                                         existing_work.COO_CEILING: ["BO107.2.3"]}
    found = {s for v in existing_work.house_tightened().values() for s in v}
    assert found == {"BO105.9", "BO105.10.2", "BO105.10.3", "BO105.10.4", "BO105.10.7", "BO107.2.3", "BO108.4"}
    stairs = {"general.r318_7_2_stair_headroom", "general.r318_7_5_1_stair_riser_height_max",
              "general.r318_7_5_2_stair_tread_depth_min", "general.r318_7_6_top_landing_width",
              "general.r321_1_1_guard_required_open_side"}
    assert stairs <= set(existing_work.house_tightened())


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


def _asks(item):
    from design_checker import ui_data
    return ui_data.asks_of({**item, "group": present.LAW_GROUP}, {"rule_kinds": {}})


def test_a_guarded_row_names_its_cause_for_the_pane():
    """The pane sorts what a row needs by its causes, which the guard sets on the items it turns (review round 1,
    skeptic 1: set on the rows, after the panel had read them, it was never seen): not stated, the Setup question,
    a fact the architect states on Project Information, never a person's check; stated work on an existing building,
    a person's check by hand. The question line itself asks the same question (one card)."""
    from design_checker import panel_data, ui_data
    out, _, _ = _run({})
    for i in [out[0]] + [i for i in out if i.get("rule") in (TIGHT, LOOSE) and i["status"] == present.REVIEW]:
        [c] = i["causes"]
        assert c["kind"] == panel_data.MARK and c["field"] == "building.existing_building_work", i["id"]
        [a] = _asks(i)
        assert a["kind"] == ui_data.MARK and a["field"] == "building.existing_building_work", i["id"]
        assert a["key"] == "field:building.existing_building_work"
    # stated work on an existing building: nothing is missing from the model, the Existing Building Code governs; a
    # person's check against it, one card under "confirm against the code", never one that needs something from the
    # architect (measure, mark: the coordinator, 2026-11-29), and #299's person_check leaves it as it is
    out, _, _ = _run({"existing_building_work": True})
    for i in [i for i in out if i["status"] == present.REVIEW and i.get("rule") != FLAG]:
        [c] = i["causes"]
        assert c["kind"] == panel_data.CONFIRM and c["key"] == "confirm:existing_building_work", i["id"]
        [a] = _asks(i)
        assert a["kind"] == ui_data.CONFIRM and not a.get("field") and a["topic"] == existing_work.CONFIRM_TOPIC, i["id"]
        assert a["why"].startswith("Check this against the Existing Building Code") and "301.3" in a["why"]
        assert ui_data.person_check(a, i, None) == a
    out, rows, _ = _run({"existing_building_work": False})
    assert rows[0]["outcome"] == "pass"
    assert not [i for i in out if i.get("causes")]


def test_a_turned_row_never_says_complies_and_its_how_far_is_a_review_rows():
    """Review round 1, skeptic 1: a turned pass kept "...: complies" at the end of its reason and "2 ft to spare" as
    its how far off, words of a pass on a row in review."""
    items = [{**_item(TIGHT, present.COMPLIES), "reason": "Level 1: Two exits (BCNYS 1007.1.1): complies",
              "how_far": "2 ft to spare", "open": {"gordium": "x"}},
             {**_item(LOOSE, present.FAILS), "reason": "Level 1: Door 30 in", "how_far": "2 in short"}]
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    for given in ({}, {"existing_building_work": True}):
        out = existing_work.apply(LAW, [dict(i) for i in items], [], {}, given, own)
        tight = next(i for i in out if i.get("rule") == TIGHT)
        assert not tight["reason"].endswith("complies") and tight["reason"].endswith("(BCNYS 1007.1.1)")
        assert tight["how_far"] == "2 ft to spare if confirmed" and "open" not in tight
    out = existing_work.apply(LAW, [dict(i) for i in items], [], {}, {"existing_building_work": True}, own)
    assert next(i for i in out if i.get("rule") == LOOSE)["how_far"] == "2 in short; see why"
    assert existing_work.COMPLIES_END.sub("", "A: complies (stated: x)") == "A (stated: x)"


def test_the_facts_are_read_from_the_values_too_and_two_ways_is_neither():
    """Review round 1 (cold reviewer): code_scope.decide reads the building facts from the check's values as well,
    the building block's standing; the guard reads them the same way, and the two stating the work two ways is
    neither (never the block's "new" over the values' "existing")."""
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    items = [_item(TIGHT, present.COMPLIES)]
    out = existing_work.apply(LAW, list(items), [], {}, {}, own, {"existing_building_work": False})
    assert _status(out, TIGHT) == [present.COMPLIES] and len(out) == 1
    out = existing_work.apply(LAW, list(items), [], {}, None, own, {"existing_building_work": True})
    assert out[0]["id"] == existing_work.GOVERNS_ID
    out = existing_work.apply(LAW, list(items), [], {}, {"existing_building_work": False}, own,
                              {"existing_building_work": True})
    assert out[0]["id"] == existing_work.QUESTION_ID and existing_work.DISAGREE in out[0]["reason"]
    assert _status(out, TIGHT) == [present.REVIEW]


def test_a_word_gordium_cant_read_is_said_and_never_decides_the_book():
    """Review round 1 (cold reviewer): a mistyped Project work once made code_scope.decide say it couldn't tell
    which code covers the building, a house's too. What the work is never decides the book: the guard's line says
    the word can't be read, and the passes need review as if not stated."""
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    out = existing_work.apply(LAW, [_item(TIGHT, present.COMPLIES)], [], {}, {"existing_building_work": "yes"}, own)
    assert out[0]["id"] == existing_work.QUESTION_ID and out[0]["reason"].startswith("Can't be read: Gordium: Project work")
    assert "until it is stated in a word Gordium reads" in out[0]["reason"]   # review round 4
    assert _status(out, TIGHT) == [present.REVIEW]
    # review round 3: the rows and their asks never tell the architect who typed a word that it isn't stated
    tight = next(i for i in out if i.get("rule") == TIGHT)
    assert "isn't stated" not in tight["reason"] and "can't be read" in tight["reason"]
    assert all("Not stated" not in c["words"] and "can't be read" in c["words"] for i in out for c in i["causes"])
    out = existing_work.apply(LAW, [_item(TIGHT, present.COMPLIES)], [], {}, {}, own)
    assert all("Not stated" in c["words"] for i in out for c in i["causes"])
    house = {"use": "one_family_detached", "dwelling_units": 1, "stories_above_grade_plane": 2}
    for bad in ({"existing_building_work": "yes"}, {"existing_building_method": "work area"}):
        assert code_scope.decide(house, bad)["code"] == code_scope.decide(house, {})["code"] is not None


# ---- part c2: the Existing Building Code's own law ------------------------------------------------------------------

def _sq(x0, y0, x1, y1):
    return [[x0, y0], [x1, y0], [x1, y1], [x0, y1]]


def test_the_existing_building_law_runs_only_for_stated_existing_work_never_a_house():
    """Its state.yaml runs_for: run where the building block (or the check's values) states work on an existing
    building, read; never where it is new, unstated or unreadable, and never for a house the Residential Code covers
    (a later plan); a law without runs_for always runs."""
    law = {"runs_for": existing_work.RUNS_FOR}
    assert existing_work.runs(law, {"existing_building_work": True}, {}, {"code": "building_code"})
    assert existing_work.runs(law, {"existing_building_work": True}, {}, {"code": None})
    assert existing_work.runs(law, None, {"existing_building_work": True}, None)
    for building, scope in (({"existing_building_work": True}, {"code": "residential_code"}),
                            ({"existing_building_work": False}, None), ({}, None),
                            ({"existing_building_work": "yes"}, None)):
        assert not existing_work.runs(law, building, {}, scope), (building, scope)
    assert existing_work.runs({}, {}, {}, {"code": "residential_code"})


def test_the_stated_level_is_checked_against_the_work_area_drawn():
    """604.1: Level 3 where the work area exceeds 50 percent of the building area. A stated Level 2 with more than half
    the floor area drawn marked in the work area, or Level 3 with half or less, isn't read (its rows need review) and
    one line says why, measured on the floors drawn (a partial model inflates the share: the coordinator, 2026-11-29);
    any room marked with Level 1 stated (a work area is reconfigured space, which Level 1 has none of); no room marked
    checks nothing. The floors are named as the stories are (`levels`), never all_levels' roofs and datums."""
    interior = {"rooms": [{"level": "L1", "floor": _sq(0, 0, 10, 10), "in_work_area": True},
                          {"level": "L1", "floor": _sq(10, 0, 20, 10), "in_work_area": False},
                          {"level": "L2", "floor": _sq(0, 0, 10, 10)}],
                "levels": [{"id": "L1", "name": "Level 1"}, {"id": "L2", "name": "Level 2"}, {"id": "L3"}],
                "all_levels": [{"id": "L1"}, {"id": "L2"}, {"id": "L3"}, {"id": "Roof"}]}
    got = existing_work.work_area_share(interior)
    assert abs(got["share"] - 1 / 3) < 1e-9 and got["floors"] == ["Level 1", "Level 2"] and got["all_floors"] is False
    why = existing_work.level_contradiction({"alteration_level": "level_3"}, interior)
    assert why and "33 percent" in why and "measured on the floors drawn" in why and "not every floor is drawn" in why
    assert existing_work.level_contradiction({"alteration_level": "level_2"}, interior) is None
    # any room marked in the work area with Level 1 stated: Level 1 has no reconfigured space (602, 202 WORK AREA;
    # review of part c2's gating, a skeptic: over half the floor marked once left Level 1 read, hiding Chapter 8)
    assert "Level 1 alteration has none of" in existing_work.level_contradiction({"alteration_level": "level_1"}, interior)
    assert existing_work.level_checked({"alteration_level": "level_3", "x": 1}, interior) == {"x": 1}
    over = {**interior, "rooms": [{**r, "in_work_area": True} for r in interior["rooms"]]}
    assert "over 50 percent" in existing_work.level_contradiction({"alteration_level": "level_2"}, over)
    assert existing_work.level_contradiction({"alteration_level": "level_3"}, over) is None
    none_marked = {**interior, "rooms": [{k: v for k, v in r.items() if k != "in_work_area"} for r in interior["rooms"]]}
    assert existing_work.work_area_share(none_marked) is None
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    # the level line only under the work area method (GOD-81: level_items' own test below)
    [item] = existing_work.level_items({}, {"alteration_level": "level_3", "existing_building_method": "work_area"},
                                       interior, own)
    assert item["status"] == present.REVIEW and item["causes"][0]["field"] == "building.alteration_level"
    # review of fix/room-fields-normalised: a work area mark Gordium can't read ("yes", 1) may say Yes, so the share is
    # read with it in and out, either contradicting the level taking it away (before, only an exact Yes counted: a
    # stated Level 1 stood beside such a room, and a Level 2 the room would carry over 50 percent)
    for mark in ("yes", 1, "TRUE", 0):
        alone = {**interior, "rooms": [{"level": "L1", "floor": _sq(0, 0, 10, 10), "name": "Hall", "in_work_area": mark},
                                       {"level": "L1", "floor": _sq(10, 0, 20, 10), "in_work_area": False}]}
        why = existing_work.level_contradiction({"alteration_level": "level_1"}, alone)
        assert why and "Level 1 alteration has none of" in why and "Hall, whose work area mark" in why, (mark, why)
        assert existing_work.level_checked({"alteration_level": "level_1", "x": 1}, alone) == {"x": 1}
        carried = {**interior, "rooms": [{"level": "L1", "floor": _sq(0, 0, 10, 4), "in_work_area": True},      # 40%
                                         {"level": "L1", "floor": _sq(0, 4, 10, 7), "name": "Hall", "in_work_area": mark},
                                         {"level": "L1", "floor": _sq(0, 7, 10, 10), "in_work_area": False}]}
        why = existing_work.level_contradiction({"alteration_level": "level_2"}, carried)
        assert why and "over 50 percent" in why and "70 percent" in why, (mark, why)
        why = existing_work.level_contradiction({"alteration_level": "level_3"}, carried)     # 40 percent with it out
        assert why and "40 percent" in why, (mark, why)
    for none in (False, None, "", "  "):                      # No, left out or blank: no mark, read as before
        plain = {**interior, "rooms": [{"level": "L1", "floor": _sq(0, 0, 10, 10), "in_work_area": none}]}
        assert existing_work.level_contradiction({"alteration_level": "level_1"}, plain) is None, none


def test_the_stated_level_is_read_only_under_the_work_area_method():
    """GOD-81: every rule of the Existing Building Code that reads the alteration level sits behind work_area_method, so
    a level kept from an earlier choice under another method, or none, is never read: no level line (even where the
    work area drawn contradicts it), and the law's values leave it out; the Existing Building Code's line says it was
    set aside, never a pass. Under the work area method, stated and read, the level line is as before."""
    interior = {"rooms": [{"level": "L1", "floor": _sq(0, 0, 10, 10), "in_work_area": True},
                          {"level": "L1", "floor": _sq(10, 0, 20, 10), "in_work_area": False}],
                "levels": [{"id": "L1", "name": "Level 1"}]}
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    level = {"alteration_level": "level_3"}                                # 50 percent marked: Level 3 contradicted
    work_area = {**level, "existing_building_method": "work_area"}
    [item] = existing_work.level_items({}, work_area, interior, own)
    assert item["id"] == existing_work.LEVEL_ID and item["status"] == present.REVIEW
    assert existing_work.level_items({}, level, interior, own, {"existing_building_method": "work_area"})   # the values'
    assert existing_work.level_read(work_area) and existing_work.without_level(work_area, {}) == (work_area, {})
    assert existing_work.level_set_aside_words(work_area) == ""
    for building, values, said in (
            ({**level, "existing_building_method": "prescriptive"}, {}, "the method stated is prescriptive"),
            ({**level, "existing_building_method": "performance"}, {}, "the method stated is performance"),
            (level, {}, "no method is stated"),
            ({}, level, "no method is stated"),                                # a level sent in the check's values
            ({**level, "existing_building_method": "Work"}, {}, "the method can't be read"),
            (work_area, {"existing_building_method": "prescriptive"}, "the method can't be read")):   # two ways
        assert not existing_work.level_read(building, values), (building, values)
        assert existing_work.level_items({}, building, interior, own, values) == [], (building, values)
        b, v = existing_work.without_level(building, values)
        assert "alteration_level" not in b and "alteration_level" not in v, (building, values)
        words = existing_work.level_set_aside_words(building, values)
        assert "Level 3" in words and "isn't read" in words and said in words, (building, values, words)
    # no level given: nothing said
    assert existing_work.level_set_aside_words({"existing_building_method": "prescriptive"}) == ""
    # said on the Existing Building Code's line, the method as stated, every answer still needs review
    out, _, results = _run({"existing_building_work": True, "existing_building_method": "prescriptive",
                            "alteration_level": "level_2"})
    assert out[0]["id"] == existing_work.GOVERNS_ID
    assert "alteration level stated (Level 2; Gordium: Alteration level) isn't read" in out[0]["reason"]
    assert "the method stated is prescriptive" in out[0]["reason"]
    assert set(results.values()) == {"needs_review"}
    out, _, _ = _run({"existing_building_work": True, "existing_building_method": "work_area",
                      "alteration_level": "level_2"})
    assert "isn't read" not in out[0]["reason"]


def test_a_stated_method_rules_chapters_7_and_8_out_only_where_it_can_stand():
    """1302.1: the performance method applies to Groups A, B, E, F, I-2, M, R and S (Group U only in a change of
    occupancy), never with Group H, I-1, I-3 or I-4. A stated performance method takes the work area method away
    (Chapters 7 and 8's flags not shown) only where every stated group lets it; groups not stated, or one it doesn't:
    not ruled out (review of part c2's gating, a skeptic). Prescriptive always rules it out; work area never."""
    m = lambda **f: code_scope.building_measures(f).get("work_area_method")   # noqa: E731
    assert m(existing_building_method="prescriptive") is False
    assert m(existing_building_method="work_area") is True
    assert m(existing_building_method="performance", occupancy_groups=["R-2", "B"]) is False
    for groups in ([], ["R-2", "I-1"], ["H-3"], ["I-4"], ["U"]):
        assert m(existing_building_method="performance", **({"occupancy_groups": groups} if groups else {})) is None
    assert m(existing_building_method="performance", occupancy_groups=["U"], change_of_occupancy=True) is False


def test_a_work_fact_stated_two_ways_is_neither():
    """Review round 2 of part c2: the building block and the check's values stating the level, a change of occupancy,
    shared exits or corridors or the method two ways: neither is read (as the work itself), so its flags show."""
    assert existing_work.two_ways({"alteration_level": "level_1", "change_of_occupancy": False},
                                  {"alteration_level": "level_2", "change_of_occupancy": False}) == ["alteration_level"]
    assert existing_work.two_ways({"alteration_level": "level_1"}, {}) == []


def test_the_level_line_never_rounds_across_50_percent_or_to_nothing():
    """Review round 3 of part c2: 50.2 percent read "50 percent ... over 50 percent", a tiny marked room "0 percent",
    and Level 1's line always ended "over 50 percent it is Level 3"."""
    assert existing_work._percent(0.502) == "50.2 percent" and existing_work._percent(0.4999) == "just under 50 percent"
    assert existing_work._percent(0.004) == "under 1 percent" and existing_work._percent(0.5) == "50 percent"
    rooms = [{"level": "L1", "floor": _sq(0, 0, 10, 10), "in_work_area": True},
             {"level": "L1", "floor": _sq(10, 0, 100, 10)}]
    why = existing_work.level_contradiction({"alteration_level": "level_1"}, {"rooms": rooms})
    assert "10 percent" in why and "Level 3" not in why


def test_a_porch_drawn_as_a_room_is_read_in_the_building_area_and_out_of_it():
    """Review round 1 of the outdoor rooms PR: a porch drawn as a room (model_measurement/routes/outdoor.py) may be
    building area or not (202 AREA, BUILDING: an area with no surrounding walls counts under the roof or floor above),
    so the share is read with it and without it, and either contradicting the stated level takes the level away. A
    living room of 400 sq ft marked in the work area, a bedroom of 300 not, a porch of 160 not: 46.5 percent with the
    porch (Level 2 read), 57 percent without it (Level 2 isn't read)."""
    def rooms(liv, bed, porch):
        return {"rooms": [{"id": "liv", "level": "L1", "floor": _sq(0, 0, 20, 20), "in_work_area": liv},
                          {"id": "bed", "level": "L1", "floor": _sq(20, 0, 35, 20), "in_work_area": bed},
                          {"id": "p", "name": "Porch", "level": "L1", "floor": _sq(35, 0, 43, 20), "in_work_area": porch}],
                "levels": [{"id": "L1", "name": "Level 1"}]}
    why = existing_work.level_contradiction({"alteration_level": "level_2"}, rooms(True, False, False))
    assert why and "57 percent" in why and "leaving out Porch, drawn as outdoors" in why, why
    # the other way: the porch marked, counted it carries the share over half (Level 3 read), left out it doesn't
    why = existing_work.level_contradiction({"alteration_level": "level_3"}, rooms(False, True, True))
    assert why and "43 percent" in why, why
    # one that may be a porch is read each way too (review round 2: "Front porch" was read with it alone)
    maybe = rooms(True, False, False)
    maybe["rooms"][2]["name"] = "Front porch"
    why = existing_work.level_contradiction({"alteration_level": "level_2"}, maybe)
    assert why and "57 percent" in why, why
    # one the floor refuses (no level, a level not listed, an id another room shares) is read each way too (round 3)
    for odd in ({"level": None}, {"level": "L9"}, {"id": "bed"}):
        refused = rooms(True, False, False)
        refused["rooms"][2].update(odd)
        why = existing_work.level_contradiction({"alteration_level": "level_2"}, refused)
        assert why and "57 percent" in why, (odd, why)
    # the rooms a reading leaves out are named, never "the rooms" as if all (review round 4): 500/900 is the porch
    # kept and the deck left out
    two = {"rooms": [{"id": "liv", "level": "L1", "floor": _sq(0, 0, 20, 20), "in_work_area": True},
                     {"id": "bed", "level": "L1", "floor": _sq(20, 0, 40, 20), "in_work_area": False},
                     {"id": "p", "name": "Porch", "level": "L1", "floor": _sq(40, 0, 45, 20), "in_work_area": True},
                     {"id": "d", "name": "Deck", "level": "L1", "floor": _sq(45, 0, 60, 20), "in_work_area": False}],
           "levels": [{"id": "L1", "name": "Level 1"}]}
    why = existing_work.level_contradiction({"alteration_level": "level_2"}, two)
    assert "56 percent" in why and "leaving out Deck, drawn" in why, why
    # more rooms that may be outdoors than are read each way: the level isn't read, saying why
    many = rooms(True, False, False)
    many["rooms"] += [{"id": f"p{i}", "name": "Porch", "level": "L1", "floor": _sq(0, 20 + i, 1, 21 + i)}
                      for i in range(existing_work.OUTDOOR_MOST)]
    assert "rooms drawn may be outdoors" in existing_work.level_contradiction({"alteration_level": "level_2"}, many)
    # a porch named otherwise is an indoor room as before: one reading, 46.5 percent, Level 2 read
    plain = rooms(True, False, False)
    plain["rooms"][2]["name"] = "Sunroom"
    assert existing_work.level_contradiction({"alteration_level": "level_2"}, plain) is None


def test_a_house_pass_met_as_stated_is_guarded_as_the_pass_it_is():
    """Main's met as stated (a rule's pass resting on the architect's statement, each_part._met) merged in: on a rule
    Appendix BO can make stricter it needs review for an existing house, as a pass does; stated new, it stands."""
    def run(given):
        items = [{**_item(HEADROOM, present.MET)}]
        rows = [{"rule": HEADROOM, "outcome": present.MET, "reason": "r", "line": "l"}]
        results = {HEADROOM: present.MET}
        own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
        return existing_work.apply(HOUSE_LAW, items, rows, results, given, own), rows, results
    out, rows, results = run({"existing_building_work": True})
    assert _status(out, HEADROOM) == [present.REVIEW] and results[HEADROOM] == "needs_review"
    assert rows[0]["outcome"] == "needs_review"
    out, rows, results = run({"existing_building_work": False})
    assert _status(out, HEADROOM) == [present.MET] and results[HEADROOM] == present.MET


@pytest.mark.parametrize("mark", ["yes", "True", 1, 0, "Yes "])
@pytest.mark.parametrize("where, key", [("rooms", "in_work_area"), ("rooms", "in_addition"),
                                        ("openings", "replacement")])
def test_a_room_or_window_mark_that_cant_be_read_may_say_existing_work(where, key, mark):
    """Review of fix/room-fields-normalised: beside Project work New, a room's work area or addition mark, or a
    window's replacement mark, counted only when exactly Yes, so one Gordium can't read ("yes", 1) read as no sign and
    the project as new (its passes kept). Now it may say Yes, as the building's own signs already read: the project
    isn't read as new. No, blank or left out stays no sign."""
    new = {"existing_building_work": False}
    item = {"id": "X1", key: mark}
    why = existing_work.new_but_existing(new, new, {}, {where: [item]})
    assert why and "can't be read (it may say Yes)" in why, why
    assert existing_work.new_but_existing(new, new, {}, {where: [{**item, key: True}]})
    for none in (False, None, "", "  "):                  # whitespace is no mark, as _unread_marks reads it
        assert existing_work.new_but_existing(new, new, {}, {where: [{**item, key: none}]}) is None, none


def test_unreadable_work_area_marks_are_read_at_their_least_and_most_and_named_either_way():
    """Review of fix/room-fields-normalised, round 3: (1) with no room marked an exact Yes, "every unreadable room out"
    gives no share and "every one in" may be over half, yet some of them in may be half or less, contradicting Level
    3: the least share, the smallest such room alone in, is read too. (2) A reading that takes such rooms as outside
    the work area names them."""
    def rooms(*marks_areas):
        x, out = 0, []
        for i, (mark, width) in enumerate(marks_areas):
            out.append({"id": f"r{i}", "name": f"Room {i}", "level": "L1", "floor": _sq(x, 0, x + width, 10),
                        "in_work_area": mark})
            x += width
        return {"rooms": out, "levels": [{"id": "L1", "name": "Level 1"}]}
    for a, b in (("yes", "no"), (1, 0)):
        mixed = rooms((a, 40), (b, 40), (False, 20))         # all in 80 percent; Room 0 or 1 alone in, 40 percent
        why = existing_work.level_contradiction({"alteration_level": "level_3"}, mixed)
        assert why and "40 percent" in why and "reading as in the work area Room" in why, (a, b, why)
        assert "reading as outside the work area Room" in why, why
    # a Yes room with an unreadable one, Level 3: the reading with it out names it as read outside the work area
    named = rooms((True, 40), ("yes", 40), (False, 20))
    why = existing_work.level_contradiction({"alteration_level": "level_3"}, named)
    assert why and "40 percent" in why and "reading as outside the work area Room 1, whose work area mark" in why, why


@pytest.mark.parametrize("path", ["outdoor", "off_plan"])
def test_a_share_only_an_unreadable_mark_gives_counts_on_the_outdoor_and_off_plan_paths(path):
    """Review round 3 of fix/room-fields-normalised (3): the more-than-8-outdoor-rooms and off-plan paths read the
    share with the unreadable marks in too, so a level beside such a room alone isn't read there either."""
    rooms = {"rooms": [{"id": "r0", "name": "Room 0", "level": "L1", "floor": _sq(0, 0, 40, 10), "in_work_area": "yes"},
                       {"id": "r1", "name": "Room 1", "level": "L1", "floor": _sq(40, 0, 100, 10),
                        "in_work_area": False}], "levels": [{"id": "L1", "name": "Level 1"}]}
    if path == "outdoor":
        _check_many(rooms)
    else:
        _check_off(rooms)


def _check_many(many):
    # more rooms that may be outdoors than are read each way, the only mark one that can't be read: the level isn't read
    many["rooms"] += [{"id": f"p{i}", "name": "Porch", "level": "L1", "floor": _sq(0, 20 + i, 1, 21 + i)}
                      for i in range(existing_work.OUTDOOR_MOST + 1)]
    assert "rooms drawn may be outdoors" in (existing_work.level_contradiction({"alteration_level": "level_2"}, many)
                                             or "")


def _check_off(off):
    # a room off the plan, the only mark one that can't be read: Level 2 isn't read on a share that leaves it out
    off["rooms"].append({"id": "x", "name": "Unplaced", "level": "L1", "on_plan": False})
    got = existing_work.level_contradiction({"alteration_level": "level_2"}, off) or ""
    assert got.startswith(existing_work.LEVEL_OFF_PLAN.split("{")[0]) and "not on the plan" in got, got


def test_a_turned_pass_under_every_reading_keeps_its_figures_never_complies():
    """GOD-134's round 1: a pass under every reading says its figures after "complies"; turned to review by the
    existing-building guard, it kept "complies under every reading: …" (COMPLIES_END took only a line's end or " (").
    The verdict goes, the figures stay."""
    from rule_format import parts
    line = "Door 1: Door swings (BCNYS 1010.1.2.1): complies" + parts.UNDER_EVERY_READING + "4.0 to 9.8 occupants"
    items = [{**_item(TIGHT, present.COMPLIES), "reason": line, "detail": {"line": line}, "open": {"gordium": "x"}}]
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    for given in ({}, {"existing_building_work": True}):
        out = existing_work.apply(LAW, [copy.deepcopy(i) for i in items], [], {}, given, own)
        tight = next(i for i in out if i.get("rule") == TIGHT)
        assert tight["status"] != present.COMPLIES
        assert "complies" not in tight["reason"], tight["reason"]
        assert tight["reason"].endswith("(BCNYS 1010.1.2.1): under every reading: 4.0 to 9.8 occupants"), tight["reason"]
    assert existing_work._turned(line, "WHY") == ("WHY. Door 1: Door swings (BCNYS 1010.1.2.1): under every reading: "
                                                  "4.0 to 9.8 occupants")
