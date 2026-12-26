"""The stated occupancy groups or use against the dwelling units the rooms' unit marks name (GOD-259,
design_checker/code_scope.py unit_marks and units_contradiction, egress.check): Group R-2 is "occupancies containing
sleeping units or more than two dwelling units" (BCNYS 310.3), Group R-3 "Buildings that do not contain more than two
dwelling units" (310.4), and the Residential Code's dwellings hold "one or two dwelling units" (RCNYS R202 DWELLING).

Where the marks contradict the statement, the code decision needs review, naming both, and no law's rules read the
stated groups, so every row resting on them needs review, a pass or a fail alike (principle 4: the true group isn't
known). Pinned: each direction, a model with no marks (nothing changes), one name on two floors (no count), the
twelve-unit apartment restated Group R-3, end to end."""

import copy
import json

import pytest

from design_checker import code_scope
from rule_format.rulebook import REPO

DRAWN = {code_scope.STORIES_DRAWN: True}
TWELVE = REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json"


def _room(rid, level, unit=None, use=None, function="residential"):
    room = {"id": rid, "name": rid, "level": level, "function": function}
    if unit is not None:
        room["unit"] = unit
    if use is not None:
        room["use"] = use
    return room


def _interior(*rooms):
    return {"rooms": list(rooms)}


def _units(n, level="L1"):
    """n units, each a living room and a toilet marked with its name, beside an unmarked corridor."""
    rooms = [_room("hall", level, use="corridor", function=None)]
    for i in range(1, n + 1):
        rooms += [_room(f"live{i}", level, f"Unit {i}"), _room(f"wc{i}", level, f"Unit {i}", use="toilet", function=None)]
    return _interior(*rooms)


def decide(values, building, interior):
    return code_scope.decide({**DRAWN, **values}, building, interior=interior)


R2 = {"occupancy_groups": ["R-2"], "r2_sleeping_units": False, "stories_above_grade_plane": 3}
R3 = {"occupancy_groups": ["R-3"], "stories_above_grade_plane": 2, "separate_means_of_egress": True}


# ---- what the marks count ---------------------------------------------------------------------------------------------

def test_no_marks_count_nothing():
    assert code_scope.unit_marks(None) is None
    assert code_scope.unit_marks(_interior(_room("a", "L1"), _room("b", "L1", "  "))) is None


def test_the_marks_count_their_names_and_the_most_only_where_every_room_is_marked():
    got = code_scope.unit_marks(_units(3))
    assert got == {"names": ["Unit 1", "Unit 2", "Unit 3"], "fewest": 3, "most": 3}
    unmarked = _units(2)
    unmarked["rooms"].append(_room("bed", "L1"))              # a lived-in room with no mark: the most isn't known
    assert code_scope.unit_marks(unmarked)["most"] is None and code_scope.unit_marks(unmarked)["fewest"] == 2


def test_a_name_on_two_floors_gives_no_most():
    # a duplex marked on both floors, or "Unit A" on each floor of a triplex: one name, one unit or several
    duplex = _interior(_room("a1", "L1", "A"), _room("a2", "L2", "A"), _room("b1", "L1", "B"), _room("b2", "L2", "B"))
    assert code_scope.unit_marks(duplex) == {"names": ["A", "B"], "fewest": 2, "most": None}


def test_alike_names_count_once_at_the_fewest_and_leave_the_most_unknown():
    got = code_scope.unit_marks(_interior(_room("a", "L1", "Apt 1"), _room("b", "L1", "apt1"), _room("c", "L1", "Apt 2")))
    assert got["fewest"] == 2 and got["most"] is None


def test_a_mark_naming_several_units_is_left_out_and_leaves_the_most_unknown():
    got = code_scope.unit_marks(_interior(_room("a", "L1", "1A, 1B"), _room("b", "L1", "2"), _room("c", "L1", "3")))
    assert got == {"names": ["2", "3"], "fewest": 2, "most": None}


def test_a_name_on_no_lived_in_room_isnt_a_dwelling_unit():
    got = code_scope.unit_marks(_interior(_room("a", "L1", "1"), _room("b", "L1", "2"),
                                          _room("shop", "L1", "Shop", function="mercantile"),
                                          _room("store", "L1", "Store", use="closet", function=None)))
    assert got["fewest"] == 2 and got["names"] == ["1", "2"] and got["most"] == 4


# ---- R-3 or a house stated, three or more units marked ----------------------------------------------------------------

