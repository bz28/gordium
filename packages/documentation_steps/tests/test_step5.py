"""Step 05, Count occupants: hand-worked rooms, every factor and quote read back from the code's own text, rounding, the
two readings of a gross factor, and random models where nothing missing ever gives a count, and nothing stated a pass."""
import json
import math
import random
import re
from pathlib import Path

import pytest
import yaml
from documentation_steps import actions, occupant_count, stage1, tables
from documentation_steps.finding import ARCHITECT, FAIL, NEEDS, PASS
from steps_model import read, room

REPO = Path(__file__).resolve().parents[3]
NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
T = tables._read("occupants")


def model(*rooms, floor=None, facts=None, schedule=None, floor2=None):
    rd = read(*rooms, facts=facts)
    if floor is not None:
        rd["levels"][0]["floor_sf"] = floor
    if floor2 is not None:
        rd["levels"][1]["floor_sf"] = floor2
    if schedule != "absent":
        rd["occupant_schedule"] = schedule
    return rd


def alone(rd):
    """Step 05's page on its own: these reads don't confirm steps 01 and 02, which it stands on (see the test of the chain)."""
    o = stage1.check(rd)["occupants"]
    return {**o, "done": o["alone"]}


def occ(*rooms, **kw):
    return alone(model(*rooms, **kw))


def row(o, r):
    return next(i for i in o["items"] if i.get("room") == r["id"])


def out(o, r):
    return next(e for e in o["rooms"] if e["room"] == r["id"])


def value(i, label):
    return next((v["value"] for v in i["values"] if v["label"] == label), None)


def said(**facts):
    return "; ".join(f"{k}={v}" for k, v in facts.items())


# ---- hand-worked rooms (the independent answer key's examples, gordium_archive/briefs/steps_03_07/answer_keys/egress.md) --

def test_a_dining_room_of_1200_sf_holds_80():
    """Example 1: 1,200 ÷ 15 net = 80 exactly; nothing is rounded."""
    r = room("Dining", use="dining", area=1200.0)
    o = occ(r)
    assert row(o, r)["people"] == 80 and row(o, r)["filter"] == PASS
    assert value(row(o, r), "Factor") == "15 sf net per person" and value(row(o, r), "Calculation") == "1,200 sf ÷ 15 = 80"
    assert out(o, r) | {"function": 0, "factor": 0} == {"room": r["id"], "level": "L1", "name": row(o, r)["name"], "group": None, "people": 80, "people_low": 80,
                                                        "people_high": 80, "basis": "table", "review": False, "scheduled": None, "scheduled_over": False, "function": 0, "factor": 0}


def test_net_takes_the_toilets_out():
    """Example 1's trap: 1,100 sf of dining beside 100 sf of toilets and closets is 1,100 ÷ 15 = 73.33, so 74; the toilet holds none."""
    d, t = room("Dining", use="dining", area=1100.0), room("Toilet", use="toilet", area=100.0)
    o = occ(d, t, floor=1250.0)
    assert (row(o, d)["people"], row(o, t)["people"]) == (74, 0)
    assert o["floors"][0]["people"] == 74


def test_a_shop_of_530_sf_holds_9_and_its_stock_room_is_its_own_function():
    """Example 2: 530 ÷ 60 gross = 8.83, so 9. With 430 sf of sales and 100 sf of stock, each room is rounded up and
    then added (the design's reading, said on the page): 8 + 1 = 9."""
    r = room("Shop", use="retail", area=530.0)
    o = occ(r, floor=530.0)
    assert row(o, r)["people"] == 9 and value(row(o, r), "Calculation") == "530 sf ÷ 60 = 8.83 → 9"
    sales, stock = room("Sales", use="retail", area=430.0), room("Stock", use="storage", area=100.0)
    o = occ(sales, stock, floor=530.0)
    assert (row(o, sales)["people"], row(o, stock)["people"], o["floors"][0]["people"]) == (8, 1, 9)
    assert "rounded up, then the rooms are added" in o["reading"] and "reading" in o["reading"].lower()


def test_a_160_sf_apartment_holds_1_never_0():
    """Example 3: 160 ÷ 200 gross = 0.8, so 1."""
    r = room("Apartment", use="dwelling_unit", area=160.0)
    assert row(occ(r, floor=160.0, facts="governing_code=Building Code"), r)["people"] == 1


def test_35_point_3_is_36():
    """Example 5, and the design's own room: 530 sf ÷ 15 = 35.33, so 36."""
    r = room("Dining", use="dining", area=530.0)
    i = row(occ(r), r)
    assert i["people"] == 36 and i["says"] == "36" and value(i, "Calculation") == "530 sf ÷ 15 = 35.33 → 36"
    assert any("Gordium's reading" in n and "not less than" in n for n in i["notes"])          # never said as the code's own words


def test_fixed_seats_are_counted_not_the_area():
    """Example 4: the seats as stated; floor without seats is added by a person (174 with the standing area)."""
    r = room("Hall", use="theater", area=5000.0, facts=said(seats=114, no_seat_floor="No"))
    i = row(occ(r), r)
    assert (i["people"], i["filter"], i["code"]["section"]) == (114, PASS, "1004.6")
    assert any("18 inches" in n and "24 inches" in n and "wheelchair" in n.lower() for n in i["notes"])
    r = room("Hall", use="theater", area=5000.0, facts=said(seats=114, no_seat_floor="Yes", stated_load=174))
    i = row(occ(r), r)
    assert (i["people"], i["filter"]) == (174, ARCHITECT)                    # stated: a person's check, never a pass


@pytest.mark.parametrize("facts,asks", [("", "seats"), (said(seats=100), "no_seat_floor"), (said(seats=100, no_seat_floor="Yes"), "stated_load"),
                                         (said(seats=100, no_seat_floor="Yes", stated_load=99), "stated_load")])
def test_fixed_seats_wait_on_every_answer(facts, asks):
    r = room("Hall", use="lecture_hall", area=900.0, facts=facts)
    i = row(occ(r), r)
    assert (i["people"], i["filter"], i["asks"][0]["field"]) == (None, NEEDS, asks)


# ---- rounding ---------------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("area,people", [(15.0, 1), (15.01, 2), (0.5, 1), (149.999, 10), (150.0, 10), (150.0000000001, 10), (150.001, 11), (0.3 * 50, 1)])
def test_a_part_of_a_person_is_a_person(area, people):
    r = room("Dining", use="dining", area=area)
    assert row(occ(r), r)["people"] == people


def test_what_is_shown_works_out_to_the_count_shown():
    """The area and the quotient on the page always lead to the count beside them: never "540 sf ÷ 15 = 36 → 37"."""
    rnd = random.Random(5)
    for _ in range(400):
        area = rnd.choice([rnd.uniform(1, 3000), rnd.randint(1, 200) * 15 + rnd.choice([0.004, 0.04, 0.4, -0.004, 0.0004, 1e-7])])
        r = room("Dining", use="dining", area=area)
        i = row(occ(r), r)
        m = re.fullmatch(r"([\d,.]+) sf ÷ 15 = ([\d,.]+)(?: → ([\d,]+))?", value(i, "Calculation"))
        assert m, value(i, "Calculation")
        shown_area, quotient, to = float(m[1].replace(",", "")), float(m[2].replace(",", "")), m[3]
        assert math.ceil(round(shown_area / 15, 6)) == i["people"], (area, value(i, "Calculation"))
        assert int(to.replace(",", "")) == i["people"] and math.ceil(quotient) == i["people"] and quotient != i["people"] if to else quotient == i["people"], (area, value(i, "Calculation"))
        places = len(m[2].partition(".")[2])
        assert abs(shown_area / 15 - quotient) <= 0.5 * 10 ** -places + 1e-9, (area, value(i, "Calculation"))      # the division shown is true of the area shown


@pytest.mark.parametrize("area,shown", [(539.6, "540 sf ÷ 15 = 36"), (1199.7, "1,200 sf ÷ 15 = 80"), (540.3, "540.3 sf ÷ 15 = 36.02 → 37"), (530.0, "530 sf ÷ 15 = 35.33 → 36")])
def test_the_division_shown_is_of_the_area_shown(area, shown):
    """Review round 1: 539.6 sf was shown as "540 sf ÷ 15 = 35.97 → 36", a sum that doesn't work out."""
    r = room("Dining", use="dining", area=area)
    assert value(row(occ(r), r), "Calculation") == shown


