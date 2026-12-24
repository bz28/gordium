"""The where-provided features (docs/decisions/2026-12-01_where_provided_features.md): each a yes/no building fact (and
the "no ramps" tick for the ramps), a No setting aside only the Building Code rules whose law applies solely where the
building has the feature: not applicable, its line saying it rests on the architect's statement, never a pass. A No the
model contradicts isn't read; its rows stay in review naming what the model shows."""

import itertools
import re

import pytest

from design_checker import code_scope, egress, present, ui_data
from rule_format.rulebook import REPO, _outcome, load

RULES = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general"
FEATURES = tuple(code_scope.WHERE_PROVIDED) + (code_scope.RAMPS,)
# the rules a No sets aside, by the feature condition each reads (the decision record's table: its law applies only
# where the building has the feature). Pinned here so a rule never starts or stops reading one unseen
EXPECTED = {
    "fire_rated_glazing": 28, "fire_rated_glazing and horizontal_exits": 1, "special_fire_protectives": 9,
    "smoke_barriers": 11, "smoke_partitions": 8, "smoke_partitions and elevators": 1, "elevators": 7,
    "elevators and special_door_hardware": 1, "areas_of_refuge": 7,
    "shafts_or_floor_openings or elevators": 13, "exit_passageways": 11,
    "horizontal_exits": 8, "egress_balconies": 4, "exterior_exit_stairways": 5,
    "smoke_control_system or smokeproof_enclosures or underground_building or high_rise_building or aircraft_related_occupancy": 15, "building_has_ramps": 17, "special_rooms_or_uses": 17,
    "special_interior_finishes": 16, "special_door_hardware": 8, "alternative_systems": 4, "accessory_occupancies": 3}
# the sections of the audit's feature list whose law reaches beyond the feature, so no feature fact sets them aside
STAY = ("716_3_4_fire_window_glazing", "1009_2_1_elevators_required", "1009_7_exterior_areas_for_assisted_rescue",
        "1009_10_directional_signage", "713_1_shafts_and_exit_stairways", "705_2_3_1_balconies",
        "903_3_1_2_2_corridors_balconies_13r", "903_2_11_6_other_required_systems", "1010_2_4_locks_and_latches",
        "1029_2_egress_court_width", "1029_3_egress_court_construction", "705_12_parapets", "705_12_1_parapet_construction",
        "705_10_1_voids", "705_2_1_type_i_ii_projections", "705_2_2_type_iii_iv_v_projections",
        "705_4_exterior_wall_materials", "705_7_1_type_iii_floor_assemblies",
        # review round 1: the table rates (or forbids) every window in a rated wall, a plain one too; 909.1 reaches
        # every smoke control system another section requires
        "table_716_1_3__fire_windows", "909_1_smoke_control_scope",
        # 713.12: an exit stair enclosure may end at its top enclosure (707.5); 1009.8.1, 1009.8.2, 1009.11: 1010.2.4
        # item 8 asks a two-way system at a locked door from an outdoor area; 710.8: 509.4.2 asks its dampers of
        # incidental-use walls
        "713_12_shaft_top", "1009_8_1_two_way_communication_system", "1009_8_2_two_way_communication_directions",
        "1009_11_instructions", "710_8_smoke_partition_ducts",
        # 1013.6.1, 1013.6.3: every exit sign (2702.2.6), as the rules read them
        "1013_6_1_exit_sign_graphics", "1013_6_3_exit_sign_power_source")
# the facts beside a feature under which a section can require it (1023.12: a smokeproof enclosure in an underground,
# high-rise or aircraft-related building), read with it in 909.20's rules
REQUIRING = ("smokeproof_enclosures", "underground_building", "high_rise_building", "aircraft_related_occupancy")


def _rules():
    out = []
    for f in sorted(RULES.glob("chapter_*.yaml")):
        out += load(f)["rules"]
    return out


def _feature_part(rule):
    """The rule's feature condition: its applies_when, less the conditions it read before (`X and (old)`)."""
    when = rule.get("applies_when") or ""
    m = re.match(r"^\((.*?)\) and \(", when) or re.match(r"^(.*?) and \(", when)
    return m.group(1) if m else when


def _reading():
    names = set(FEATURES)
    return [r for r in _rules() if isinstance(r.get("applies_when"), str)
            and set(re.findall(r"[a-z_0-9]+", r["applies_when"])) & names]


def test_the_rules_each_feature_sets_aside_are_the_decisions_and_no_more():
    got = {}
    for r in _reading():
        got[_feature_part(r)] = got.get(_feature_part(r), 0) + 1
    assert got == EXPECTED
    assert sum(EXPECTED.values()) == 194


@pytest.mark.parametrize("rid", STAY)
def test_a_section_whose_law_reaches_beyond_the_feature_reads_no_feature(rid):
    rule = next(r for r in _rules() if r["id"] == f"general.bc_{rid}")
    names = set(re.findall(r"[a-z_0-9]+", rule.get("applies_when") or ""))
    assert not names & set(FEATURES), (rid, rule.get("applies_when"))


