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
    # attached units stated not townhouse units are one Building Code building: Group R-3 beside 4 units is held, by
    # the marks or, with none, by the units stated (GROUP_UNITS_CONFLICT, review round 2)
    row = (row[0], {**R3, "townhouse_units": False})
    assert decide(*row, _interior())["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT
    assert decide(*row, _units(4))["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT


@pytest.mark.parametrize("lot", [{"accessory_dwelling_unit": True, "adu_detached": True}, {"primary_buildings": 2}])
def test_marks_that_may_count_another_building_on_the_lot_hold_nothing(lot):
    # 310.4 and R202 DWELLING count a building's dwelling units, not the lot's: a two-family house and its detached
    # ADU marked Unit 1, Unit 2 and ADU are two buildings (review round 1), under the Residential Code
    values = {"use": "two_family", "stories": 2, **lot}
    marked = _units(2)
    marked["rooms"].append(_room("adu", "L1", "ADU"))
    assert decide(values, R3, marked) == decide(values, R3, _interior())
    assert decide(values, R3, marked)["code"] == code_scope.RESIDENTIAL


def test_an_adu_not_stated_attached_holds_on_the_marks_until_its_place_is_stated():
    # undecided (whether it is detached isn't stated), both codes run, the Building Code's rules reading the groups:
    # the marks' hold, which stating the ADU detached clears (the Residential Code: the exemption)
    values = {"use": "two_family", "stories": 2, "accessory_dwelling_unit": True}
    marked = _units(2)
    marked["rooms"].append(_room("adu", "L1", "ADU"))
    assert decide(values, R3, _interior())["code"] is None
    assert decide(values, R3, marked)["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT
    assert decide({**values, "adu_detached": True}, R3, marked)["code"] == code_scope.RESIDENTIAL
    # an ADU stated attached is the building's own third unit: held
    attached = {"use": "two_family", "stories": 2, "accessory_dwelling_unit": True, "adu_detached": False}
    assert decide(attached, R3, marked)["code"] is None
    assert decide(attached, R3, marked)["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT


@pytest.mark.parametrize("bc", [{"follows_building_code": True}, {"stories_above_grade_plane": 4}])
@pytest.mark.parametrize("case", ["townhouse", "detached_adu", "adu_not_stated_attached", "two_primary"])
def test_under_the_building_code_the_exemptions_hold_beside_twelve_marks(case, bc):
    """Review round 2 (a skeptic's confirmed false pass): a townhouse, or a lot that may hold another building, is
    left out only where the Residential Code governs, which reads no group. Under the Building Code its rules read
    Group R-3 (one exit from a story, 7 3/4 in risers): a townhouse is "A building that contains three or more
    attached townhouse units" (BCNYS 202 TOWNHOUSE), and which building each mark is in isn't known. Held."""
    values, building = {"stories": 2 if "follows_building_code" in bc else 4}, {**R3, **bc}
    if case == "townhouse":
        values.update(use="one_family_attached", attached_units_in_building=12)
        building["townhouse_units"] = True
    else:
        values["use"] = "two_family"
        values.update({"detached_adu": {"accessory_dwelling_unit": True, "adu_detached": True},
                       "adu_not_stated_attached": {"accessory_dwelling_unit": True},
                       "two_primary": {"primary_buildings": 2}}[case])
    unmarked = decide(values, building, _interior())
    # not the Residential Code (a townhouse under the Building Code is held without marks too: its stated units)
    assert unmarked["code"] != code_scope.RESIDENTIAL, unmarked["why"]
    if case == "townhouse":
        assert unmarked["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT
    got = decide(values, building, _units(12))
    assert got["code"] is None and got["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT
    assert "name 12 dwelling units" in got["why"]


def test_a_marks_hold_comes_before_any_other_hold_but_the_residential_codes():
    # a use not stated holds the decision too: the marks' hold names what contradicts the group
    got = decide({}, R3, _units(3))
    assert got["code"] is None and got["ask_headline"] == code_scope.UNITS_GROUP_CONFLICT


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
    """Every row's outcome, and every whole-building result's (results: the flags, which aren't rows; review round
    2)."""
    got = {(r["rule"], r["part"], r["id"]): r["outcome"] for r in result["egress"]["rows"]}
    got.update({(rule, "result", None): o for rule, o in result["egress"]["results"].items()})
    return got


@pytest.fixture(scope="module")
def twelve():
    """The twelve-unit apartment as saved (Group R-2, 12 units marked), restated Group R-3, and restated Group R-3 with
    the check taken away (code_scope.units_contradiction answering None: the code before GOD-259)."""
    saved, restated = _twelve(), _twelve(["R-3"])
    from design_checker import egress
    real = egress._without_groups
    egress._without_groups = lambda facts, groups=None: facts      # the rows read the groups as stated, as before
    try:
        unheld = _twelve(["R-3"])
    finally:
        egress._without_groups = real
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


# ---- the stated use or units against the stated group: held the same way --------------------------------------------

def _unmarked_twelve(groups, **facts):
    """The twelve-unit apartment with its unit marks taken off, its groups and lot facts restated."""
    r = json.loads(TWELVE.read_text(encoding="utf-8"))
    for room in r["interior"]["rooms"]:
        room.pop("unit", None)
    r["interior"]["building"]["occupancy_groups"] = groups
    for k, v in facts.items():
        if v is None:
            r["facts"].pop(k, None)
            r["interior"]["building"].pop(k, None)
        else:
            r["facts"][k] = v
    return r


def _answer(request, strip=True):
    from design_checker import egress
    from design_checker.__main__ import answer
    real = egress._without_groups
    if not strip:
        egress._without_groups = lambda facts, groups=None: facts   # the code before GOD-259: the groups read as stated
    try:
        a = answer(copy.deepcopy(request))
    finally:
        egress._without_groups = real
    assert a["ok"], a.get("error")
    return a["result"]


@pytest.fixture(scope="module")
def two_family():
    """Restated Group R-3 and a two-family use beside its 12 stated dwelling units (no marks): held, the groups
    stripped and not; and Group R-2 (as saved, no marks)."""
    held = _unmarked_twelve(["R-3"], use="two_family")
    return {"held": _answer(held), "unheld": _answer(held, strip=False),
            "r2": _answer(_unmarked_twelve(["R-2"]))}


def test_a_use_and_units_that_contradict_the_group_hold_the_groups_too(two_family):
    scope = two_family["held"]["which_code"]
    assert scope["code"] is None and scope["why"].startswith(
        "the use is a two-family dwelling (2 dwelling units on the lot) but 12 dwelling units are stated")
    r2, unheld, held = (_outcomes(two_family[k]) for k in ("r2", "unheld", "held"))
    # before GOD-259 the decision was held, yet the rows read Group R-3: rules passed that Group R-2 doesn't
    kinder = {k[0] for k, o in unheld.items() if o == "pass" and r2.get(k) != "pass"}
    assert kinder >= {"general.bc_table_1006_3_4_2__h_i_r", "general.bc_table_504_4_r3"}
    assert not {k[0] for k, o in held.items() if o == "pass" and r2.get(k) != "pass"}
    for k in (k for k in held if k in r2 and k in unheld):
        if held[k] in ("pass", "fail", "not_applicable"):
            assert r2[k] == unheld[k] == held[k], (k, r2[k], unheld[k], held[k])


def test_the_conflicts_that_hold_the_groups_are_those_about_the_group_use_and_units():
    assert code_scope.GROUP_CONFLICTS == {code_scope.UNITS_GROUP_CONFLICT, code_scope.USE_GROUP_CONFLICT,
                                          code_scope.USE_UNITS_CONFLICT, code_scope.USE_DWELLING_UNITS_CONFLICT,
                                          code_scope.ADU_COUNT_CONFLICT, code_scope.GROUP_UNITS_CONFLICT}
    # each is what decide says where those facts disagree
    house = {"use": "two_family", "stories": 2}
    for values, building, headline in (
            ({**house, "dwelling_units": 5}, R3, code_scope.USE_DWELLING_UNITS_CONFLICT),
            ({**house, "attached_units_in_building": 5}, R3, code_scope.USE_UNITS_CONFLICT),
            (house, {**R3, "occupancy_groups": ["R-2"]}, code_scope.USE_GROUP_CONFLICT),
            ({**house, "accessory_dwelling_unit": True, "adus_on_parcel": 0}, R3, code_scope.ADU_COUNT_CONFLICT)):
        got = decide(values, building, _interior())
        assert got["code"] is None and got["ask_headline"] == headline, (values, got)


def test_a_hold_with_nothing_against_the_group_keeps_the_groups():
    # stories not stated: the decision needs review, but nothing stated disagrees with Group R-3, so the rows read it
    # exactly as before (stripping the groups or not gives the same answer)
    request = _unmarked_twelve(["R-3"], use="two_family", dwelling_units=2, stories=None, stories_above_grade_plane=None)
    request["interior"]["building"]["separate_means_of_egress"] = True
    got = _answer(request)
    assert got["which_code"]["code"] is None
    assert code_scope.decide({**request["facts"]}, request["interior"]["building"],
                             interior=request["interior"]).get("ask_headline") not in code_scope.GROUP_CONFLICTS
    assert _outcomes(got) == _outcomes(_answer(request, strip=False))


# ---- review round 2 ---------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("values, building, said", [
    ({"use": "multiple_family", "dwelling_units": 12}, R3, "12 dwelling units are stated on the lot"),
    ({"use": "two_family", "stories": 2, "dwelling_units": 2, "accessory_dwelling_unit": True, "adu_detached": False},
     R3, "the facts stated give 3 dwelling units in one building (an accessory dwelling unit among them)"),
    ({"use": "one_family_attached", "attached_units_in_building": 4, "stories": 2}, {**R3, "townhouse_units": False},
     "4 attached units that are not townhouse units are stated")])
def test_group_r3_beside_more_than_two_stated_dwelling_units_is_held(values, building, said):
    """Decided the Building Code before, its rules reading the stated R-3 (a cold reviewer's finding, round 2)."""
    got = decide(values, building, _interior())
    assert got["code"] is None and got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT
    assert got["why"].startswith(f"Group R-3 is stated, but {said}")
    assert code_scope.GROUP_UNITS_CONFLICT in code_scope.GROUP_CONFLICTS
    # with no groups stated, as before: the Building Code
    unstated = {k: v for k, v in building.items() if k != "occupancy_groups"}
    assert decide(values, unstated, _interior())["code"] == code_scope.BUILDING


def test_stated_units_over_two_primary_buildings_hold_nothing():
    values = {"use": "multiple_family", "dwelling_units": 4, "primary_buildings": 2}
    assert decide(values, R3, _interior())["code"] == code_scope.BUILDING


def test_what_the_stated_groups_show_stays_unread_with_them():
    from design_checker.egress import _without_groups
    facts = {"occupancy_groups": ["R-3", "R-1"], "special_rooms_or_uses": False, "care_facility": False,
             "occupancy_group": "mixed", "elevators": False}
    got = _without_groups(facts, facts["occupancy_groups"])
    assert got == {"care_facility": False, "elevators": False}       # R-1 shows special uses: its No not read
    got = _without_groups({**facts, "occupancy_groups": ["R-3", "I-2"]}, ["R-3", "I-2"])
    assert got == {"special_rooms_or_uses": False, "elevators": False}   # I-2 shows care
    assert _without_groups({"special_rooms_or_uses": True}, ["R-1"]) == {"special_rooms_or_uses": True}


def test_a_level_that_isnt_text_never_crashes_the_count():
    got = code_scope.unit_marks(_interior({**_room("a", "L1", "1"), "level": ["L1"]}, _room("b", "L1", "2")))
    assert got["fewest"] == 2


def test_the_architects_choice_of_the_building_code_never_passes_over_stated_units_against_r3():
    # review round 2 (a skeptic's confirmed false pass): chosen the Building Code, R-3 beside 12 stated units read R-3
    values = {"use": "multiple_family", "dwelling_units": 12}
    got = decide(values, {**R3, "follows_building_code": True}, _interior())
    assert got["code"] is None and got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT
    # with Group R-2 stated, the choice stands
    assert decide(values, {**R3, "occupancy_groups": ["R-2"], "follows_building_code": True},
                  _interior())["code"] == code_scope.BUILDING


def test_a_townhouse_under_the_building_code_with_r3_is_held_and_under_the_residential_code_isnt():
    row = {"use": "one_family_attached", "attached_units_in_building": 12}
    town = {**R3, "townhouse_units": True}
    got = decide({**row, "stories": 4}, {**town, "stories_above_grade_plane": 4}, _interior())
    assert got["code"] is None and got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT
    assert "BCNYS 202 TOWNHOUSE" in [c["section"] for c in got["cites"]]
    assert decide({**row, "stories": 2}, town, _interior())["code"] == code_scope.RESIDENTIAL


@pytest.mark.parametrize("groups", [["R-3", "B"], ["R-3", "S-2"]])
def test_r3_beside_another_group_and_more_than_two_stated_units_is_held(groups):
    # review round 2 (a skeptic's confirmed false pass): decided from the groups, R-3 read; B or S-2 holds no dwelling
    # unit, so the R-3 part would hold all 12
    got = decide({"use": "multiple_family", "dwelling_units": 12}, {**R3, "occupancy_groups": groups}, _interior())
    assert got["code"] is None and got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT
    assert decide({"use": "multiple_family", "dwelling_units": 12}, {**R3, "occupancy_groups": ["R-2", "B"]},
                  _interior())["code"] == code_scope.BUILDING


ADU_ATTACHED = {"accessory_dwelling_unit": True, "adu_detached": False, "adus_on_parcel": 1}


@pytest.mark.parametrize("extra", [{"home_occupation": True}, {"care_facility": True}, {"rooms_let_for_profit": 2},
                                   {"rooms_let_for_profit": "two"}, {code_scope.SET_ASIDE: {"stories": "x"}},
                                   {"bed_and_breakfast": True}, {"townhouse_units": None}])
def test_another_hold_first_never_hides_r3_beside_three_units_in_one_building(extra):
    # review round 3 (a skeptic's confirmed false pass): a two-family dwelling and its attached ADU, chosen the
    # Building Code, with another hold reached first: the wrapper's check reads the stated units, whatever held first
    values = {"use": "two_family", "separate_means_of_egress": True, **ADU_ATTACHED, **extra}
    got = decide(values, {**R3, "follows_building_code": True}, _interior())
    assert got["code"] is None and got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT, got["why"]


def test_attached_units_townhouse_not_stated_building_code_chosen_is_held():
    # review round 3: 4 attached units, townhouse units not stated, chosen the Building Code: one building of 4
    values = {"use": "one_family_attached", "attached_units_in_building": 4}
    got = decide(values, {**R3, "follows_building_code": True}, _interior())
    assert got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT, got["why"]


def test_units_in_the_building_beside_a_building_code_use_are_read():
    # review round 3: a bed and breakfast that isn't R202's, or a multiple-family use, 5 units stated in the building
    for values in ({"use": "bed_and_breakfast_inn", "bed_and_breakfast": False, "attached_units_in_building": 5},
                   {"use": "multiple_family", "attached_units_in_building": 6}):
        got = decide(values, R3, _interior())
        assert got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT, (values, got["why"])


@pytest.mark.parametrize("groups", [["R-3", "U"], ["R-3", "B"], ["R-3", "A-2"]])
def test_a_house_chosen_the_building_code_beside_another_group_is_not_held(groups):
    # review round 3 (a skeptic's over-hold, round 2's choice-of-the-Building-Code check): a house and its garage
    # (Group U) or office under the Building Code contradicts nothing
    for values in ({"use": "one_family_detached"}, {"use": "one_family_detached", "dwelling_units": 1},
                   {"use": "two_family", "dwelling_units": 2}):
        got = decide(values, {**R3, "occupancy_groups": groups, "follows_building_code": True}, _interior())
        assert got["code"] == code_scope.BUILDING, (values, got["why"])


def test_every_hold_reached_first_still_reads_the_stated_units():
    """Whatever held the decision first, R-3 beside 3+ units stated in one building is the groups' hold (the coordinator,
    round 3: no earlier hold may hide it): each use, each count, every other fact stated or not, chosen the Building Code
    or not."""
    import itertools
    for use, (key, n), fbc, extra in itertools.product(
            ["one_family_detached", "two_family", "one_family_attached", "one_family_semi_detached", "multiple_family",
             "bed_and_breakfast_inn", "dormitory"],
            [("dwelling_units", 3), ("dwelling_units", 12), ("attached_units_in_building", 4)], [None, True],
            [{}, {"home_occupation": True}, {"care_facility": True}, {"rooms_let_for_profit": 2},
             {"separate_means_of_egress": False}, {"stories": 4}]):
        values = {"use": use, key: n, **extra}
        building = {**R3, **({"follows_building_code": True} if fbc else {})}
        got = decide(values, building, _interior())
        if got["code"] == code_scope.RESIDENTIAL:
            continue  # reads no group (a townhouse)
        assert got["ask_headline"] in code_scope.GROUP_CONFLICTS, (values, fbc, got["why"])


def test_a_count_sent_as_a_whole_float_is_read():
    # review round 3 (cold reviewer): 12.0 escaped the hold where 12 was held
    for building in (R3, {**R3, "follows_building_code": True}, {**R3, "occupancy_groups": ["R-3", "B"]}):
        got = decide({"use": "multiple_family", "dwelling_units": 12.0}, building, _interior())
        assert got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT, got["why"]
        assert "12 dwelling units" in got["why"]


def test_the_ask_names_the_mark_the_count_came_from():
    # review round 3: the count from the attached building or an attached ADU asks for those marks, never only
    # Gordium: Dwelling units (which leaves an ADU out, so correcting it couldn't clear the hold)
    four = decide({"use": "one_family_attached", "attached_units_in_building": 4},
                  {**R3, "follows_building_code": True}, _interior())
    assert "Gordium: Units in the attached building" in four["ask"]
    adu = decide({"use": "two_family", "separate_means_of_egress": True, **ADU_ATTACHED, "home_occupation": True},
                 {**R3, "follows_building_code": True}, _interior())
    assert "Gordium: Accessory dwelling unit" in adu["ask"] and "Gordium: Dwelling units" not in adu["ask"]


def test_r2_beside_a_house_use_stays_the_use_against_the_group():
    """Group R-2 beside a house use is the use against the group, as on main, even where the stated units put 3 or more
    in one building: review round 3 skipped it there, and round 4 found the skip passed over every later hold (care,
    rooms let, the units against the use). Held, never the Building Code (simple and safe)."""
    rows = [({"use": "one_family_attached", "attached_units_in_building": 4}, {"townhouse_units": False}),
            ({"use": "two_family", "separate_means_of_egress": True, **ADU_ATTACHED}, {}),
            ({"use": "two_family", "separate_means_of_egress": True, **ADU_ATTACHED, "care_facility": True}, {}),
            ({"use": "two_family", "separate_means_of_egress": True, **ADU_ATTACHED, "rooms_let_for_profit": 3}, {}),
            ({"use": "one_family_detached", "attached_units_in_building": 4}, {"townhouse_units": True})]
    for values, more in rows:
        for groups in (["R-2"], ["R-2", "I-1"]):
            got = decide(values, {**R3, **more, "occupancy_groups": groups}, _interior())
            assert got["code"] is None and got["ask_headline"] == code_scope.USE_GROUP_CONFLICT, (values, got["why"])


def test_primary_buildings_that_cant_be_read_hold_and_name_the_mark():
    # review round 4: "two" or NaN primary buildings may be one: held, the ask naming Gordium: Primary buildings
    for many in ("two", float("nan"), float("inf")):
        got = decide({"use": "multiple_family", "dwelling_units": 4, "primary_buildings": many}, R3, _interior())
        assert got["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT, got["why"]
        assert "Gordium: Primary buildings" in got["ask"]
    got = decide({"use": "multiple_family", "dwelling_units": 4, "primary_buildings": 2}, R3, _interior())
    assert got.get("ask_headline") != code_scope.GROUP_UNITS_CONFLICT


def test_the_existing_building_code_says_why_the_groups_are_held():
    # review round 3 (cold reviewer): the Existing Building Code's own line was in no test
    from design_checker import egress
    r = json.loads(TWELVE.read_text(encoding="utf-8"))
    r["interior"]["building"].update({"occupancy_groups": ["R-3"], "existing_building_work": True,
                                      "change_of_occupancy": True, "previous_occupancy_groups": ["R-3"],
                                      "existing_building_method": "work_area"})
    result = _answer(r)
    key = f"egress.{egress.UNITS_HELD_ID}"
    assert result["statuses"][key] == "needs_review"
    text = json.dumps(result)
    assert "Gordium doesn't read the stated occupancy groups: Group R-3 is stated, but the rooms' unit marks" in text
    # Chapter 10's own words say the groups after the change are held, never "aren't stated" (the coordinator, round 4)
    assert "the groups after it are stated but not read, because they disagree with what else is stated" in text
    assert "Correct the groups after it, or the facts they disagree with" in text
    assert "the groups after it aren't stated" not in text


def test_chapter_10_held_words_ask_for_the_held_lines_fix():
    # a wording skeptic, round 4: restating held groups changes nothing; the groups before, if missing, still asked
    from design_checker import existing_work as ew
    _, ask, _ = ew.chapter_10_words(True, "work_area", {"change_of_occupancy": True,
                                                       "previous_occupancy_groups": ["R-3"]}, {}, None, None, held=True)
    assert "stated but not read" in ask and "aren't stated" not in ask and "State every group" not in ask
    assert ask.endswith('Correct the groups after it, or the facts they disagree with, as "The occupancy groups '
                        'disagree with what else is stated" says')
    _, ask, _ = ew.chapter_10_words(True, "work_area", {"change_of_occupancy": True}, {}, None, None, held=True)
    assert "State every group the building had before the work (Gordium: Previous occupancy groups), and correct" in ask
    _, plain, _ = ew.chapter_10_words(True, "work_area", {"change_of_occupancy": True,
                                                         "previous_occupancy_groups": ["R-3"]}, {}, None, None)
    assert "the groups after it aren't stated" in plain and plain.endswith("(Gordium: Occupancy groups)")