def test_any_floor_at_all_holds_one_person():
    """Review round 1: a sliver of floor is never 0 people (the answer key's example 3: "never 0")."""
    r = room("Dining", use="dining", area=0.000005)
    assert row(occ(r), r)["people"] == 1 and occupant_count.up(4e-7) == 1 and occupant_count.up(0) == 0


# ---- a gross factor: two readings ---------------------------------------------------------------------------------------

def test_a_gross_room_takes_its_share_of_the_corridors_and_walls():
    """Offices of 600 and 400 sf, a 200 sf corridor, a 1,500 sf floor: alone 600 ÷ 150 = 4 and 400 ÷ 150 = 2.67 → 3; with
    their share, 1,500 ÷ 1,000 = 1.5 of each: 900 ÷ 150 = 6 and 600 ÷ 150 = 4. The count is the higher."""
    a, b, c = room("Office", use="office", area=600.0), room("Office", use="office", area=400.0), room("Corridor", use="corridor", area=200.0)
    o = occ(a, b, c, floor=1500.0)
    assert (out(o, a)["people_low"], out(o, a)["people_high"], out(o, a)["people"]) == (4, 6, 6)
    assert (out(o, b)["people_low"], out(o, b)["people_high"], out(o, b)["people"]) == (3, 4, 4)
    assert value(row(o, a), "With its share of the floor") == "900 sf ÷ 150 = 6"
    assert o["floors"][0]["people"] == 10 and o["floors"][0]["people_low"] == 7
    assert row(o, a)["filter"] == PASS and row(o, c)["people"] == 0


def test_rooms_of_different_gross_factors_are_a_persons_check():
    """How a floor's corridors and walls fall to its gross rooms is Gordium's reading (in proportion to their areas), and
    202 doesn't say. A shop of 500 sf (60 gross), a stock room of 3,000 sf (300 gross) and a 1,500 sf corridor on 5,000 sf:
    in proportion 12 + 15 = 27, but with the corridor all the shop's it is 34 + 10. Never a pass (review round 1)."""
    shop, stock, hall = room("Shop", use="retail", area=500.0), room("Stock", use="storage", area=3000.0), room("Corridor", use="corridor", area=1500.0)
    o = occ(shop, stock, hall, floor=5000.0, facts="outdoor_areas=No")
    assert (row(o, shop)["people"], row(o, shop)["filter"], row(o, stock)["people"], row(o, stock)["filter"]) == (12, ARCHITECT, 15, ARCHITECT)
    assert T["readings"]["share"] in row(o, shop)["notes"] and "Gordium's reading" in T["readings"]["share"] and not o["done"]
    assert out(o, shop)["review"] and "202" == row(o, shop)["code"]["section"]
    # no corridor or wall left over (the floor is the rooms): nothing is split, so nothing is a reading
    o = occ(shop2 := room("Shop", use="retail", area=500.0), room("Stock", use="storage", area=3000.0), floor=3500.0, facts="outdoor_areas=No")
    assert row(o, shop2)["filter"] == PASS and o["done"]


def test_rooms_of_one_gross_factor_say_the_share_is_a_reading():
    a, b = room("Office", use="office", area=600.0), room("Office", use="office", area=400.0)
    o = occ(a, b, floor=1500.0)
    assert row(o, a)["filter"] == PASS and T["readings"]["share"] in row(o, a)["notes"]


def test_a_space_with_no_room_leaves_its_floor_uncounted():
    """Review round 1: 800 sf of enclosed floor with no room is in nobody's count (a net factor never reaches it), so
    the floor's total is "so far" and the step isn't done, until the space has a room or is said to be none."""
    d = room("Dining", use="dining", area=1200.0)
    rd = model(d, facts="outdoor_areas=No")
    assert alone(rd)["done"]
    rd["empty_areas"] = [{"id": "s1", "level": "L1", "area_sf": 800.0, "at": [5, 5]}]
    o = alone(rd)
    assert (o["done"], o["floors"][0]["complete"], o["floors"][0]["people"]) == (False, False, 80) and "step 01" in o["floors"][0]["gap"]
    rd["building"]["not_rooms"] = "Level 1@5,5,800"
    o = alone(rd)
    assert (o["done"], o["floors"][0]["complete"], o["floors"][0]["gap"]) == (True, True, None)
    rd["empty_areas"] = None                    # the spaces couldn't be read
    o = alone(rd)
    assert (o["done"], o["floors"][0]["complete"]) == (False, False) and "couldn't read" in o["floors"][0]["gap"]
    rd["empty_areas"] = [{"id": "s2", "level": "L2", "area_sf": 800.0, "at": [5, 5]}]       # another floor's space is that floor's
    assert alone(rd)["floors"][0]["gap"] is None


@pytest.mark.parametrize("level", ["LX", None])
def test_a_room_on_no_floor_that_was_read_has_no_count(level):
    """Self-review: it had a count and a pass, in no floor's total, and the step was done with no floor shown."""
    r = room("Dining", use="dining", area=300.0, level=level)
    o = occ(r, facts="outdoor_areas=No", schedule=None)
    assert (row(o, r)["people"], row(o, r)["filter"], out(o, r)["people"], o["done"]) == (None, NEEDS, None, False)
    rd = model(r2 := room("Dining", use="dining", area=300.0), facts="outdoor_areas=No", schedule=None)
    rd["levels"] = None                         # the list of floors missing from the read: nothing is counted
    o = alone(rd)
    assert (row(o, r2)["people"], o["done"], o["floors"]) == (None, False, [])


def test_a_schedule_that_wasnt_read_leaves_the_step_open():
    """Self-review: an add-in that sends no schedule hasn't shown there is none to compare."""
    r = room("Dining", use="dining", area=300.0)
    assert not occ(r, facts="outdoor_areas=No", schedule="absent")["done"] and occ(r, facts="outdoor_areas=No", schedule=None)["done"]


def test_net_rooms_come_out_of_the_share():
    """A 300 sf dining room (net) beside a 1,000 sf office on a 1,500 sf floor: the office takes (1,500 − 300) ÷ 1,000 = 1.2:
    1,200 ÷ 150 = 8. The dining room is its own area alone: 20."""
    d, f = room("Dining", use="dining", area=300.0), room("Office", use="office", area=1000.0)
    o = occ(d, f, floor=1500.0)
    assert (row(o, d)["people"], out(o, f)["people_low"], out(o, f)["people_high"]) == (20, 7, 8)


@pytest.mark.parametrize("floor", [None, 0, -5, float("nan"), "big", True, 900.0])
def test_a_gross_room_has_no_count_without_the_floors_area(floor):
    """Both readings or none: with no floor area (or one smaller than the rooms) a gross room needs input; a net room doesn't."""
    f, d = room("Office", use="office", area=1000.0), room("Dining", use="dining", area=300.0)
    rd = model(f, d)
    rd["levels"][0]["floor_sf"] = floor
    o = alone(rd)
    assert (row(o, f)["people"], row(o, f)["filter"], out(o, f)["people"]) == (None, NEEDS, None)
    assert row(o, f)["asks"][0]["goto"] == 3 and row(o, d)["people"] == 20
    assert not o["done"] and not o["floors"][0]["complete"]


def test_a_room_with_no_count_yet_stays_in_the_share():
    """An unconfirmed room's area isn't taken out: the gross rooms' second reading is never too small."""
    f, x = room("Office", use="office", area=1000.0), room("Hall of mirrors", area=400.0)
    low = out(occ(f, x, floor=1500.0), f)
    x2 = room("Dining", use="dining", area=400.0)
    settled = out(occ(f2 := room("Office", use="office", area=1000.0), x2, floor=1500.0), f2)
    assert low["people_high"] == 10 and settled["people_high"] == 8 and low["people_high"] >= settled["people_high"]