def test_no_answer_to_the_features_ever_makes_a_row_pass():
    """Every rule reading a feature fact, under every answer to the facts it reads (yes, no, blank) and each answer
    to the occupancy group and sprinkler facts beside them: only needs review or not applicable, never a pass, a fail
    or met as stated. And all its feature facts No (with the group stated, R-2) sets it aside."""
    others = [{}, {"occupancy_group": "R-2", "nfpa_13r_stated": True, "smokeproof_enclosures": False},
              {"occupancy_group": "I-2"}, {"occupancy_group": "mixed", "smokeproof_enclosures": True}]
    kinds = _law()["kinds"]
    for rule in _reading():
        feats = sorted(set(re.findall(r"[a-z_0-9]+", rule["applies_when"])) & (set(FEATURES) | set(REQUIRING)))
        for combo in itertools.product((True, False, None), repeat=len(feats)):
            for other in others:
                values = {**other, **{f: v for f, v in zip(feats, combo) if v is not None}}
                assert _outcome(rule, values, kinds) in ("needs_review", "not_applicable"), (rule["id"], values)
        no = {f: False for f in feats}
        assert _outcome(rule, {"occupancy_group": "R-2", **no}, kinds) == "not_applicable", rule["id"]


def test_each_rule_has_a_yes_and_a_no_worked_example():
    for rule in _reading():
        feats = set(re.findall(r"[a-z_0-9]+", _feature_part(rule)))
        expects = {(tuple(sorted(e["given"].items())), e["expect"]) for e in rule["examples"]}
        assert any(dict(g).get(next(iter(feats & set(FEATURES)))) is True and x == "needs_review" for g, x in expects)
        assert any(all(v is False for v in dict(g).values()) and dict(g) and x == "not_applicable" for g, x in expects)


def _law():
    return next(law for law in egress.laws("regulations/jurisdictions/new_york/ithaca_city")["laws"]
                if law.get("scope") == code_scope.BUILDING)


def _flag(law, rid):
    return next(r for r in law["rules"] if r["id"] == rid)


def _item(law, rid, building, interior=None):
    values = code_scope.building_measures(building, interior)
    return egress._flag_item(law, _flag(law, rid), rid, values, law["kinds"], {}, set(building))


def test_a_no_says_it_rests_on_the_architects_statement_in_plain_words():
    law = _law()
    item = _item(law, "general.bc_1024_1_exit_passageways_general", {"occupancy_groups": ["R-2"], "exit_passageways": False})
    assert item["status"] == present.NOT_APPLICABLE
    assert item["reason"] == ("Not applicable, as you stated: the building has no exit passageway (Gordium: Exit "
                              "passageways: No). This rests on your statement, not on the model: if the building has "
                              "one, this applies")
    assert not re.search(r"\b[a-z][a-z0-9]*(?:_[a-z0-9]+)+\b", item["reason"])
    # two features, both No: both said
    both = _item(law, "general.bc_712_1_9_two_story_openings",
                 {"occupancy_groups": ["R-2"], "elevators": False, "shafts_or_floor_openings": False})
    assert "Gordium: Shafts or floor openings: No" in both["reason"] and "Gordium: Elevators or lifts: No" in both["reason"]
    # set aside by the group, not the feature: the rule's own words, never "as you stated" about a feature
    group = _item(law, "general.bc_1009_8_two_way_communication", {"occupancy_groups": ["I-2"], "elevators": False})
    assert group["status"] == present.NOT_APPLICABLE and "as you stated: the building" not in group["reason"]


def test_a_yes_or_a_blank_keeps_the_persons_check_and_a_blank_asks():
    law = _law()
    rid = "general.bc_1024_1_exit_passageways_general"
    yes = _item(law, rid, {"occupancy_groups": ["R-2"], "exit_passageways": True})
    blank = _item(law, rid, {"occupancy_groups": ["R-2"]})
    assert yes["status"] == blank["status"] == present.REVIEW
    assert "waiting_facts" not in yes and blank["waiting_facts"] == ["exit_passageways"]
    assert code_scope.field_of("exit_passageways") == "building.exit_passageways"
    assert ui_data.FIELD_HEADLINES["building.exit_passageways"]


def _door(**more):
    return {"id": "D1", "name": "D1", **more}


# each thing the model can show, and the fact whose No it contradicts
SHOWN = [({"doors": [_door(exit_kind="exit_passageway")]}, "exit_passageways", "general.bc_1024_1_exit_passageways_general"),
         ({"doors": [_door(exit_kind="horizontal_exit")]}, "horizontal_exits", "general.bc_1026_1_horizontal_exits_general"),
         ({"doors": [_door(exit_kind="exterior_stair_or_ramp")]}, "exterior_exit_stairways", "general.bc_1027_3_open_side"),
         ({"doors": [_door(hardware="panic")]}, "special_door_hardware", "general.bc_1010_2_8_3_panic_hardware_installation"),
         ({"doors": [_door(hardware="panic_electric")]}, "special_door_hardware", "general.bc_1010_2_10_door_hardware_release"),
         ({"rooms": [{"id": "C1", "use": "corridor", "walls_smoke_partitions": True}]}, "smoke_partitions",
          "general.bc_710_6_smoke_partition_penetrations"),
         ({"features_drawn": {"elevator": ["Elevator 1"]}}, "elevators", "general.bc_1003_7_elevators_escalators_moving_walks"),
         ({"features_drawn": {"shaft": ["Shaft Opening 7"]}}, "shafts_or_floor_openings", "general.bc_713_2_shaft_construction")]


