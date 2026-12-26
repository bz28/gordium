"""Work on an existing house: the Residential Code's own guard, before and after, on the real rulebook
(design_checker/existing_work.py `_apply_house`; docs/decisions/2026-11-30_existing_houses_which_law.md).

A house the Residential Code covers is governed, for work on it as an existing building, by that code's Appendix BO
(19 NYCRR 1227.2(d)(1); R102.6.1). Before this guard, a basement stair altered in an existing house passed R318.7's
headroom, landings and risers on a new stair's limits, though Appendix BO can be stricter there (BO105.10.2 to
BO105.10.4): a false pass. Here one fully measured basement stair, every stair rule of the real rulebook run on it,
then the guard: stated new, every answer as before; stated existing or not stated, no rule Appendix BO can make
stricter passes, and every other answer stands."""

import copy

import pytest

from design_checker import each_part, existing_work, present
from rule_format.rulebook import REPO, load

RC = load(REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml")
LAW = {"scope": "residential_code", "rules": RC["rules"]}
# a 36 in wide straight basement stair, 13 risers of 7 1/2 in, 10 in treads, 6 ft 10 in headroom, 36 in landings,
# a handrail on one side: within every new-stair limit of R318.7
STAIR = {"id": "s1", "name": "Basement stair", "measures": {
    "stair_riser_height": 7.5, "stair_tread_depth": 10, "stair_headroom": 82, "stair_clear_width": 36,
    "stair_clear_width_at_handrail": 32, "stair_handrail_sides": 1, "stair_riser_count": 13,
    "stair_riser_variation": 0, "stair_tread_variation": 0, "stair_spiral": False, "stair_serves_sleeping_loft": False,
    "stair_vertical_rise": 97.5, "stair_exterior": False, "stair_top_landing": True, "stair_bottom_landing": True,
    "stair_width": 36, "stair_top_landing_width": 36, "stair_bottom_landing_width": 36, "stair_landing_depth": 36,
    "stair_straight_run": True, "stair_landings_rectangular": True, "stair_top_door": False,
    "stair_top_door_swings_over": False, "stair_top_door_exterior": False, "stair_at_enclosed_garage": False,
    "stair_top_landing_drop": 0, "stair_to_grade_serving_deck": False, "stair_egress_door_access": False,
    "stair_treads_identical": True, "stair_bulkhead": False, "stair_required_egress": True}}
STRICTER = set(existing_work.house_tightened())


def _checked():
    stairs = [r for r in RC["rules"] if r.get("for_each") == "stair"]
    got = each_part.check_parts(copy.deepcopy(stairs), {"stair": [copy.deepcopy(STAIR)]}, {}, {})
    return got["items"], got["rows"], got["results"]


def _guarded(given):
    items, rows, results = _checked()
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    return existing_work.apply(LAW, items, rows, results, given, own), rows, results


def _passes(items):
    return {i["rule"] for i in items if i.get("rule") and i["status"] == present.COMPLIES}


def test_the_stair_passes_the_new_stair_rules_before_the_guard():
    """The setup: the stair meets the new-stair limits, so headroom, risers, treads and landings pass."""
    items, _, _ = _checked()
    passed = _passes(items)
    assert {"general.r318_7_2_stair_headroom", "general.r318_7_5_1_stair_riser_height_max",
            "general.r318_7_5_2_stair_tread_depth_min", "general.r318_7_6_top_landing_width",
            "general.r318_7_6_straight_run_landing_depth", "general.r318_7_1_stair_clear_width_above_handrail",
            "general.r318_7_8_stair_handrail_one_side"} <= passed


def test_stated_new_every_answer_is_as_before():
    before, _, results_before = _checked()
    after, _, results_after = _guarded({"existing_building_work": False})
    assert [(i["id"], i["status"]) for i in after] == [(i["id"], i["status"]) for i in before]
    assert results_after == results_before


@pytest.mark.parametrize("given", [{"existing_building_work": True}, {}, {"existing_building_work": "maybe"}],
                         ids=["stated existing", "not stated", "unreadable"])
def test_an_existing_house_passes_nothing_appendix_bo_can_make_stricter(given):
    """After: no rule the walk finds Appendix BO can make stricter passes (headroom, risers, treads, landings); the
    rest pass as before (width, BO105.10.1 only relaxes; a handrail, BO105.10.6 the same as R318 and R320); the one
    line first; every turned row names its Appendix BO section."""
    before, _, _ = _checked()
    after, rows, results = _guarded(given)
    passed_before, passed_after = _passes(before), _passes(after)
    assert not passed_after & STRICTER
    assert passed_after == passed_before - STRICTER
    assert {"general.r318_7_1_stair_clear_width_above_handrail", "general.r318_7_8_stair_handrail_one_side"} \
        <= passed_after
    line = after[0]
    assert line["id"] in (existing_work.HOUSE_GOVERNS_ID, existing_work.HOUSE_QUESTION_ID)
    assert line["status"] == present.REVIEW and "Appendix BO" in line["reason"]
    for i in after:
        if i.get("rule") in passed_before & STRICTER:
            assert i["status"] == present.REVIEW and any(s in i["reason"] for s in existing_work.house_tightened()[
                i["rule"]]), i["rule"]
    assert not [k for k, v in results.items() if v == "pass" and k in STRICTER]
    assert not [r for r in rows if r.get("outcome") == "pass" and r.get("rule") in STRICTER]


def test_the_before_and_after_in_numbers():
    """The PR's own before and after, pinned: what passes on this stair for a new house and an existing one."""
    before, _, _ = _checked()
    after, _, _ = _guarded({"existing_building_work": True})
    turned = sorted(_passes(before) - _passes(after))
    assert turned == ["general.r318_7_2_stair_headroom", "general.r318_7_5_1_stair_riser_height_max",
                      "general.r318_7_5_1_stair_riser_variation_max", "general.r318_7_5_2_stair_tread_depth_min",
                      "general.r318_7_5_2_stair_tread_variation_max", "general.r318_7_6_bottom_landing_width",
                      "general.r318_7_6_stair_bottom_landing", "general.r318_7_6_stair_top_landing",
                      "general.r318_7_6_straight_run_landing_depth", "general.r318_7_6_top_landing_width"]


# ---- the two skeptics' findings (review round 1), each pinned -------------------------------------------------------
GUARD = "general.r321_1_1_guard_required_open_side"


def _guard_rows(drop, given, interior=None, guard=True, sides=None):
    """R321.1.1 on one open side (guard: an existing guard there, or not), run on the real rule, then the guard."""
    rule = next(r for r in RC["rules"] if r["id"] == GUARD)
    side = {"id": "o1", "name": "Platform edge", "measures": {"open_side_drop": drop, "guard_present": guard}}
    got = each_part.check_parts([copy.deepcopy(rule)], {rule["for_each"]: [side] if sides is None else sides}, {}, {})
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    out = existing_work.apply(LAW, got["items"], got["rows"], got["results"], given, own, None, interior)
    return out, got["results"]


def test_a_guard_none_required_is_not_the_answer_for_an_existing_house():
    """Skeptics 1 and 2: R321.1.1 needs no guard at a drop of 30 in or less, so its answer is not applicable, not a
    pass; but in a work area the building official may require one where an existing guard is dangerous (BO105.10.7
    item 2). For an existing house, or one not stated new, that not applicable needs review; stated new, it stands."""
    new, results = _guard_rows(24, {"existing_building_work": False})
    assert results[GUARD] == "not_applicable"
    for given in ({"existing_building_work": True}, {}):
        out, results = _guard_rows(24, given)
        row = next(i for i in out if i.get("rule") == GUARD)
        assert row["status"] == present.REVIEW and results[GUARD] == "needs_review", given
        assert "BO105.10.7" in row["reason"] and "doesn't ask it here" in row["reason"]
        # made as every rule item is (review round 2): the part's own name and key, and the law's decoration
        assert row["name"] == "Platform edge" and row["part"]["id"] == "o1" and row["element"] == "Platform edge"
        assert row["id"] == f"{GUARD}@-/o1"
    rule = next(r for r in RC["rules"] if r["id"] == GUARD)
    side = {"id": "o1", "name": "Platform edge", "measures": {"open_side_drop": 24, "guard_present": True}}
    got = each_part.check_parts([copy.deepcopy(rule)], {"open_side": [side]}, {}, {})
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    out = existing_work.apply(LAW, got["items"], got["rows"], got["results"], {"existing_building_work": True}, own,
                              None, None, lambda i: {**i, "code": {"section": "R321.1.1"}})
    assert next(i for i in out if i.get("rule") == GUARD)["code"] == {"section": "R321.1.1"}
    assert existing_work.house_turns()[GUARD] == ("pass", "not_applicable")
    # review round 2: no existing guard there (guard_present no), or no open side at all: nothing for BO105.10.7
    # item 2 ("where the existing guards are deemed dangerous") to reach, so not applicable stands
    for given in ({"existing_building_work": True}, {}):
        out, results = _guard_rows(24, given, guard=False)
        assert results[GUARD] == "not_applicable" and not [i for i in out if i.get("rule") == GUARD], given
        out, results = _guard_rows(24, given, sides=[])
        assert results[GUARD] == "not_applicable" and not [i for i in out if i.get("rule") == GUARD], given


@pytest.mark.parametrize("work", [{"alteration_level": "level_2"}, {"change_of_occupancy": True},
                                  {"existing_building_method": "work_area"}, "room"],
                         ids=["alteration level", "change of occupancy", "method", "room in the work area"])
def test_a_house_stated_new_beside_facts_only_existing_work_has_is_not_read_as_new(work):
    """Skeptic 2: stated new beside an alteration level, a change of occupancy, a method or a room marked in the work
    area (each only work on an existing building has): neither is read, so the question line asks and no rule
    Appendix BO can make stricter passes."""
    interior = {"rooms": [{"id": "r1", "in_work_area": True}]} if work == "room" else None
    given = {"existing_building_work": False, **({} if work == "room" else work)}
    items, rows, results = _checked()
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    after = existing_work.apply(LAW, items, rows, results, given, own, None, interior)
    assert after[0]["id"] == existing_work.HOUSE_QUESTION_ID and "only work on an existing building has" in \
        after[0]["reason"]
    assert not _passes(after) & STRICTER
    # the Building Code's guard reads the same contradiction
    bc = {"scope": "building_code", "rules": [{"id": "general.bc_x", "kind": "rule", "title": "X"}]}
    item = {"id": "x@1", "rule": "general.bc_x", "status": present.COMPLIES, "reason": "ok", "detail": {}}
    out = existing_work.apply(bc, [item], [], {}, given, own, None, interior)
    assert out[0]["id"] == existing_work.QUESTION_ID and out[1]["status"] == present.REVIEW


@pytest.mark.parametrize("law", ["house", "building"])
def test_a_project_stated_new_asks_each_fact_its_contradiction_rests_on_and_changes_no_outcome(law):
    """GOD-232 (found live on the twelve-unit): stated new beside a method and a change of occupancy, the guard asked
    only Gordium: Project work, so the facts the contradiction rests on (in a topic Setup folds last under New) were
    reached only by search. Every item that asks Project work now asks each such fact too, by its own field, with how
    to settle it either way; every status, reason and result is as before, and nothing is asked twice. Fails on revert
    (the items' causes held Project work's alone)."""
    given = {"existing_building_work": False, "existing_building_method": "work_area", "change_of_occupancy": True}
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    if law == "house":
        items, rows, results = _checked()
        rulebook = LAW
    else:
        rulebook = {"scope": "building_code", "rules": [{"id": "general.bc_x", "kind": "rule", "title": "X"}]}
        items = [{"id": "x@1", "rule": "general.bc_x", "status": present.COMPLIES, "reason": "ok", "detail": {}}]
        rows, results = [], {}
    rows_before, results_before = copy.deepcopy(rows), copy.deepcopy(results)
    after = existing_work.apply(rulebook, copy.deepcopy(items), rows, results, given, own)
    # the same answer, causes aside: the outcome of the guard before GOD-232
    orig = existing_work.sign_causes
    try:
        existing_work.sign_causes = lambda b, v: []
        r2, res2 = copy.deepcopy(rows_before), copy.deepcopy(results_before)
        plain = existing_work.apply(rulebook, copy.deepcopy(items), r2, res2, given, own)
    finally:
        existing_work.sign_causes = orig
    strip = lambda xs: [{k: v for k, v in i.items() if k != "causes"} for i in xs]   # noqa: E731
    assert strip(after) == strip(plain) and rows == r2 and results == res2
    asking = [i for i in after if any(c.get("key") == "fact:existing_building_work" for c in i.get("causes") or [])]
    assert asking and asking[0]["id"] in (existing_work.HOUSE_QUESTION_ID, existing_work.QUESTION_ID)
    for i in asking:
        keys = [c["key"] for c in i["causes"]]
        assert keys == ["fact:existing_building_work", "fact:existing_building_method", "fact:change_of_occupancy"], keys
        method, change = i["causes"][1], i["causes"][2]
        assert method["field"] == "building.existing_building_method" and method["kind"] == "mark"
        assert change["field"] == "building.change_of_occupancy"
        assert "Gordium: Existing building method" in method["words"] and "choose Not stated" in method["words"]
        assert "choose No" in change["words"] and "choose Existing building work" in change["words"]
    # the items that don't ask Project work ask nothing new
    for a, p in zip(after, plain):
        if a not in asking:
            assert a.get("causes") == p.get("causes")
    # stated new with no sign, or stated existing: nothing added
    for clean in ({"existing_building_work": False}, {"existing_building_work": True, "change_of_occupancy": True}):
        out = existing_work.apply(rulebook, copy.deepcopy(items), copy.deepcopy(rows_before),
                                  copy.deepcopy(results_before), clean, own)
        assert not [c for i in out for c in i.get("causes") or [] if c.get("key") in
                    ("fact:existing_building_method", "fact:change_of_occupancy") and c.get("words", "").startswith(
                        "Stated a new building")], clean


def test_the_signs_named_and_asked_are_the_same_facts():
    """GOD-232: the contradiction's words (new_but_existing) and its asks (sign_causes) read one list (sign_keys),
    each WORK_SIGNS fact asked with words of its own; a sign stated in the check's values counts as in the block."""
    assert set(existing_work.SIGN_ASK_PARTS) == set(existing_work.WORK_SIGNS)
    every = {k: True for k in existing_work.WORK_SIGNS}
    assert [c["measure"] for c in existing_work.sign_causes({}, every)] == list(existing_work.WORK_SIGNS)
    assert existing_work.sign_causes({"change_of_occupancy": False, "alteration_level": ""}, None) == []


def test_the_pane_asks_every_fact_of_the_contradiction_at_once_each_saying_how_to_settle_it():
    """GOD-232, review round 1: the pane's asks (ui_data.asks_of) of the guard's line, stated new beside every fact
    only existing work has: Project work and each fact, by its own field, each card's headline how a new building
    settles it (never the field's "Say which method the work follows"); the alteration level asked beside the method
    (ui_data._method_first leaves a level out under an unsettled method, but this one is part of the contradiction: both
    settled in one check). Fails on revert of either ui_data change, or of the asks."""
    from design_checker import ui_data
    given = {"existing_building_work": False, "existing_building_method": "prescriptive", "alteration_level": 2,
             "change_of_occupancy": True, "bed_and_breakfast": True, "previous_occupancy_groups": ["R-3"]}
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}   # noqa: E731
    bc = {"scope": "building_code", "rules": [{"id": "general.bc_x", "kind": "rule", "title": "X"}]}
    item = {"id": "x@1", "rule": "general.bc_x", "status": present.COMPLIES, "reason": "ok", "detail": {}}
    out = existing_work.apply(bc, [item], [], {}, given, own)
    asks = ui_data.asks_of({**out[0], "group": present.LAW_GROUP}, {"rule_kinds": {}})
    by = {a["field"]: a for a in asks}
    assert set(by) == {"building.existing_building_work", "building.existing_building_method",
                       "building.alteration_level", "building.change_of_occupancy", "building.bed_and_breakfast",
                       "building.previous_occupancy_groups"}, list(by)
    assert by["building.existing_building_method"]["headline"] == \
        "Choose Not stated for the existing building method, or say the work is on an existing building"
    assert by["building.alteration_level"]["headline"].startswith("Choose Not stated for the alteration level")
    assert by["building.change_of_occupancy"]["headline"].startswith("Answer No to the change of occupancy")
    assert by["building.previous_occupancy_groups"]["headline"].startswith("Clear the previous occupancy groups")
    assert "in Revit's Project Information" in by["building.previous_occupancy_groups"]["why"]
    bb = by["building.bed_and_breakfast"]["why"]
    assert bb.count("which") == 1 and "the house" not in bb and "is stated" not in bb, bb
    assert by["building.bed_and_breakfast"]["headline"].startswith("Answer No to Bed and breakfast,")
    assert all(a["kind"] == "mark" for a in asks)
    # the level's own rule stands where nothing contradicts: an unstated project asks the method first, never the level
    rows = [{"kind": "mark", "key": "fact:existing_building_method", "words": "x", "elements": [],
             "measure": "existing_building_method", "field": "building.existing_building_method"},
            {"kind": "mark", "key": "fact:alteration_level", "words": "y", "elements": [],
             "measure": "alteration_level", "field": "building.alteration_level"}]
    plain = ui_data.asks_of({"status": present.REVIEW, "group": present.LAW_GROUP, "causes": rows}, {"rule_kinds": {}})
    assert [a["field"] for a in plain] == ["building.existing_building_method"]
    assert plain[0]["headline"] == ui_data.FIELD_HEADLINES["building.existing_building_method"]


