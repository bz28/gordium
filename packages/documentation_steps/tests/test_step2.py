"""Each group the tables give, worked by hand from Chapter 3; and the ways a wrong one could be let through."""
import itertools
import re

import pytest
from steps_model import asked, items, one, read, room
from documentation_steps import group, stage1, tables

NO_HAZARD = "hazard_any=No"


def gives(r, *others, facts=None, **kw):
    i = one(r, *others, facts=facts, **kw)
    assert i["filter"] != "pass"                      # nothing approved: never a pass
    return i.get("suggested") or asked(i)


@pytest.mark.parametrize("use,facts,building,want", [
    ("office", None, None, ["B"]),
    ("retail", None, NO_HAZARD, ["M"]),
    ("classroom", "grades=Through 12th grade", None, ["E"]),
    ("classroom", "grades=Above 12th grade", None, ["B"]),
    ("theater", "accessory=No; seats=300", None, ["A-1"]),
    ("theater", "accessory=No; seats=40; tenant_load=45", None, ["B"]),
    ("gym", "accessory=No; spectators=Yes; tenant_load=400", None, ["A-4"]),
    ("gym", "accessory=No; spectators=No; tenant_load=400", None, ["A-3"]),
    ("bakery", None, NO_HAZARD, ["F-1"]),
    ("brewing", "alcohol=20% or less", NO_HAZARD, ["F-2"]),
    ("brewing", "alcohol=Over 20%", NO_HAZARD, ["F-1"]),
    ("factory", "made_goods=Noncombustible", NO_HAZARD, "process_hazard"),      # 306.3 has two conditions: ask the second
    ("factory", "made_goods=Noncombustible; process_hazard=No", NO_HAZARD, ["F-2"]),
    ("factory", "made_goods=Noncombustible; process_hazard=Yes", NO_HAZARD, ["F-1"]),
    ("factory", "made_goods=Other goods", NO_HAZARD, ["F-1"]),
    ("storage", "accessory=No; low_hazard_goods=Yes", NO_HAZARD, ["S-2"]),
    ("storage", "accessory=No; low_hazard_goods=No", NO_HAZARD, ["S-1"]),
    ("storage", "hazard=Yes; hazard_kind=Detonation", "hazard_any=Yes", ["H-1"]),
    ("storage", "hazard=Yes; hazard_kind=Health hazard", "hazard_any=Yes", ["H-4"]),
    ("laboratory", "hazard=No", "hazard_any=Yes", ["B"]),
    ("repair_garage", None, NO_HAZARD, ["S-1"]),
    ("parking", "parking=Public", None, ["S-2"]),
    ("dwelling_sleeping", None, "governing_code=Building Code; dwelling_units=4; stay=Over 30 days", ["R-2"]),
    ("dwelling_sleeping", None, "governing_code=Building Code; dwelling_units=4; stay=30 days or less", ["R-1"]),
    ("dwelling_sleeping", None, "governing_code=Building Code; dwelling_units=2; stay=Over 30 days", ["R-3"]),
    ("guest_room", None, "guest_stay=30 days or less", ["R-1"]),
    ("guest_room", None, "guest_stay=Over 30 days; guest_rooms=6", ["R-2"]),
    ("guest_room", None, "guest_stay=Over 30 days; guest_rooms=5", ["R-3"]),
    ("lodging_room", None, "guest_rooms=6; governing_code=Building Code", ["R-1"]),
    ("lodging_room", None, "guest_rooms=5; governing_code=Building Code", ["R-3"]),
    ("dormitory", None, "shared_stay=Over 30 days; occupants=17", ["R-2"]),
    ("dormitory", None, "shared_stay=Over 30 days; occupants=16", ["R-3"]),
    ("dormitory", None, "shared_stay=30 days or less; occupants=11", ["R-1"]),
    ("dormitory", None, "shared_stay=30 days or less; occupants=10", ["R-3"]),
    ("custodial_care", None, "residents=17", ["I-1"]),
    ("custodial_care", None, "residents=16", ["R-4"]),
    ("custodial_care", None, "residents=6", ["R-4"]),
    ("custodial_care", None, "residents=5", ["R-3"]),
    ("training", None, None, ["B"]),
    ("medical_care", None, "patients=6", ["I-2"]),
    ("medical_care", None, "patients=3; patients_all=5", ["R-3"]),
    ("detention", None, "detained=6", ["I-3"]),
    ("day_care", "care_place=Another building; care_age=Children over 2½", "persons_in_care=6", ["E"]),
    ("day_care", "care_place=Another building; care_age=Adults", "persons_in_care=6", ["I-4"]),
    ("day_care", "care_place=Another building; care_age=Children 2½ or younger; care_exit=Yes", "persons_in_care=100", ["E"]),
    ("day_care", "care_place=Another building; care_age=Children 2½ or younger; care_exit=Yes", "persons_in_care=101", ["I-4"]),
    ("day_care", "care_place=Another building; care_age=Children 2½ or younger; care_exit=No", "persons_in_care=20", ["I-4"]),
    ("utility_building", None, None, ["U"]),
    ("shaft", None, None, ["none"]),
])
def test_the_group_chapter_3_gives(use, facts, building, want):
    assert gives(room("R", use=use, facts=facts), facts=building) == want