@pytest.mark.parametrize("interior, fact, rid", SHOWN)
def test_a_no_the_model_contradicts_isnt_read_and_the_row_says_what_it_shows(interior, fact, rid):
    law = _law()
    building = {"occupancy_groups": ["R-2"], fact: False,      # (a shaft No sets 713 aside only beside elevators No)
                **({"elevators": False} if fact == "shafts_or_floor_openings" else {})}
    values = code_scope.building_measures(building, interior)
    assert fact not in values and fact in values[code_scope.FEATURE_CLASHES]
    item = _item(law, rid, building, interior)
    assert item["status"] == present.REVIEW and "This contradicts what you stated" in item["reason"]
    assert "waiting_facts" not in item                       # answered: the card asks to correct it, never to answer
    causes = present.law_causes(item)
    assert [c["key"] for c in causes] == [f"clash:{fact}"] and causes[0]["field"] == f"building.{fact}"
    assert code_scope.MARK[fact] in causes[0]["words"]
    # not stated, the model's showing it is a Yes (the person's check, never asked); stated Yes, as stated
    assert code_scope.building_measures({"occupancy_groups": ["R-2"]}, interior)[fact] is True
    assert code_scope.building_measures({"occupancy_groups": ["R-2"], fact: True}, interior)[fact] is True


@pytest.mark.parametrize("drawn", [["Elevator 1", 3], "Elevator 1", 7])
def test_drawn_features_that_cant_be_read_never_let_a_no_stand(drawn):
    interior = {"features_drawn": drawn if not isinstance(drawn, list) else {"elevator": drawn}}
    values = code_scope.building_measures({"elevators": False}, interior)
    assert "elevators" not in values and "can't be read" in values[code_scope.FEATURE_CLASHES]["elevators"]
    assert "elevators" not in code_scope.building_measures({}, interior)          # may: never a Yes on it either


def test_a_model_showing_none_never_says_none():
    for interior in ({"doors": [_door(exit_kind="exterior_at_discharge", hardware="latch")], "rooms": [],
                      "features_drawn": {"elevator": [], "shaft": []}, "ramps": []}, None, {}):
        values = code_scope.building_measures({"occupancy_groups": ["R-2"]}, interior)
        assert not set(values) & set(FEATURES), interior


RAMP_TICK = {"kind": "ramp", "source": "Gordium: This house has no ramps (Yes on Project Information)"}


def test_the_no_ramps_tick_sets_aside_the_ramp_rules_and_a_ramp_drawn_overrules_it():
    law = _law()
    rid = "general.bc_1012_2_slope"
    ticked = {"has_none": [RAMP_TICK]}
    assert code_scope.building_measures({}, ticked)[code_scope.RAMPS] is False
    item = _item(law, rid, {"occupancy_groups": ["R-2"]}, ticked)
    assert item["status"] == present.NOT_APPLICABLE
    assert "(Gordium: This house has no ramps, ticked)" in item["reason"] and "rests on your statement" in item["reason"]
    # blank: asks the tick
    blank = _item(law, rid, {"occupancy_groups": ["R-2"]}, {})
    assert blank["waiting_facts"] == [code_scope.RAMPS] and code_scope.field_of(code_scope.RAMPS) == "has_none: ramp"
    assert ui_data.FIELD_HEADLINES["has_none: ramp"]
    # ticked beside a ramp drawn (or ramps that can't be read): the tick isn't read, the row says so
    for ramps in ([{"id": "R1"}], "a ramp"):
        clash = {"has_none": [RAMP_TICK], "ramps": ramps}
        values = code_scope.building_measures({}, clash)
        assert code_scope.RAMPS not in values and code_scope.RAMPS in values[code_scope.FEATURE_CLASHES]
        row = _item(law, rid, {"occupancy_groups": ["R-2"]}, clash)
        assert row["status"] == present.REVIEW and code_scope.RAMPS_TICK in row["reason"] and "waiting_facts" not in row
        # the tick is ticked, never "your No": its card offers to untick it or correct the model (review round 6)
        cause = present.law_causes(row)[0]
        assert "your No" not in row["reason"] and "your No" not in cause["words"], row["reason"]
        assert "untick" in cause["words"] and cause["field"] == code_scope.RAMPS_FIELD
        # a ramp drawn contradicts the tick; ramps that can't be read don't, the tick may be right (review round 7)
        drawn = isinstance(ramps, list)
        assert ("This contradicts what you stated" in row["reason"]) is drawn, row["reason"]
        assert ("Gordium can't check the tick" in row["reason"]) is not drawn, row["reason"]
    # a tick resting on a reading isn't the architect's plain statement: not read
    reading = {"has_none": [{**RAMP_TICK, "reading": True}]}
    assert code_scope.RAMPS not in code_scope.building_measures({}, reading)
    # a ramp drawn, nothing ticked: a Yes
    assert code_scope.building_measures({}, {"ramps": [{"id": "R1"}]})[code_scope.RAMPS] is True


