"""Step 04, Map fire protection: boundaries worked by hand for each approach, every pair of Table 508.4 read back, the
second reader's worked examples (gordium_archive/briefs/steps_03_07/answer_keys/fire_protection.md), and random models
in which a rating that is missing or can't be read never passes."""
import importlib.util
import itertools
import random
from pathlib import Path

import pytest
from steps_model import read, room
from documentation_steps import actions, fire_protection as fp, mixed_use, stage1, tables
from documentation_steps.finding import FAIL, NEEDS, PASS

NONE = fp.NONE_NEEDED


def facts(ctype="VB", system="NFPA 13"):
    return (f"governing_code=Building Code; construction_type={ctype}; stories_above_grade=2; building_height_ft=20"
            + (f"; sprinkler_system={system}" if system else ""))


def wall(rating="1 HR", id=None, **more):
    wall.n = getattr(wall, "n", 0) + 1
    return {"id": id or f"w{wall.n}", "kind": "wall", "type": f"Wall {rating}", "type_id": f"wt:{rating}", "rating": rating, "openings": [], **more}


def door(w, a, b, rating="45 min"):
    door.n = getattr(door, "n", 0) + 1
    return {"id": f"d{door.n}", "wall": w["id"], "type": f"Door {rating}", "type_id": f"dt:{rating}", "rating": rating, "rooms": [a["id"], b["id"]]}


def model(*rooms, approach="separated", ctype="VB", system="NFPA 13", sides=(), stacks=(), doors=(), said=None, units=None, main=None):
    """A read of the model: `sides` are (room, room, wall...) and `stacks` (room below, room above, floor...)."""
    rd = read(*rooms, facts=facts(ctype, system), units=units)
    if approach:
        pick = f"approach={approach}" + (f", main={main}" if main else "")
        rd["building"]["mixed_use"] = f"Level 1: {pick}, story=1; Level 2: {pick}, story=2"
    rd["building"]["fire_protection"] = said
    for lv in rd["levels"]:                 # each story's area as its walls give it, so step 03 can work the approach out
        lv["floor_sf"] = sum(r["area_sf"] or 0 for r in rooms if r["level"] == lv["id"]) or None
    walls, floors = {}, {}
    for a, b, *between in sides:
        walls.update({w["id"]: w for w in between})
    for a, b, *between in stacks:
        floors.update({f["id"]: f for f in between})
    rd["fire"] = {"walls": list(walls.values()), "floors": list(floors.values()), "doors": list(doors), "problems": [],
                  "pairs": [{"a": a["id"], "b": b["id"], "between": [w["id"] for w in between]} for a, b, *between in sides],
                  "stacks": [{"below": a["id"], "above": b["id"], "floors": [f["id"] for f in between]} for a, b, *between in stacks],
                  "wall_types": [], "door_types": []}
    return rd


def fire(rd):
    """Step 04's page on its own: these reads don't confirm steps 01 to 03, which it stands on (see the tests of the chain)."""
    f = stage1.check(rd)["fire"]
    return {**f, "done": f["alone"], "blockers": [x for x in f["blockers"] if "this step stands on" not in x]}


def held(rd, status):
    """What a boundary between two groups shows: as worked out where step 03's approach stands; else needs input, "see step 03"
    (a fail stays a fail)."""
    return status if status == FAIL or all(l["filter"] == PASS for l in stage1.check(rd)["mixed"]["levels"]) else NEEDS


def between(f):
    """The cards of walls and floors: not the questions about rooms no room was found beside."""
    return [c for c in f["boundaries"] if not c["id"].startswith("beside:")]


def card(rd, n=0):
    return between(fire(rd))[n]


def beside(rd):
    """The questions about rooms no room was found beside, by the room's name (its number left out)."""
    return {c["name"].split(" (")[0]: c for c in fire(rd)["boundaries"] if c["id"].startswith("beside:")}


def dining(**kw):
    return room("Dining", use="dining", area=1500, group="A-2", **kw)


def flat(name="Flat", area=700, **kw):
    return room(name, use="dwelling_unit", area=area, group="R-2", **kw)


def office(name="Office", area=1500, **kw):
    return room(name, use="office", area=area, group="B", **kw)


def shop(area=800, **kw):
    return room("Shop", use="retail", area=area, group="M", **kw)


def step3(rd):
    """Step 03's verdict on the first level: an approach saved there stands only when it isn't fail or needs_input."""
    return stage1.check(rd)["mixed"]["levels"][0]["filter"]


def hours(c):
    return None if c["required"]["hi"] is None else c["required"]["hi"] / 60


# ---- a rating as typed ----------------------------------------------------------------------------------------------

@pytest.mark.parametrize("text,minutes", [("1 HR", 60), ("1 hr", 60), ("1-hour", 60), ("2 hours", 120), ("60 min", 60), ("45 MIN", 45), ("1-1/2 hr", 90),
                                          ("1 1/2 HR", 90), ("3/4 hr", 45), ("¾ hr", 45), ("1½ hr", 90), ("0.5 hr", 30), ("1/3 hr", 20), ("20 minutes", 20),
                                          ("1 HR rated", 60), ("2 hr fire rated", 120)])
def test_a_rating_typed_is_read(text, minutes):
    assert fp.rating_minutes(text) == minutes


@pytest.mark.parametrize("text", [None, "", " ", "1", "60", "2.0", "None", "N/A", "A", "B Label", "1 hr or 2 hr", "1 hr 30 min", "one hour", "-1 hr", "1/0 hr",
                                  "3/2 hr", "1 h r", "hr", "1 hr?", "~1 hr", "1 hr min", "UL 1 hr", 60, 1.0, True])
def test_a_rating_not_plainly_a_time_is_not_read(text):
    assert fp.rating_minutes(text) is None


def test_ratings_are_read_as_gordium_check_reads_them():
    """One reading of a typed rating in Gordium: this step's is model_measurement's, held together here."""
    path = Path(__file__).parents[2] / "model_measurement" / "model_measurement" / "fire_rating.py"
    spec = importlib.util.spec_from_file_location("fire_rating_of_check", path)
    theirs = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(theirs)
    rnd = random.Random(4)
    bits = ["1", "2", "3", "4", "45", "60", "90", "20", "1/2", "3/4", "1-1/2", "1 1/2", "0.5", "1.5", "½", "¾", " ", "-", "hr", "HR", "hour", "hours", "min",
            "minutes", "h", "rated", "fire rated", "None", "A", "B", "/", ".", "–"]
    texts = ["".join(rnd.choice(bits) + rnd.choice(["", " "]) for _ in range(rnd.randint(1, 4))) for _ in range(4000)]
    for t in texts + ["1 HR", "1-1/2 hr", "3/4 hr", "60 min", "1", "None", "1 hr 30 min"]:
        assert fp.rating_minutes(t) == theirs.minutes(t), t


def test_minutes_are_said_plainly():
    assert [fp.span(m) for m in (20, 30, 45, 60, 90, 120, 180, 240, 75, 0)] == ["20 min", "½ hr", "¾ hr", "1 hr", "1½ hr", "2 hr", "3 hr", "4 hr", "1¼ hr", "no rating"]


# ---- between occupancy groups: each approach, by hand ----------------------------------------------------------------

def test_separated_takes_table_508_4s_hours_and_its_sprinkler_column():
    a, b = dining(), office()
    c = card(model(a, b, system="None", sides=[(a, b, wall("2 HR"))]))
    assert (c["status"], hours(c), c["required"]["kind"]) == (PASS, 2, fp.BARRIER)            # A beside B, NS: 2 hours
    assert c["why"] == ["Separated, Table 508.4 (NS)"] and c["name"] == "Dining (%s) / Office (%s)" % (a["number"], b["number"])
    assert [x["section"] for x in c["code"]] == ["508.4.4", "508.4.4.1", "Table 508.4", "707.3.9"]
    c = card(model(a, b, system="None", sides=[(a, b, wall("1 HR"))]))
    assert c["status"] == FAIL and "rated 1 hr, less than the 2 hr required" in c["reason"]
    c = card(model(a, b, system="NFPA 13", sides=[(a, b, wall("1 HR"))]))                     # S: 1 hour
    assert (c["status"], hours(c)) == (PASS, 1) and c["why"] == ["Separated, Table 508.4 (S)"]


@pytest.mark.parametrize("system", ["NFPA 13R", "NFPA 13D", "None"])
def test_only_nfpa_13_reads_the_s_column(system):
    a, b = dining(), office()
    f = fire(model(a, b, system=system, sides=[(a, b, wall("1 HR"))]))
    assert f["boundaries"][0]["status"] == FAIL and hours(f["boundaries"][0]) == 2 and "NS column" in f["column"]


def test_nonseparated_and_accessory_ask_nothing_between_groups():
    a, b = dining(), office()
    c = card(model(a, b, approach="nonseparated", sides=[(a, b, wall(None))]))
    assert (c["status"], c["verdict"], c["filter"]) == (NONE, "No rating needed", PASS) and c["why"] == ["Nonseparated, 508.3.3"]
    assert c["code"][0] == {"section": "508.3.3", "quote": "No separation is required between nonseparated occupancies."}
    b = office(area=100)                                                                     # under 10 percent of the story (508.2.3)
    c = card(model(a, b, approach="accessory", main="A-2", sides=[(a, b, wall(None))]))
    assert c["status"] == NONE and c["why"] == ["Accessory, 508.2.4"]
    assert any("fire area" in n for n in c["notes"])                                         # Table 508.4 note f: said, not checked