def test_floors_are_never_added_together():
    a, b = room("Dining", use="dining", area=300.0), room("Dining", use="dining", area=450.0, level="L2")
    o = occ(a, b)
    assert [(f["name"], f["people"]) for f in o["floors"]] == [("Level 1", 20), ("Level 2", 30)]
    assert set(o) - {"stands_on"} == {"items", "floors", "schedule", "rooms", "reading", "done", "alone", "not_counted"}           # no figure anywhere for the building


def test_levels_of_one_story_are_a_persons_check():
    """A mezzanine's people who leave through the floor below are added there (1004.2.2): said, and the step isn't done."""
    a, b = room("Dining", use="dining", area=300.0, group="A-2"), room("Dining", use="dining", area=450.0, level="L2", group="A-2")
    rd = model(a, b, facts="outdoor_areas=No")
    rd["building"]["mixed_use"] = "Level 1: story=1; Level 2: story=1"
    o = alone(rd)
    assert all("1004.2.2" in f["note"] for f in o["floors"]) and not o["done"]
    rd["building"]["mixed_use"] = "Level 1: story=1; Level 2: story=2"
    o = alone(rd)
    assert all(f["note"] is None for f in o["floors"]) and o["done"]


# ---- stated, never a pass -------------------------------------------------------------------------------------------------

def test_an_outdoor_area_is_the_officials_to_assign():
    r = room("Roof terrace", use="roof_deck", area=600.0)
    i = row(occ(r), r)
    assert (i["people"], i["filter"], i["asks"][0]["field"], i["code"]["section"]) == (None, NEEDS, "stated_load", "1004.7")
    r = room("Roof terrace", use="roof_deck", area=600.0, facts="stated_load=40")
    o = occ(r)
    assert (row(o, r)["people"], row(o, r)["filter"], out(o, r)["review"], out(o, r)["basis"]) == (40, ARCHITECT, True, "outdoor")
    assert not o["done"]


@pytest.mark.parametrize("facts,filter_", [(None, NEEDS), ("outdoor_areas=Yes", ARCHITECT), ("outdoor_areas=No", PASS)])
def test_outdoor_areas_not_drawn_are_asked_of_the_building(facts, filter_):
    r = room("Dining", use="dining", area=300.0)
    o = occ(r, facts=facts)
    assert o["items"][0]["id"] == "occ:outdoor" and o["items"][0]["filter"] == filter_ and o["done"] == (filter_ == PASS)


def test_the_officials_number_is_used_and_is_a_persons_check():
    """1004.5, exception: the approved number, although less than the calculation, as stated; never a pass on its own."""
    r = room("Dining", use="dining", area=1200.0, facts="official_load=60")
    o = occ(r, facts="outdoor_areas=No")
    assert (row(o, r)["people"], row(o, r)["filter"], out(o, r)["basis"], out(o, r)["review"]) == (60, ARCHITECT, "official", True)
    assert "80" in row(o, r)["reason"] and row(o, r)["code"]["section"] == "1004.5" and not o["done"]


def test_more_than_one_for_each_7_sf_fails():
    """1004.5.1: an increase past Table 1004.5's number never goes over one occupant for each 7 sq ft."""
    ok = room("Dining", use="dining", area=1200.0, facts="official_load=171")           # 1,200 ÷ 7 = 171.4
    over = room("Dining", use="dining", area=1200.0, facts="official_load=172")
    o = occ(ok, over)
    assert (row(o, ok)["people"], row(o, ok)["filter"]) == (171, ARCHITECT)
    assert (row(o, over)["people"], row(o, over)["filter"], out(o, over)["people"]) == (None, FAIL, None)
    assert yaml.safe_load(tables.LOAD_FACTORS.read_text(encoding="utf-8"))["increase_cap"]["sq_ft_per_occupant"] == 7 == occupant_count._cap()


def test_a_bowling_alley_is_the_architects_own_figure():
    r = room("Bowling", use="bowling", area=4000.0)
    assert row(occ(r), r)["filter"] == NEEDS and row(occ(r), r)["people"] is None
    r = room("Bowling", use="bowling", area=4000.0, facts="stated_load=85")
    i = row(occ(r), r)
    assert (i["people"], i["filter"]) == (85, ARCHITECT) and "5 persons for each lane" in i["code"]["quote"]


def test_a_lobby_is_asked_its_function():
    r = room("Lobby", use="lobby", area=300.0)
    i = row(occ(r), r)
    assert (i["people"], i["filter"], i["asks"][0]["field"]) == (None, NEEDS, "load_function")
    r = room("Lobby", use="lobby", area=300.0, facts="load_function=No occupants of its own")
    f = room("Office", use="office", area=1000.0)
    assert row(occ(r, f, floor=1400.0), r)["people"] == 0 and row(occ(r, f, floor=1400.0), r)["filter"] == PASS


def test_a_lobby_with_no_occupants_needs_a_room_that_takes_its_floor_in():
    """Review round 2: alone on its floor, or beside net rooms only (or a gross room with no count yet), its floor is
    in nobody's count, so the answer isn't taken: it needs its function. A corridor there is left out by 202's words."""
    for beside in ([], [room("Dining", use="dining", area=300.0)], [room("Office", use="office", area=1000.0)]):       # the office: no floor area, no count
        r = room("Lobby", use="lobby", area=600.0, facts="load_function=No occupants of its own")
        o = occ(r, *beside, facts="outdoor_areas=No")
        assert (row(o, r)["people"], row(o, r)["filter"], row(o, r)["asks"][0]["field"], o["done"]) == (None, NEEDS, "load_function", False)
    c, d = room("Corridor", use="corridor", area=200.0), room("Dining", use="dining", area=300.0)
    o = occ(c, d, facts="outdoor_areas=No")
    assert (row(o, c)["people"], row(o, c)["filter"]) == (0, PASS) and "left out of the net floor area" in row(o, c)["reason"]
    r = room("Lobby", use="lobby", area=300.0, facts="load_function=Airport terminal: Waiting areas")
    i = row(occ(r, floor=300.0), r)
    assert (i["people"], i["filter"], value(i, "Factor")) == (20, PASS, "15 sf gross per person")


def test_a_live_work_unit_is_a_persons_check():
    r = room("Live work", use="live_work", area=900.0, facts="load_function=Business areas")
    i = row(occ(r, floor=900.0, facts="governing_code=Building Code"), r)
    assert (i["people"], i["filter"]) == (6, ARCHITECT) and "1004.3" in i["reason"]


def test_a_live_work_unit_counted_by_its_seats_is_a_persons_check_too():
    """Review round 1: one row for a unit of two functions is never a pass, whichever way the row is counted."""
    r = room("Live work", use="live_work", area=800.0, facts=said(load_function="Assembly with fixed seats", seats=3, no_seat_floor="No"))
    o = occ(r, floor=800.0, facts="governing_code=Building Code; outdoor_areas=No")
    assert (row(o, r)["people"], row(o, r)["filter"], out(o, r)["review"], o["done"]) == (3, ARCHITECT, True, False) and "1004.3" in row(o, r)["reason"]


def test_concentrated_business_is_never_less_than_one_for_each_50_sf():
    r = room("Lobby", use="lobby", area=1000.0, facts="load_function=Business areas: Concentrated business use areas")
    assert row(occ(r, floor=1000.0), r)["filter"] == NEEDS
    for stated_, people in ((10, 20), (35, 35)):
        r = room("Lobby", use="lobby", area=1000.0, facts=f"load_function=Business areas: Concentrated business use areas; stated_load={stated_}")
        i = row(occ(r, floor=1000.0), r)
        assert (i["people"], i["filter"], i["code"]["section"]) == (people, ARCHITECT, "1004.8")
    assert T["concentrated_business"] == {"sq_ft_per_occupant": 50, "area": "gross"}


def test_a_rink_has_a_deck_too():
    """Review round 2: Table 1004.5, "Rink and pool 50 gross" and "Decks 15 gross": 17,000 sf of ice and 3,000 of deck
    is 340 + 200 = 540, not 20,000 ÷ 50 = 400; and with the ice not stated there is no count."""
    r = room("Rink", use="rink", area=20000.0, facts=said(spectators="No"))
    i = row(occ(r, floor=20000.0), r)
    assert (i["people"], i["filter"], i["asks"][0]["field"]) == (None, NEEDS, "water_sf") and "ice" in i["asks"][0]["headline"]
    r = room("Rink", use="rink", area=20000.0, facts=said(spectators="No", water_sf=17000))
    assert row(occ(r, floor=20000.0), r)["people"] == 540


