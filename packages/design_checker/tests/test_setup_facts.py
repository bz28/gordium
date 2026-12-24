"""Which Setup facts can still settle a row (design_checker/setup_facts.py), the answer's `setup_facts`: on the
four-unit apartment as the Revit add-in recorded it (the needs-review audit, docs/audits/2026-11-29_needs_review_audit.md),
with only the always-asked facts stated, the facts that settle nothing drop out and every fact the audit found settles
rows stays; a stated fact is never asked again; and, the property, every fact left out truly settles nothing: stating
it, either way, moves no row of the check."""

import copy
import json

import pytest

from design_checker import code_scope, existing_work, setup_facts
from design_checker.__main__ import answer
from rule_format.rulebook import REPO

REQUEST = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json"
LOT = {"dwelling_units": 4, "rooms_let_for_profit": 0, "conversion": False, "primary_buildings": 1, "stories": 2,
       "corner_lot": False, "accessory_dwelling_unit": False, "home_occupation": False, "stream_near_lot": False,
       "abuts_r1_district": False, "primary_buildings_same_use": True}
CORE = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 2,
        "existing_building_work": False}
# the audit's "settle nothing for a four-unit R-2" (its distinct-questions paragraph), the building facts among them;
# but care facility: since PR #307, 308.5's classification flags apply where `occupancy_group_i4 or care_facility`, so
# for an R-2 a No sets them aside, and it is asked (merge train 2026-11-30)
NOTHING = ("other_level_egress_into_corridors", "occupant_load_increased", "merchandise_pads")
# (townhouse units and separate means of egress settle 905.3's rows together, both Yes, and service corridors settles
# a row beside another blank fact's answer: each asked, review round 2)
# (corridors within dwelling units, the audit's tenth, is read by the routes' own measuring: always asked)
# the audit's facts that settle rows here (each its count of rows as the last one left), the building facts
SETTLES = ("assembly_fixed_seating", "assembly_spaces", "special_egress_spaces", "high_rise_building",
           "aircraft_related_occupancy", "underground_building", "stages_or_platforms", "nfpa_13r_heights_within",
           "ambulatory_care_facility", "occupied_outdoor_areas", "emergency_voice_alarm_system", "building_has_atrium",
           "standpipe_system", "mezzanines", "loads_not_by_area", "r2_sleeping_units", "egress_balcony_increase_taken")


_ROUTES = {}


@pytest.fixture(scope="module", autouse=True)
def _routes_once():
    """The routes measured once per drawing: no building fact the walks below vary changes them (corridors within
    dwelling units, the one the routes read, is always asked and never varied), so each check reads the same
    measuring, kept apart per call (a deep copy), and the walk runs in CI's time."""
    import copy
    from design_checker import egress
    real = egress.measure_routes

    def cached(interior, **kw):
        key = json.dumps({k: v for k, v in (interior or {}).items() if k != "building"}, sort_keys=True, default=str) +             json.dumps(kw, sort_keys=True, default=str)
        if key not in _ROUTES:
            _ROUTES[key] = real(interior, **kw)
        return copy.deepcopy(_ROUTES[key])
    egress.measure_routes = cached
    yield
    egress.measure_routes = real


def _ask(building):
    r = json.loads(REQUEST.read_text(encoding="utf-8"))
    r["facts"].update(LOT)
    r["interior"]["building"] = building
    got = answer(r)
    assert got.get("ok"), str(got)[:500]
    return got["result"]


# the core check's own call to setup_facts.settling_detail and the _law_values call that fed it (the Building Code's),
# kept by the core fixture: test_settling_detail_takes_every_answer_to_every_fact calls the real step again from them
_SETTLING = {}


@pytest.fixture(scope="module")
def core():
    from design_checker import egress
    law_values, settling = egress._law_values, setup_facts.settling_detail

    def law_values_kept(law, values, allowed, building, *more):
        if law.get("scope") == code_scope.BUILDING:
            _SETTLING["law_values"] = (law, values, allowed, building, *more)
        return law_values(law, values, allowed, building, *more)

    def settling_kept(*args):
        _SETTLING["settling"] = args
        return settling(*args)
    egress._law_values, setup_facts.settling_detail = law_values_kept, settling_kept
    try:
        return _ask(dict(CORE))
    finally:
        egress._law_values, setup_facts.settling_detail = law_values, settling