@pytest.mark.parametrize("approach,kw", [("accessory", {"main": "A-2"}), ("nonseparated", {"system": "None"})])
def test_an_approach_that_step_03_fails_gives_nothing(approach, kw):
    """Accessory at half the story, and nonseparated over the unsprinklered limits: saved, but step 03 fails them."""
    a, b = dining(), office()
    rd = model(a, b, approach=approach, sides=[(a, b, wall("4 HR"))], **kw)
    assert step3(rd) == FAIL
    c = card(rd)
    assert c["status"] == NEEDS and c["reason"].startswith("Settle step 03 for Level 1 first") and not fire(rd)["done"]
    rd["levels"][0]["floor_sf"] = None                                                       # and one step 03 can't work out yet
    assert step3(rd) == NEEDS and card(rd)["status"] == NEEDS


def test_two_accessory_groups_side_by_side_are_a_persons_check():
    a, b, m = dining(), office(area=70), shop(area=70)
    rd = model(a, b, m, approach="accessory", main="A-2", sides=[(b, m, wall("2 HR"))])
    assert step3(rd) == PASS
    f = fire(rd)
    assert between(f)[0]["status"] == NEEDS and "Neither B nor M is the main group" in between(f)[0]["reason"] and not f["done"]


def test_no_approach_picked_is_asked_never_passed():
    a, b = dining(), office()
    c = card(model(a, b, approach=None, sides=[(a, b, wall("4 HR"))]))
    assert c["status"] == NEEDS and "Pick the mixed-use approach for Level 1 in step 03" in c["reason"] and c["required"]["text"] == "Not known yet"


def test_one_group_is_not_a_boundary():
    a, b = office("Office A"), office("Office B")
    f = fire(model(a, b, approach=None, sides=[(a, b, wall(None))]))
    assert f["boundaries"] == [] and f["done"]


def test_not_permitted_fails_whatever_the_wall():
    a, b = flat(), room("Ward", use="patient_room" if "patient_room" in tables.uses() else None, area=900, group="I-2")
    c = card(model(a, b, system="NFPA 13R", sides=[(a, b, wall("4 HR"))]))
    assert c["status"] == FAIL and c["reason"] == "Table 508.4 doesn't permit R-2 beside I-2 without NFPA 13 sprinklers throughout"
    assert c["required"]["text"] == "Not permitted"
    assert hours(card(model(a, b, system="NFPA 13", sides=[(a, b, wall("2 HR"))]))) == 2


@pytest.mark.parametrize("approach", ["accessory", "nonseparated", "separated"])
def test_groups_h_2_to_h_5_are_separated_whatever_the_approach(approach):
    a, h = office(), room("Solvents", area=200, group="H-3")
    rd = model(a, h, approach=approach, main="B", sides=[(a, h, wall("1 HR"))])
    c = card(rd)
    assert (c["status"], hours(c)) == (held(rd, PASS), 1)                                               # B beside H-3, S: 1 hour
    assert ("508.2.4" in [x["section"] for x in c["code"]]) == (approach == "accessory")
    c = card(model(a, h, approach=approach, main="B", system="None", sides=[(a, h, wall("1 HR"))]))
    assert (c["status"], hours(c)) == (FAIL, 2)


def test_h_1_is_never_no_separation():
    a, h = office(), room("Magazine", area=200, group="H-1")
    for approach in ("accessory", "nonseparated"):
        c = card(model(a, h, approach=approach, main="B", sides=[(a, h, wall("4 HR"))]))
        assert c["status"] == NEEDS and "H-1" in c["reason"]
    assert card(model(a, h, sides=[(a, h, wall("4 HR"))]))["status"] == FAIL


GROUPS = [g for g in tables.groups() if g != "none"]


@pytest.mark.parametrize("sprinklers", ["NFPA 13", "None"])
def test_every_pair_of_table_508_4_is_read_back(sprinklers):
    """Every two groups, side by side as separated occupancies: the card asks exactly the table's cell."""
    seen = set()
    for ga, gb in itertools.combinations(GROUPS, 2):
        a, b = room("One", area=500, group=ga), room("Two", area=500, group=gb)
        said = f"unit:{fp.pair_key(a['id'], b['id'])}=No; garage:{a['id']}=No; garage:{b['id']}=No"       # the table alone
        rd = model(a, b, system=sprinklers, sides=[(a, b, wall("4 HR"))], said=said)
        cards = fire(rd)["boundaries"]
        cell = mixed_use.separation(ga, gb, sprinklers == "NFPA 13")
        seen.add(cell)
        assert len(cards) == 1, (ga, gb)
        c = cards[0]
        if cell is None:
            assert c["status"] == FAIL and c["required"]["text"] == "Not permitted", (ga, gb)
        elif cell == 0:
            assert c["status"] == held(rd, NONE) and c["required"]["hi"] == 0, (ga, gb)
        else:
            assert c["status"] == held(rd, PASS) and c["required"]["hi"] == c["required"]["lo"] == cell * 60 and c["required"]["kind"] == fp.BARRIER, (ga, gb)
            lower = fire(model(a, b, system=sprinklers, sides=[(a, b, wall(f"{cell * 60 - 15} min"))], said=said))["boundaries"][0]
            assert lower["status"] == FAIL, (ga, gb)
    assert seen >= {None, 0, 1, 2, 3} and (4 in seen) == (sprinklers == "None")



def test_note_b_is_said_and_not_taken():
    a, g = office(), room("Parking", area=3000, group="S-2")
    c = card(model(a, g, system="None", sides=[(a, g, wall("1 HR"))]))
    assert (c["status"], hours(c)) == (FAIL, 2) and any("note b" in n for n in c["notes"])


# ---- around dwelling and sleeping units ------------------------------------------------------------------------------

@pytest.mark.parametrize("approach", ["accessory", "nonseparated", "separated"])
def test_a_home_is_separated_under_every_approach(approach):
    """The second reader's examples 1 to 3 and 11."""
    a, b = dining(), flat(area=150)
    stood = 0
    for ctype, system, want in (("VB", "None", 60), ("VB", "NFPA 13", 60), ("VA", "NFPA 13", 60), ("VB", "NFPA 13R", 60), ("IIB", "NFPA 13", 60), ("IIIB", "NFPA 13", 60)):
        rd = model(a, b, approach=approach, main="A-2", ctype=ctype, system=system, sides=[(a, b, wall("4 HR"))])
        c = card(rd)
        if approach != "separated" and step3(rd) != PASS:         # the approach doesn't stand: nothing is taken from it
            assert c["status"] == NEEDS and c["reason"].startswith("Settle step 03"), (ctype, system)
            continue
        stood += 1
        table = (mixed_use.separation("A-2", "R-2", system == "NFPA 13") * 60) if approach == "separated" else 0
        assert c["required"]["hi"] == max(want, table), (ctype, system)
        assert c["required"]["kind"] == (fp.BARRIER if approach == "separated" else fp.PARTITION)
        assert "Dwelling or sleeping unit, 420.2" in c["why"]
        assert ("708.3" in [x["section"] for x in c["code"]])
    assert stood >= (6 if approach == "separated" else 4)


def test_example_1_no_sprinklers_with_homes_never_passes_the_page():
    a, b = flat("Flat A"), flat("Flat B")
    f = fire(model(a, b, approach=None, system="None", sides=[(a, b, wall("1 HR"))]))
    assert f["boundaries"][0]["status"] == PASS and hours(f["boundaries"][0]) == 1           # the wall itself: 1-hour fire partition
    assert f["fails"] == ["The building has Group R-2 and no sprinkler system: 420.4 asks for one throughout"] and not f["done"]
    assert [c["section"] for c in f["code"]["sprinklers"]] == ["420.4", "903.2.8"]
    f = fire(model(a, b, approach=None, system=None, sides=[(a, b, wall("1 HR"))]))
    assert not f["fails"] and any("420.4" in x for x in f["blockers"]) and not f["done"]
    assert fire(model(a, b, approach=None, system="NFPA 13R", sides=[(a, b, wall("1 HR"))]))["done"]
    # the second reader's example 1 itself: a flat beside a restaurant, nonseparated, no sprinklers. Step 03 fails the approach
    # there, so the wall is asked about, and the page fails on 420.4
    d = dining()
    f = fire(model(d, a, approach="nonseparated", system="None", sides=[(d, a, wall("1 HR"))]))
    assert f["boundaries"][0]["status"] == NEEDS and f["fails"] and not f["done"]


def test_a_room_beside_one_not_read_is_never_left_out():
    a = dining()
    rd = model(a, approach=None, sides=[(a, {"id": "another phase's room"}, wall("4 HR"))])
    c = card(rd)
    assert c["status"] == NEEDS and "wasn't read" in c["reason"] and not fire(rd)["done"]


@pytest.mark.parametrize("bad", [{"pairs": [{"a": 1, "b": 2}]}, {"pairs": "none"}, {"stacks": [{"below": "x"}]}, {"pairs": [{"a": "x", "b": "y", "between": [3]}]},
                                 {"walls": {"id": "w"}}, {"stacks": [[]]}])
def test_a_read_that_isnt_as_it_should_be_stops_the_page(bad):
    a, b = dining(), office()
    rd = model(a, b, approach="nonseparated", sides=[(a, b, wall("1 HR"))])
    assert fire(rd)["done"]
    rd["fire"].update(bad)
    f = fire(rd)
    assert not f["done"] and "weren't read as they should be" in f["blockers"][-1]


def test_a_whole_unit_in_the_buildings_one_dwelling_unit_is_not_cut_from_its_rooms():
    home, bed = room("House", use="dwelling_unit", area=900, group="R-3"), room("Bedroom", use="dwelling_sleeping", area=150, group="R-3")
    assert fire(model(home, bed, approach=None, units=1, sides=[(home, bed, wall(None))]))["boundaries"] == []
    assert card(model(home, bed, approach=None, units=2, sides=[(home, bed, wall(None))]))["status"] == NEEDS