def test_a_pool_not_yet_answered_still_makes_its_floor_a_reading():
    """Review round 2: the office passed while the pool waited on its water surface, then became a person's check."""
    for facts in (said(spectators="No"), said(spectators="No", water_sf=1500)):
        p, f = room("Pool", use="pool", area=2000.0, facts=facts), room("Office", use="office", area=1000.0)
        o = occ(p, f, floor=4000.0)
        assert (row(o, f)["filter"], out(o, f)["review"]) == (ARCHITECT, True), facts


def test_a_ticked_floor_with_a_space_and_no_room_is_shown_and_holds_the_step_open():
    """Review round 2: Level 2's 800 sf with no room at all had no floor row, and the step was done."""
    d = room("Dining", use="dining", area=1200.0)
    rd = model(d, facts="outdoor_areas=No")
    rd["empty_areas"] = [{"id": "s2", "level": "L2", "area_sf": 800.0, "at": [5, 5]}]
    o = alone(rd)
    assert not o["done"] and [(f["name"], f["people"], f["complete"], bool(f["gap"])) for f in o["floors"]] == [("Level 1", 80, True, False), ("Level 2", 0, False, True)]
    rd["empty_areas"] = None
    o = alone(rd)
    assert not o["done"] and [f["name"] for f in o["floors"] if "couldn't read" in f["gap"]] == ["Level 1", "Level 2"]


def test_the_page_names_the_floors_that_werent_counted():
    """Only the floors ticked are counted (Luke, 2026-12-21): done is about those, and the page says which weren't."""
    rd = model(room("Dining", use="dining", area=1200.0), facts="outdoor_areas=No")
    assert alone(rd)["not_counted"] is None
    rd["unread_levels"] = ["Level 3"]
    rd["groups_elsewhere"] = [{"level": "Level 3", "elevation_ft": 20, "group": "A-2", "area_sf": 5000}, {"level": "Roof", "elevation_ft": 30, "group": "A-3", "area_sf": None}]
    o = alone(rd)
    assert "Level 3, Roof" in o["not_counted"] and o["not_counted"].count("Level 3") == 1
    del rd["unread_levels"], rd["groups_elsewhere"]
    assert "couldn't tell" in alone(rd)["not_counted"]


def test_the_page_names_the_rooms_of_other_phases_that_werent_counted():
    """422 Auburn: ten second-floor rooms in phase Existing were mentioned nowhere."""
    rd = {**model(room("Dining", use="dining", area=1200.0), facts="outdoor_areas=No"), "phase": "New Construction"}
    rd["elsewhere"] = [{"phase": "Existing", "rooms": 15, "levels": [{"level": "First Floor", "rooms": 5}, {"level": "Second Floor", "rooms": 10}]}]
    only = "Not counted, only rooms in phase New Construction are: "
    assert alone(rd)["not_counted"] == only + "15 rooms in phase Existing (First Floor: 5, Second Floor: 10)"
    rd["elsewhere"][0]["rooms"] = 5                                         # a count of the ticked floors only never hides the rest
    assert "15 rooms in phase Existing" in alone(rd)["not_counted"]
    rd["elsewhere"] = [{"phase": "Existing", "rooms": 5}, {"phase": None, "rooms": 1}]          # a read that names no levels
    assert alone(rd)["not_counted"] == only + "5 rooms in phase Existing; 1 room in another phase"
    rd["unread_levels"] = ["Roof"]                                          # both are said
    assert alone(rd)["not_counted"].startswith("Not counted, their plans aren't ticked: Roof. ") and only in alone(rd)["not_counted"]
    rd["unread_levels"], rd["elsewhere"] = [], []
    assert alone(rd)["not_counted"] is None


def test_rooms_in_copies_of_a_group_with_different_counts_are_never_written():
    """Review round 2: Revit may keep one value in every copy of a group. Where the copies' counts differ nothing is
    written to them, and the card is a person's check (to try live in Revit: a whole-number parameter in group copies)."""
    for schedule in (None, {"name": "Occupant Load", "ours": True, "count": "parameter", "field": "Gordium: Occupant load"}, FIRM):
        a, b = room("Unit", use="dining", area=300.0), room("Unit", use="dining", area=450.0, level="L2")
        c = room("Cafe", use="dining", area=150.0)
        a["occupants"], b["occupants"] = {"copies": "77:Unit"}, {"copies": "77:Unit"}
        rd = model(a, b, c, schedule=schedule, facts="outdoor_areas=No")
        got = actions.writes(rd, {"do": "occupants"})["writes"]
        assert {w["element"] for w in got} <= {"project", c["id"]} and any(w["element"] == c["id"] for w in got), schedule
        if schedule:
            c["occupants"] = ({"function": "Assembly without fixed seats: Unconcentrated (tables and chairs)", "factor": "15 sf net per person", "load": "10"}
                              if schedule["ours"] else {"schedule": "10"})
            o = alone(rd)
            assert (o["schedule"]["filter"], o["schedule"]["button"], o["done"]) == (ARCHITECT, None, False) and "copies of a group" in o["schedule"]["says"]
            assert "copy of a group" in row(o, a)["notes"][-1]
            b["area_sf"] = 300.0                # the copies agree: written like any room
            assert {w["element"] for w in actions.writes(rd, {"do": "occupants"})["writes"]} == {a["id"], b["id"]}


def test_gordiums_schedule_isnt_a_pass_while_a_room_has_no_count():
    """Review round 2: the schedule's floor total is too low while a room on the floor has no count."""
    d, x = room("Dining", use="dining", area=530.0), room("Hall of mirrors", area=100.0)
    d["occupants"] = {"function": "Assembly without fixed seats: Unconcentrated (tables and chairs)", "factor": "15 sf net per person", "load": "36"}
    o = occ(d, x, schedule={"name": "Occupant Load", "ours": True, "count": "parameter"})
    assert (o["schedule"]["filter"], o["schedule"]["button"]) == (NEEDS, None) and "1 room has no count yet" in o["schedule"]["says"]


def test_a_schedule_isnt_a_pass_when_nothing_was_compared():
    x = room("Hall of mirrors", area=100.0)
    x["occupants"] = {"schedule": "3"}
    for kind in ("parameter", "formula"):
        card = occ(x, schedule={**FIRM, "count": kind})["schedule"]
        assert (card["filter"], card["says"], card["button"]) == (None, "No room has a count to compare yet", None)


@pytest.mark.parametrize("text", ["1.000", "1,200", "35.0", "035 "])
def test_only_a_number_written_as_gordium_writes_it_is_written_over(text):
    """Review round 2: "1.000" (a thousand, with a dot) read as 1 and was replaced. A lower number that isn't plain digits
    is left for a person; plain digits and a blank are written."""
    d = room("Dining", use="dining", area=30000.0)          # 2,000 counted
    d["occupants"] = {"schedule": text}
    rd = model(d, schedule=FIRM, facts="outdoor_areas=No")
    o = alone(rd)
    if text == "035 ":
        assert actions.writes(rd, {"do": "occupants"})["writes"] == [{"element": d["id"], "mark": "schedule_count", "text": "2000"}]
        return
    assert (o["schedule"]["filter"], o["schedule"]["button"], o["done"]) == (NEEDS, None, False)
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "occupants"})


def test_no_room_schedule_is_what_the_card_says():
    assert occ(room("Dining", use="dining", area=300.0))["schedule"]["title"] == "No room schedule of occupant loads found"


def test_a_pool_is_water_and_deck():
    """1004.3: 3,000 sf of water at 50 and 1,500 sf of deck at 15: 60 + 100 = 160."""
    r = room("Pool", use="pool", area=4500.0, facts=said(water_sf=3000, spectators="No"))
    assert row(occ(r, floor=4500.0), r)["people"] == 160
    for facts in ("", said(water_sf=3000), said(water_sf=5000, spectators="No"), said(water_sf=3000, spectators="Yes")):
        r = room("Pool", use="pool", area=4500.0, facts=facts)
        assert row(occ(r, floor=4500.0), r)["people"] is None, facts
    r = room("Pool", use="pool", area=4500.0, facts=said(water_sf=3000, spectators="Yes", stated_load=400))
    assert (row(occ(r, floor=4500.0), r)["people"], row(occ(r, floor=4500.0), r)["filter"]) == (400, ARCHITECT)