def test_group_r3_beside_three_marked_units_needs_review_naming_both():
    got = decide({"use": "multiple_family"}, R3, _units(3))
    assert got["code"] is None and got["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT
    assert got["why"].startswith("Group R-3 is stated, but the rooms' unit marks (Gordium: Unit) name 3 dwelling "
                                 "units (Unit 1, Unit 2 and Unit 3)")
    assert [c["section"] for c in got["cites"]] == ["BCNYS 310.3", "BCNYS 310.4", "RCNYS R202 DWELLING"]
    assert got["ask_facts"] == ["occupancy_groups", "use"]
    # with the marks taken off, the decision is as before: the Building Code, its rows reading Group R-3
    assert decide({"use": "multiple_family"}, R3, _interior())["code"] == code_scope.BUILDING


@pytest.mark.parametrize("use", ["one_family_detached", "two_family", "one_family_semi_detached", "bed_and_breakfast_inn"])
def test_a_house_or_bed_and_breakfast_use_beside_three_marked_units_needs_review(use):
    got = decide({"use": use, "stories": 2}, {"separate_means_of_egress": True}, _units(3))
    assert got["code"] is None and got["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT
    assert "the use is a" in got["why"] and "name 3 dwelling units" in got["why"]


def test_the_architects_choice_of_the_building_code_is_held_too():
    # its rules would read Group R-3 as stated: a story with one exit passes for R-3 (Table 1006.3.4(2))
    got = decide({"use": "multiple_family"}, {**R3, "follows_building_code": True}, _units(4))
    assert got["code"] is None and "name 4 dwelling units" in got["why"]


def test_a_duplex_marked_on_both_floors_is_unchanged():
    duplex = _interior(_room("a1", "L1", "A"), _room("a2", "L2", "A"), _room("b1", "L1", "B"), _room("b2", "L2", "B"))
    house = ({"use": "two_family", "stories": 2}, {**R3})
    assert decide(*house, duplex) == decide(*house, _interior())
    assert decide(*house, duplex)["code"] == code_scope.RESIDENTIAL


def test_a_townhouse_of_marked_units_is_unchanged():
    # R202 TOWNHOUSE: "three or more attached townhouse units" (R101.2 item 3), each its own dwelling unit (review
    # round 1: held, with no statement to clear it; Group R-2 beside a house use is already a conflict)
    row = ({"use": "one_family_attached", "attached_units_in_building": 4, "stories": 2},
           {**R3, "townhouse_units": True})
    assert decide(*row, _units(4)) == decide(*row, _interior())
    assert decide(*row, _units(4))["code"] == code_scope.RESIDENTIAL
    # attached units stated not townhouse units are a Building Code building: Group R-3 beside 4 marked units is held
    row = (row[0], {**R3, "townhouse_units": False})
    assert decide(*row, _interior())["code"] == code_scope.BUILDING
    assert decide(*row, _units(4))["code"] is None


@pytest.mark.parametrize("lot", [{"accessory_dwelling_unit": True, "adu_detached": True},
                                 {"accessory_dwelling_unit": True},          # not stated attached: may be detached
                                 {"primary_buildings": 2}])
def test_marks_that_may_count_another_building_on_the_lot_hold_nothing(lot):
    # 310.4 and R202 DWELLING count a building's dwelling units, not the lot's: a two-family house and its detached
    # ADU marked Unit 1, Unit 2 and ADU are two buildings (review round 1)
    values = {"use": "two_family", "stories": 2, **lot}
    marked = _units(2)
    marked["rooms"].append(_room("adu", "L1", "ADU"))
    assert decide(values, R3, marked) == decide(values, R3, _interior())
    # an ADU stated attached is the building's own third unit: held
    attached = {"use": "two_family", "stories": 2, "accessory_dwelling_unit": True, "adu_detached": False}
    assert decide(attached, R3, marked)["code"] is None
    assert decide(attached, R3, marked)["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT


def test_r3_beside_r2_or_three_units_with_group_r2_stated_is_unchanged():
    both = {"occupancy_groups": ["R-2", "R-3"], "stories_above_grade_plane": 3}
    assert decide({"use": "multiple_family"}, both, _units(3)) == decide({"use": "multiple_family"}, both, _interior())


# ---- R-2 stated, two or fewer units marked -----------------------------------------------------------------------------

def test_group_r2_beside_two_marked_units_needs_review():
    got = decide({"use": "multiple_family"}, R2, _units(2))
    assert got["code"] is None and got["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT
    assert got["why"].startswith("Group R-2 is stated, with dwelling units, not sleeping units, but the rooms' unit marks "
                                 "(Gordium: Unit) name 2 dwelling units (Unit 1 and Unit 2)")
    assert "BCNYS 508.5.2" in [c["section"] for c in got["cites"]]      # live/work units: R-2 whatever the count


@pytest.mark.parametrize("change", [
    "unmarked",            # a lived-in room with no mark: a third unit may be unmarked
    "two_floors",          # a name on two floors: one unit or two
    "sleeping",            # sleeping units not stated No: R-2 with any number of dwelling units
    "home_occupation",     # a live/work unit is Group R-2 (508.5.2)
    "three"])              # three units marked: R-2 as stated
def test_group_r2_is_kept_where_the_marks_cant_say_two_or_fewer(change):
    interior, building, values = _units(3 if change == "three" else 2), dict(R2), {"use": "multiple_family"}
    if change == "unmarked":
        interior["rooms"].append(_room("bed", "L1"))
    if change == "two_floors":
        interior["rooms"].append(_room("up", "L2", "Unit 1"))
    if change == "sleeping":
        del building["r2_sleeping_units"]
    if change == "home_occupation":
        values["home_occupation"] = True
    assert decide(values, building, interior) == decide(values, building, _interior())


def test_the_twelve_unit_apartment_as_saved_is_unchanged():
    r = json.loads(TWELVE.read_text(encoding="utf-8"))
    got = decide(r["facts"], r["interior"]["building"], r["interior"])
    assert got["code"] == code_scope.BUILDING and "Group R-2" in got["why"]
    assert code_scope.unit_marks(r["interior"])["fewest"] == 12


# ---- end to end: no rule reads the contradicted groups ------------------------------------------------------------------

def _twelve(groups=None):
    from design_checker.__main__ import answer
    r = json.loads(TWELVE.read_text(encoding="utf-8"))
    if groups:
        r["interior"]["building"]["occupancy_groups"] = groups
    a = answer(r)
    assert a["ok"], a.get("error")
    return a["result"]


def _outcomes(result):
    return {(r["rule"], r["part"], r["id"]): r["outcome"] for r in result["egress"]["rows"]}


@pytest.fixture(scope="module")
def twelve():
    """The twelve-unit apartment as saved (Group R-2, 12 units marked), restated Group R-3, and restated Group R-3 with
    the check taken away (code_scope.units_contradiction answering None: the code before GOD-259)."""
    saved, restated = _twelve(), _twelve(["R-3"])
    real = code_scope.units_contradiction
    code_scope.units_contradiction = lambda *a, **k: None
    try:
        unheld = _twelve(["R-3"])
    finally:
        code_scope.units_contradiction = real
    return {"saved": saved, "restated": restated, "unheld": unheld}


# the rules that pass on the twelve-unit apartment restated Group R-3 and don't as saved (Group R-2), before GOD-259:
# Table 1006.3.4(2) let a story of R-3 one exit; R-3's 7 3/4 in risers (the 7 1/2 in stair fails for R-2's 7 in);
# Table 504.4's R-3 stories; Table 1006.2.1's R-3 common path
KINDER_FOR_R3 = ("general.bc_table_1006_3_4_2__h_i_r", "general.bc_1011_5_2_riser_height", "general.bc_table_504_4_r3",
                 "general.bc_table_1006_2_1_r3_r4")


def test_before_the_check_a_stated_r3_passed_rows_that_r2_doesnt(twelve):
    saved, unheld = _outcomes(twelve["saved"]), _outcomes(twelve["unheld"])
    kinder = {k[0] for k, o in unheld.items() if o == "pass" and saved.get(k) != "pass"}
    assert kinder == set(KINDER_FOR_R3)
    assert twelve["unheld"]["which_code"]["code"] == code_scope.BUILDING


def test_the_twelve_unit_restated_group_r3_needs_review_naming_both(twelve):
    scope = twelve["restated"]["which_code"]
    assert scope["code"] is None
    assert scope["why"].startswith("Group R-3 is stated, but the rooms' unit marks (Gordium: Unit) name 12 dwelling "
                                   "units (101, 102, 103, 104, 201")
    # none of the rows a stated R-3 passed and R-2 doesn't passes now
    saved = _outcomes(twelve["saved"])
    assert not {k[0] for k, o in _outcomes(twelve["restated"]).items() if o == "pass" and saved.get(k) != "pass"}


def test_every_pass_or_fail_held_is_the_same_under_either_group(twelve):
    """A row that passes, fails or doesn't apply with the groups held does so as saved (R-2) and restated (R-3) alike:
    it rests on no group, so no answer comes from a group the model contradicts (the 7 1/2 in stair, failing for R-2
    and passing for R-3, needs review)."""
    saved, unheld, held = _outcomes(twelve["saved"]), _outcomes(twelve["unheld"]), _outcomes(twelve["restated"])
    both = [k for k in held if k in saved and k in unheld]
    assert len(both) > 2000
    for k in both:
        if held[k] in ("pass", "fail", "not_applicable"):
            assert saved[k] == unheld[k] == held[k], (k, saved[k], unheld[k], held[k])
    riser = [k for k in both if k[0] == "general.bc_1011_5_2_riser_height" and saved[k] == "fail"]
    assert riser and all(unheld[k] == "pass" and held[k] == "needs_review" for k in riser)


def test_the_twelve_unit_as_saved_still_reads_group_r2(twelve):
    got = twelve["saved"]
    assert got["which_code"]["code"] == code_scope.BUILDING
    assert any(k[0] == "general.bc_table_1006_3_4_1__r2_dwelling_units" and o != "not_applicable"
               for k, o in _outcomes(got).items())
