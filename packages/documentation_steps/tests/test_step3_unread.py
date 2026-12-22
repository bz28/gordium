"""Step 03 never passes over rooms it knows nothing of: a placed room with no approved group, or a floor whose rooms are all
in another phase (live Revit runs, 2026-12-21: 385 Rhode Island's shops under a home, 422 Auburn's second floor)."""
import random

import pytest
from documentation_steps import actions, mixed_use, stage1
from documentation_steps.finding import NEEDS, PASS
from steps_model import read, room

ONE = "governing_code=Building Code; construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20"
TWO = ONE.replace("grade=1", "grade=2")


def shops(n, **more):
    return [room(f"Shop {i}", number=str(i), use="retail", area=100, **more) for i in range(1, n + 1)]


def model(*rooms, facts=ONE, mixed="Level 1: story=1; Level 2: story=2"):
    rd = read(*rooms, facts=facts)
    for l in rd["levels"]:
        l["floor_sf"] = sum(r["area_sf"] or 0 for r in rooms if r["level"] == l["id"]) or None
    rd["building"]["mixed_use"] = mixed
    return rd


def step3(rd):
    a = stage1.check(rd)
    return a["steps"]["3"]["done"], {c["name"]: c for c in a["mixed"]["levels"]}


def home(**more):
    return room("Flat", use="dwelling_unit", area=1000, group="R-3", **more)


def test_shops_with_no_group_under_a_home_are_never_one_group_in_the_building():
    done, c = step3(model(*shops(3), home(level="L2"), facts=TWO))
    assert not done
    assert c["Level 1"]["filter"] == NEEDS and c["Level 1"]["reason"] == "3 rooms have no occupancy group (Shop 1 (1), Shop 2 (2), Shop 3 (3)): see step 02"
    assert c["Level 2"]["filter"] == NEEDS and "Level 1 (Shop 1 (1), Shop 2 (2), Shop 3 (3))" in c["Level 2"]["reason"]
    done, c = step3(model(*shops(5), home()))
    assert "5 rooms have no occupancy group (Shop 1 (1), Shop 2 (2), Shop 3 (3) and 2 more)" in c["Level 1"]["reason"]


@pytest.mark.parametrize("approach", mixed_use.APPROACHES)
def test_a_saved_approach_never_passes_with_a_room_with_no_group(approach):
    rooms = [room("Office", use="office", area=1900, group="B"), room("Store", use="retail", area=100, group="M")]
    mixed = f"Level 1: story=1, approach={approach}"
    done, c = step3(model(*rooms, mixed=mixed))
    assert done and c["Level 1"]["filter"] == PASS
    done, c = step3(model(*rooms, room("Kitchen", use="commercial_kitchen", area=100), mixed=mixed))
    assert not done and c["Level 1"]["filter"] == NEEDS and "Kitchen" in c["Level 1"]["reason"]


def test_a_room_approved_as_needing_no_group_doesnt_hold_the_story_but_unknown_text_and_an_open_room_do():
    assert step3(model(home(), room("Hall", use="corridor", area=80, group="none")))[0]
    assert not step3(model(home(), room("Hall", use="corridor", area=80, group="n/a")))[0]
    assert not step3(model(home(), room("Shop", use="retail", state="not_enclosed", area=None)))[0]


def test_a_room_with_no_group_on_a_floor_not_ticked_holds_the_building():
    rd = model(home())
    rd["unread_levels"] = ["Level 3"]
    rd["groups_elsewhere"] = [{"level": "Level 3", "room": "Flat (301)", "group": "R-3", "area_sf": 400}, {"level": "Level 3", "room": "Shop (302)", "group": None, "area_sf": 400}]
    done, c = step3(rd)
    assert not done and "Level 3 (Shop (302))" in c["Level 1"]["reason"] and "tick the floor plan of Level 3" in c["Level 1"]["reason"]


# ---- a floor whose rooms are all in another phase ---------------------------------------------------------------------------

def phased(*rooms, levels=(("Level 1", 5), ("Second Floor", 10)), **more):
    rd = model(*(rooms or [home()]), **more)
    rd["elsewhere"] = [{"phase": "Existing", "rooms": sum(n for _, n in levels), "levels": [{"level": l, "rooms": n} for l, n in levels]}]
    return rd


def click(rd, value, level="other_phase:Second Floor"):
    got = actions.writes(rd, {"do": "mixed", "level": level, "key": "rooms", "value": value})
    rd["building"]["mixed_use"] = got["writes"][0]["text"]
    return rd