def test_an_assembly_room_is_told_to_post_its_load():
    r = room("Dining", use="dining", area=1200.0, group="A-2")
    assert any("1004.9" in n for n in row(occ(r), r)["notes"])
    r = room("Office", use="office", area=1200.0, group="B")
    assert not any("1004.9" in n for n in row(occ(r, floor=1200.0), r)["notes"])


# ---- never a false pass: random models -----------------------------------------------------------------------------------

USES = list(tables.uses())
FUNCTIONS = tables.facts()["load_function"]["answers"]
NO_ROW = set(T["no_occupants"]) | set(T["ask_function"]) | set(T["outdoor"])


def a_model(rnd):
    say = lambda p, *a: rnd.choice(a) if rnd.random() < p else None
    rooms = []
    for _ in range(rnd.randint(1, 7)):
        f = {"seats": say(.6, 10, 120), "no_seat_floor": say(.6, "No", "Yes"), "stated_load": say(.4, 5, 60, 500), "official_load": say(.15, 3, 50, 4000),
             "spectators": say(.6, "No", "Yes"), "water_sf": say(.6, 0, 400, 99999), "load_function": say(.7, *FUNCTIONS)}
        rooms.append(room("X", use=say(.9, *USES), area=say(.9, 0.2, 90.0, 400.5, 2999.99), level=rnd.choice(["L1", "L1", "L2"]),
                          state=rnd.choice(["placed"] * 8 + ["not_enclosed"]), group=say(.5, "A-2", "B", "none"),
                          facts="; ".join(f"{k}={v}" for k, v in f.items() if v is not None)))
    return model(*rooms, floor=say(.7, 500.0, 4000.0, 9000.0), floor2=say(.7, 500.0, 4000.0), facts="governing_code=Building Code" + (say(.7, "; outdoor_areas=No", "; outdoor_areas=Yes") or ""))


def facts_of(r):
    return dict(p.split("=") for p in (r["facts"] or "").split("; ") if p)


def may_count(r, floor_known):
    """Written again here, on its own: what a room must have before it can have any count."""
    use = r["use"] and next(u for u in tables.uses().values() if u.label == r["use"])
    f = facts_of(r)
    area = r["area_sf"] if r["state"] == "placed" else None
    if not use:
        return False
    if use.id in T["outdoor"]:
        return "stated_load" in f
    if use.id in T["no_occupants"]:
        return True
    fid = use.load
    if use.id in T["ask_function"]:
        if "load_function" not in f or f["load_function"] == T["none"] and use.id in T["two_functions"]:
            return False
        if f["load_function"] == T["none"]:
            return True
        fid = next(k for k, v in T["functions"].items() if v == f["load_function"])
    if fid in ("seats", "assembly_fixed_seats"):
        return "seats" in f and (f.get("no_seat_floor") == "No" or f.get("no_seat_floor") == "Yes" and "stated_load" in f)
    if fid in ("bowling_center", "mall"):
        return "stated_load" in f
    if area is None:
        return False
    if "official_load" in f and not (use.table == "sport" and "spectators" not in f) and not (use.load == "pool" and "water_sf" not in f) and fid != "concentrated_business":
        return True
    if fid == "concentrated_business" and "stated_load" not in f:
        return False
    gross = fid == "concentrated_business" or use.load == "pool" or tables.load_factors()[fid]["area"] == "gross"
    return floor_known or not gross


def may_pass(r):
    """A pass stands on nothing stated in place of the table: no outdoor area, no official's number, no stated load."""
    use = next(u for u in tables.uses().values() if u.label == r["use"])
    f = facts_of(r)
    if use.id in T["outdoor"] or use.id in T["two_functions"]:
        return False
    if use.id in T["no_occupants"] or f.get("load_function") == T["none"] and use.id in T["ask_function"]:
        return True
    fid = use.load if use.id not in T["ask_function"] else next(k for k, v in T["functions"].items() if v == f["load_function"])
    if fid in ("seats", "assembly_fixed_seats"):
        return f.get("no_seat_floor") == "No"
    if fid in ("bowling_center", "mall", "concentrated_business") or "official_load" in f:
        return False
    return use.table != "sport" or f.get("spectators") == "No"


def test_random_models_nothing_missing_ever_counts_and_nothing_stated_ever_passes():
    rnd = random.Random(1004)
    counted = passed = blank = 0
    for _ in range(1500):
        rd = a_model(rnd)
        answer = stage1.check(rd)
        o = answer["occupants"]
        cards = {c["id"]: c for c in answer["mixed"]["levels"]}
        raw = {r["id"]: r for r in rd["rooms"]}
        assert {e["room"] for e in o["rooms"]} == set(raw) == {i["room"] for i in o["items"] if i.get("room")}
        for e in o["rooms"]:
            r, i = raw[e["room"]], row(o, raw[e["room"]])
            floor_known = (cards.get(r["level"], {}).get("area") or {}).get("sf") is not None
            assert (e["people"] is None) == (i["people"] is None) and e["people"] == i["people"]
            if not may_count(r, floor_known):
                blank += 1
                assert e["people"] is None and e["people_low"] is None and e["people_high"] is None and i["filter"] in (NEEDS, FAIL), (r, i)
            if e["people"] is None:
                assert i["filter"] != PASS and e["basis"] is None and not e["review"], (r, i)
                continue
            counted += 1
            assert isinstance(e["people"], int) and e["people"] == e["people_high"] >= e["people_low"] >= 0
            assert i["filter"] in (PASS, ARCHITECT) and e["review"] == (i["filter"] == ARCHITECT)
            if i["filter"] == PASS:
                passed += 1
                assert may_pass(r), (r, i)
                if e["basis"] == "table":           # never fewer than the room's own area over its factor
                    use = next(u for u in tables.uses().values() if u.label == r["use"])
                    f = facts_of(r)
                    if use.load != "pool":
                        fid = use.load if use.id not in T["ask_function"] else next(k for k, v in T["functions"].items() if v == f["load_function"])
                        assert e["people_low"] == math.ceil(round(r["area_sf"] / tables.load_factors()[fid]["factor"], 6)) >= 1
        for f in o["floors"]:
            mine = [e for e in o["rooms"] if e["level"] == f["level"]]
            assert f["people"] == sum(e["people"] or 0 for e in mine) and f["complete"] == all(e["people"] is not None for e in mine)
        assert o["done"] == answer["steps"]["5"]["done"]
        if o["done"]:
            assert all(i["filter"] == PASS for i in o["items"]) and all(e["people"] is not None for e in o["rooms"])
    assert counted > 1500 and passed > 800 and blank > 800          # the hunt reaches all three


def test_taking_away_what_a_count_stands_on_takes_the_count_away():
    """Every counted room of a random model, with its area, its use or its closed walls taken away: no count, no pass
    (the floor's area taken away: test_a_gross_room_has_no_count_without_the_floors_area)."""
    rnd = random.Random(7)
    tried = 0
    for _ in range(300):
        rd = a_model(rnd)
        o = alone(rd)
        for e in o["rooms"]:
            if e["people"] is None or e["basis"] == "none":
                continue
            for what in ("area", "use", "state"):
                less = json.loads(json.dumps(rd))
                r = next(x for x in less["rooms"] if x["id"] == e["room"])
                if what == "area":
                    r["area_sf"] = rnd.choice([None, 0, -3, "x"])
                elif what == "use":
                    r["use"] = rnd.choice([None, "Something else"])
                else:
                    r["state"] = "not_enclosed"
                now = stage1.check(less)["occupants"]
                if what != "use" and e["basis"] in ("seats", "stated", "outdoor"):
                    continue                    # counted by seats or as stated: its area isn't what the count stands on
                tried += 1
                assert out(now, r)["people"] is None and row(now, r)["filter"] == NEEDS, (what, r)
    assert tried > 500