def test_the_apartment_asks_only_the_facts_that_can_settle_a_row(core):
    asked = set(core["setup_facts"])
    assert not asked & set(NOTHING), asked & set(NOTHING)
    assert set(SETTLES) <= asked, set(SETTLES) - asked
    # 907.2.9.1's flag (Group R-2's manual fire alarm system) is set aside on a Yes: so it is asked
    assert "manual_fire_alarm_system" in asked
    assert "care_facility" in asked                            # 308.5's flags, set aside on a No (PR #307)
    assert not asked & set(setup_facts.CORE)                   # the form asks those whatever this says


def test_a_fact_only_a_rule_over_parts_reads_is_found_with_its_parts_kinds():
    """Table 1020.3's corridor width row reads corridors within dwelling units beside the corridor's own width: with
    the part's measure kinds (as the check's part_outcome gives them), stating it no settles a row in review."""
    from rule_format.rulebook import REPO as _r, load
    rules = [r for r in load(_r / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/"
                                  "drafted/general.yaml")["rules"] if r["id"] == "general.bc_table_1020_3_corridor_width"]
    assert rules and "corridors_within_dwelling_units" in str(rules[0])
    from rule_format.rulebook import Context, _kinds
    allowed = Context.for_jurisdiction(_r / "regulations/jurisdictions/new_york/new_york_state_building").allowed()
    values = {"occupancy_group": "R-2", "ambulatory_care_facility": False, "special_egress_spaces": False,
              "occupancy_group_i4": False, "other_occupancy_present": True}
    parts = {"corridor": [{"id": "c", "measures": {"corridor_width": 40, "corridor_occupant_load": 60}}]}
    alt = {**values, "corridors_within_dwelling_units": False}
    assert setup_facts._moves(setup_facts._formulas(rules), {"corridors_within_dwelling_units"}, values, alt, parts,
                              _kinds(allowed), allowed)
    assert "corridors_within_dwelling_units" in setup_facts.MEASURED_FROM       # and the routes read it: always asked


def test_a_stated_fact_is_never_asked_again(core):
    stated = {**CORE, "mezzanines": False, "assembly_spaces": False}
    asked = set(_ask(stated)["setup_facts"])
    assert "mezzanines" not in asked and "assembly_spaces" not in asked


def _rows(result):
    return {(r.get("rule"), r.get("id")): r.get("outcome") for r in result["egress"]["rows"]}


@pytest.fixture
def results_only(core, monkeypatch):
    """The walks below (the facts left out, each fact's topics, each fact's count) compare only the check's rule
    results, parts' rows and the pane's items, never which Setup facts it asks: working those out
    (setup_facts.settling_detail, every blank fact tried against every rule) was three quarters of each check again
    and writes nothing else (it fills only setup_facts and the four setup_fact_* parts: setup_fact_sets,
    setup_fact_rules, setup_fact_rules_with and setup_fact_whole), so the checks the walks run
    skip it. The core answer (worked out first: this fixture asks for it) keeps the real one: the facts walked and
    what each is said to settle are its own. GOD-120: on 72 of the walks' checks (every fact left out, each way, and
    four asked facts) the results, rows and items were the same with and without it, 145 s against 642 s. Returns the
    real one (_ask_real)."""
    real = setup_facts.settling_detail
    monkeypatch.setattr(setup_facts, "settling_detail", lambda *a, **k: {})
    return real


def _ask_real(real, building):
    """A check with the real settling_detail, under results_only: the left-out and topics walks run each fact's first
    and last answer so (a yes and a no; one group and two groups; construction types IA and VB; a work sign beside a
    new building), the count walk its yes, so the Setup facts' working-out still meets every fact the walks state, and
    a crash there still fails the walk. The answers between (other groups, types, levels) skip it here: the Building
    Code's real step (the only law these new-building checks run it on) runs with each of them in
    test_settling_detail_takes_every_answer_to_every_fact (GOD-120 review)."""
    stub = setup_facts.settling_detail
    setup_facts.settling_detail = real
    try:
        return _ask(building)
    finally:
        setup_facts.settling_detail = stub


