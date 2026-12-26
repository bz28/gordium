"""The facts the routes read where a stair discharges through the level of exit discharge (BCNYS 1028.2,
model_measurement routes/discharge_level.py): passed from the check, the sprinkler systems as they count and the stated
construction, never a fact not stated."""
import pytest

from design_checker import egress


@pytest.fixture(autouse=True)
def credit_on(monkeypatch):
    """The 1028.2 credit switched on for these tests of what rests on it (it is off: discharge_level.CREDIT)."""
    from model_measurement.routes import discharge_level
    monkeypatch.setattr(discharge_level, "CREDIT", True)


def test_the_routes_get_the_sprinklers_as_they_count_and_the_stated_construction():
    interior = {"building": {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13",
                             "discharge_level_separated_below": True}}
    got = egress._route_facts(interior, {})
    assert got["sprinklered_903_3_1_1"] is True and got["discharge_level_separated_below"] is True
    assert "discharge_vestibule_fire_partition" not in got                      # not stated: not known
    r13 = egress._route_facts({"building": {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r"}}, {})
    assert r13.get("sprinklered_903_3_1_2") is not True                         # its limits not stated: not counted
    assert egress._route_facts(None, {"discharge_vestibule_fire_partition": True}) == {
        "discharge_vestibule_fire_partition": True, "r3_decided": False}                             # a fact sent in the check's values
    # GOD-249: the stated groups as given, every one, for the landing's length (routes._short_landing)
    assert got["occupancy_groups"] == ["R-2"]
    mixed = egress._route_facts({"building": {"occupancy_groups": ["R-3", "B"]}}, {})
    assert mixed["occupancy_groups"] == ["R-3", "B"] and mixed["occupancy_group"] == "mixed"
    assert egress._route_facts({"building": {"occupancy_groups": ["R-3"]}}, {"occupancy_groups": ["R-3", "U"]})[
        "occupancy_groups"] == ["R-3"]                                          # the description's block, as merged
    assert "occupancy_groups" not in egress._route_facts({"building": {"occupancy_groups": "R-3"}}, {})   # not a list



def test_the_36_in_landing_only_where_the_code_decision_settles_the_building():
    """GOD-249 (the coordinator: one source of truth): the routes read the 36 in landing only where code_scope.decide's
    own answer settles the building as at most two dwelling units and not Group R-2. Every case the skeptics found is
    here: a two-family house with an attached ADU (decide: R-2, 310.3), a multiple family use (none of R101.2's
    dwellings), 4 units stated in a two-family's building, two ADUs, an infinite count, units not stated (each held at
    review), and the one decide settles as R-3 (a two-family dwelling without separate means of egress, 310.4)."""
    from design_checker import code_scope
    from model_measurement.routes import _short_landing
    for values, block, short in [
        ({"use": "two_family", "accessory_dwelling_unit": True, "adu_detached": False}, {}, False),
        ({"use": "multiple_family"}, {}, False),
        ({"use": "two_family", "attached_units_in_building": 4}, {}, False),
        ({"use": "two_family", "accessory_dwelling_unit": True, "adu_detached": True, "adus_on_parcel": 2}, {}, False),
        ({"use": "one_family_detached", "dwelling_units": float("inf")}, {}, False),     # never a crash
        ({"use": "two_family"}, {}, False),                                            # held at review
        ({}, {}, False),
        ({"use": "two_family"}, {"separate_means_of_egress": False}, True),             # R-3 (310.4), 2 units
        # the common case: a one-family house is the Residential Code's once its stories are stated (the Building
        # Code's routes, and this landing, don't run); not stated, held at review: 44 in where the Building Code runs
        ({"use": "one_family_detached"}, {}, False),
        ({"use": "one_family_detached", "accessory_dwelling_unit": True, "adu_detached": True}, {}, False),
        ({"use": "one_family_detached", "stories_above_grade_plane": 2}, {}, True),      # Residential Code, 1 unit
        ({"use": "one_family_detached", "stories_above_grade_plane": 4}, {}, True),      # Building Code, R-3, 1 unit
    ]:
        building = {"occupancy_groups": ["R-3"], **block}
        scope = code_scope.decide(values, building)
        got = egress._route_facts({"building": building}, values, scope)
        assert got["r3_decided"] is short and _short_landing(got) is short, (values, scope["code"], scope["why"])
        assert got["decided_why"] == scope["why"]
    assert egress._route_facts({"building": {"occupancy_groups": ["R-3"]}}, {})["r3_decided"] is False   # no answer


def test_a_row_passing_on_a_stair_through_the_level_says_the_reading_1031_2_too():
    """1028 round 2, skeptic A: 1031.2 (an escape opening in each sleeping room, R-2 excepted where the story has two
    exits) passed on a stair counted through the level of exit discharge without saying the reading it rests on."""
    import copy
    import sys
    from pathlib import Path
    from rule_format.rulebook import REPO, Context
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement/tests"))
    import test_routes_discharge_level as T
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    d = copy.deepcopy(T.building())
    for r in d["rooms"]:
        if r["id"] in ("b0", "b1", "b2"):
            r["sleeping"] = True
    d["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13", "stories_above_grade_plane": 2,
                     "special_egress_spaces": False, "existing_building_work": False,
                     "discharge_level_separated_below": True, "corridors_within_dwelling_units": False}
    got = egress.check(egress.laws(str(place)), d, {"use": "multiple_family", "dwelling_units": 6},
                       Context.for_jurisdiction(place).allowed(), ground=T.GROUND)
    passing = [r for r in got["rows"] if "1031_2_escape_opening_where" in r["rule"] and r["outcome"] == "pass"]
    assert passing and all("1028.2" in str(r.get("rests_on")) for r in passing), passing


def test_an_openings_rows_passing_on_its_rooms_one_exit_figure_say_the_reading_too():
    """1028 round 3, skeptic B: 1031.3's size rows are set aside where the room's story has two exits (R-2), and the
    opening's copy of that figure didn't carry the reading it rests on: a 6 in window passed silently."""
    import copy
    import sys
    from pathlib import Path
    from rule_format.rulebook import REPO, Context
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement/tests"))
    import test_routes_discharge_level as T
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    d = copy.deepcopy(T.building())
    for r in d["rooms"]:
        if r["id"] in ("b0", "b1", "b2"):
            r["sleeping"] = True
    d["openings"] = [{"id": "w1", "name": "Window 1", "room": "b0", "escape": True, "operation": "casement",
                      "frame": {"left": 0, "right": 0.5, "bottom": 2, "top": 2.5},
                      "hinged": {"side": "right", "open_angle": 90, "sash_width": 0.5, "sash_thickness": 0.125,
                                 "hinge_offset": 0},
                      "ground_outside": 0}]
    d["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13", "stories_above_grade_plane": 2,
                     "special_egress_spaces": False, "existing_building_work": False,
                     "discharge_level_separated_below": True, "corridors_within_dwelling_units": False}
    got = egress.check(egress.laws(str(place)), d, {"use": "multiple_family", "dwelling_units": 6},
                       Context.for_jurisdiction(place).allowed(), ground=T.GROUND)
    passing = [r for r in got["rows"] if "1031_3" in r["rule"] and r.get("part") == "escape_opening"
               and r["outcome"] == "pass"]
    assert all("1028.2" in str(r.get("rests_on")) for r in passing), passing


def test_a_fact_the_credit_waits_on_gets_its_own_card():
    """#374's handover (UI): a stair discharging through the level waiting on the separation fact made only the
    generic card "Mark the story exit count in the model". Each row waiting on it now asks the fact itself, by its
    field and headline, as other building facts ask; one card for the building, whichever rows wait on it."""
    import copy
    import sys
    from pathlib import Path
    from design_checker import panel_data, present, ui_data
    from rule_format.rulebook import REPO, Context
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement/tests"))
    import test_routes_discharge_level as T
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    d = copy.deepcopy(T.building())
    d["building"] = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13", "stories_above_grade_plane": 2,
                     "special_egress_spaces": False, "existing_building_work": False,
                     "corridors_within_dwelling_units": False}        # the separation not stated
    got = egress.check(egress.laws(str(place)), d, {"use": "multiple_family", "dwelling_units": 6},
                       Context.for_jurisdiction(place).allowed(), ground=T.GROUND)
    field = "building.discharge_level_separated_below"
    waiting = [i for i in got["items"] if any(c.get("field") == field for c in i.get("causes") or [])]
    assert waiting, "no row asks the separation fact"
    for r in waiting:
        (c,) = [c for c in r["causes"] if c.get("field") == field]
        assert c["kind"] == panel_data.MARK and c["key"] == "fact:discharge_level_separated_below"
        assert "not stated for the project" in c["words"] and "1028.2" in c["words"]
        asks = ui_data.asks_of({"status": present.REVIEW, "group": present.LAW_GROUP, "causes": r["causes"]}, {})
        (a,) = [a for a in asks if a.get("field") == field]
        assert a["headline"] == ui_data.FIELD_HEADLINES[field] and a["key"] == f"field:{field}"
        # the generic card stays only for what else the reason asks (a stair's door out to mark), never alone
        generic = [a for a in asks if a.get("field") != field and "Discharge level separated" in a["why"]]
        assert all("unmarked door" in a["why"] for a in generic)
    assert {i["id"].rsplit("/", 1)[-1] for i in waiting} >= {"b0", "b1", "b2"}


def test_the_vestibule_partition_gets_its_own_card_and_a_fact_stated_no_none():
    """The same for exception 2's fire partition, both facts named in one reason, in the reason's order; a fact
    stated no is no card to state it (the reason says it is stated)."""
    from model_measurement.routes import discharge_level as dl
    from design_checker import panel_data
    both = (f"STAIR (S) through the vestibule V (1028.2 exception 2): whether the level of exit discharge is "
            f"separated from the areas below {dl.UNSTATED[dl.SEPARATED]}; whether V is separated from the rest of the "
            f"level by a fire partition (708) {dl.UNSTATED[dl.PARTITION]}")
    assert panel_data.discharge_facts(both) == [dl.SEPARATED, dl.PARTITION]
    assert panel_data.discharge_facts(both.split("; ")[1]) == [dl.PARTITION]
    no = (f"whether V is separated from the rest of the level by a fire partition (708) is stated not so (the mark "
          f"{dl.MARKS[dl.PARTITION]})")
    assert panel_data.discharge_facts(no) == [] and panel_data.discharge_facts(None) == []


def test_the_credits_sprinkler_condition_asks_its_own_fact():
    """R3-9 (fix/1028-credit-on round 3): 1.3's sprinkler condition named the mark Gordium: Sprinkler system and fell to
    the generic card; with NFPA 13R stated and its 903.3.1.2 limits not all stated, it sent the architect to the mark
    already set. Unstated: the sprinkler system's own card; 13R with its heights not stated: the heights' card."""
    import copy
    import sys
    from pathlib import Path
    from rule_format.rulebook import REPO, Context
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "model_measurement/tests"))
    import test_routes_discharge_level as T
    place = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    base = {"occupancy_groups": ["R-2"], "stories_above_grade_plane": 2, "special_egress_spaces": False,
            "existing_building_work": False, "discharge_level_separated_below": True,
            "corridors_within_dwelling_units": False}
    for extra, field in (({}, "building.sprinkler_system"),
                         ({"sprinkler_system": "nfpa_13r"}, "building.nfpa_13r_heights_within")):
        d = copy.deepcopy(T.building())
        d["building"] = {**base, **extra}
        got = egress.check(egress.laws(str(place)), d, {"use": "multiple_family", "dwelling_units": 6},
                           Context.for_jurisdiction(place).allowed(), ground=T.GROUND)
        (row,) = [i for i in got["items"] if i["id"] == "general.bc_1007_1_1_remoteness@-/L1"]
        assert any(c.get("field") == field for c in row.get("causes") or []), (field, row.get("causes"))