def test_every_feature_has_its_mark_and_words_and_never_makes_a_row_met_as_stated():
    # a feature answered No sets rows aside as not applicable, resting on the statement; it is never what makes a row
    # "Met (as you stated)": none is a stated fact (stated: true, the only facts a met_when may read), so the rule
    # checks refuse any met_when reading one (the coordinator, 2026-12-02)
    from rule_format.rulebook import PROPOSED_MEASURES, Context, _met_when_problems
    records = load(RULES.parent.parent / PROPOSED_MEASURES)
    ctx = Context.for_jurisdiction(RULES.parents[2])
    assert not set(FEATURES) & (ctx.stated() | ctx.provided() | code_scope.STATED | code_scope.PROVIDED)
    assert not any(isinstance(r.get("met_when"), str) and set(re.findall(r"[a-z_0-9]+", r["met_when"])) & set(FEATURES)
                   for r in _rules())
    for f in FEATURES:
        assert "stated" not in records[f] and "fact" not in records[f], f
        flag = {"id": "general.x", "kind": "flag", "met_when": f}
        assert any("isn't a fact the architect states" in p for p in _met_when_problems(flag, ctx)), f
        if f != code_scope.RAMPS:
            assert code_scope.FACTS[f] == "yes_no" and code_scope.MARK[f].startswith("Gordium: ")
            assert ui_data.FIELD_HEADLINES[f"building.{f}"]
    marks = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
    for f in code_scope.WHERE_PROVIDED:
        assert re.search(rf'"{re.escape(code_scope.MARK[f])}", new\("[0-9a-f-]+"\), MarkValueKind\.YesNo, '
                         rf'MarkBinding\.Instance, \[ProjectInformation\],\s*"building\.{f}"', marks), f
        assert f"Marks.{_cs_name(marks, f)}, \"{f}\")" in (
            REPO / "apps/revit_addin/src/Gordium.Revit.Reading/ProjectCheck.cs").read_text(encoding="utf-8"), f


def _cs_name(marks: str, fact: str) -> str:
    m = re.search(rf"MarkDefinition (\w+) = new\(\s*\"[^\"]+\", new\(\"[0-9a-f-]+\"\), MarkValueKind\.YesNo, "
                  rf"MarkBinding\.Instance, \[ProjectInformation\],\s*\"building\.{fact}\"", marks)
    return m.group(1)


# ---- review round 1 ------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("requires", ["high_rise_building", "underground_building", "aircraft_related_occupancy"])
def test_909_20_stays_where_1023_12_can_require_a_smokeproof_enclosure(requires):
    # 909.20 applies "Where required by Section 1023.12": a building that may need one keeps it, whatever it provides
    kinds = _law()["kinds"]
    rules = [r for r in _rules() if r["id"].startswith("general.bc_909_20")]
    assert len(rules) == 15
    for rule in rules:
        no = {"smoke_control_system": False, "smokeproof_enclosures": False, "high_rise_building": False,
              "underground_building": False, "aircraft_related_occupancy": False}
        assert _outcome(rule, no, kinds) == "not_applicable", rule["id"]
        assert _outcome(rule, {**no, requires: True}, kinds) == "needs_review", rule["id"]
        assert _outcome(rule, {k: v for k, v in no.items() if k != requires}, kinds) == "needs_review", rule["id"]


def test_a_no_sent_in_the_checks_values_is_set_aside_by_a_clash_too():
    # a No the check's values carry (not the building block) was read back after the clash dropped it
    law = _law()
    values, allowed = egress._law_values(law, {"elevators": False}, {}, {"occupancy_groups": ["R-2"]},
                                         {"features_drawn": {"elevator": ["Elevator 1"]}})
    assert "elevators" not in values and "elevators" in values[code_scope.FEATURE_CLASHES]
    rid = "general.bc_1003_7_elevators_escalators_moving_walks"
    item = egress._flag_item(law, _flag(law, rid), rid, values, allowed, {}, {"elevators", "occupancy_groups"})
    assert item["status"] == present.REVIEW and "This contradicts what you stated" in item["reason"]


def test_the_ramps_clash_card_says_the_tick_is_ticked():
    law = _law()
    clash = {"has_none": [RAMP_TICK], "ramps": [{"id": "R1"}]}
    row = _item(law, "general.bc_1012_2_slope", {"occupancy_groups": ["R-2"]}, clash)
    words = present.law_causes(row)[0]["words"]
    assert "(it says No)" not in words and words.endswith("untick Gordium: This house has no ramps or correct the model")


def test_a_stated_egress_balcony_increase_says_the_building_has_an_egress_balcony():
    # 1017.2.1's increase needs an exterior egress balcony: No beside it contradicts the architect's own statement
    values = code_scope.building_measures({"egress_balcony_increase_taken": True, "egress_balconies": False})
    assert "egress_balconies" not in values
    assert "Gordium: Egress balcony increase is Yes" in values[code_scope.FEATURE_CLASHES]["egress_balconies"]
    assert code_scope.building_measures({"egress_balcony_increase_taken": True})["egress_balconies"] is True
    assert code_scope.building_measures({"egress_balcony_increase_taken": False, "egress_balconies": False})[
        "egress_balconies"] is False


# ---- review round 1, the clash skeptics ------------------------------------------------------------------------------