def test_a_floor_with_rooms_only_in_another_phase_is_named_until_answered():
    rd = phased()
    done, c = step3(rd)
    assert not done and set(c) == {"Level 1", "Second Floor"}              # Level 1 has a room in the phase read: not asked
    second = c["Second Floor"]
    assert second["filter"] == NEEDS and "10 in phase Existing, none in New Construction" in second["reason"]
    assert second["other_phase"] == {"text": "No occupied rooms on this floor in the finished building", "confirmed": False}
    assert c["Level 1"]["filter"] == NEEDS and "Second Floor" in c["Level 1"]["reason"]
    done, c = step3(click(rd, "none"))
    assert done and c["Second Floor"]["other_phase"]["confirmed"] and c["Level 1"]["filter"] == PASS
    assert mixed_use.picks(rd["building"]["mixed_use"])["Level 1"] == {"story": 1}                   # the other answers stay
    actions_ = actions.writes(rd, {"do": "mixed", "level": "L1", "key": "story", "value": "1"})      # and this one, on another click
    assert "Second Floor: rooms=none" in actions_["writes"][0]["text"]
    assert not step3(click(rd, None))[0]


def test_what_other_steps_read():
    rd = phased()
    [p] = mixed_use.other_phase_levels(rd)
    assert (p["level"], p["rooms"], p["answered"]) == ("Second Floor", 10, False)
    assert mixed_use.other_phase_open(rd)
    assert mixed_use.other_phase_levels(click(rd, "none"))[0]["answered"] and not mixed_use.other_phase_open(rd)
    for more in ({"unread_levels": ["Second Floor"]}, {"groups_elsewhere": [{"level": "Second Floor", "group": "R-3", "area_sf": 9}]}):
        assert mixed_use.other_phase_levels({**phased(), **more}) == []     # it has rooms in the phase read: its plan is ticked instead
    assert mixed_use.other_phase_levels(read()) == [] and not mixed_use.other_phase_open(read())


def test_an_older_read_that_doesnt_say_the_levels_asks_for_another_check():
    rd = phased()
    del rd["elsewhere"][0]["levels"]
    assert mixed_use.other_phase_levels(rd) is None and mixed_use.other_phase_open(rd)
    done, c = step3(rd)
    assert not done and c["Level 1"]["filter"] == NEEDS and "Check again" in c["Level 1"]["reason"]


def test_an_answer_two_levels_would_share_is_neithers():
    rd = phased(levels=(("Second:Floor", 2), ("Second Floor", 10)), mixed="Second Floor: rooms=none; Level 1: story=1")
    done, c = step3(rd)
    assert not done and all("rename" in c[n]["reason"] for n in ("Second:Floor", "Second Floor"))


def test_only_the_one_answer_is_taken():
    for level, value in (("other_phase:Second Floor", "yes"), ("L1", "none"), ("other_phase:Attic", "none")):
        with pytest.raises(ValueError):
            click(phased(), value, level)


def test_no_rooms_in_the_phase_read_is_never_done():
    rd = click(phased(room("Lost", state="not_placed", level=None, area=None), levels=(("Second Floor", 10),)), "none")
    assert not step3(rd)[0]


def test_random_buildings_never_pass_over_a_room_with_no_group_or_a_floor_of_another_phase():
    rnd, passed = random.Random(3), 0
    for _ in range(1500):
        rooms = [room("R", use="office", area=500, group=rnd.choice(["B", "B", "B", "B", "none", "M", None, "x"]), level=rnd.choice(["L1", "L2"]),
                      state=rnd.choice(["placed"] * 9 + ["not_enclosed"])) for _ in range(rnd.randint(1, 4))]
        ways = rnd.choice(["", ", approach=nonseparated", ", approach=separated"])
        rd = model(*rooms, facts=TWO, mixed=f"Level 1: story=1{ways}; Level 2: story=2{ways}" + rnd.choice(["", "; Attic: rooms=none"]))
        if rnd.random() < 0.4:
            rd["elsewhere"] = [{"phase": "Existing", "rooms": 2, "levels": [{"level": "Attic", "rooms": 2}]}]
        if rnd.random() < 0.4:
            rd["unread_levels"], rd["groups_elsewhere"] = ["Level 3"], rnd.choice([[], [{"level": "Level 3", "group": g, "area_sf": 50} for g in rnd.choices(["B", None, "none"], k=2)]])
        done, c = step3(rd)
        away = rd.get("groups_elsewhere")
        blank = any(r["group"] in (None, "x") for r in rooms) or away == [] or any(e["group"] is None for e in away or [])
        open_ = rd.get("elsewhere") and "rooms=none" not in rd["building"]["mixed_use"]
        if blank or open_:
            assert not done and all(x["filter"] != PASS for x in c.values() if "other_phase" not in x), rd
        passed += done
    assert passed > 50