def test_the_half_hour_needs_the_sprinklers_and_the_type_known():
    a, b = flat("Flat A"), flat("Flat B")
    c = card(model(a, b, approach=None, system=None, sides=[(a, b, wall("1/2 hr"))]))
    assert c["status"] == NEEDS and c["required"]["text"] == "1 hr fire partition, or ½ hr" and "sprinkler system" in c["reason"]
    assert card(model(a, b, approach=None, system=None, sides=[(a, b, wall("1 HR"))]))["status"] == PASS      # enough either way
    assert card(model(a, b, approach=None, system=None, sides=[(a, b, wall("20 min"))]))["status"] == FAIL    # too low either way
    c = card(model(a, b, approach=None, ctype=None, sides=[(a, b, wall("1/2 hr"))]))
    assert c["status"] == NEEDS and "type of construction" in c["reason"]
    c = card(model(a, b, approach=None, sides=[(a, b, wall("1/2 hr"))]))
    assert c["status"] == PASS and "708.3" in [x["section"] for x in c["code"]]
    assert "1/2 hour" in [x for x in c["code"] if x["section"] == "708.3"][-1]["quote"]


def test_rooms_of_one_unit_are_asked_about_not_guessed():
    bed, living = room("Bedroom", use="dwelling_sleeping", area=150, group="R-2"), room("Living", use="dwelling_living", area=250, group="R-2")
    rd = model(bed, living, approach=None, sides=[(bed, living, wall(None))])
    c = card(rd)
    assert c["status"] == NEEDS and c["asks"][0]["key"] == "unit" and c["asks"][0]["value"] is None and "edge of a dwelling or sleeping unit" in c["reason"]
    got = actions.writes(rd, {"do": "fire", "key": "unit", "rooms": [bed["id"], living["id"]], "value": "No"})
    assert got["undo"] == "Edge of a dwelling or sleeping unit" and got["writes"][0]["element"] == "project" and got["writes"][0]["mark"] == "fire_protection"
    rd["building"]["fire_protection"] = got["writes"][0]["text"]
    assert (card(rd)["status"], card(rd)["asks"][0]["value"]) == (NONE, "No")
    rd["building"]["fire_protection"] = actions.writes(rd, {"do": "fire", "key": "unit", "rooms": [living["id"], bed["id"]], "value": "Yes"})["writes"][0]["text"]
    assert card(rd)["status"] == NEEDS and "No Fire Rating is typed" in card(rd)["reason"]
    rd["building"]["fire_protection"] = actions.writes(rd, {"do": "fire", "key": "unit", "rooms": [living["id"], bed["id"]], "value": None})["writes"][0]["text"]
    assert rd["building"]["fire_protection"] == "" and card(rd)["asks"][0]["value"] is None


def test_the_one_dwelling_unit_of_a_building_is_not_cut_up():
    bed, living = room("Bedroom", use="dwelling_sleeping", area=150, group="R-3"), room("Living", use="dwelling_living", area=250, group="R-3")
    assert fire(model(bed, living, approach=None, units=1, sides=[(bed, living, wall(None))]))["boundaries"] == []
    assert len(fire(model(bed, living, approach=None, units=2, sides=[(bed, living, wall(None))]))["boundaries"]) == 1
    assert len(fire(model(bed, living, approach=None, sides=[(bed, living, wall(None))]))["boundaries"]) == 1


def test_a_floor_between_homes_is_a_horizontal_assembly():
    low, high = flat("Flat 1"), flat("Flat 2", level="L2")
    c = card(model(low, high, approach=None, ctype="VA", stacks=[(low, high, {"id": "f1", "kind": "floor", "type": "Floor 1 HR", "type_id": "ft", "rating": "1 HR"})]))
    assert (c["status"], c["kind"], c["required"]["kind"], hours(c)) == (PASS, "floor", fp.HORIZONTAL, 1) and c["doors"] == [] and c["floors"][0]["type"] == "Floor 1 HR"
    assert c["name"].startswith("Flat 2") and c["name"].endswith("below") and [x["section"] for x in c["code"]] == ["420.1", "420.3", "711.2.4.3", "711.2.4"]
    c = card(model(low, high, approach=None, stacks=[(low, high, {"id": "f1", "kind": "floor", "type": "F", "type_id": "ft", "rating": "1/2 hr"})]))
    assert (c["status"], hours(c)) == (PASS, 0.5)                                              # VB and NFPA 13: 711.2.4.3's exception
    assert card(model(low, high, approach=None, stacks=[(low, high)]))["reason"] == "No floor found between them"


def test_a_home_over_another_occupancy_keeps_the_full_hour():
    """711.2.4.3's exception is for floors "separating dwelling units and sleeping units"."""
    low, high = dining(), flat(level="L2")
    c = card(model(low, high, approach="nonseparated", stacks=[(low, high, {"id": "f1", "kind": "floor", "type": "F", "type_id": "ft", "rating": "1/2 hr"})]))
    assert (c["status"], hours(c)) == (FAIL, 1)


def test_a_rated_floor_is_never_less_than_its_type_of_construction():
    low, high = flat("Flat 1"), flat("Flat 2", level="L2")
    floor = lambda r: {"id": "f1", "kind": "floor", "type": "F", "type_id": "ft", "rating": r}
    c = card(model(low, high, approach=None, ctype="IA", stacks=[(low, high, floor("1 HR"))]))
    assert (c["status"], hours(c)) == (FAIL, 2) and any("Table 601" in n for n in c["notes"])
    assert card(model(low, high, approach=None, ctype="IA", stacks=[(low, high, floor("2 HR"))]))["status"] == PASS
    c = card(model(low, high, approach=None, ctype=None, system="None", stacks=[(low, high, floor("4 HR"))]))
    assert c["status"] == NEEDS and "type of construction" in c["reason"]
    assert [fp.floor_601(t) for t in mixed_use._t()["types"]] == [120, 120, 60, 0, 60, 0, 120, 120, 120, "HT", 60, 0]


# ---- rooms with added hazards (Table 509.1) --------------------------------------------------------------------------

def marked(rd, r, row, sprinklers=None):
    rd["building"]["fire_protection"] = actions.writes(rd, {"do": "fire", "key": "incidental", "room": r["id"], "value": row})["writes"][0]["text"]
    if sprinklers:
        rd["building"]["fire_protection"] = actions.writes(rd, {"do": "fire", "key": "sprinklers", "room": r["id"], "value": sprinklers})["writes"][0]["text"]
    return rd


def furnace(system="None", rating="1 HR", sprinklers=None, row="furnace", doors=None):
    a, b = office(), room("Furnace", use="mechanical", area=120, group="B")
    w = wall(rating)
    rd = model(a, b, approach=None, system=system, sides=[(a, b, w)], doors=[door(w, a, b, d) for d in doors or []])
    return marked(rd, b, row, sprinklers)


def test_table_509_1_is_read_from_its_own_words():
    r = fp.rows()
    assert len(r) == 18
    assert [k for k, v in r.items() if v["reads"] == ("fixed", 60, "or")] == ["furnace", "boiler", "refrigerant", "lab_e", "lab_ambulatory", "laundry", "waste"]
    assert [k for k, v in r.items() if v["reads"] == ("fixed", 60, "and")] == ["lab_i2", "laundry_i2", "padded", "maintenance_i2", "waste_care", "storage_care"]
    assert r["incinerator"]["reads"] == ("fixed", 120, "and") and r["paint"]["reads"] == ("either", 120, 60) and r["energy_storage"]["reads"] == ("fixed", 120, None)
    assert r["hydrogen"]["reads"] == ("by_group", {"B": 60, "F": 60, "M": 60, "S": 60, "U": 60, "A": 120, "E": 120, "I": 120, "R": 120}) and r["electrical"]["reads"] == ("elsewhere",)
    with pytest.raises(ValueError):
        fp._protection("1 hour, or provide automatic sprinkler system")


def test_example_4_a_furnace_room_or_sprinklers():
    c = card(furnace())                                                    # 4b: no sprinklers, 1-hour fire barrier
    assert (c["status"], hours(c), c["required"]["kind"]) == (PASS, 1, fp.BARRIER) and c["why"] == ["Incidental use, Table 509.1"]
    assert [x["section"] for x in c["code"]] == ["509.4", "509.4.1", "707.3.7"]
    assert card(furnace(rating="45 min"))["status"] == FAIL
    assert (card(furnace(doors=["45 min"]))["status"], card(furnace(doors=["20 min"]))["status"]) == (PASS, FAIL)      # other fire barriers: 3/4 hour
    c = card(furnace(sprinklers="Yes", rating=None))                       # 4a: the room alone has sprinklers (509.4.2.1)
    assert c["status"] == NONE and any("smoke" in n for n in c["notes"]) and "509.4.2" in [x["section"] for x in c["code"]]
    assert card(furnace(system="NFPA 13", rating=None))["status"] == NONE
    c = card(furnace(system="NFPA 13R", rating=None))                      # may not reach the room: asked
    assert c["status"] == NEEDS and c["required"]["text"] == "1 hr fire barrier, or none"
    assert card(furnace(system="NFPA 13R", rating="1 HR"))["status"] == PASS
    assert card(furnace(system="NFPA 13R", sprinklers="No", rating="45 min"))["status"] == FAIL
    c = card(furnace(system=None, rating="45 min"))
    assert c["status"] == NEEDS and "sprinkler system" in c["reason"]


def test_example_12_and_rows_keep_the_wall():
    c = card(furnace(system="NFPA 13", rating="1 HR", row="incinerator"))
    assert (c["status"], hours(c)) == (FAIL, 2)
    assert card(furnace(system="NFPA 13", rating="2 HR", row="incinerator", doors=["90 min"]))["status"] == PASS
    assert card(furnace(system="NFPA 13", rating="2 HR", row="incinerator", doors=["60 min"]))["status"] == FAIL       # 2-hour barrier: 1 1/2-hour door
    c = card(furnace(system="None", rating="2 HR", row="incinerator"))
    assert c["status"] == FAIL and "asks for sprinklers in Furnace" in c["reason"]
    assert card(furnace(system="None", rating="2 HR", row="incinerator", sprinklers="Yes"))["status"] == PASS
    assert card(furnace(system="NFPA 13R", rating="2 HR", row="incinerator"))["status"] == NEEDS
    assert [hours(card(furnace(system=s, rating="2 HR", row="paint"))) for s in ("None", "NFPA 13")] == [2, 1]
    c = card(furnace(system="NFPA 13R", rating="1 HR", row="paint"))
    assert c["status"] == NEEDS and c["required"]["text"] == "2 hr fire barrier, or 1 hr"
    assert hours(card(furnace(system="NFPA 13", rating="2 HR", row="energy_storage"))) == 2