@pytest.mark.parametrize("building, interior, values, rid", [
    ({"occupancy_groups": ["I-3"]}, None, {}, "general.bc_1010_2_15_correctional_facilities"),      # 308.4
    ({"occupancy_groups": ["R-1"]}, None, {}, "general.bc_907_2_11_8_portable_smoke_alarms"),        # 310.2
    ({"occupancy_groups": ["R-2"]}, None, {"use": "hotel_motel"}, "general.bc_907_2_11_8_portable_smoke_alarms"),
    ({"occupancy_groups": ["R-3"]}, None, {"rooms_let_for_profit": 2}, "general.bc_907_2_11_8_portable_smoke_alarms"),
    ({"occupancy_groups": ["R-2"]}, {"rooms": [{"id": "K1", "function": "commercial_kitchen"}]}, {},
     "general.bc_903_2_11_5_commercial_cooking"),
    ({"occupancy_groups": ["R-2"]}, {"rooms": [{"id": "G1", "function": "parking_garage"}]}, {},
     "general.bc_903_2_10_1_commercial_parking")])
def test_what_the_architect_states_or_the_rooms_show_of_a_special_use_never_lets_a_no_stand(building, interior,
                                                                                            values, rid):
    law = _law()
    got, allowed = egress._law_values(law, values, {}, {**building, "special_rooms_or_uses": False}, interior)
    assert "special_rooms_or_uses" not in got and "special_rooms_or_uses" in got[code_scope.FEATURE_CLASHES]
    item = egress._flag_item(law, _flag(law, rid), rid, got, allowed, {}, {"special_rooms_or_uses"})
    assert item["status"] == present.REVIEW
    if interior:            # a room's function only may be the use: the No isn't taken, a person checks (round 3)
        assert "Gordium doesn't take your No beside it" in item["reason"]
        assert present.law_causes(item)[0]["kind"] == "decide"
    else:                   # the architect's own statement shows it: a contradiction to correct
        assert "This contradicts what you stated" in item["reason"]
        assert present.law_causes(item)[0]["key"] == "clash:special_rooms_or_uses"


@pytest.mark.parametrize("interior, fact", [
    ({"doors": [_door(exit_kind="Exit passageway")]}, "exit_passageways"),
    ({"doors": {"D1": {"exit_kind": "exit_passageway"}}}, "exit_passageways"),
    ({"doors": ["D1"]}, "horizontal_exits"),
    ({"doors": [_door(hardware="Panic")]}, "special_door_hardware"),
    ({"rooms": [{"id": "C1", "walls_smoke_partitions": "yes"}]}, "smoke_partitions")])
def test_marks_that_cant_be_read_never_let_a_no_stand(interior, fact):
    values = code_scope.building_measures({fact: False}, interior)
    assert fact not in values and fact in values[code_scope.FEATURE_CLASHES]
    assert fact not in code_scope.building_measures({}, interior)          # may: never a Yes on it
    # the well-formed words that show nothing leave a No standing
    assert code_scope.building_measures({fact: False}, {"doors": [_door(exit_kind="exit_enclosure", hardware="latch")],
                                                        "rooms": [{"id": "C1", "walls_smoke_partitions": False}]})[fact] is False


@pytest.mark.parametrize("fact", [f for f, _ in code_scope.EXIT_KIND_SHOWS.values()])
@pytest.mark.parametrize("word", ["Stair", "Exterior stair", "", 3])
def test_an_exit_word_the_add_in_cant_read_never_lets_a_no_stand(fact, word):
    # GOD-96: the Revit add-in leaves `exit_kind` off a door whose Exit word isn't one of the format's and sends the
    # word as typed (`exit_word_not_read`, RouteReader.cs). It may be any exit, so a stated No on exit passageways,
    # horizontal exits or exterior exit stairways isn't taken beside it: its rows need review, never "doesn't apply"
    interior = {"doors": [_door(exit_word_not_read=word)]}
    values = code_scope.building_measures({fact: False}, interior)
    assert fact not in values and fact in values[code_scope.FEATURE_CLASHES]
    assert "can't be read" in values[code_scope.FEATURE_CLASHES][fact]
    assert fact not in code_scope.building_measures({}, interior)          # may: never a Yes on it
    # a door with no Exit mark, or a word Gordium reads as an exit that shows nothing, leaves the No standing
    for plain in (_door(), _door(exit_kind="exit_enclosure"), _door(exit_kind="exterior_at_discharge", exit_word_not_read=None)):
        assert code_scope.building_measures({fact: False}, {"doors": [plain]})[fact] is False


def test_an_exit_word_not_read_keeps_its_row_in_review():
    law = _law()
    building = {"occupancy_groups": ["R-2"], "exterior_exit_stairways": False}
    interior = {"doors": [_door(exit_word_not_read="Stair")]}
    item = _item(law, "general.bc_1027_3_open_side", building, interior)
    assert item["status"] == present.REVIEW and "exit mark \"Stair\" can't be read" in item["reason"]
    # beside a door with no Exit mark the architect's No stands: the row doesn't apply, resting on that statement
    assert _item(law, "general.bc_1027_3_open_side", building, {"doors": [_door()]})["status"] == "not_applicable"


@pytest.mark.parametrize("interior, fact, rid", [
    ({"features_drawn": {"shaft": "Shaft Opening 7"}}, "shafts_or_floor_openings", "general.bc_712_1_9_two_story_openings"),
    ({"ramps": "a ramp"}, code_scope.RAMPS, "general.bc_1012_2_slope"),
    ({"has_none": [RAMP_TICK, RAMP_TICK]}, code_scope.RAMPS, "general.bc_1012_2_slope")])