@pytest.mark.parametrize("fact", sorted(code_scope.FACTS))
def test_settling_detail_takes_every_answer_to_every_fact(core, fact):
    """The real settling step (setup_facts.settling_detail) with the fact stated at each answer it takes, beside the
    walks' CORE, on the core check's own law, measuring and code choice, the law's values worked out again for the
    stated building as the check does (egress._law_values): it returns, and gives each blank fact how it settles
    rules in the shape the check reads (egress.py: "alone" a set of rule ids, "together" rule id -> the facts it
    waits on, "any" yes/no), never the stated fact. The walks above skip this step on most answers (results_only:
    GOD-120), so this keeps a crash on any of them failing CI, at about a second an answer, not a whole check."""
    from design_checker import egress
    law, values, allowed, building, *more = _SETTLING["law_values"]
    s_law, measured, *_, interior, decide = _SETTLING["settling"]
    assert s_law is law and isinstance(building, dict)
    answers = setup_facts.answers(code_scope.FACTS[fact])
    assert answers or fact in setup_facts.NOT_ASKED, fact                  # every fact a form asks has answers
    for v in answers:
        stated_building = {**building, fact: v}
        law_values, law_allowed = egress._law_values(law, values, allowed, stated_building, *more)
        block = {**{k: values[k] for k in code_scope.FACTS if k in values}, **stated_building}
        detail = setup_facts.settling_detail(law, measured, law_values, law_allowed, block, interior, decide)
        assert isinstance(detail, dict), (fact, v, detail)
        # never empty: results_only's stand-in gives {}, and the real step finds 39 blank facts or more on every
        # answer here (I-4 the fewest), so a stand-in or a step that works out nothing never passes (review round 1)
        assert detail, (fact, v)
        assert fact not in detail, (fact, v)                                # a stated fact is never asked again
        assert set(detail) <= set(code_scope.FACTS), (fact, v, set(detail) - set(code_scope.FACTS))
        for f, d in detail.items():
            assert set(d) == {"alone", "together", "any"}, (fact, v, f, d)
            assert isinstance(d["alone"], set) and all(isinstance(r, str) for r in d["alone"]), (fact, v, f, d)
            assert isinstance(d["together"], dict) and all(
                isinstance(r, str) and isinstance(o, set) for r, o in d["together"].items()), (fact, v, f, d)
            assert isinstance(d["any"], bool), (fact, v, f, d)


def test_the_facts_left_out_include_those_that_settle_nothing(core):
    left_out = set(setup_facts.candidates(CORE)) - set(core["setup_facts"])
    assert set(NOTHING) <= left_out


@pytest.mark.parametrize("fact", sorted(setup_facts.candidates(CORE)))
def test_each_fact_left_out_moves_no_row_stated_any_way(core, results_only, fact):
    """The property behind leaving a fact out, over every fact the module leaves out (not a list written here): stated
    each way it takes, the check's every rule result and every part's row are the same as with it blank (whole checks
    run again, never the module's own reading). One fact a test (GOD-120: the walk of every fact in one test ran 13
    minutes on CI, near a test's 15-minute limit), as the topics walk below."""
    if fact in core["setup_facts"]:
        return                                           # asked: the walks below check what it settles
    base, rows = core["egress"]["results"], _rows(core)
    answers = setup_facts.answers(code_scope.FACTS[fact])
    for i, v in enumerate(answers):
        now = _ask_real(results_only, {**CORE, fact: v}) if i in (0, len(answers) - 1) else _ask({**CORE, fact: v})
        moved = {k: (base[k], now["egress"]["results"].get(k)) for k in base if base[k] != now["egress"]["results"].get(k)}
        moved_rows = {k: (o, _rows(now).get(k)) for k, o in rows.items() if o != _rows(now).get(k)}
        if fact in existing_work.WORK_SIGNS and v not in (None, False, ""):
            # PR #358: a fact only work on an existing building has (an alteration level, a method, a change of
            # occupancy said yes), stated beside "a new building" (CORE), contradicts it, so neither is read and
            # the Building Code's passes need review (existing_work.new_but_existing). Never asked for a new
            # building (it can only take a pass away): it moves rows to needs review only, and says why
            assert all(after == "needs_review" for _, after in moved.values()), (fact, v, moved)
            assert all(after == "needs_review" for _, after in moved_rows.values()), (fact, v, moved_rows)
            assert existing_work.QUESTION_ID in json.dumps(now["view"]), (fact, v)
            continue
        assert not moved, (fact, v, moved)
        assert not moved_rows, (fact, v, moved_rows)