def test_rows_for_other_groups_and_other_books_are_a_persons_check():
    c = card(furnace(row="lab_i2", rating="4 HR"))
    assert c["status"] == NEEDS and "isn't for a Group B room" in c["reason"]
    c = card(furnace(row="electrical", rating="4 HR"))
    assert c["status"] == NEEDS and "NFPA 70" in c["reason"]
    assert hours(card(furnace(row="hydrogen", rating="1 HR"))) == 1          # Group B
    a, b = dining(), room("Hydrogen", area=100, group="A-2")
    rd = marked(model(a, b, approach=None, sides=[(a, b, wall("1 HR"))]), b, "hydrogen")
    assert (card(rd)["status"], hours(card(rd))) == (FAIL, 2)


def test_marking_a_room_makes_its_same_group_walls_boundaries_and_taking_it_back_unmakes_them():
    rd = furnace()
    assert len(fire(rd)["boundaries"]) == 1
    listed = {r["name"]: r for r in fire(rd)["rooms"]}
    furnace_room = next(r for r in listed.values() if r["row"] == "furnace")
    assert furnace_room["row_label"].startswith("Furnace room") and furnace_room["sprinklers"]["ask"]
    assert any(r["hint"] for r in fire(model(room("Boiler Room", area=90, group="B"), approach=None))["rooms"])
    got = actions.writes(rd, {"do": "fire", "key": "incidental", "room": furnace_room["id"], "value": None})
    assert got["writes"][0]["text"] == "" and got["undo"] == "Take back incidental use"
    rd["building"]["fire_protection"] = ""
    assert fire(rd)["boundaries"] == []


def test_the_higher_rating_wins_and_both_reasons_show():
    a, b = dining(), flat()
    rd = marked(model(a, b, system="NFPA 13R", sides=[(a, b, wall("2 HR"))]), a, "incinerator", "Yes")
    c = card(rd)
    assert c["why"] == ["Separated, Table 508.4 (NS)", "Dwelling or sleeping unit, 420.2", "Incidental use, Table 509.1"]
    assert (hours(c), c["required"]["kind"], c["status"]) == (2, fp.BARRIER, held(rd, PASS))


# ---- doors (Table 716.1(2)) ------------------------------------------------------------------------------------------

def test_a_doors_rating_follows_the_kind_of_wall_and_its_hours():
    assert [fp.door_minutes(fp.BARRIER, h * 60, False) for h in (4, 3, 2, 1.5, 1)] == [180, 180, 90, 90, 45]
    assert [fp.door_minutes(fp.PARTITION, h * 60, False) for h in (1, 0.5)] == [45, 20]
    assert [fp.door_minutes(fp.PARTITION, h * 60, True) for h in (1, 0.5)] == [20, 20]
    assert fp.door_minutes(fp.PARTITION, 120, False) is None and fp.door_minutes(fp.BARRIER, 30, False) is None


def test_example_6_a_door_in_an_occupancy_separation():
    a, b = dining(), office()
    w = wall("2 HR")
    c = card(model(a, b, system="None", sides=[(a, b, w)], doors=[door(w, a, b, "1-1/2 hr")]))
    assert c["status"] == PASS and c["door_required"]["text"] == "1½ hr" and [x["section"] for x in c["code"]][-2:] == ["707.6", "716.2.2"]
    assert card(model(a, b, system="None", sides=[(a, b, w)], doors=[door(w, a, b, "1 HR")]))["status"] == FAIL
    w = wall("1 HR")
    assert card(model(a, b, sides=[(a, b, w)], doors=[door(w, a, b, "45 min")]))["status"] == PASS       # S: 1 hour, door 3/4, not 1
    c = card(model(a, b, sides=[(a, b, w)], doors=[door(w, a, b, "20 min")]))
    assert c["status"] == FAIL and c["reason"] == "Door 20 min is rated 20 min, less than the ¾ hr required"


def test_a_door_with_no_rating_or_one_not_read_never_passes():
    a, b = dining(), office()
    w = wall("1 HR")
    for typed, said in ((None, "No Fire Rating is typed"), ("B Label", "can't read"), ("45", "can't read")):
        c = card(model(a, b, sides=[(a, b, w)], doors=[door(w, a, b, typed)]))
        assert c["status"] == NEEDS and said in c["reason"], typed


def test_a_home_beside_a_corridor_never_takes_the_corridor_walls_lower_door():
    a, hall = flat(), room("Corridor", use="corridor", area=300, group="R-2")
    w = wall("1 HR")
    c = card(model(a, hall, approach=None, ctype="VA", sides=[(a, hall, w)], doors=[door(w, a, hall, "20 min")]))
    assert c["status"] == FAIL and c["door_required"]["text"] == "¾ hr" and [x["section"] for x in c["code"]][-2:] == ["708.6", "716.2.2"]
    assert c["door_types_ok"] == [] and c["wall_types_ok"] == []
    c = card(model(a, hall, approach=None, ctype="VA", sides=[(a, hall, w)], doors=[door(w, a, hall, "45 min")]))
    assert c["status"] == PASS
    b = flat("Flat B")
    w2 = wall("1 HR")
    c = card(model(a, b, approach=None, ctype="VA", sides=[(a, b, w2)], doors=[door(w2, a, b, "20 min")]))
    assert c["status"] == FAIL and c["door_required"]["text"] == "¾ hr"


def test_a_door_belongs_to_the_boundary_it_opens_across_and_is_never_dropped():
    a, b, m = dining(), office(), shop()
    w = wall("2 HR")
    lost = {**door(w, a, b, None), "rooms": [a["id"], None]}                 # Revit gives one side only: held to both boundaries
    mine = door(w, a, b, "90 min")
    f = fire(model(a, b, m, system="None", sides=[(a, b, w), (a, m, w)], doors=[mine]))
    by = {c["name"].split(" / ")[1].split(" (")[0]: c for c in f["boundaries"]}
    assert [d["id"] for d in by["Office"]["doors"]] == [mine["id"]] and by["Shop"]["doors"] == []
    f = fire(model(a, b, m, system="None", sides=[(a, b, w), (a, m, w)], doors=[lost]))
    assert all(c["status"] == NEEDS and len(c["doors"]) == 1 for c in f["boundaries"])
    assert all(c["doors"] == [] for c in fire(model(a, b, approach="nonseparated", sides=[(a, b, w)], doors=[mine]))["boundaries"])


# ---- never a false pass ----------------------------------------------------------------------------------------------

def test_the_verdicts_of_the_design():
    a, b = dining(), office()
    need = lambda **kw: card(model(a, b, system="None", **kw))
    assert need(sides=[(a, b)])["reason"] == "No wall found between them"
    assert need(sides=[(a, b, wall(None))])["status"] == NEEDS
    c = need(sides=[(a, b, wall("2"))])
    assert c["status"] == NEEDS and c["reason"] == "Wall 2's Fire Rating reads “2”, which Gordium can't read as hours or minutes"
    c = need(sides=[(a, b, {"id": "sep1", "kind": "line"})])
    assert c["status"] == NEEDS and c["reason"].startswith("No wall here, only a room separation line") and c["walls"][0]["says"] == "No wall"
    assert need(sides=[(a, b, {"id": "cw", "kind": "other"})])["status"] == NEEDS
    assert need(sides=[(a, b, wall("2 HR"), wall("1 HR"))])["status"] == FAIL               # every wall between them, not the best one
    assert need(sides=[(a, b, wall("2 HR"), wall(None))])["status"] == NEEDS
    assert need(sides=[(a, b, wall("2 HR")), (a, b, wall("3 HR"))])["status"] == PASS
    assert card(model(a, b, system=None, sides=[(a, b, wall("4 HR"))]))["status"] == NEEDS
    assert card(model(a, b, system="None", sides=[(a, b, wall("4 HR"))]))["verdict"] == "Passes"


def test_a_wall_named_and_not_read_is_never_a_pass():
    a, b = dining(), office()
    rd = model(a, b, system="None", sides=[(a, b, wall("2 HR"))])
    rd["fire"]["walls"] = []
    assert card(rd)["status"] == NEEDS and "isn't a Revit wall" in card(rd)["reason"]


def test_without_the_models_walls_nothing_is_done():
    a, b = dining(), office()
    rd = model(a, b, sides=[(a, b, wall("1 HR"))])
    assert fire(rd)["done"] and stage1.check(rd)["steps"]["4"] == {"done": True}
    del rd["fire"]
    f = fire(rd)
    assert not f["done"] and f["blockers"] == ["The model's walls, floors and doors weren't read: check again"]
    rd["fire"] = {"problems": ["Walls on Level 2 couldn't be read"], "pairs": []}
    assert not fire(rd)["done"]
    assert not fire(read(facts=facts()))["done"]                                             # no rooms: nothing to pass


def test_a_room_with_no_group_stops_the_page():
    a, b = dining(), room("Mystery", area=100)
    f = fire(model(a, b, sides=[(a, b, wall("4 HR"))]))
    assert not f["done"] and "1 room has no occupancy group (Mystery" in f["blockers"][0] and f["boundaries"] == []


def test_stairs_shafts_and_rooms_with_no_group_needed_are_said_not_checked():
    a, s = office(), room("Stair", use="stair", area=120, group="B")
    v = room("Shaft", use="shaft", area=20, group="none")
    f = fire(model(a, s, v, approach=None, sides=[(a, s, wall(None)), (a, v, wall(None))]))
    assert f["boundaries"] == [] and f["not_checked"][-1].startswith("2 walls or floors next to a stair")
    assert len(f["not_checked"]) == len(tables._read("separations")["not_checked"]) + 1