def test_a_blank_the_model_may_show_isnt_asked_and_the_card_says_what_cant_be_read(interior, fact, rid):
    # no answer would settle these rows (Yes keeps them; No would clash), so the card asks to fix the model, never
    # to answer a question the Setup form doesn't ask
    law = _law()
    building = {"occupancy_groups": ["R-2"], "elevators": False}
    item = _item(law, rid, building, interior)
    assert item["status"] == present.REVIEW and fact not in (item.get("waiting_facts") or [])
    causes = present.law_causes(item)
    assert causes[0]["kind"] == "fix_model" and "can't be" in causes[0]["words"], causes
    assert "not stated for the project" not in " ".join(c["words"] for c in causes)


def test_a_clash_is_said_only_where_the_no_could_have_set_the_row_aside():
    law = _law()
    rid = "general.bc_713_2_shaft_construction"            # shafts or elevators: an elevator stated applies it anyway
    interior = {"features_drawn": {"shaft": ["Shaft Opening 7"]}}
    yes = _item(law, rid, {"occupancy_groups": ["R-2"], "elevators": True, "shafts_or_floor_openings": False}, interior)
    assert yes["status"] == present.REVIEW and "clashes" not in yes and "contradicts" not in yes["reason"]
    no = _item(law, rid, {"occupancy_groups": ["R-2"], "elevators": False, "shafts_or_floor_openings": False}, interior)
    assert no["status"] == present.REVIEW and no["clashes"][0]["key"] == "shafts_or_floor_openings"


def test_a_clash_cards_headline_names_the_mark_whole():
    law = _law()
    for building, interior, rid, mark in [
            ({"occupancy_groups": ["R-2"]}, {"has_none": [RAMP_TICK], "ramps": [{"id": "R1"}]}, "general.bc_1012_2_slope",
             code_scope.RAMPS_TICK),
            ({"occupancy_groups": ["R-2"], "egress_balcony_increase_taken": True, "egress_balconies": False}, None,
             "general.bc_1021_1_egress_balconies_as_corridors", "Gordium: Egress balconies")]:
        cause = present.law_causes(_item(law, rid, building, interior))[0]
        headline = ui_data._from_cause(cause, None)["headline"]
        assert headline == f"Correct {mark} or the model: they disagree", headline


# ---- review round 2 ------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("use, rid", [("parking_garage", "general.bc_903_2_10_2_mechanical_access_garages"),
                                      ("restaurant_or_tavern", "general.bc_903_2_11_5_commercial_cooking"),
                                      ("dormitory", "general.bc_907_2_9_3_group_r2_college_detection")])
def test_a_lot_use_that_may_be_a_special_use_never_lets_a_no_stand_and_isnt_asked(use, rid):
    law = _law()
    got, allowed = egress._law_values(law, {"use": use}, {}, {"occupancy_groups": ["R-2"], "special_rooms_or_uses": False})
    assert "special_rooms_or_uses" in got[code_scope.FEATURE_CLASHES]
    item = egress._flag_item(law, _flag(law, rid), rid, got, allowed, {}, {"special_rooms_or_uses"})
    # a No beside what only may be the feature isn't taken, and isn't called a contradiction: a person checks
    assert item["status"] == present.REVIEW and "Gordium doesn't take your No beside it" in item["reason"]
    assert "contradicts" not in item["reason"] and present.law_causes(item)[0]["kind"] == "decide"
    blank, allowed = egress._law_values(law, {"use": use}, {}, {"occupancy_groups": ["R-2"]})
    assert "special_rooms_or_uses" not in blank and "special_rooms_or_uses" in blank[code_scope.FEATURE_UNREAD]
    row = egress._flag_item(law, _flag(law, rid), rid, blank, allowed, {}, set())
    assert "waiting_facts" not in row
    cause = present.law_causes(row)[0]
    assert cause["kind"] == "decide" and "a person checks whether it is" in cause["words"]
    assert ui_data._from_cause(cause, None)["headline"] == "A person checks whether it is one of Gordium: Special rooms or uses's"


def test_a_shafts_no_the_model_contradicts_is_said_while_elevators_is_blank():
    law = _law()
    item = _item(law, "general.bc_713_2_shaft_construction", {"occupancy_groups": ["R-2"], "shafts_or_floor_openings": False},
                 {"features_drawn": {"shaft": ["S1"]}})
    assert "the model draws a shaft opening (S1)" in item["reason"]
    assert "clash:shafts_or_floor_openings" in [c["key"] for c in present.law_causes(item)]


def test_an_unreadable_cards_headline_names_the_mark_whole():
    law = _law()
    row = _item(law, "general.bc_1012_2_slope", {"occupancy_groups": ["R-2"]}, {"has_none": [RAMP_TICK, RAMP_TICK]})
    cause = present.law_causes(row)[0]
    assert cause["kind"] == "fix_model"
    assert ui_data._from_cause(cause, None)["headline"] == "Fix the model so Gordium can read it (Gordium: This house has no ramps)"


def test_rooms_that_cant_be_read_never_let_a_no_stand():
    for rooms in (["x"], "rooms"):
        values = code_scope.building_measures({"smoke_partitions": False, "special_rooms_or_uses": False}, {"rooms": rooms})
        assert {"smoke_partitions", "special_rooms_or_uses"} <= set(values[code_scope.FEATURE_CLASHES])