def test_the_walk_holds_the_skeptics_stricter_verdicts():
    """Skeptic 1: a bed and breakfast conversion's BO108.4 (an escape opening's sill within 14 ft of grade with a
    ladder, or a sprinkler system, or an exterior stair) is stricter than R319.1 and R319.2.3; an exterior door's
    landing that is also an altered basement stair's keeps its depth and width (BO105.10.3). Skeptic 2: a sleeping
    loft's ceiling against BO105.9's 6 ft 8 in (when unsure, stricter)."""
    walked = existing_work.house_tightened()
    assert walked["general.r319_2_3_escape_opening_max_sill_height"] == ["BO108.4"]
    assert walked["general.r319_1_sleeping_room_escape_opening_operable"] == ["BO108.4"]
    assert walked["general.r318_3_exterior_door_landing_width"] == ["BO105.10.3"]
    assert walked["general.r318_3_exterior_door_landing_depth"] == ["BO105.10.3"]
    assert walked["general.r315_3_sleeping_loft_ceiling_height"] == ["BO105.9", "BO107.2.3"]
    assert walked["general.r319_1_loft_room_escape_opening_operable"] == ["BO108.4"]


def test_end_to_end_a_house_check_carries_the_guard():
    """Through egress.check, as every host calls it: the ranch stated existing carries the line that Appendix BO
    governs; stated new, none; not stated, the question."""
    import sys
    from pathlib import Path
    sys.path.insert(0, str(Path(__file__).parent))
    import egress_house
    from design_checker import egress
    import yaml
    house = yaml.safe_load((REPO / "test_data/interior_houses/1_ranch_compliant/house.yaml").read_text(encoding="utf-8"))
    found = egress.laws(REPO / "regulations/jurisdictions/new_york/ithaca_city")
    ids = {}
    for name, work in (("new", False), ("existing", True), ("unstated", None)):
        values = {**egress_house.HOUSE, "stories_above_grade_plane": 1, "dwelling_units": 1}
        values.pop("existing_building_work")
        if work is not None:
            values["existing_building_work"] = work
        got = egress.check(copy.deepcopy(found), copy.deepcopy(house), values, egress_house.ALLOWED)
        ids[name] = {i["id"] for i in got["items"]}
        if work is not False:
            assert not [k for k, v in got["results"].items() if v == "pass" and k in STRICTER], name
    assert existing_work.HOUSE_GOVERNS_ID in ids["existing"] and existing_work.HOUSE_QUESTION_ID in ids["unstated"]
    assert not {existing_work.HOUSE_GOVERNS_ID, existing_work.HOUSE_QUESTION_ID} & ids["new"]