def test_a_room_above_on_a_floor_not_ticked_is_asked_for():
    a = flat()
    rd = model(a, approach=None, stacks=[(a, {"id": "elsewhere"})])
    c = card(rd)
    assert c["status"] == NEEDS and "isn't ticked" in c["reason"] and not fire(rd)["done"]


def test_marks_are_read_strictly():
    assert fp.marks("incidental:r1=furnace; sprinklers:r1=Yes; unit:r2+r1=No; garage:r1+r3=Yes") == {
        "incidental": {"r1": "furnace"}, "sprinklers": {"r1": "Yes"}, "garage": {}, "unit": {"r1+r2": "No"}, "beside": {}}
    # answers of the older kinds (a garage question about two rooms, a mechanical one of its own) aren't read: asked again
    assert fp.marks("garage:r1=Mechanical; garage:r2=Garage; garage:r3=No; garage:r4=Yes; garage:r5+r6=No; mechanical:r7=Yes")["garage"] == {
        "r1": "Mechanical", "r2": "Garage", "r3": "No"}
    for bad in ("incidental:r1=kiln", "sprinklers:r1=yes", "unit:r1=No", "unit:r1+r1=No", "unit:r1+r2+r3=No", "other:r1=Yes", "incidental:=furnace", "r1=furnace",
                "unit:r1+r2=No; unit:r2+r1=Yes", "incidental:r1=furnace; incidental:r1=boiler"):
        assert fp.marks(bad) == {"incidental": {}, "sprinklers": {}, "garage": {}, "unit": {}, "beside": {}}, bad
    assert fp.write_marks(fp.marks("unit:r2+r1=No;incidental:r1=furnace")) == "incidental:r1=furnace; unit:r1+r2=No"


@pytest.mark.parametrize("action", [{"key": "incidental", "room": "nobody", "value": "furnace"}, {"key": "incidental", "room": "ROOM", "value": "kiln"},
                                    {"key": "sprinklers", "room": "ROOM", "value": "yes"}, {"key": "unit", "rooms": ["ROOM"], "value": "Yes"},
                                    {"key": "unit", "rooms": ["ROOM", "ROOM"], "value": "Yes"}, {"key": "rating", "room": "ROOM", "value": "Yes"},
                                    {"key": "unit", "rooms": ["ROOM", 7], "value": "No"}])
def test_refused(action):
    a = office()
    rd = model(a, approach=None)
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "fire", **{k: (a["id"] if v == "ROOM" else [a["id"] if x == "ROOM" else x for x in v] if isinstance(v, list) else v) for k, v in action.items()}})


def test_types_are_listed_used_first_with_what_is_typed():
    a, b = dining(), office()
    rd = model(a, b, sides=[(a, b, wall("1 HR"))])
    rd["fire"]["wall_types"] = [{"id": "t3", "name": "Zed", "rating": None, "used": 0}, {"id": "t1", "name": "Generic 5\"", "rating": "abc", "used": 12},
                                {"id": "t2", "name": "Alpha 2hr", "rating": "2 HR", "used": 0}]
    got = fire(rd)["wall_types"]
    assert [(t["name"], t["minutes"], t["says"], t["used"]) for t in got] == [("Generic 5\"", None, "“abc”", 12), ("Alpha 2hr", 120, "2 hr", 0), ("Zed", None, "no rating typed", 0)]


# ---- random models: what passes is held to the code's conditions, written again here ---------------------------------

RATINGS = [None, "", "1 HR", "2 HR", "3 HR", "4 HR", "1/2 hr", "45 min", "20 min", "1-1/2 hr", "2", "B", "None", "1 hr or 2", "60"]
ROOMS = [("dining", "A-2"), ("office", "B"), ("retail", "M"), ("dwelling_unit", "R-2"), ("dwelling_sleeping", "R-2"), ("corridor", "B"), ("corridor", "R-2"),
         (None, "H-3"), (None, "I-2"), (None, "S-2"), (None, "S-1"), (None, "U"), (None, "H-1"), (None, None), ("guest_room", "R-1"), (None, "F-1")]


def _random_model(rnd):
    rooms = []
    for i in range(rnd.randint(2, 6)):
        use, group = rnd.choice(ROOMS)
        rooms.append(room(f"Room {i}", use=use if use in tables.uses() else None, area=rnd.choice([80, 400, 1500]), group=group, level=rnd.choice(["L1", "L1", "L2"])))
    sides, stacks, doors = [], [], []
    for a, b in itertools.combinations(rooms, 2):
        if rnd.random() < 0.6:
            if a["level"] == b["level"]:
                between = [rnd.choice([wall(rnd.choice(RATINGS)), wall(rnd.choice(RATINGS)), {"id": f"line{len(sides)}", "kind": "line"}, {"id": f"odd{len(sides)}", "kind": "other"}])
                           for _ in range(rnd.choice([0, 1, 1, 1, 2]))]
                sides.append((a, b, *between))
                doors += [{**door(w, a, b, rnd.choice(RATINGS)), "rooms": rnd.choice([[a["id"], b["id"]], [a["id"], None], []])} for w in between if rnd.random() < 0.4]
            else:
                low, high = (a, b) if a["level"] == "L1" else (b, a)
                stacks.append((low, high, *[{"id": f"f{len(stacks)}{n}", "kind": "floor", "type": "F", "type_id": "f", "rating": rnd.choice(RATINGS)} for n in range(rnd.choice([0, 1, 1, 2]))]))
    said = []
    for r in rooms:
        if rnd.random() < 0.25:
            said.append(f"incidental:{r['id']}={rnd.choice(list(fp.rows()))}")
            if rnd.random() < 0.5:
                said.append(f"sprinklers:{r['id']}={rnd.choice(['Yes', 'No'])}")
    for a, b in itertools.combinations(rooms, 2):
        if rnd.random() < 0.5:
            said.append(f"unit:{a['id']}+{b['id']}={rnd.choice(['Yes', 'No'])}")
        if rnd.random() < 0.5:
            said.append(f"garage:{rnd.choice([a, b])['id']}={rnd.choice(['No', 'Garage', 'Mechanical'])}")
    rd = model(*rooms, approach=rnd.choice([None, "accessory", "nonseparated", "separated"]), main=rnd.choice([None, "B", "A-2"]),
               ctype=rnd.choice([None, "VB", "VA", "IA", "IIB", "IV-HT"]), system=rnd.choice([None, "None", "NFPA 13", "NFPA 13R"]),
               sides=sides, stacks=stacks, doors=doors, said="; ".join(said), units=rnd.choice([None, 1, 3]))
    if rnd.random() < 0.05:
        del rd["fire"]
    return rd, rooms


def _least(rd, a, b, floor):
    """The least rating, in minutes, that the code could ask of the wall or floor between two rooms, written again from
    the code and not from fire_protection: every rule that can apply, each at the least it can come to."""
    f = dict(p.strip().split("=") for p in rd["building"]["facts"].split(";"))
    system, ctype = f.get("sprinkler_system"), f.get("construction_type")
    picks = mixed_use.picks(rd["building"].get("mixed_use"))
    said = fp.marks(rd["building"].get("fire_protection"))
    ga, gb = a["group"], b["group"]
    least = 0
    if ga != gb:
        approaches = {picks.get({"L1": "Level 1", "L2": "Level 2"}[r["level"]], {}).get("approach") for r in (a, b)}
        table = "separated" in approaches or any(g in ("H-2", "H-3", "H-4", "H-5") for g in (ga, gb))
        if table and system is not None:
            cell = mixed_use.separation(ga, gb, system == "NFPA 13")
            least = max(least, 10 ** 6 if cell is None else cell * 60)
    units = ("I-1", "R-1", "R-2", "R-3", "R-4")
    whole = lambda r: r["group"] in units and (r["use"] or "") in [tables.uses()[u].label for u in ("dwelling_unit", "guest_room", "lodging_room") if u in tables.uses()]
    # the building's one dwelling unit (stated, and no more whole-unit rooms than one): rooms of dwelling uses are inside it
    homes_ = [u.label for u in tables.uses().values() if u.table == "dwelling"]
    one = rd["building"].get("dwelling_units") == 1 and sum(r["use"] == tables.uses()["dwelling_unit"].label for r in rd["rooms"]) <= 1
    if one and all((r["use"] or "") in homes_ for r in (a, b)):
        pass
    elif whole(a) or whole(b) or said["unit"].get(fp.pair_key(a["id"], b["id"])) == "Yes" and (ga in units or gb in units):
        half = system == "NFPA 13" and ctype in ("IIB", "IIIB", "VB") and (not floor or (ga in units and gb in units))
        least = max(least, 30 if half or system is None or (system == "NFPA 13" and ctype is None) else 60)
    for r in (a, b):
        row = fp.rows().get(said["incidental"].get(r["id"]))
        if row is None:
            continue
        words = row["protection"]
        has = True if system == "NFPA 13" else {"Yes": True, "No": False}.get(said["sprinklers"].get(r["id"]), False if system == "None" else None)
        if words == "2 hours":
            least = max(least, 120)
        elif words.startswith("2 hours and"):
            least = max(least, 120)
        elif words.startswith("2 hours; or 1 hour and"):
            least = max(least, 60 if has is not False else 120)
        elif words.startswith("1 hour and"):
            least = max(least, 60)
        elif words.startswith("1 hour or"):
            least = max(least, 60 if has is False else 0)
        elif words.startswith("1 hour in Group"):
            least = max(least, 60)
        else:
            least = 10 ** 6                      # NFPA 70's: never a pass
    return least