# ---- review round 3 ------------------------------------------------------------------------------------------------

def test_a_room_function_beside_a_no_is_a_persons_check_and_unreadable_wins_whatever_the_order():
    law = _law()
    rid = "general.bc_903_2_11_5_commercial_cooking"
    kitchen = {"id": "K1", "function": "commercial_kitchen"}
    row = _item(law, rid, {"occupancy_groups": ["R-2"], "special_rooms_or_uses": False}, {"rooms": [kitchen]})
    assert row["status"] == present.REVIEW and "contradicts" not in row["reason"]
    assert [c["kind"] for c in present.law_causes(row)] == ["decide"]
    for rooms in ([kitchen, 7], [7, kitchen]):                   # an unreadable room: the model's to fix first
        row = _item(law, rid, {"occupancy_groups": ["R-2"]}, {"rooms": rooms})
        assert [c["kind"] for c in present.law_causes(row)] == ["fix_model"], rooms
    got, allowed = egress._law_values(law, {"use": "parking_garage"}, {}, {"occupancy_groups": ["S-2"]}, {"rooms": "bad"})
    row = egress._flag_item(law, _flag(law, rid), rid, got, allowed, {}, set())
    assert [c["kind"] for c in present.law_causes(row)] == ["fix_model"]


# ---- review round 4 ------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("values", [{"use": "hotel_motel"}, {"rooms_let_for_profit": 2}])
def test_a_sure_showing_from_the_lot_wins_over_a_room_that_only_may_show_it(values):
    law = _law()
    rid = "general.bc_903_2_11_5_commercial_cooking"
    got, allowed = egress._law_values(law, values, {}, {"occupancy_groups": ["R-2"], "special_rooms_or_uses": False},
                                      {"rooms": [{"id": "K1", "function": "commercial_kitchen"}]})
    row = egress._flag_item(law, _flag(law, rid), rid, got, allowed, {}, {"special_rooms_or_uses"})
    assert "This contradicts what you stated" in row["reason"] and "uses's" not in row["reason"]
    assert [c["key"] for c in present.law_causes(row)] == ["clash:special_rooms_or_uses"]


def test_a_feature_answer_that_cant_be_read_is_said_never_asked_and_never_decides_the_code():
    law = _law()
    rid = "general.bc_1024_1_exit_passageways_general"
    row = _item(law, rid, {"occupancy_groups": ["R-2"], "exit_passageways": "maybe"})
    assert row["status"] == present.REVIEW and "waiting_facts" not in row
    assert "Gordium: Exit passageways holds “maybe”, which Gordium can't read: answer it Yes or No" in row["reason"]
    assert "No answer settles this" not in row["reason"]       # answering it does (review of the CI fixes)
    cause = present.law_causes(row)[0]
    assert cause["kind"] == "mark" and cause["field"] == "building.exit_passageways"
    assert ui_data._from_cause(cause, None)["headline"] == ui_data.FIELD_HEADLINES["building.exit_passageways"]
    # the architect's own answer before a room that only may be the feature; a sure showing over it
    kitchen = {"rooms": [{"id": "K1", "function": "commercial_kitchen"}]}
    assert "holds “maybe”" in code_scope.building_measures({"special_rooms_or_uses": "maybe"}, kitchen)[
        code_scope.FEATURE_UNREAD]["special_rooms_or_uses"]
    assert code_scope.building_measures({"egress_balconies": "maybe", "egress_balcony_increase_taken": True})[
        "egress_balconies"] is True
    assert code_scope.decide({"use": "one_family_detached"}, {"exit_passageways": "maybe"}) == (
        code_scope.decide({"use": "one_family_detached"}, {}))


@pytest.mark.parametrize("fact, rid", [("smoke_partitions", "general.bc_710_3_smoke_partition_rating"),
                                       ("special_rooms_or_uses", "general.bc_903_2_11_5_commercial_cooking")])
def test_rooms_not_read_never_let_a_no_resting_on_room_marks_stand(fact, rid):
    # train 6's review: with no room read (rooms_not_read, #393), what the rooms' marks would show can't be seen, so a
    # No on smoke partitions or special rooms isn't taken (710's rows, a commercial kitchen's) and the rows say why
    law = _law()
    interior = {"rooms_not_read": ["No Rooms are drawn in the model"]}
    values = code_scope.building_measures({"occupancy_groups": ["R-2"], fact: False}, interior)
    assert fact not in values and "No Rooms are drawn in the model" in values[code_scope.FEATURE_CLASHES][fact]
    row = _item(law, rid, {"occupancy_groups": ["R-2"], fact: False}, interior)
    assert row["status"] == present.REVIEW and "No Rooms are drawn in the model" in row["reason"]
    assert "Gordium can't check your No" in row["reason"] and "contradicts" not in row["reason"]
    # none read: said whole, never "aren't all read" (review: it understated it and said it twice)
    assert "the model's rooms can't be read (No Rooms are drawn in the model)" in row["reason"]
    assert "aren't all read" not in row["reason"] and "some of the" not in row["reason"]
    assert present.law_causes(row)[0]["kind"] == "fix_model"
    # a No resting on no room mark is still taken beside it, where the doors are read (an exit passageway is a door's)
    assert code_scope.building_measures({"exit_passageways": False}, {**interior, "doors": []})["exit_passageways"] is False