def test_small_assembly_the_load_side():
    """303.1.2 item 1: 735 sf at 15 net is 49 people, 736 is 50 (rounded up): under 750 sf either way, item 2 holds too."""
    for area in (735, 736, 749.9):
        assert gives(room("D", use="dining", area=area, facts="accessory=Yes; serves=M")) == ["B", "M"]
    assert gives(room("D", use="dining", area=750, facts="accessory=Yes; serves=M")) == ["A-2"]
    # a big room with a light load: exercise, 2,450 sf at 50 is 49
    assert gives(room("G", use="gym", area=2450, facts="accessory=Yes; serves=R-2; spectators=No")) == ["B", "R-2"]
    assert gives(room("G", use="gym", area=2451, facts="accessory=Yes; serves=R-2; spectators=No")) == ["A-3"]


def test_in_a_school_assembly_is_not_separate():
    assert gives(room("G", use="gym", area=9000, facts="accessory=Yes; serves=E"), room("C", use="classroom", facts="grades=Through 12th grade")) == ["E"]


def test_not_accessory_turns_on_the_tenant_space_not_the_room():
    small = room("D", use="dining", area=300, facts="accessory=No")          # 20 people
    assert gives(small) == "tenant_load"
    big = room("D2", use="dining", area=900, facts="accessory=No")                # 60: its tenant space holds at least that
    assert gives(small, big) == "tenant_load" and gives(big, small) == ["A-2"]
    small["facts"] = "accessory=No; tenant_load=30"
    assert gives(small) == ["B"]
    small["facts"] = "accessory=No; tenant_load=10"                          # less than the room's own 20: not believed
    assert gives(small) == "tenant_load"


def test_pool_asks_for_its_water_only_where_it_matters():
    big = room("Pool", use="pool", area=9000, facts="accessory=Yes; serves=B; spectators=No")
    assert gives(big) == ["A-3"]                                            # 180 at the least
    mid = room("Pool", use="pool", area=2000, facts="accessory=Yes; serves=B; spectators=No")
    assert gives(mid) == "water_sf"                                         # 40 to 134
    mid["facts"] += "; water_sf=2000"
    assert gives(mid) == ["B"]
    mid["facts"] = "accessory=Yes; serves=B; spectators=No; water_sf=2001"
    assert gives(mid) == "water_sf"                                         # more water than room


