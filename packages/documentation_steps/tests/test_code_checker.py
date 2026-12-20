"""Found by checking the rules against the code text (2025 BCNYS): each test says the code's rule, and failed when written."""
import pytest
from steps_model import asked, items, one, read, room
from documentation_steps import room_use, stated, tables


def passes(*a, **kw):
    return one(*a, **kw)["filter"] == "pass"


# ---- the groups ------------------------------------------------------------------------------------------------------

def test_small_tenant_spaces_are_not_added_together():
    """303.1.1 "A building or tenant space ... less than 50": two 30-person cafes may be two tenants: ask, don't add."""
    a, b = (room("Cafe", use="dining", area=450, facts="accessory=No", group="A-2") for _ in "ab")
    assert asked(one(a, b)) == "tenant_load" and not passes(a, b)


def test_assembly_said_to_serve_e_is_e():
    """303.1.3: a school's gym building has no classroom in it; the architect says it serves E."""
    gym = room("Gym", use="gym", area=9000, facts="accessory=Yes; serves=E; spectators=No", group="A-3")
    i = one(gym, room(use="office"))
    assert i["filter"] != "pass" and i.get("suggested") == ["E"]


def test_a_restaurants_kitchen_is_not_added_to_the_others():
    """304.1 counts kitchens "not associated with restaurants" only."""
    k = room("K", use="commercial_kitchen", area=500, facts="kitchen_serves=No")
    assert one(k, room("K2", use="commercial_kitchen", area=3000, facts="kitchen_serves=Yes; serves=A-2"))["suggested"] == ["B"]


def test_five_or_fewer_patients_counts_every_patient():
    """308.3.2 is "five or fewer persons receiving medical care", not five who can't leave: a 40-bed hospital isn't R-3."""
    counts_some = "can't leave" in tables.facts()["patients"]["ask"]
    assert not (counts_some and passes(room("Ward", use="medical_care", group="R-3"), facts="patients=3"))


def test_stay_can_differ_between_hotel_rooms_and_apartments():
    """310.2 and 310.3 are by the occupants' stay; 302.1 classes each portion. One building can have both."""
    hotel = room("Guest Room", use="guest_room", facts=None)
    flat = room("Bedroom", use="dwelling_sleeping")
    b = "governing_code=Building Code; dwelling_units=10; guest_rooms=20; guest_stay=30 days or less; stay=Over 30 days"
    assert one(hotel, flat, facts=b).get("suggested") == ["R-1"] and one(flat, hotel, facts=b).get("suggested") == ["R-2"]


@pytest.mark.parametrize("use,group,more", [("bakery", "F-1", ""), ("retail", "M", ""), ("mechanical", "S-2", "serves=B")])
def test_over_the_hazard_limits_every_use_that_can_hold_it_is_asked(use, group, more):
    """307.1 is "a building or structure, or a portion thereof", whatever its use: flour dust, paint, fuel."""
    assert not passes(room("R", use=use, group=group, facts=more), facts="hazard_any=Yes")


# ---- answers that contradict ------------------------------------------------------------------------------------------

def test_a_room_over_the_hazard_limits_is_never_passed_by_the_buildings_no():
    r = room("S", use="storage", facts="hazard=Yes; hazard_kind=Detonation; accessory=No; low_hazard_goods=Yes", group="S-2")
    assert not passes(r, facts="hazard_any=No")


def test_a_fact_marked_twice_with_two_answers_is_no_answer():
    assert stated.read("accessory=Yes; accessory=No", "room") == {}


def test_project_details_and_the_mark_disagreeing_on_units_is_no_answer():
    """310.4: Project details say 40 dwelling units, an older mark says 2."""
    r = room("Bedroom", use="dwelling_sleeping", group="R-3")
    assert not passes(r, facts="governing_code=Building Code; dwelling_units=2; stay=Over 30 days", units=40)


def test_fewer_guest_rooms_than_the_model_has_is_no_answer():
    rooms = [room("Guest Room", use="guest_room", group="R-3") for _ in range(12)]
    assert not passes(*rooms, facts="guest_stay=Over 30 days; guest_rooms=5")


def test_fewer_dwelling_units_than_the_model_has_is_no_answer():
    rooms = [room("Apartment", use="dwelling_unit", group="R-3") for _ in range(12)]
    assert not passes(*rooms, facts="governing_code=Building Code; stay=Over 30 days; dwelling_units=2")


@pytest.mark.parametrize("use,group,facts", [
    ("dwelling_sleeping", "R-3", "governing_code=Building Code; stay=Over 30 days; dwelling_units=0"),
    ("guest_room", "R-3", "guest_stay=Over 30 days; guest_rooms=0"),
    ("dormitory", "R-3", "shared_stay=Over 30 days; occupants=0"),
    ("custodial_care", "R-3", "residents=0")])