def test_under_the_residential_code_there_is_no_count():
    got = stage1.check(model(room("Bedroom", use="dwelling_sleeping"), facts="governing_code=Residential Code"))
    assert "occupants" not in got and got["steps"]["5"] == {"done": False}


def test_every_use_is_counted_one_way():
    """Each use of uses.yaml has a row of the table, or is one the step knows holds no occupants, is asked, or is outdoors."""
    for u in tables.uses().values():
        if u.load is None:
            assert u.id in NO_ROW, u.id
        elif u.load not in ("seats", "pool"):
            assert u.load in tables.load_factors(), u.id
    assert not set(T["no_occupants"]) & set(T["ask_function"]) and not set(T["outdoor"]) & (set(T["no_occupants"]) | set(T["ask_function"]))
    assert tables.facts()["load_function"]["answers"] == [*T["functions"].values(), T["none"]]


# ---- the schedule ------------------------------------------------------------------------------------------------------

def two():
    return room("Dining", use="dining", area=530.0), room("Kitchen store", use="storage", area=100.0)


def test_no_schedule_one_click_makes_it():
    d, s = two()
    rd = model(d, s, floor=630.0, schedule=None)
    card = alone(rd)["schedule"]
    assert (card["state"], card["button"], card["filter"]) == ("none", "Make the schedule", None)
    got = actions.writes(rd, {"do": "occupants"})
    assert got["undo"] == "Make occupant load schedule"
    assert got["writes"][0] == {"element": "project", "mark": "occupant_schedule", "text": "Occupant Load"}
    assert {(w["element"], w["mark"]): w["text"] for w in got["writes"][1:]} == {
        (d["id"], "occupant_function"): "Assembly without fixed seats: Unconcentrated (tables and chairs)", (d["id"], "occupant_factor"): "15 sf net per person",
        (d["id"], "occupant_load"): "36", (s["id"], "occupant_function"): "Accessory storage areas, mechanical equipment room",
        (s["id"], "occupant_factor"): "300 sf gross per person", (s["id"], "occupant_load"): "1"}


def test_gordiums_own_schedule_is_kept_up_to_date():
    d, s = two()
    d["occupants"] = {"function": "Assembly without fixed seats: Unconcentrated (tables and chairs)", "factor": "15 sf net per person", "load": "36", "schedule": "36"}
    s["occupants"] = {"function": "Accessory storage areas, mechanical equipment room", "factor": "300 sf gross per person", "load": "1", "schedule": "1"}
    ours = {"name": "Occupant Load", "ours": True, "count": "parameter", "field": "Gordium: Occupant load"}
    rd = model(d, s, floor=700.0, schedule=ours, facts="outdoor_areas=No")
    o = alone(rd)
    assert (o["schedule"]["filter"], o["schedule"]["button"], o["done"]) == (PASS, None, True)
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "occupants"})
    d["area_sf"] = 600.0                        # the room grew: 40 now
    o = alone(rd)
    assert (o["schedule"]["filter"], o["schedule"]["button"], o["done"]) == (NEEDS, "Update the schedule", False)
    assert actions.writes(rd, {"do": "occupants"}) == {"undo": "Update occupant load schedule", "writes": [{"element": d["id"], "mark": "occupant_load", "text": "40"}]}
    d["use"] = None                             # no count any more: its fields are cleared, never left saying 40
    got = actions.writes(rd, {"do": "occupants"})["writes"]
    assert {(w["mark"], w["text"]) for w in got if w["element"] == d["id"]} == {("occupant_function", ""), ("occupant_factor", ""), ("occupant_load", "")}


FIRM = {"name": "OCCUPANT LOAD SCHEDULE", "ours": False, "count": "parameter", "field": "Occupant Load"}


def test_the_architects_own_schedule_a_lower_count_is_written_a_higher_one_left():
    d, s = two()
    k = room("Kitchen", use="commercial_kitchen", area=400.0)
    x = room("Bar", use="bar", area=100.0)
    d["occupants"], s["occupants"], k["occupants"], x["occupants"] = {"schedule": "35"}, {"schedule": "4"}, {"schedule": None}, {"schedule": "20"}
    rd = model(d, s, k, x, floor=1130.0, schedule=FIRM)
    o = alone(rd)
    assert (o["schedule"]["filter"], o["schedule"]["button"]) == (NEEDS, "Update the schedule") and not o["done"]
    assert "35" in row(o, d)["notes"][-1] and "lower" in row(o, d)["notes"][-1] and row(o, d)["filter"] == PASS          # no review for the rounding
    assert out(o, s)["scheduled"] == 4 and "higher, left as it is" in row(o, s)["notes"][-1] and out(o, d)["scheduled"] is None
    got = actions.writes(rd, {"do": "occupants"})
    assert got == {"undo": "Update occupant load schedule", "writes": [{"element": d["id"], "mark": "schedule_count", "text": "36"},
                                                                       {"element": k["id"], "mark": "schedule_count", "text": str(out(o, k)["people"])}]}
    d["occupants"], k["occupants"] = {"schedule": "36"}, {"schedule": str(out(o, k)["people"])}
    o = alone(rd)
    assert (o["schedule"]["filter"], o["schedule"]["button"]) == (PASS, None)


def test_a_higher_schedule_count_over_one_for_each_7_sf_is_a_persons_check():
    """1004.5.1: an increased load is never past one for each 7 sf. A schedule that shows more is never a pass: the card
    is a person's check, the step isn't done, and step 06 is told (review round 1: it was a note on a passing row)."""
    d = room("Dining", use="dining", area=70.0)
    d["occupants"] = {"schedule": "11"}
    o = occ(d, schedule=FIRM, facts="outdoor_areas=No")
    assert "1004.5.1" in row(o, d)["notes"][-1] and (o["schedule"]["filter"], o["schedule"]["button"], o["done"]) == (ARCHITECT, None, False)
    assert "1004.5.1" in o["schedule"]["says"] and (out(o, d)["scheduled"], out(o, d)["scheduled_over"]) == (11, True)
    d["occupants"] = {"schedule": "10"}
    o = occ(d, schedule=FIRM, facts="outdoor_areas=No")
    assert "1004.5.1" not in row(o, d)["notes"][-1] and (o["schedule"]["filter"], o["done"]) == (PASS, True)
    assert (out(o, d)["scheduled"], out(o, d)["scheduled_over"]) == (10, False)
    formula = {"name": "Occupancy", "ours": False, "count": "formula", "field": "Occupants"}
    d["occupants"] = {"schedule": "11"}
    o = occ(d, schedule=formula, facts="outdoor_areas=No")
    assert (o["schedule"]["filter"], o["done"]) == (ARCHITECT, False)


def test_an_increase_is_held_against_the_rooms_own_floor():
    """1004.5.1: "one occupant per 7 square feet of occupiable floor space": the room's own area, never its share of the
    corridors and walls (review round 2). 1,000 sf of office on a 1,400 sf floor: 142 at most, not 200. With no floor
    area, more than the table's can't be told from less."""
    f = room("Office", use="office", area=1000.0, facts="official_load=142")
    o = occ(f, floor=1400.0)
    assert (row(o, f)["people"], row(o, f)["filter"]) == (142, ARCHITECT)
    f = room("Office", use="office", area=1000.0, facts="official_load=143")
    assert row(occ(f, floor=1400.0), f)["filter"] == FAIL
    assert "occupiable floor space" in T["quotes"]["1004.5.1"]
    g = room("Office", use="office", area=700.0)
    g["occupants"] = {"schedule": "140"}        # 700 ÷ 7 = 100: the schedule's 140 is past it, whatever the floor
    o = occ(g, floor=1050.0, schedule=FIRM, facts="outdoor_areas=No")
    assert (o["schedule"]["filter"], o["done"], out(o, g)["scheduled_over"]) == (ARCHITECT, False, True)
    f = room("Office", use="office", area=1000.0, facts="official_load=20")
    i = row(occ(f), f)
    assert (i["people"], i["filter"], i["asks"][0]["goto"]) == (None, NEEDS, 3)
    f = room("Office", use="office", area=1000.0, facts="official_load=5")        # fewer than the table's on any floor: the exception
    i = row(occ(f), f)
    assert (i["people"], i["filter"]) == (5, ARCHITECT) and "7 or more" in i["reason"]