def test_kitchens():
    k = room("K", use="commercial_kitchen", area=2000, facts="kitchen_serves=No")
    assert gives(k) == ["B"]
    assert gives(k, room("K2", use="commercial_kitchen", area=600, facts="kitchen_serves=No")) == ["F-1"]
    assert gives(k, room("??")) == "mark"                                    # a room not confirmed could be a kitchen
    k["facts"] = "kitchen_serves=Yes"
    assert gives(k, room("D", use="dining", area=3000, facts="accessory=No")) == ["A-2"]
    assert gives(k) == "serves"


def test_private_garage_limit():
    f = "governing_code=Building Code"
    assert gives(room("G", use="parking", area=1000, facts="parking=Owner or tenants"), facts=f) == ["U"]
    assert gives(room("G", use="parking", area=1000.4, facts="parking=Owner or tenants"), facts=f) == ["S-2"]


def test_a_support_room_takes_the_buildings_one_group_only_when_every_room_is_known():
    hall = room("Hall", use="corridor")
    assert gives(hall, room(use="office")) == ["B"]
    assert gives(hall, room(use="office"), room("Shop", use="retail")) == "serves"
    assert gives(hall, room(use="office"), room("??")) == "serves"
    assert gives(hall) == "serves"


def test_a_mechanical_room_is_the_architects_pick():
    i = one(room("M", use="mechanical"), room(use="office"), facts=NO_HAZARD)
    assert i["suggested"] == ["S-2", "B"] and i["asks"][0]["kind"] == "decide" and i["filter"] == "architect_review"


def approved(use, g, facts=None, **kw):
    return one(room("R", use=use, group=g, facts=facts, **kw))


def test_approval():
    assert approved("office", "B")["filter"] == "pass"
    assert approved("office", "M")["filter"] == "fail"
    assert approved("office", "Z-9")["filter"] == "architect_review"


def test_an_approval_never_passes_what_isnt_known():
    assert approved("storage", "S-2")["filter"] == "needs_input"
    assert one(room("R", use="dwelling_sleeping", group="R-3"), facts="governing_code=Building Code")["filter"] == "needs_input"
    r = room("Office", group="B")                                          # approved, then its use taken back
    assert one(r)["filter"] == "needs_input"
    assert approved("roof_deck", "A-2", "serves=A-2")["filter"] == "architect_review"     # left to a person


def test_an_approval_fails_once_the_model_outgrows_it():
    f = "accessory=Yes; serves=M"
    assert approved("dining", "B", f, area=700)["filter"] == "pass"
    assert approved("dining", "B", f, area=900)["filter"] == "fail"


def test_no_area_is_never_decided_by_area():
    i = one(room("D", use="dining", area=None, state="not_enclosed", facts="accessory=Yes; serves=M", group="B"))
    assert i["filter"] == "needs_input"


def test_every_use_every_group_unanswered_never_passes():
    """With nothing stated, no approval of a use that turns on a fact passes."""
    for u, g in itertools.product(tables.uses().values(), tables.all_groups()):
        i = one(room("R", use=u.id, group=g), facts="governing_code=Building Code")
        if i["filter"] == "pass":
            assert g in i["suggested"], (u.id, g)
            assert not any(k in tables.facts() for row in tables.rows(u) for k in (row.get("when") or {})) or len({tuple(r.get("groups") or [r["group"]]) for r in tables.rows(u)}) == 1, (u.id, g)


def test_compare_with_no_upper_end():
    assert group.compare("<50", 60, None) is False
    assert group.compare("<50", 40, None) is None
    assert group.compare(">=6", 6, None) is True
    assert group.compare(">5", 5, None) is None


def test_same_model_same_answer():
    rd = read(room(use="office"), room("Hall", use="corridor"), room("Dining"))
    assert stage1.check(rd) == stage1.check(rd)


def test_every_item_cites_a_section():
    for i in items(read(*[room(u.label, use=u.id) for u in tables.uses().values()], room("?")), 2):
        assert i["code"]["section"] and i["code"]["quote"]