@pytest.mark.parametrize("interior", [
    {"doors": []},                                                       # no rooms sent, no words why
    {"doors": [], "rooms": None},                    # null: the measuring's "not read", as a key left out (review)
    {"doors": [], "rooms": [{"id": "r1", "level": "L1"}], "unknown_spaces": [{"id": "u1"}]},   # an area with no room
    # the enclosed areas with no room, not a list: can't be read, so no room is read (the measuring's not_a_list)
    {"doors": [], "rooms": [{"id": "r1", "level": "L1"}], "levels": [{"id": "L1"}], "unknown_spaces": {"id": "u1"}},
    {"doors": [], "rooms": [{"id": "r1", "level": "L1"}], "levels": [{"id": "L1"}], "unknown_spaces": "u1"},
    # an area with no text id: the measuring reads no room at all (review round 6: said whole, never "some of")
    {"doors": [], "rooms": [{"id": "r1", "level": "L1"}], "levels": [{"id": "L1"}], "unknown_spaces": [{"level": "L1"}]},
    # rooms not a list, with levels: none read, never "no room is drawn on Level 1" (review round 6)
    {"doors": [], "rooms": {"id": "r1"}, "levels": [{"id": "L1", "name": "Level 1"}]},
    {"doors": [], "rooms": [{"id": "r1", "level": "L1"}], "levels": [{"id": "L1"}, {"id": "L2", "name": "Level 2"}]},
    # a story drawn with only a deck: no indoor room read there (the measuring's _unread_stories)
    {"doors": [], "rooms": [{"id": "r1", "level": "L1"}, {"id": "d1", "name": "Deck", "level": "L2", "function": "deck"}],
     "levels": [{"id": "L1"}, {"id": "L2", "name": "Level 2"}]}])
def test_rooms_not_all_read_never_let_a_room_mark_no_stand(interior):
    values = code_scope.building_measures({"smoke_partitions": False, "special_rooms_or_uses": False}, interior)
    assert {"smoke_partitions", "special_rooms_or_uses"} <= set(values[code_scope.FEATURE_CLASHES])
    # some rooms read (an area or a story without one): "some of"; none read: the rooms, whole
    said = values[code_scope.FEATURE_CLASHES]["smoke_partitions"]
    spaces = interior.get("unknown_spaces", [])
    partial = isinstance(interior.get("rooms"), list) and (
        isinstance(spaces, list) and all(isinstance(s, dict) and s.get("id") for s in spaces) and (
            spaces or "levels" in interior))
    assert said.startswith("some of the model's rooms can't be read (" if partial else "the model's rooms can't be read ("), said
    assert partial or "no room is drawn on" not in said, said
    # every room read on every story: the No stands
    read = {"doors": [], "rooms": [{"id": "r1", "level": "L1"}], "levels": [{"id": "L1"}]}
    assert code_scope.building_measures({"smoke_partitions": False}, read)["smoke_partitions"] is False


@pytest.mark.parametrize("interior", [{"rooms": []}, {"rooms": [], "doors": None}])    # left out, or null (review)
def test_doors_not_read_never_let_a_door_mark_no_stand(interior):
    values = code_scope.building_measures({f: False for f in ("exit_passageways", "horizontal_exits",
                                                              "exterior_exit_stairways", "special_door_hardware")},
                                          interior)
    assert {"exit_passageways", "horizontal_exits", "exterior_exit_stairways", "special_door_hardware"} <= set(
        values[code_scope.FEATURE_CLASHES])


def test_an_unreadable_answer_is_said_beside_a_lot_use_that_only_may_show_it():
    law = _law()
    rid = "general.bc_903_2_11_5_commercial_cooking"
    got, allowed = egress._law_values(law, {"use": "restaurant_or_tavern"}, {},
                                      {"occupancy_groups": ["R-2"], "special_rooms_or_uses": "maybe"})
    row = egress._flag_item(law, _flag(law, rid), rid, got, allowed, {}, {"special_rooms_or_uses"})
    assert "holds “maybe”, which Gordium can't read" in row["reason"]
    assert present.law_causes(row)[0]["kind"] == "mark"


@pytest.mark.parametrize("mark", [{"no_rooms": True}, {"not_a_story": True}])
def test_a_story_stated_roomless_lets_a_room_mark_no_stand_and_odd_levels_never_crash(mark):
    interior = {"doors": [], "rooms": [{"id": "r1", "level": "L1"}], "levels": [{"id": "L1"}, {"id": "L2"}],
                "all_levels": [{"id": "L1"}, {"id": "L2", **mark}]}
    assert code_scope.building_measures({"smoke_partitions": False}, interior)["smoke_partitions"] is False
    odd = {"doors": [], "rooms": [{"id": "r", "level": ["x"]}], "levels": [{"id": {"x": 1}}]}
    code_scope.features_shown(odd)                                   # never a crash
    said = code_scope.building_measures({"exit_passageways": False}, {"rooms": []})[code_scope.FEATURE_CLASHES]
    assert "sends no doors" in said["exit_passageways"] and "exit mark" not in said["exit_passageways"]