def test_or_more_is_said_only_where_the_tables_number_isnt_whole():
    """Review round 1: a net room's 80 is exact, and was shown as "80 or more"."""
    r = room("Dining", use="dining", area=1200.0, facts="official_load=60")
    assert "Table 1004.5's 80:" in row(occ(r), r)["reason"]


@pytest.mark.parametrize("text,n", [("36", 36), (" 36 ", 36), ("36.0", 36), ("36.000000", 36), ("1,200", 1200), ("1,200.0", 1200), ("0", 0), ("1.000", None), ("12.000", None), ("1234.000", 1234), ("35,33", None), ("1,5", None),
                                    ("3.5.0", None), ("36.5", None), ("1,2345", None), (",36", None), ("36.", None), ("", None), ("१२", None), ("1234567890", None)])
def test_only_a_whole_number_reads_as_a_count(text, n):
    """Review round 1: "35,33" (a decimal comma: fewer than 36) read as 3,533, "higher, left as it is"."""
    assert occupant_count._whole(text) == n


def test_a_decimal_comma_is_never_read_as_a_higher_count():
    d = room("Dining", use="dining", area=530.0)
    d["occupants"] = {"schedule": "35,33"}
    o = occ(d, schedule=FIRM, facts="outdoor_areas=No")
    assert (o["schedule"]["filter"], o["done"], out(o, d)["scheduled"]) == (NEEDS, False, None) and "doesn't read" in row(o, d)["notes"][-1]


def test_the_card_names_the_column_it_read():
    d = room("Dining", use="dining", area=530.0)
    d["occupants"] = {"schedule": "36"}
    assert "its column “Occupant Load”" in occ(d, schedule=FIRM)["schedule"]["says"]
    d["occupants"] = {"schedule": "35"}
    assert "its column “Occupant Load”" in occ(d, schedule=FIRM)["schedule"]["says"]


def test_two_columns_that_could_be_the_count_are_a_persons_check():
    """Review round 1: with more than one, Gordium picks none and writes into neither."""
    d = room("Dining", use="dining", area=530.0)
    d["occupants"] = {"schedule": "35"}
    rd = model(d, schedule={**FIRM, "fields": ["Occupant Load", "Fire Load"]}, facts="outdoor_areas=No")
    o = alone(rd)
    assert (o["schedule"]["filter"], o["schedule"]["button"], o["done"]) == (ARCHITECT, None, False) and "Fire Load" in o["schedule"]["says"]
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "occupants"})
    rd["occupant_schedule"]["fields"] = ["Occupant Load"]
    assert alone(rd)["schedule"]["button"] == "Update the schedule"


def test_a_room_no_longer_counted_keeps_nothing_gordium_wrote():
    """Review round 1: a room that isn't placed any more kept its old load in Gordium's schedule, "up to date"."""
    d, s = two()
    d["occupants"] = {"function": "Assembly without fixed seats: Unconcentrated (tables and chairs)", "factor": "15 sf net per person", "load": "36", "schedule": "36"}
    s["occupants"] = {"function": "Accessory storage areas, mechanical equipment room", "factor": "300 sf gross per person", "load": "1", "schedule": "1"}
    gone = room("Old dining", use="dining", area=None, state="not_placed", level=None)
    gone["occupants"] = {"function": None, "factor": None, "load": "99", "schedule": "99"}
    ours = {"name": "Occupant Load", "ours": True, "count": "parameter", "field": "Gordium: Occupant load"}
    rd = model(d, s, gone, floor=700.0, schedule=ours, facts="outdoor_areas=No")
    o = alone(rd)
    assert (o["schedule"]["filter"], o["schedule"]["button"], o["done"]) == (NEEDS, "Update the schedule", False)
    assert actions.writes(rd, {"do": "occupants"})["writes"] == [{"element": gone["id"], "mark": "occupant_load", "text": ""}]
    gone["occupants"]["load"] = None
    o = alone(rd)
    assert o["schedule"]["filter"] == PASS and "floors ticked" in o["schedule"]["says"]


@pytest.mark.parametrize("text", ["about 40", "36.5", "-3", "३६", "1e3"])
def test_a_count_that_doesnt_read_is_never_written_over(text):
    d = room("Dining", use="dining", area=530.0)
    d["occupants"] = {"schedule": text}
    rd = model(d, schedule=FIRM)
    o = alone(rd)
    assert o["schedule"]["filter"] == NEEDS and o["schedule"]["button"] is None and "doesn't read" in row(o, d)["notes"][-1] and not o["done"]
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "occupants"})


def test_a_formula_is_compared_never_changed():
    d = room("Dining", use="dining", area=530.0)
    formula = {"name": "Occupancy Schedule", "ours": False, "count": "formula", "field": "Occupants"}
    for text, filter_, word in (("35", NEEDS, "comes out lower than counted here: see each room's row"), ("36", PASS, "no room fewer"), (None, ARCHITECT, "a person compares"), ("36.4", ARCHITECT, "a person compares")):
        d["occupants"] = {"schedule": text}
        rd = model(d, schedule=formula, facts="outdoor_areas=No")
        o = alone(rd)
        assert o["schedule"]["filter"] == filter_ and word in o["schedule"]["says"] and o["schedule"]["button"] is None, text
        assert "its column “Occupants”" in o["schedule"]["says"] and "rounded up" not in o["schedule"]["says"] and o["done"] == (filter_ == PASS)
        with pytest.raises(ValueError):
            actions.writes(rd, {"do": "occupants"})


def test_a_schedule_with_no_count_column_is_a_persons_check():
    d = room("Dining", use="dining", area=530.0)
    for kind in ("unknown", None, 7):
        o = occ(d, schedule={"name": "Occupancy", "ours": False, "count": kind}, facts="outdoor_areas=No")
        assert o["schedule"]["filter"] == ARCHITECT and o["schedule"]["button"] is None and not o["done"]


def test_an_add_in_that_doesnt_read_schedules_offers_nothing():
    d = room("Dining", use="dining", area=530.0)
    rd = model(d, schedule="absent")
    assert alone(rd)["schedule"]["button"] is None
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "occupants"})


def test_random_schedules_never_lower_a_count_or_write_over_a_persons_text():
    rnd = random.Random(3)
    wrote = 0
    for _ in range(400):
        rd = a_model(rnd)
        rd["occupant_schedule"] = dict(FIRM)
        for r in rd["rooms"]:
            r["occupants"] = {"schedule": rnd.choice([None, "", " ", "0", "3", "36", "500", "n/a", "12 max"])}
        o = alone(rd)
        if not o["schedule"]["button"]:
            continue
        people = {e["room"]: e["people"] for e in o["rooms"]}
        raw = {r["id"]: r for r in rd["rooms"]}
        for w in actions.writes(rd, {"do": "occupants"})["writes"]:
            wrote += 1
            had = (raw[w["element"]]["occupants"]["schedule"] or "").strip()
            assert w["mark"] == "schedule_count" and people[w["element"]] is not None and w["text"] == str(people[w["element"]])
            assert had == "" or had.isdecimal() and int(had) < people[w["element"]], (had, w)
    assert wrote > 200


# ---- the code's own text --------------------------------------------------------------------------------------------------

def _pages():
    """The book's text by page, from the code cache (kept outside the repo: copyrighted); None where it isn't on this machine."""
    try:
        from rule_format.rulebook import code_cache
    except ImportError:
        return None
    entry = yaml.safe_load((NY / "1_source_documents/sources.yaml").read_text(encoding="utf-8"))["documents"][0]
    # every page's text, whichever extractor version wrote it: the rows are checked against the record's page and line
    found = sorted((code_cache() / entry["sha256"]).glob(Path(entry["file"]).stem + ".text_*.jsonl"), key=lambda f: f.stat().st_mtime)
    if not found:
        return None
    path = found[-1]
    pages = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        r = json.loads(line)
        if "text" in r and "line" in r:
            pages.setdefault(r["page"], {})[r["line"]] = r["text"]
    return pages


PAGES = _pages()
book = pytest.mark.skipif(PAGES is None, reason="the code's text isn't on this machine (the code cache)")