def test_a_school_is_inferred_from_its_classrooms():
    gym = room("G", use="gym", area=9000, facts="accessory=Yes; spectators=No")
    assert gives(gym, room("C", use="classroom", facts="grades=Through 12th grade")) == ["E"]


def test_the_seats_are_the_least_a_room_with_fixed_seats_holds():
    """1004.6: 40 seats in 5,000 sf: the open floor counts too."""
    r = room("T", use="theater", area=5000, facts="accessory=Yes; serves=B; seats=40")
    assert gives(r) == "stated_load"
    r["facts"] += "; stated_load=45"
    assert gives(r) == ["B"]
    r["facts"] = r["facts"].replace("45", "39")                              # fewer than its seats: not believed
    assert gives(r) == "stated_load"


@pytest.mark.parametrize("home", [room("Bedroom"), room("B", use="dwelling_sleeping", group="R-3"), room("Live/Work Unit", use="live_work"), room("L", use="lodging_room")])
def test_a_building_with_homes_says_its_code_before_anything_else(home):
    """101.2 exception 1: the Residential Code's buildings have no occupancy groups: neither step is for them."""
    office = room("Office", use="office", group="B")
    for said in (None, "Residential Code"):
        got = stage1.check(read(home, office, facts=said and f"governing_code={said}"))
        assert got["code"]["fact"]["value"] == said and not got["view"]["items"] and not got["plan"] and not got["steps"]["1"]["done"] and not got["steps"]["2"]["done"]
    got = stage1.check(read(home, office, facts="governing_code=Building Code"))
    assert got["code"] is None and got["view"]["items"] and [f["value"] for i in got["view"]["items"] for f in i.get("facts", []) if f["key"] == "governing_code"] == (
        ["Building Code"] if home.get("use") else [])                        # and can be changed in a home's own card


def test_under_the_residential_code_every_room_is_under_it():
    """One answer for the building: no room is left to mark, and none passes or has a group."""
    rooms = room("Bedroom"), room("Office", use="office", group="B"), room("??")
    assert stage1.check(read(*rooms))["code"]["rooms"] == []                 # not said yet: of no room
    got = stage1.check(read(*rooms, facts="governing_code=Residential Code"))["code"]["rooms"]
    assert {r["room"] for r in got} == {r["id"] for r in rooms} and all(r["under"] == "Residential Code" for r in got)
    assert not any(k in r for r in got for k in ("filter", "approved", "suggested"))


def test_a_building_with_no_homes_is_never_asked_its_code():
    """Whatever its project says of the Residential Code, an office is the Building Code's."""
    for facts in (None, "governing_code=Residential Code"):
        got = stage1.check(read(room("Office", use="office", group="B"), facts=facts))
        assert got["code"] is None and "governing_code" not in str(got["view"]) and got["steps"]["2"]["done"]


def test_a_name_that_may_be_a_home_or_not_asks_nothing():
    got = stage1.check(read(room("Kitchen / Dining"), room("Bar")))
    assert got["code"] is None and got["view"]["items"]


def test_the_residential_code_for_many_units_says_its_limit():
    for units, told in ((2, False), (40, True)):
        note = stage1.check(read(room("B", use="dwelling_sleeping"), facts=f"governing_code=Residential Code; dwelling_units={units}"))["code"]["note"]
        assert bool(note) is told


def test_a_patients_count_the_code_leaves_open():
    """308.3, 308.3.2: more than five patients, five or fewer who can't leave: neither row's."""
    i = one(room("W", use="medical_care", group="R-3"), facts="patients=3; patients_all=40")
    assert i["filter"] == "architect_review"


def test_large_training_rooms_are_the_architects_pick():
    assert gives(room("T", use="training", area=5000)) == ["B", "A-3"]


def test_live_work_units():
    unit = room("Live/Work Unit", use="live_work", area=900)
    assert one(unit, facts="governing_code=Building Code")["suggested"] == ["R-2"]
    big = room("Live/Work Unit", use="live_work", area=3100)
    assert one(big, facts="governing_code=Building Code")["asks"][0]["kind"] == "decide"