def test_the_property_catches_a_fact_that_moves_a_row(core):
    """The oracle above, on a fact the module keeps: stating it moves a row (so a module that dropped it would be
    caught)."""
    base = core["egress"]["results"]
    now = _ask({**CORE, "mezzanines": False, "loads_not_by_area": False, "occupied_outdoor_areas": False})
    assert any(base[k] != now["egress"]["results"].get(k) for k in base)
    now = _ask({**CORE, "assembly_spaces": False, "assembly_fixed_seating": False})["egress"]["results"]
    assert any(base[k] != now.get(k) for k in base)


def test_facts_a_row_needs_answered_together_are_both_asked(core):
    """Review round 2: 905.3.1's standpipe rows don't apply only to Group R-2 townhouses whose every unit has its own
    means of egress: neither fact settles them alone, both together do, so both are asked; and so are the Existing
    Building Code's change of occupancy and shared exits beside its alteration level."""
    asked = set(core["setup_facts"])
    assert {"townhouse_units", "separate_means_of_egress"} <= asked
    both = _ask({**CORE, "townhouse_units": True, "separate_means_of_egress": True})["egress"]["results"]
    assert any(core["egress"]["results"][k] != both.get(k) for k in core["egress"]["results"])
    existing = set(_ask({**CORE, "existing_building_work": True})["setup_facts"])
    assert {"change_of_occupancy", "alteration_level"} <= existing


def test_a_part_that_isnt_one_is_never_a_crash():
    got = setup_facts.settling({"rules": [{"id": "x", "kind": "flag", "applies_when": "building_has_atrium",
                                          "for_each": "story", "when_none": "needs_review"}]},
                               {"parts": {"story": ["bad", {"measures": 5}]}}, {}, {}, {}, {"rooms": []}, None)
    assert isinstance(got, set)


def test_a_fact_that_changes_the_code_choice_is_asked():
    """The code choice is tried too: a fact whose answer changes which book governs is asked, whatever the rules
    read (a stand-in decide, as egress.check passes code_scope.decide)."""
    law = {"rules": []}
    decide = lambda facts: "residential_code" if facts.get("separate_means_of_egress") is True else "building_code"
    got = setup_facts.settling(law, {"parts": {}}, {}, {}, dict(CORE), {"rooms": []}, decide)
    assert "separate_means_of_egress" in got
    assert "separate_means_of_egress" not in setup_facts.settling(law, {"parts": {}}, {}, {}, dict(CORE),
                                                                   {"rooms": []}, lambda facts: "building_code")


def test_facts_together_on_a_rule_over_parts_are_tried_with_the_parts_kinds():
    """Review round 4: a rule over corridors reading two blank facts beside a corridor's width is settled only with
    the corridor's measure kinds (as the check gives them): both facts are asked."""
    from rule_format.rulebook import Context
    allowed = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/new_york_state_building").allowed()
    rule = {"id": "t", "kind": "rule", "for_each": "corridor", "applies_when": "not (assembly_spaces or building_has_atrium)",
            "check": "corridor_width >= 44"}
    parts = {"corridor": [{"id": "c", "measures": {"corridor_width": 40}}]}
    got = setup_facts._together(setup_facts._formulas([rule]), ["assembly_spaces", "building_has_atrium"], {}, allowed,
                                parts, {}, {"rooms": []})
    assert set(got) == {"assembly_spaces", "building_has_atrium"}
    assert got == {"assembly_spaces": {"t"}, "building_has_atrium": {"t"}}      # each with the rule it settles