def test_none_is_no_answer_where_the_model_has_one(use, group, facts):
    assert not passes(room("R", use=use, group=group), facts=facts)


def test_no_seats_is_no_answer_for_a_room_with_fixed_seats():
    """1004.6: floor with no fixed seats is counted by 1004.5 and added: 10,000 sf is not an occupant load of 0."""
    assert not passes(room("T", use="theater", area=10000, facts="accessory=Yes; serves=M; seats=0", group="B"))


# ---- not measured, not known --------------------------------------------------------------------------------------------

def test_a_tenant_load_is_not_believed_while_the_room_is_not_measured():
    """303.1.1: the room's own load can't be held against the figure."""
    r = room("D", use="dining", area=None, state="not_enclosed", facts="accessory=No; tenant_load=30", group="B")
    assert not passes(r)


def test_a_tenant_load_not_yet_believed_asks_what_the_rooms_own_load_waits_on():
    """303.1.1: asking the tenant load again throws the answer away; the seats, or the walls, would let it be believed."""
    theater = one(room("T", use="theater", facts="accessory=No; tenant_load=30"))
    dining = one(room("D", use="dining", area=None, state="not_enclosed", facts="accessory=No; tenant_load=30"))
    assert asked(theater) == "seats"
    assert [(a["kind"], a["key"]) for a in dining["asks"]] == [("fix_model", f"state:{dining['room']}")]


def test_a_kitchen_not_measured_is_asked_to_be_closed_not_every_use_confirmed():
    """304.1 adds the kitchens of no restaurant: one not measured is a wall to close, every use being confirmed."""
    k1 = room("K1", use="commercial_kitchen", area=500, facts="kitchen_serves=No")
    k2 = room("K2", use="commercial_kitchen", area=None, state="not_enclosed", facts="kitchen_serves=No")
    for i in (one(k1, k2), one(k2, k1)):
        assert [(a["kind"], a["key"], a["elements"]) for a in i["asks"]] == [("fix_model", f"state:{k2['id']}", [k2["id"]])]
        assert "K2" in i["asks"][0]["headline"] and i["code"]["section"] == "304.1"
    assert asked(one(k1, room("K3", use="commercial_kitchen", area=3000))) == "kitchen_serves"


@pytest.mark.parametrize("state", ["not_enclosed", "something new"])
def test_an_area_is_read_only_of_a_placed_room(state):
    assert not passes(room("D", use="dining", area=300, state=state, facts="accessory=Yes; serves=M", group="B"))


def test_a_malformed_not_a_room_mark_is_no_answer():
    space = {"id": "area:L1:1", "level": "L1", "area_sf": 5000.0, "at": [1.0, 2.0]}
    got = items(read(room(use="office"), spaces=[space], not_rooms="Level 1@1,2,inf"), 1)
    assert not any(i["id"] == "spaces:all" for i in got)


# ---- the group a room serves ---------------------------------------------------------------------------------------------

def test_a_public_garage_is_a_second_group():
    """311.3: a hall beside offices and a public garage can serve either: ask."""
    hall = room("Hall", use="corridor", group="B")
    assert asked(one(hall, room(use="office"), room("Garage", use="parking", area=50000, facts="parking=Public"))) == "serves"


def test_a_kitchen_waits_for_every_dining_room_to_be_confirmed():
    k = room("K", use="commercial_kitchen", facts="kitchen_serves=Yes", group="B")
    cafe = room("Cafe", use="dining", area=300, facts="accessory=No; tenant_load=30")
    assert passes(k, cafe) and not passes(k, cafe, room("Main Dining", area=5000))


# ---- names ---------------------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("name,wrong", [
    ("Deck", "pool_deck"), ("Dance Hall", "corridor"), ("Pool Hall", "corridor"), ("Town Hall", "corridor"), ("Study Hall", "corridor"),
    ("Auto Shop", "retail"), ("Security Screening", "theater"), ("Operating Theater", "theater"), ("Animal Holding", "detention"),
    ("Nursing Room", "medical_care"), ("Commercial Laundry", "laundry"), ("Dry Cleaning", "janitor"), ("Water Treatment", "clinic"),
    ("Electrical Distribution", "warehouse"), ("Boiler Plant", "factory"), ("Electrical Closet", "closet"), ("Data Closet", "closet"),
    ("Study Room", "home_office")])
def test_a_name_is_not_proposed_a_use_it_does_not_say(name, wrong):
    assert room_use.propose({"name": name}, homes=False).use != wrong