def test_a_served_group_passes_only_once_a_room_has_it():
    """A two-family house model: a stair serving R-3 while the dwelling's group isn't decided, then decided otherwise."""
    stair = room("Stair", use="stair", facts="serves=R-3", group="R-3")
    home = room("Bedroom", use="dwelling_sleeping")
    def stair_is(*rooms, facts=""):
        return next(i for i in stage1.check(read(stair, *rooms, facts=facts))["view"]["items"] if i["id"] == f"group:{stair['id']}")["filter"]
    code = "governing_code=Building Code; stay=Over 30 days; dwelling_units="
    assert stair_is(home, facts="governing_code=Building Code") == "needs_input"                                   # the dwelling isn't decided
    assert stair_is(home, facts=code + "1") == "pass"
    assert stair_is(home, facts=code + "9") == "architect_review"            # R-2: no room is R-3
    assert stair_is(home, room("??"), facts=code + "9") == "needs_input"     # a room not confirmed may yet be
    assert stair_is() == "architect_review"


def test_a_group_already_written_on_the_room_is_never_approved_over_unseen():
    """A mixed-use model: "DELIVERIES (U)" where the code gives B: not one of those a single click approves."""
    for r in (room("DELIVERIES (U)", use="office"), room("Office", use="office", occupancy="u")):
        i = one(r)
        assert i["asks"][0]["kind"] == "decide" and i["asks"][0]["headline"] == "Marked U; §304.1 gives B" and i["filter"] == "architect_review"
    assert one(room("Office (B)", use="office"))["asks"][0]["kind"] == "confirm"
    assert one(room("Office", use="office", occupancy="Business"))["asks"][0]["kind"] == "confirm"
    assert approved("office", "B")["filter"] == "pass"


def test_a_question_of_the_whole_building_is_in_each_room_that_turns_on_it():
    """Not in a card of its own: asked in the storage and the shop, never in the office; one answer is both rooms'."""
    rooms = room("Storage", use="storage"), room("Shop", use="retail"), room("Office", use="office")
    def hazard(facts):
        return {i["use"]: [f["value"] for f in i["facts"] if f["key"] == "hazard_any"] for i in stage1.check(read(*rooms, facts=facts))["view"]["items"] if i.get("use") and "facts" in i}
    assert hazard(None) == {"storage": [None], "retail": [None], "office": []}
    assert hazard("hazard_any=No") == {"storage": ["No"], "retail": ["No"], "office": []}


def test_r3s_name_is_true_of_every_use_the_tables_give_it():
    """310.4 is more than one- and two-unit houses: small care, day care in a home, small lodging houses and hotels,
    congregate living. Its name, shown wherever the group is, claims no count of units."""
    gives_r3 = {t for t, rows in tables._read("decisions")["tables"].items() if any("R-3" in (r.get("groups") or [r.get("group")]) for r in rows)}
    assert gives_r3 > {"dwelling"}
    assert not re.search(r"\b(one|two|units?)\b", tables.group_label("R-3"), re.I)


def test_a_stage_or_platform_takes_its_halls_group_not_always_a1():
    """§410 sets a stage's rules but names no group: a platform in a church or lecture hall is part of that hall's A-3,
    so the architect picks (A-1 or the group it serves), and approving the hall's group never fails."""
    hall = room("Sanctuary", use="worship", area=3000, group="A-3", facts="accessory=No; tenant_load=400")
    platform = room("Platform", use="stage", area=1000, group="A-3", facts="accessory=No; tenant_load=400; serves=A-3")
    i = one(platform, hall, facts="hazard_any=No")
    assert i["filter"] != "fail", i
    assert "A-3" in (i.get("suggested") or []) + (i.get("allowed") or []) or i["filter"] in ("pass", "review"), i