def test_a_fact_a_flag_s_met_when_reads_is_asked():
    """Merge train 2026-11-30 (#328 beside #331): a flag's met_when is one of its formulas. 907.2.9.1's manual fire
    alarm system moved from its applies_when to its met_when (#331): a Yes makes the row met as stated, so the fact
    can settle it and is asked (it was dropped while setup_facts read only applies_when, check and review_when)."""
    from rule_format.rulebook import REPO as _r, Context, load
    rules = [r for r in load(_r / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/"
                                  "drafted/general.yaml")["rules"] if r["id"] == "general.bc_907_2_9_1_group_r2_fire_alarm"]
    assert rules and rules[0].get("met_when") == "manual_fire_alarm_system"
    allowed = Context.for_jurisdiction(_r / "regulations/jurisdictions/new_york/new_york_state_building").allowed()
    values = {"occupancy_group": "R-2"}
    assert "manual_fire_alarm_system" in setup_facts.settling({"rules": rules}, {"parts": {}}, values, allowed,
                                                              dict(CORE), {"rooms": []}, None)


def test_a_fact_the_greatest_story_load_reads_is_asked(monkeypatch):
    """Merge train 2026-11-30 (#328 beside #323): the most occupants any story can hold (1007.1.2's flag) is measured
    only where the building states no mezzanine, no occupied outdoor areas, no loads not by area and no special
    egress spaces. A blank one of them, stated no, moves that measure though no part's load moves: it is asked."""
    from design_checker import occupant_load
    monkeypatch.setattr(occupant_load, "apply", lambda *a, **k: None)          # the parts' loads stay as given
    parts = {"story": [{"id": "L1", "name": "Level 1", "measures": {"story_occupant_load": 30}}]}
    levels = {"measures": {"stories_above_lowest_at_most": 0}, "not_measured": {},
              "more": {"level_ids": ["L1"], "levels": ["Level 1"], "level_floors_ft": [[0, 0]]}}
    measured = {"routes_parts": parts, "load_factors": {}, "building": levels}
    others = {f: False for f in occupant_load.GREATEST_FACTS}
    for fact in occupant_load.GREATEST_FACTS:
        assert fact in setup_facts.LOAD_FACTS
        world = {k: v for k, v in others.items() if k != fact}
        assert setup_facts._loads_move(measured, {"rooms": []}, world, {**world, fact: False}), fact
    # and with every one stated no, the measure is the same either way of an unrelated fact
    assert not setup_facts._loads_move(measured, {"rooms": []}, others, {**others, "building_has_atrium": True})


def test_the_greatest_story_loads_facts_all_blank_are_each_asked(monkeypatch):
    """Review of the merge train 2026-11-30: with every one of the greatest story load's facts blank, none moves it
    alone (the others still keep it unmeasured), but each does beside the others answered no: all of them are asked,
    so 1007.1.2's three-exits row (set aside on the measure) can be settled from the form."""
    from design_checker import occupant_load
    from rule_format.rulebook import REPO as _r, Context, load
    monkeypatch.setattr(occupant_load, "apply", lambda *a, **k: None)          # the parts' loads stay as given
    rules = [r for r in load(_r / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/"
                                  "drafted/general.yaml")["rules"] if r["id"] == "general.bc_1007_1_2_three_or_more_exits"]
    assert rules and "story_occupant_loads_at_most" in rules[0]["applies_when"]
    allowed = Context.for_jurisdiction(_r / "regulations/jurisdictions/new_york/new_york_state_building").allowed()
    parts = {"story": [{"id": "L1", "name": "Level 1", "measures": {"story_occupant_load": 30}}]}
    levels = {"measures": {"stories_above_lowest_at_most": 0}, "not_measured": {},
              "more": {"level_ids": ["L1"], "levels": ["Level 1"], "level_floors_ft": [[0, 0]]}}
    measured = {"routes_parts": parts, "load_factors": {}, "building": levels, "parts": {}}
    stated = {"occupancy_groups": ["B"], "sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 1,
              "existing_building_work": False, "high_rise_building": False}
    got = setup_facts.settling({"rules": rules}, measured, {"occupancy_group": "B", "high_rise_building": False},
                               allowed, stated, {"rooms": []}, None)
    assert set(setup_facts.GREATEST_FACTS) <= got, set(setup_facts.GREATEST_FACTS) - got   # fixed seating too
    assert set(occupant_load.GREATEST_FACTS) | {"assembly_fixed_seating"} <= set(setup_facts.GREATEST_FACTS)