def plain(s):
    return re.sub(r"[^a-z0-9.]+", "", s.lower().replace("[fn2]", "2").replace("’", "").replace("'", ""))


def section_text(pages):
    """Pages joined as running text: a word broken at a line's end is joined, page furniture left out."""
    lines = [t for p in pages for n, t in sorted(PAGES[p].items()) if not re.fullmatch(r"102102166|MEANS OF EGRESS|DEFINITIONS|\.|\d+ 2025 BUILDING CODE OF NEW YORK STATE|2025 BUILDING CODE OF NEW YORK STATE \d+", t)]
    return re.sub(r"(?<=[a-z])- ", "", " ".join(lines))


@book
@pytest.mark.parametrize("key,quote", list(T["quotes"].items()))
def test_every_quote_is_the_codes_own_words_under_its_own_section(key, quote):
    if key.startswith("202"):
        text = section_text([47])
        start = text.index("FLOOR AREA, GROSS" if key.endswith("gross") else "FLOOR AREA, NET")
        body = text[start:text.index("FLOOR FIRE DOOR ASSEMBLY") if key.endswith("net") else text.index("FLOOR AREA, NET")]
    else:
        text = section_text([311, 312, 313])
        section = "1004.5" if key.startswith("Table") else key.split()[0]
        # a section's heading is its number, its title and a full stop ("1004.6 Fixed seating."): the table's "See Section 1004.6" is not one
        start = re.search(rf"(?<![\d.]){re.escape(section)} [A-Z][a-z ]+\.", text).start()
        after = [m for m in re.finditer(r"(?<![\d.])(1004\.\d+(?:\.\d+)?) [A-Z][a-z ]+\.|SECTION 1005", text[start + len(section):])
                 if not (m.group(1) or "").startswith(section + ".") or section == "1004.5"]          # its own subsections are inside it; 1004.5 ends with its table
        end = start + len(section) + after[0].start() if after else len(text)
        body = text[start:end]
    assert plain(quote) in plain(body), f"not in {key.split()[0]}: {quote}"


@book
def test_every_factor_is_its_row_of_table_1004_5_read_back_from_the_page():
    """Each row of the rulebook's record, found on its own page and line of the book, says the factor and gross or net the
    record gives it; and the table on the page has no row the record lacks."""
    f = tables.load_factors()
    assert len(f) == 41
    for fid, row_ in f.items():
        src = row_["source"]
        on_page = " ".join(PAGES[src["page"]][n] for n in range(src["lines"][0], src["lines"][1] + 1))
        assert on_page == src["quote"], fid
        m = re.fullmatch(r"(.+?) (\d+) (gross|net)", src["quote"])
        if row_["factor"] is None:
            assert "See Section" in src["quote"] or fid == "bowling_center", fid
            assert row_["area"] is None
        else:
            assert m and (int(m[2]), m[3]) == (row_["factor"], row_["area"]), fid
        # the words shown on the pane are the row's own (its heading, where it has one, before them)
        words = T["functions"][fid].split(": ")[-1]
        assert plain(words.replace(", not fixed", "—not fixed").replace("Courtrooms, other", "Courtrooms—other").replace("Mall buildings, covered", "Mall buildings—covered")).rstrip(".") in plain(src["quote"]), fid
    table = [PAGES[312][n] for n in range(11, 51)] + [PAGES[313][n] for n in range(5, 13)]
    assert len(table) == 48                     # the answer key's count: 48 printed rows, 7 of them headings
    numbered = [t for t in table if re.search(r" \d+ (gross|net)$", t)]
    assert len(numbered) == 38 and {r["source"]["quote"] for r in f.values()} == {t for t in table if re.search(r" \d+ (gross|net)$| See Section [\d.]+$", t)}
    headings = [t for t in table if t not in {r["source"]["quote"] for r in f.values()}]
    assert headings == ["Airport terminal", "Assembly", "Assembly without fixed seats", "Educational", "Institutional areas", "Library", "Skating rinks, swimming pools"]


def test_the_rows_under_a_heading_say_so():
    """The page's indents, lost in the text: stock rooms are Mercantile's row, vocational shops are Educational's (not a retail shop's)."""
    assert T["functions"]["storage_stock_shipping"] == "Mercantile: Storage, stock, shipping areas"
    assert T["functions"]["vocational_shop"] == "Educational: Shops and other vocational room areas"
    assert T["functions"]["concentrated_business"] == "Business areas: Concentrated business use areas"
    assert tables.uses()["retail"].load == "mercantile" and tables.load_factors()["mercantile"]["factor"] == 60
    want = {"assembly_unconcentrated": (15, "net"), "assembly_concentrated": (7, "net"), "assembly_standing": (5, "net"), "mercantile": (60, "gross"),
            "residential": (200, "gross"), "business": (150, "gross"), "storage_stock_shipping": (300, "gross"), "vocational_shop": (50, "net"),
            "commercial_kitchen": (200, "gross"), "classroom": (20, "net"), "exercise_room": (50, "gross"), "rink_pool": (50, "gross"), "pool_deck": (15, "gross")}
    assert {k: (tables.load_factors()[k]["factor"], tables.load_factors()[k]["area"]) for k in want} == want


# ---- review of the stacked steps ---------------------------------------------------------------------------------------

def test_a_gross_rooms_share_of_a_floor_area_only_stated_is_a_persons_check():
    r = room("Office", use="office", area=1000, group="B")
    rd = model(r, floor=1400)
    walls = alone(rd)
    assert row(walls, r)["filter"] == PASS and row(walls, r)["people"] == 10
    rd = model(r)                                                # the walls don't close: the story's area is only stated
    rd["building"]["mixed_use"] = "Level 1: area=1400, story=1"
    got = stage1.check(rd)
    assert got["mixed"]["levels"][0]["area"]["source"] == "stated"
    i = row(got["occupants"], r)
    assert i["filter"] == ARCHITECT and i["people"] == 10 and "as stated, which the walls don't confirm" in i["reason"] and not got["occupants"]["alone"]


def test_step_05_is_done_only_when_steps_01_and_02_are():
    r = room("Office", use="office", area=1000, group="B")
    got = stage1.check(model(r, floor=1000))
    below = got["steps"]["1"]["done"] and got["steps"]["2"]["done"]
    assert got["steps"]["5"]["done"] == got["occupants"]["done"] == (got["occupants"]["alone"] and below)
    r2 = room("Office", use="office", area=1000)                 # its group isn't approved: step 02 isn't done
    got = stage1.check(model(r2, floor=1000))
    assert not got["steps"]["2"]["done"] and not got["steps"]["5"]["done"] and "02" in got["occupants"]["stands_on"]


def test_an_area_of_true_gives_no_count():
    r = room("Dining", use="dining", area=100, group="A-2")
    r["area_sf"] = True
    i = row(occ(r, floor=1000), r)
    assert i["people"] is None and i["filter"] != PASS



def test_step_05_waits_on_a_floor_whose_rooms_are_all_in_another_phase():
    """422 Auburn: the Second Floor's rooms are all in the existing phase. Step 05 is not done until step 03's box says
    that floor has no occupied rooms in the finished building."""
    r = room("Dining", use="dining", area=600.0)
    rd = read(r)
    rd["elsewhere"] = [{"phase": "Existing", "rooms": 10, "levels": [{"level": "Second Floor", "rooms": 10}]}]
    got = stage1.check(rd)
    assert not got["steps"]["5"]["done"] and "another phase" in got["occupants"]["stands_on"]
    rd["building"]["mixed_use"] = "Second Floor: rooms=none"
    assert "another phase" not in (stage1.check(rd)["occupants"].get("stands_on") or "")



def test_an_older_read_that_names_no_levels_says_check_again():
    """Review of the stack, round 2 (6): an older add-in's read counts the other phases' rooms and not their levels, so
    step 03 asks about no floor: step 05 says to check again, never to answer a question that isn't there."""
    rd = read(room("Dining", use="dining", area=600.0))
    rd["elsewhere"] = [{"phase": "Existing", "rooms": 3}]
    got = stage1.check(rd)
    assert not got["steps"]["5"]["done"]
    assert "Check again" in got["occupants"]["stands_on"] and "Step 03 asks" not in got["occupants"]["stands_on"]