@pytest.mark.parametrize("seed", range(40))
def test_random_models_never_pass_on_a_rating_missing_unread_or_too_low(seed):
    rnd = random.Random(seed)
    for _ in range(25):
        rd, rooms = _random_model(rnd)
        by = {r["id"]: r for r in rooms}
        got = stage1.check(rd)
        f, mixed = got["fire"], got["mixed"]["levels"]
        if f["done"]:
            assert "fire" in rd and all(r["group"] for r in rooms)
            assert all(c["status"] in (PASS, NONE) for c in f["boundaries"])
            system = dict(p.strip().split("=") for p in rd["building"]["facts"].split(";")).get("sprinkler_system")
            assert not (any((r["group"] or "").startswith("R-") for r in rooms) and system in (None, "None"))
        for c in f["boundaries"]:
            assert c["status"] in fp.VERDICTS and c["verdict"] == fp.VERDICTS[c["status"]] and (c["reason"] is None or c["status"] == NONE and c["reason"].startswith("No rating needed between these groups.")) == (c["status"] in (PASS, NONE))
            if len(c["rooms"]) < 2 or c["status"] not in (PASS, NONE):
                continue
            a, b = by[c["rooms"][0]], by[c["rooms"][1]]
            floor = c["kind"] == "floor"
            least = _least(rd, a, b, floor)
            if a["group"] != b["group"] and c["status"] in (PASS, NONE) and not all(w.startswith("Incidental") for w in c["why"]):
                # two groups side by side, under any approach: nothing passes unless step 03 stands on both rooms' levels
                assert all(l["filter"] == PASS for l in mixed if l["id"] in (a["level"], b["level"])), (seed, c["name"])
            if c["status"] == NONE:
                assert least == 0, (seed, c["name"], c["why"])
                continue
            shown = c["floors"] if floor else c["walls"]
            assert shown and c["required"]["hi"] is not None and c["required"]["hi"] >= least > -1
            for e in shown:
                assert e["kind"] in ("wall", "floor") and fp.rating_minutes(e["rating"]) is not None and fp.rating_minutes(e["rating"]) >= max(least, c["required"]["hi"]), (seed, c["name"], e)
            for d in c["doors"]:
                got = fp.rating_minutes(d["rating"])
                assert got is not None and got >= 20 and got >= c["door_required"]["hi"], (seed, c["name"], d)
            # no door of this boundary's walls was left out
            mine = {w["id"] for w in shown}
            through = [d for d in rd["fire"]["doors"] if d["wall"] in mine and (set(x for x in d["rooms"] if x) in ({a["id"], b["id"]}, set()) or len([x for x in d["rooms"] if x]) < 2)]
            assert {d["id"] for d in through} <= {d["id"] for d in c["doors"]}, (seed, c["name"])


# ---- review round 1 ----------------------------------------------------------------------------------------------------

def test_an_approach_that_waits_on_a_persons_check_in_step_03_gives_nothing():
    """One story split over two levels: step 03 leaves the approach saved to a person's check, so nothing is taken from it."""
    a, b, c = dining(), office(), office("Office 2", level="L2")
    rd = model(a, b, c, approach="nonseparated", sides=[(a, b, wall("4 HR"))])
    rd["building"]["mixed_use"] = "Level 1: approach=nonseparated, story=1; Level 2: approach=nonseparated, story=1"
    assert step3(rd) == "architect_review"
    got = card(rd)
    assert got["status"] == NEEDS and got["reason"].startswith("Settle step 03 for Level 1 first") and not fire(rd)["done"]


@pytest.mark.parametrize("beside", ["stair", "nothing"])
def test_a_marked_room_is_never_left_out(beside):
    """An incinerator room (2 hours and sprinklers, Table 509.1) beside only a stair, or beside nothing found."""
    o, s = office(), room("Stair", use="stair", area=120, group="B")
    sides = [(o, s, wall("1 HR"))] if beside == "stair" else []
    mark = f"incidental:{o['id']}=incinerator"
    f = fire(model(o, s, approach=None, system="None", said=mark, sides=sides))
    c = f["boundaries"][0]
    assert not f["done"] and c["status"] == FAIL and c["why"] == ["Incidental use, Table 509.1"]
    assert "asks for sprinklers in Office" in c["reason"] and "as well as the rating, and it has none" in c["reason"]
    f = fire(model(o, s, approach=None, system="NFPA 13", said=mark, sides=sides))
    c = f["boundaries"][0]
    assert not f["done"] and [x["section"] for x in c["code"]][0] == "509.4"
    if beside == "stair":                       # the wall to the stair is held to the 2 hours
        assert c["status"] == FAIL and c["required"]["hi"] == 120 and c["walls"][0]["minutes"] == 60
        f = fire(model(o, s, approach=None, system="NFPA 13", said=mark, sides=[(o, s, wall("2 HR"))]))
        assert f["done"] and f["boundaries"][0]["status"] == PASS
    else:
        assert c["status"] == NEEDS and c["reason"].startswith("No wall or floor between Office") and "and another room was found" in c["reason"]
    # with no room marked, a wall beside a stair is counted as not checked, as before
    f = fire(model(o, s, approach=None, sides=[(o, s, wall("1 HR"))]))
    assert f["boundaries"] == [] and any("next to a stair" in n for n in f["not_checked"])


@pytest.mark.parametrize("gone", ["pairs", "stacks", "walls", "floors", "doors", "all", "none_values", "problems"])
def test_a_read_with_a_list_missing_stops_the_page(gone):
    a, b = dining(), office()
    rd = model(a, b, approach="nonseparated", sides=[(a, b, wall("1 HR"))])
    assert fire(rd)["done"]
    if gone == "all":
        rd["fire"] = {}
    elif gone == "none_values":
        rd["fire"].update(pairs=None, walls=None)
    elif gone == "problems":
        rd["fire"]["problems"] = "the walls couldn't be read"
    else:
        del rd["fire"][gone]
    f = fire(rd)
    assert not f["done"] and "weren't read as they should be" in f["blockers"][-1]


def test_not_permitted_is_never_worded_as_a_rating():
    a, b = flat(), room("Ward", use="dining", area=900, group="I-2")
    rd = model(a, b, approach="separated", system="None", sides=[(a, b, wall("1 HR"))], doors=[])
    w = rd["fire"]["walls"][0]
    rd["fire"]["doors"] = [door(w, a, b, "45 min")]
    assert mixed_use.separation("R-2", "I-2", False) is None
    c = card(rd)
    assert c["status"] == FAIL and c["doors"]
    assert all(e["reason"].endswith("no rating is enough here") for e in c["walls"] + c["doors"])
    rd["building"]["mixed_use"] = None                                                       # and where the approach isn't picked yet
    c = card(rd)
    assert c["status"] == NEEDS and all(e["reason"].endswith("what is needed here isn't settled yet") for e in c["walls"] + c["doors"])


def test_a_doors_rating_cites_its_table():
    a, b = dining(), office()
    w = wall("2 HR")
    c = card(model(a, b, approach="separated", system="None", sides=[(a, b, w)], doors=[door(w, a, b, "90 min")]))
    assert c["doors"] and [x["section"] for x in c["code"]][-2:] == ["707.6", "716.2.2"]
    assert "Table 716.1(2)" in c["code"][-1]["quote"]
    assert "716.2.2" not in [x["section"] for x in card(model(a, b, approach="separated", system="None", sides=[(a, b, w)]))["code"]]


def test_readings_are_said_as_readings():
    a, f = dining(), flat(area=150)
    c = card(model(a, f, approach="separated", ctype="VB", system="NFPA 13", sides=[(a, f, wall("4 HR"))]))
    assert c["required"]["lo"] == 60 and any(n.startswith("Gordium's reading, to confirm: a unit's wall to another occupancy keeps the full hour") for n in c["notes"])
    assert card(model(a, f, approach="separated", ctype="VB", system="NFPA 13", sides=[(a, f, wall("1/2 HR"))]))["status"] == FAIL
    g = flat("Flat B")
    two = card(model(f, g, approach=None, ctype="VB", system="NFPA 13", sides=[(f, g, wall("1/2 HR"))]))
    assert two["status"] == PASS and not any(n.startswith("Gordium's reading") for n in two["notes"])                  # unit to unit: the exception's own words
    hall = room("Hall", use="corridor", area=200, group="R-2")
    c = card(model(f, hall, approach=None, system="NFPA 13R", sides=[(f, hall, wall("1 HR"))]))
    assert any("a unit's wall to a corridor is held to 420.2" in n for n in c["notes"])


def test_the_types_that_would_do_are_the_checkers_to_say():
    a, b = dining(), office()
    rd = model(a, b, approach="separated", system="None", sides=[(a, b, wall("1 HR"))])
    rd["fire"]["wall_types"] = [{"id": "t1", "name": "One", "rating": "1 HR", "used": 2}, {"id": "t2", "name": "Two", "rating": "2 HR", "used": 0},
                                {"id": "t3", "name": "Odd", "rating": "rated", "used": 0}, {"id": "t4", "name": "Bare", "rating": None, "used": 0}]
    c = card(rd)
    assert c["required"]["hi"] == 120 and c["wall_types_ok"] == ["t2"]


# ---- review round 2 ----------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("openings", [["Windows: Fixed 36 x 48"], ["Rectangular Straight Wall Opening"], "a window", [3]])
def test_a_rated_wall_with_an_opening_that_isnt_a_door_never_passes(openings):
    a, b = dining(), office()
    rd = model(a, b, approach="separated", system="None", sides=[(a, b, wall("2 HR"))])
    assert card(rd)["status"] == PASS and fire(rd)["done"]
    rd["fire"]["walls"][0]["openings"] = openings
    c = card(rd)
    assert c["status"] == NEEDS and not fire(rd)["done"]
    if not isinstance(openings, list):          # not a list at all: the wall isn't taken as read, and the page stops
        assert "weren't read as they should be" in fire(rd)["blockers"][-1]
        return
    assert "has an opening that isn't a door (" in c["reason"] and "707.6" in [x["section"] for x in c["code"]]
    if isinstance(openings, list) and isinstance(openings[0], str):
        assert openings[0] in c["reason"]
    rd["fire"]["walls"][0]["openings"] = []
    assert card(rd)["status"] == PASS
    # where no rating is asked, an opening asks nothing
    rd = model(a, b, approach="nonseparated", sides=[(a, b, wall(None, openings=["Windows: Fixed"]))])
    assert card(rd)["status"] == NONE