def test_each_fact_is_said_under_topics_or_all(core):
    """The answer's `setup_fact_sets` (the Revit pane asks a fact under the topics turned on and folds the rest:
    docs/decisions/2026-12-04_check_first_topics.md): the same facts as `setup_facts`, each with its check sets or
    "all" (the property is checked fact by fact below)."""
    sets = core["setup_fact_sets"]
    assert set(sets) == set(core["setup_facts"])
    known = {s["key"] for s in core["view"]["check_sets"]["sets"]} | {"all"}
    assert all(v and set(v) <= known for v in sets.values()), sets
    # facts the routes or the occupant loads read move rows of any topic: asked whatever is on
    assert sets["corridors_within_dwelling_units"] == ["all"]
    assert sets["areas_of_refuge"] == ["accessible_exits"]
    # every fact the walk below may need is one it walks (the parameters are every fact the form may leave out)
    assert set(sets) <= set(setup_facts.candidates(CORE))


@pytest.mark.parametrize("fact", sorted(setup_facts.candidates(CORE)))
def test_each_fact_is_said_under_the_topics_of_the_rows_it_settles(core, results_only, fact):
    """The property, checked by whole checks run again (never the module's own reading): stating a fact with named
    topics, each way it takes, moves only results in those topics (or in none), so a question is never folded away
    from a result it settles. One fact a test (CI: one walk of every fact ran 10 minutes, past a part's time limit)."""
    sets = core["setup_fact_sets"]
    if fact not in sets or "all" in sets[fact]:
        return                                           # not asked, or asked whatever is on: nothing to fold
    base = {i["id"]: (i["status"], i.get("check_set")) for i in core["view"]["items"]}
    answers = setup_facts.answers(code_scope.FACTS[fact])
    for n, v in enumerate(answers):
        got = _ask_real(results_only, {**CORE, fact: v}) if n in (0, len(answers) - 1) else _ask({**CORE, fact: v})
        now = {i["id"]: (i["status"], i.get("check_set")) for i in got["view"]["items"]}
        # a result changed or gone, and one that only appears once the fact is stated (review round 3 of the check-first
        # stack: only the results there before were compared)
        moved = {k: base[k][1] for k in base if (now.get(k) or (None,))[0] != base[k][0]}
        moved |= {k: now[k][1] for k in now.keys() - base.keys()}
        assert all(s is None or s in sets[fact] for s in moved.values()), (fact, v, sets[fact], moved)


def test_each_fact_says_how_it_settles_rules(core):
    """The answer's `setup_fact_rules`, `setup_fact_rules_with` and `setup_fact_whole` (plan A3: the Revit Setup
    checklist asks the biggest first): between them the same facts as `setup_facts`, each once. A count is the rules
    an answer settles on its own; the rules it settles only beside other answers are said apart, with those facts
    (eval 2026-12-15, C6: Elevators said 22 where its answer alone settles 9, the other 13 reading
    `shafts_or_floor_openings or elevators`); a fact moving the occupant loads, the routes or the code is never a
    number (the eval's Assembly spaces said 907). Words only: an order."""
    counts, with_, whole = core["setup_fact_rules"], core["setup_fact_rules_with"], core["setup_fact_whole"]
    assert set(counts) | set(whole) == set(core["setup_facts"])
    assert not set(counts) & set(whole)
    assert set(with_) <= set(counts)
    assert all(isinstance(n, int) and n >= 0 for n in counts.values()), counts
    assert all(counts[f] >= 1 or f in with_ for f in counts), counts          # every fact asked settles something
    assert all(w["rules"] >= 1 and w["with"] for w in with_.values()), with_
    assert "corridors_within_dwelling_units" in whole                    # read by the routes: any rule may move
    assert counts["elevators"] == 9 and with_["elevators"] == {"rules": 13, "with": ["shafts_or_floor_openings"]}
    assert counts["shafts_or_floor_openings"] == 0 and with_["shafts_or_floor_openings"]["with"] == ["elevators"]
    assert "areas_of_refuge" in counts and "areas_of_refuge" not in with_
    # T10: the facts settling exactly the same rules alone are named together, each with the same count
    same = core.get("setup_fact_rules_same") or {}
    assert all(f in counts and counts[f] >= 1 and all(counts[o] == counts[f] and f in same[o] for o in others)
               for f, others in same.items()), same