def test_no_rating_needed_between_groups_says_fire_areas_arent_checked_on_the_card():
    a, s = office(), room("Store", use="retail", area=800, group="S-1")
    assert mixed_use.separation("B", "S-1", True) == 0
    c = card(model(a, s, approach="separated", sides=[(a, s, wall(None))]))
    assert c["status"] == NONE and "Fire areas aren't checked here" in c["reason"]


@pytest.mark.parametrize("key,bad", [("doors", ["junk"]), ("doors", [5]), ("doors", [{"id": "d", "wall": None, "rating": None}]), ("doors", [{"id": "d", "wall": "w", "rooms": "x"}]),
                                     ("wall_types", 5), ("door_types", [{"id": "x", "name": 3}]), ("wall_types", ["x"]), ("mark", 5)])
def test_a_door_type_or_mark_that_isnt_as_it_should_be_stops_the_page_and_never_breaks_it(key, bad):
    a, b = dining(), office()
    rd = model(a, b, approach="separated", system="None", sides=[(a, b, wall("2 HR"))])
    assert fire(rd)["done"]
    if key == "mark":
        rd["building"]["fire_protection"] = bad
    else:
        rd["fire"][key] = bad
    f = fire(rd)
    assert not f["done"] and "weren't read as they should be" in f["blockers"][-1]


def test_a_rating_under_what_is_asked_for_certain_says_so_though_more_may_be_asked():
    f, g = flat(), flat("Flat B")                # 420.2's hour for certain, and a Table 509.1 row sent to NFPA 70 on top
    c = card(model(f, g, approach=None, ctype="VA", sides=[(f, g, wall("1/2 hr"))], said=f"incidental:{g['id']}=electrical"))
    assert c["status"] == FAIL and c["required"]["lo"] == 60 and c["required"]["hi"] is None
    assert "less than the 1 hr required" in c["walls"][0]["reason"]



# ---- review round 3 ----------------------------------------------------------------------------------------------------



@pytest.mark.parametrize("change", [{"kind": "x"}, {"openings": None}, {"kind": None}])
def test_a_wall_entry_of_no_known_kind_or_with_no_openings_list_stops_the_page(change):
    a, b = flat(), flat("Flat B")
    rd = model(a, b, approach=None, sides=[(a, b, wall("1 HR"))])
    assert fire(rd)["done"]
    rd["fire"]["walls"][0].update(change)
    f = fire(rd)
    assert not f["done"] and "weren't read as they should be" in f["blockers"][-1]


# ---- mechanical-access parking garages, 406.6.4.1 --------------------------------------------------------------------



def test_the_mechanical_garage_rule_is_the_codes():
    q = fp.quote("406.6.4.1")
    assert "not less than 2-hour fire barriers" in q and "not less than 2-hour horizontal" in q and "other occupancies and accessory uses" in q
    assert fp._t()["mechanical_garage_hours"] == 2 and fp._t()["mechanical_garage_group"] == "S-2"


# ---- garages: one question a room, three answers (406.3.2, 406.6.4.1, Table 508.4 note c) -------------------------------

def says(rd, room_, value):
    rd["building"]["fire_protection"] = actions.writes(rd, {"do": "fire", "key": "garage", "rooms": [room_["id"]], "value": value})["writes"][0]["text"]
    return rd


@pytest.mark.parametrize("approach", ["separated", "nonseparated"])
def test_a_group_s2_room_is_asked_once_before_anything_beside_it_passes(approach):
    """406.6.4.1: a mechanical-access enclosed parking garage is 2 hours from every other occupancy, whatever Table 508.4 says."""
    o, s_, p = office(area=100), shop(area=100), room("Parking", use="parking", area=100, group="S-2")
    rd = model(o, s_, p, approach=approach, sides=[(o, p, wall("1 HR")), (s_, p, wall("1 HR"))])
    assert step3(rd) == PASS and mixed_use.separation("B", "S-2", True) == 1
    for c in fire(rd)["boundaries"]:
        assert c["status"] == NEEDS and f"Say whether {c['name'].split(' / ')[-1] if False else 'Parking'}" in c["reason"]
        assert [(x["key"], x["rooms"], x["value"], len(x["options"])) for x in c["asks"]] == [("garage", [p["id"]], None, 3)]
        assert "406.6.4.1" in [x["section"] for x in c["code"]]
    says(rd, p, "Mechanical")                                                                    # one answer serves every wall of the room
    assert rd["building"]["fire_protection"] == f"garage:{p['id']}=Mechanical"
    for c in fire(rd)["boundaries"]:
        assert c["status"] == FAIL and c["required"]["lo"] == c["required"]["hi"] == 120 and c["required"]["kind"] == fp.BARRIER
        assert ("garage", "Mechanical") in [(x["key"], x["value"]) for x in c["asks"]]
    two = model(o, p, approach=approach, sides=[(o, p, wall("2 HR"))], said=rd["building"]["fire_protection"])
    assert card(two)["status"] == held(two, PASS) and "Mechanical-access parking garage, 406.6.4.1" in card(two)["why"]
    for value in ("No", "Garage"):                                                               # the table stands, and the answer shows
        says(rd, p, value)
        for c in fire(rd)["boundaries"]:
            assert c["status"] == (PASS if approach == "separated" else NONE) and c["required"]["hi"] == (60 if approach == "separated" else 0)
            assert ("garage", value) in [(x["key"], x["value"]) for x in c["asks"]]
    for bad in ({"rooms": [p["id"], o["id"]], "value": "No"}, {"rooms": [p["id"]], "value": "Yes"}):
        with pytest.raises(ValueError):
            actions.writes(rd, {"do": "fire", "key": "garage", **bad})
    twin = room("Parking 2", use="parking", area=1500, group="S-2")                              # two Group S-2 rooms: one occupancy
    assert fire(model(p, twin, approach=None, sides=[(p, twin, wall(None))]))["boundaries"] == []


@pytest.mark.parametrize("approach", ["separated", "nonseparated"])
@pytest.mark.parametrize("group,rating,door_rating", [("U", "1/2 hr", "20 min"), ("U", "4 HR", "3 HR"), ("S-2", "1/2 hr", "20 min"), ("S-2", "4 HR", "3 HR")])
def test_a_home_beside_a_garage_has_one_question_and_never_passes_or_fails_on_the_hour_until_it_is_no_garage(approach, group, rating, door_rating):
    """406.3.2 speaks of private garages and dwelling units itself (Table 508.4 note c): a person's check."""
    h, g = room("House", use="dwelling_unit", area=1800, group="R-3"), room("Garage", use="parking", area=150, group=group)
    w = wall(rating)
    rd = model(h, g, approach=approach, system="NFPA 13", sides=[(h, g, w)], doors=[door(w, h, g, door_rating)])
    c = card(rd)
    assert c["status"] == NEEDS and [x["key"] for x in c["asks"]] == ["garage"]
    assert "beside a Group S-2 or U room" in " ".join(c["why"]) and "a garage," not in " ".join(c["why"])
    c = card(says(rd, g, "Garage"))
    assert c["status"] == NEEDS and [(x["key"], x["value"]) for x in c["asks"]] == [("garage", "Garage")]
    assert "beside a garage" in " ".join(c["why"]) and "Table 508.4" in [x["section"] for x in c["code"]]
    assert step3(rd) == PASS
    c = card(says(rd, g, "Mechanical"))                                                          # 2 hours, and the answers don't fight
    assert c["required"]["lo"] == c["required"]["hi"] == 120 and c["status"] == (FAIL if rating == "1/2 hr" else PASS)
    assert [x["key"] for x in c["asks"]] == ["garage"]
    c = card(says(rd, g, "No"))                                                                  # not a garage: 420.2's hour, and the table as separated
    table = mixed_use.separation("R-3", group, True) * 60 if approach == "separated" else 0
    assert c["required"]["lo"] == c["required"]["hi"] == max(60, table) and c["status"] == (FAIL if rating == "1/2 hr" else PASS)
    assert ("garage", "No") in [(x["key"], x["value"]) for x in c["asks"]]
    rd["building"]["fire_protection"] = f"garage:{fp.pair_key(h['id'], g['id'])}=No; mechanical:{g['id']}=No"     # the older answers: asked again
    assert card(rd)["status"] == NEEDS and card(rd)["asks"][0]["value"] is None


def test_the_units_edge_can_still_be_said_beside_a_garage():
    a, g = room("Lobby", area=300, group="R-2"), room("Parking", area=3000, group="S-2")
    c = card(model(a, g, approach="nonseparated", sides=[(a, g, wall("2 HR"))], said=f"garage:{g['id']}=Garage"))
    assert c["status"] == NEEDS and sorted(x["key"] for x in c["asks"]) == ["garage", "unit"]
    assert "A private garage beside a home follows 406.3.2" in c["reason"]


# ---- review of the stacked steps ---------------------------------------------------------------------------------------

@pytest.mark.parametrize("case", ["elsewhere", "not_enclosed", "stated_units", "unread_level"])
@pytest.mark.parametrize("system", ["None", None])
def test_homes_anywhere_in_the_building_with_no_sprinklers_never_pass(case, system):
    """420.4, 903.2.8: the homes may be on a floor not ticked, in a room not enclosed, or only stated."""
    a, b = office("Office A"), office("Office B")
    rooms = [a, b]
    if case == "not_enclosed":
        rooms.append({**flat(), "state": "not_enclosed"})
    rd = model(*rooms, approach=None, system=system, units=3 if case == "stated_units" else None, sides=[(a, b, wall(None))])
    rd["groups_elsewhere"] = []
    assert fire(rd)["done"] or case in ("not_enclosed", "stated_units")
    if case == "elsewhere":
        rd["groups_elsewhere"] = [{"level": "Level 3", "group": "R-2", "area_sf": 900}]
    if case == "unread_level":
        del rd["groups_elsewhere"]
        rd["unread_levels"] = ["Level 3"]
    f = fire(rd)
    assert not f["done"] and any("420.4" in x for x in f["fails"] + f["blockers"])
    if case != "unread_level":
        assert bool(f["fails"]) == (system == "None") and [c["section"] for c in f["code"]["sprinklers"]][:1] == ["420.4"]
    rd["building"]["facts"] = rd["building"].get("facts")                                        # and with NFPA 13 nothing of it blocks
    assert not any("420.4" in x for x in (lambda g: g["fails"] + g["blockers"])(fire(
        {**rd, "building": {**rd["building"], **model(a, system="NFPA 13")["building"], "dwelling_units": rd["building"].get("dwelling_units")}})))


def test_a_separated_approach_that_step_03_fails_gives_no_pass_though_the_hours_show():
    a, b = dining(), office()
    a["area_sf"] = b["area_sf"] = 30000
    rd = model(a, b, approach="separated", sides=[(a, b, wall("2 HR"))])
    assert step3(rd) == FAIL
    c = card(rd)
    assert c["status"] == NEEDS and c["reason"].startswith("See step 03") and c["required"]["hi"] == 60 and not fire(rd)["done"]


def test_step_04_is_done_only_when_the_steps_it_stands_on_are():
    a, b = office("Office A"), office("Office B")
    rd = model(a, b, approach=None, sides=[(a, b, wall(None))])
    got = stage1.check(rd)
    below = all(got["steps"][n]["done"] for n in "123")
    assert got["fire"]["alone"] and got["steps"]["4"]["done"] == got["fire"]["done"] == below
    if not below:
        assert "this step stands on" in got["fire"]["blockers"][-1]
    rd["unread_levels"] = ["Level 3"]                                                             # step 03 waits: another level may hold another group
    got = stage1.check(rd)
    assert not got["steps"]["3"]["done"] and not got["steps"]["4"]["done"] and "03" in got["fire"]["blockers"][-1]


@pytest.mark.parametrize("kind", ["wall", "floor"])
def test_a_units_wall_or_floor_to_a_room_with_no_group_needed_is_a_persons_check(kind):
    f_, n = flat("Flat A"), room("Loft", area=200, group="none", level="L2" if kind == "floor" else "L1")
    rd = model(f_, n, approach=None, **({"sides": [(f_, n, wall(None))]} if kind == "wall" else {"stacks": [(f_, n, {"id": "f1", "kind": "floor", "type": "F", "type_id": "ft", "rating": None})]}))
    f = fire(rd)
    assert not f["done"] and len(between(f)) == 1
    c = between(f)[0]
    assert c["status"] == NEEDS and "has no occupancy group" in c["reason"] and ("420.2" if kind == "wall" else "420.3") in c["reason"]
    o = office()                                                                                  # beside an office it is still left out, and counted
    f = fire(model(o, n, approach=None, sides=[(o, n, wall(None))]))
    assert f["boundaries"] == [] and any("no group needed" in x for x in f["not_checked"])


def test_an_area_of_true_is_no_area():
    r = dining()
    r["area_sf"] = True
    rd = model(r, approach=None)
    assert stage1.R(rd["rooms"][0], None, None, {}).area is None


# ---- a room no room was found beside ----------------------------------------------------------------------------------

def test_a_room_with_no_neighbour_found_is_asked_about_never_done():
    a, b, c = office("Office A"), office("Office B"), office("Office C")
    rd = model(a, b, c, approach=None, sides=[(a, b, wall(None))])
    assert list(beside(rd)) == ["Office C"] and not fire(rd)["done"]
    q = beside(rd)["Office C"]
    assert q["status"] == NEEDS and "No room was found beside Office C" in q["reason"] and q["asks"][0]["key"] == "beside"
    wrote = actions.writes(rd, {"do": "fire", "key": "beside", "rooms": q["asks"][0]["rooms"], "value": "No"})
    rd["building"]["fire_protection"] = wrote["writes"][0]["text"]
    assert beside(rd)["Office C"]["status"] == NONE and beside(rd)["Office C"]["asks"][0]["value"] == "No" and fire(rd)["done"]
    rd["building"]["fire_protection"] = f"beside:{c['id']}=Yes"                                   # one is there: its wall was never read
    assert beside(rd)["Office C"]["status"] == NEEDS and not fire(rd)["done"]
    rd["fire"]["pairs"].append({"a": b["id"], "b": c["id"], "between": [rd["fire"]["walls"][0]["id"]]})
    assert beside(rd) == {} and fire(rd)["done"]


def test_a_neighbour_on_another_floor_doesnt_stand_for_those_of_its_own():
    """Europa: a first-floor shop paired with the basement alone, its neighbours on the first floor missed."""
    a, b, c, low = office("Office A"), office("Office B"), office("Office C"), office("Cellar", level="L2")
    rd = model(a, b, c, low, approach=None, sides=[(a, b, wall(None)), (c, low, wall(None))])
    assert list(beside(rd)) == ["Office C"]                                                       # the cellar has no other room on its floor: its neighbour is found


def test_the_only_room_read_is_not_asked_about_unless_a_floor_isnt_ticked():
    rd = model(office(), approach=None)
    assert beside(rd) == {} and fire(rd)["done"]
    rd["unread_levels"] = ["Level 3"]
    assert list(beside(rd)) == ["Office"]


def test_a_stair_or_a_room_with_no_group_is_not_asked_about_and_a_marked_room_is_said_once():
    a, b, s, f_ = office("Office A"), office("Office B"), room("Stair", use="stair", area=100, group="B"), office("Furnace")
    rd = model(a, b, s, f_, approach=None, sides=[(a, b, wall(None))], said=f"incidental:{f_['id']}=furnace")
    assert beside(rd) == {} and [c["id"] for c in fire(rd)["boundaries"]].count(f"room:{f_['id']}") == 1


def test_yes_to_a_room_beside_it_is_settled_by_naming_the_room_never_by_itself():
    """Review of the stack, round 2 (8): "Yes" alone stays a person's check; naming the room makes the wall between them
    an ordinary card with no wall read, which never passes where the code asks a rating of it."""
    a, b, c = office("Office A"), office("Office B"), dining()
    rd = model(a, b, c, approach="separated", system="None", sides=[(a, b, wall(None))])
    q = beside(rd)["Dining"]
    assert [o["value"] for o in q["asks"][0]["options"]] == ["No", *sorted([a["id"], b["id"]], key=lambda i: {a["id"]: "A", b["id"]: "B"}[i]), "Yes"]
    say = lambda value: rd["building"].__setitem__("fire_protection", actions.writes(
        rd, {"do": "fire", "key": "beside", "rooms": [c["id"]], "value": value})["writes"][0]["text"])
    say("Yes")
    q = beside(rd)["Dining"]
    assert q["status"] == NEEDS and "isn't listed" in q["reason"] and not fire(rd)["done"]
    say(b["id"])                                                    # the dining room is beside Office B: Table 508.4 asks hours of that wall
    assert "Dining" not in beside(rd)
    wall_ = next(x for x in fire(rd)["boundaries"] if set(x["rooms"]) == {b["id"], c["id"]})
    assert wall_["status"] == NEEDS and wall_["reason"] == "No wall found between them" and wall_["required"]["hi"] > 0 and not fire(rd)["done"]
    assert wall_["asks"][-1]["key"] == "beside" and wall_["asks"][-1]["value"] == b["id"]          # and it can be answered again
    say(None)
    assert beside(rd)["Dining"]["asks"][0]["value"] is None
    d = office("Office D")                                          # a room of the same group: the code asks nothing between them
    rd = model(a, b, d, approach=None, sides=[(a, b, wall(None))])
    rd["building"]["fire_protection"] = f"beside:{d['id']}={b['id']}"
    q = beside(rd)["Office D"]
    assert q["status"] == NONE and "asks nothing of the wall between them" in q["reason"] and fire(rd)["done"]
    rd["building"]["fire_protection"] = f"beside:{d['id']}=a room that is gone"          # a name that isn't a room: asked again
    assert beside(rd)["Office D"]["status"] == NEEDS and beside(rd)["Office D"]["asks"][0]["value"] is None
    with pytest.raises(Exception):
        actions.writes(rd, {"do": "fire", "key": "beside", "rooms": [d["id"]], "value": d["id"]})



def test_a_room_named_as_beside_stays_until_the_read_finds_that_room():
    """The architect named Office B as sharing a wall with the Dining room. A later read that finds Office A beside the
    Dining room, but still not Office B, keeps the Dining / Office B card: that wall is never dropped unchecked."""
    a, b, c = office("Office A"), office("Office B"), dining()
    for sides in ([(a, b, wall(None))], [(a, b, wall(None)), (a, c, wall("3 HR"))]):
        rd = model(a, b, c, approach="separated", system="None", sides=sides)
        rd["building"]["fire_protection"] = f"beside:{c['id']}={b['id']}"
        f = fire(rd)
        assert not f["done"] and any(c["name"] in x["name"] and b["name"] in x["name"] for x in f["boundaries"])



def test_a_room_named_as_beside_that_is_gone_is_said():
    """The room named was taken out of the model: the question comes back, saying why, and never passes."""
    a, c = office("Office A"), dining()
    rd = model(a, c, approach="separated", system="None", sides=[])
    rd["building"]["fire_protection"] = f"beside:{c['id']}=gone"
    card = next(x for x in fire(rd)["boundaries"] if x["id"] == f"beside:{c['id']}")
    assert card["status"] != "pass" and any("isn't placed on this floor" in n for n in card["notes"])