def test_two_facts_settling_the_same_rules_are_said_together():
    """T10 ("62" twice is really 62): `setup_fact_rules_same` names, for each fact whose answer alone settles a set of
    rules, the other facts settling exactly that set; a set merely the same size, a fact settling none alone, or one
    moving the whole check is never named. None where no two share one (the answer then carries no such part)."""
    from design_checker.egress import _fact_rules

    def d(alone=(), together=None, any_=False):
        return {"alone": set(alone), "together": together or {}, "any": any_}
    kept = {"special_height_area_provisions": d({"a", "b"}), "unwalled_covered_areas": d({"a", "b"}),
            "construction_type": d({"a", "b", "c"}), "atrium": d({"x", "y"}), "elevators": d(), "shafts": d(),
            "mezzanines": d({"a", "b"}, any_=True)}
    out = _fact_rules(kept)
    assert out["setup_fact_rules_same"] == {"special_height_area_provisions": ["unwalled_covered_areas"],
                                            "unwalled_covered_areas": ["special_height_area_provisions"]}
    assert out["setup_fact_rules"]["atrium"] == 2                  # the same size, other rules: never named
    three = _fact_rules({**kept, "standpipe_system": d({"b", "a"})})["setup_fact_rules_same"]
    assert three["standpipe_system"] == ["special_height_area_provisions", "unwalled_covered_areas"]
    assert _fact_rules({"atrium": d({"x"}), "elevators": d()})["setup_fact_rules_same"] is None
    assert _fact_rules(None)["setup_fact_rules_same"] is None


@pytest.mark.parametrize("fact", ["areas_of_refuge", "elevators", "fire_rated_glazing", "shafts_or_floor_openings"])
def test_a_facts_count_is_the_rules_its_answer_alone_moves(core, results_only, fact):
    """The property, checked by whole checks run again: stating the fact either way, every other blank fact left
    blank, moves exactly the rules its count says (too high ranked Elevators above lines that settle more: C6; too low
    would rank a question below one that settles less)."""
    counts = core["setup_fact_rules"]
    if fact not in counts:
        return
    base = {}
    for i in core["view"]["items"]:
        base.setdefault(i["rule"], set()).add(i["status"])
    moved = set()
    for v in (True, False):
        now = {}
        got = _ask_real(results_only, {**CORE, fact: v}) if v else _ask({**CORE, fact: v})
        for i in got["view"]["items"]:
            now.setdefault(i["rule"], set()).add(i["status"])
        moved |= {r for r in base.keys() | now.keys() if base.get(r) != now.get(r)}
    assert len(moved) == counts[fact], (fact, counts[fact], sorted(moved)[:10])


def test_the_memo_never_hands_a_yes_no_answer_to_a_count():
    """The worked-answer memo (_SEEN) keys each value with its type: True == 1 == 1.0 as Python keys, but a formula
    reads a yes/no and a number apart, so a remembered answer is always the one worked out afresh (focused review of
    #496's speedup)."""
    cases = [("x", "boolean", (True, 1, 1.0)), ("x >= 1", "number", (1, True, 1.0))]
    for text, kind, vals in cases:
        setup_facts._SEEN.clear()
        for v in vals:
            fresh = setup_facts._value_worked(text, {"x": v}, {"x": kind})
            assert setup_facts._value(text, {"x": v}, {"x": kind}) == fresh, (text, v)
            assert type(setup_facts._value(text, {"x": v}, {"x": kind})) is type(fresh), (text, v)
    setup_facts._SEEN.clear()
