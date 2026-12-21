"""Step 03, Check mixed uses: the tables are the rulebook's, the arithmetic is shown, and nothing passes that isn't known."""
import ast
import re
from pathlib import Path

import pytest
import yaml
from documentation_steps import actions, mixed_use, stage1, tables
from documentation_steps.finding import ARCHITECT, FAIL, NEEDS, PASS
from steps_model import read, room

REPO = Path(__file__).resolve().parents[3]
BEN_TESTS = REPO / "packages/rule_format/tests/test_ny_building_chapter_5.py"
CHAPTER_5 = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general/chapter_05.yaml"
VB_NONE = "governing_code=Building Code; construction_type=VB; sprinkler_system=None; stories_above_grade=1; building_height_ft=20"
IIA_13 = "construction_type=IIA; sprinkler_system=NFPA 13; stories_above_grade=2; building_height_ft=30"


def test_tables_are_the_rulebooks_own():
    """Tables 504.3, 504.4 and 506.2 are the cells the Building Code rulebook's tests type from the page images."""
    ben = {n.targets[0].id: ast.literal_eval(n.value) for n in ast.parse(BEN_TESTS.read_text(encoding="utf-8")).body
           if isinstance(n, ast.Assign) and isinstance(n.targets[0], ast.Name) and n.targets[0].id.startswith(("TABLE_", "TYPES"))}
    mine = tables._read("heights_areas")
    assert mine["types"] == ben["TYPES"]
    assert mine["height_504_3"] == ben["TABLE_504_3"]
    assert mine["stories_504_4"] == ben["TABLE_504_4"]
    assert mine["area_506_2"] == ben["TABLE_506_2"]


def plain(s):
    return re.sub(r"[^a-z0-9.]+", "", s.lower().replace("- ", ""))


def test_chapter_5_quotes_are_the_rulebooks_words():
    """504's and 506's words as the rulebook quotes them (508's are read from the code in test_quotes)."""
    rules = yaml.safe_load(CHAPTER_5.read_text(encoding="utf-8"))
    rules = rules if isinstance(rules, list) else [r for v in rules.values() if isinstance(v, list) for r in v]
    quoted = plain(" ".join(s.get("quote", "") for r in rules if isinstance(r, dict) for s in r.get("sources") or [] if isinstance(s, dict)))
    for section, words in tables._read("heights_areas")["quotes"].items():
        if section.startswith(("504", "506")):
            assert plain(words) in quoted, section


def test_separation_reads_both_ways():
    assert mixed_use.separation("A-2", "M", True) == 1 and mixed_use.separation("M", "A-2", False) == 2
    assert mixed_use.separation("B", "M", True) == 0                    # same row: no separation
    assert mixed_use.separation("R-2", "H-2", False) is None            # not permitted
    assert mixed_use.separation("A-2", "F-2", False) == 1 and mixed_use.separation("A-2", "F-2", True) == 0
    assert mixed_use.separation("H-3", "H-4", True) == 1


def test_area_columns():
    b = {"construction_type": "VB", "sprinkler_system": "None", "stories_above_grade": 2}
    assert mixed_use.allowed_area("A-2", b) == 6000
    assert mixed_use.allowed_area("A-2", {**b, "sprinkler_system": "NFPA 13"}) == 18000       # SM: more than one story
    assert mixed_use.allowed_area("A-2", {**b, "sprinkler_system": "NFPA 13", "stories_above_grade": 1}) == 24000
    assert mixed_use.allowed_area("A-2", {**b, "sprinkler_system": "NFPA 13R"}) == 6000       # no S13R column: NS
    assert mixed_use.allowed_area("R-2", {**b, "sprinkler_system": "NFPA 13R"}) == 7000
    assert mixed_use.allowed_area("H-1", b) is None                                            # NP in VB
    assert mixed_use.allowed_stories("I-1", b) == 2 and mixed_use.allowed_height("A-2", b) == 40


def numbered(mixed, names=("Level 1", "Level 2")):
    """The story of each level, as the architect gives it, unless the test says otherwise."""
    got = mixed_use.picks(mixed)
    for i, name in enumerate(names, 1):
        got.setdefault(name, {}).setdefault("story", i)
    return mixed_use.write_picks(got)


def story(*rooms, facts=VB_NONE, mixed=None, floor=None, number=True):
    if facts and "stories_above_grade=2" in facts and not any(r["level"] == "L2" for r in rooms):
        rooms += (room("Shaft", use="shaft", area=1, group="none", level="L2"),)     # the story above, read: no group
    rd = read(*rooms, facts=facts)
    two_levels = any(r["level"] == "L2" for r in rooms)
    rd["building"]["mixed_use"] = numbered(mixed, ("Level 1", "Level 2") if two_levels else ("Level 1",)) if number else mixed
    if floor is not None:
        rd["levels"][0]["floor_sf"] = floor
    return rd, stage1.check(rd)["mixed"]["levels"][0]


def restaurant(dining=2430, shop=530, flat=160):
    return (room("Dining", use="dining", area=dining, group="A-2"), room("Shop", use="retail", area=shop, group="M"),
            room("Flat", use="dwelling_unit", area=flat, group="R-2"))


def test_the_drafts_example_shows_its_math():
    rd, c = story(*restaurant(), floor=3120)
    acc, non, sep = c["approaches"]
    assert c["main"] == "A-2" and [g["group"] for g in c["groups"]] == ["A-2", "M", "R-2"]
    assert "690 ÷ 3,120 = 0.22; 0.22 > 0.10" in acc["math"]
    assert not acc["passes"]
    assert "3,120 ÷ 6,000 = 0.52; 0.52 ≤ 1.00" in non["math"]
    assert "Sum: 0.49 ≤ 1.00" in sep["math"] and "M: 530 ÷ 9,000 = 0.06" in sep["math"]
    # R-2 in a building with no sprinklers: 504.4 note d, a person's check in all three, never a pass
    assert [a["status"] for a in (acc, non, sep)] == ["fail", "review", "review"]
    assert all(any("note d" in n for n in a["notes"]) for a in (acc, non, sep))
    assert c["filter"] == ARCHITECT and c["reason"].startswith("None passes outright")


def test_accessory_passes_when_small_and_is_picked():
    rooms = (room("Office", use="office", area=1900, group="B"), room("Store", use="retail", area=100, group="M"))
    rd, c = story(*rooms, facts=IIA_13, floor=2000)
    assert [a["passes"] for a in c["approaches"]] == [True, True, True]
    assert c["filter"] == ARCHITECT
    got = actions.writes(rd, {"do": "mixed", "level": "L1", "key": "approach", "value": "accessory"})
    assert got["writes"] == [{"element": "project", "mark": "mixed_use", "text": "Level 1: approach=accessory, story=1; Level 2: story=2"}]
    _, c = story(*rooms, facts=IIA_13, floor=2000, mixed=got["writes"][0]["text"])
    assert c["filter"] == PASS and c["chosen"] == "accessory"


def test_a_saved_approach_that_fails_fails():
    rooms = (room("Office", use="office", area=1500, group="B"), room("Store", use="retail", area=500, group="M"))
    _, c = story(*rooms, facts=IIA_13, floor=2000, mixed="Level 1: approach=accessory")
    assert c["filter"] == FAIL                                        # 0.25 of the story


def test_main_group_picked():
    rooms = (room("Office", use="office", area=1100, group="B"), room("Store", use="retail", area=900, group="M"))
    _, c = story(*rooms, facts=IIA_13, floor=2000, mixed="Level 1: main=M")
    assert c["main"] == "M" and c["approaches"][0]["math"][0] == "Main group: M"


def test_nothing_known_is_guessed():
    rooms = (room("Office", use="office", area=1500, group="B"), room("Store", use="retail", area=500, group="M"))
    assert story(*rooms, facts=None, floor=2000)[1]["filter"] == NEEDS                          # building facts
    _, c = story(*rooms, facts=IIA_13)                                                          # no Revit floor
    assert c["filter"] == NEEDS and c["area"]["ask"]
    assert story(*rooms, facts=IIA_13, mixed="Level 1: area=2000")[1]["filter"] == ARCHITECT    # stated instead
    assert story(*rooms, facts=IIA_13, floor=1200)[1]["filter"] == NEEDS                       # less than its rooms
    assert story(rooms[0], room("Store", use="retail", area=500), facts=IIA_13, floor=2000)[1]["filter"] == PASS    # no group: not counted


def test_one_group_is_no_mixed_use():
    _, c = story(room("Office", use="office", area=1500, group="B"), room("Copy", use="office", area=100, group="B"), floor=1600)
    assert c["filter"] == PASS and not c["approaches"]


def test_setup_marks_come_first():
    rooms = (room("Office", use="office", area=1500, group="B"), room("Store", use="retail", area=500, group="M"))
    rd = read(*rooms, facts="construction_type=VB; building_height_ft=30")
    rd["building"]["setup"] = {"construction_type": "IIA", "sprinkler_system": "NFPA 13", "stories_above_grade": 2}
    b, shown = mixed_use.building(rd)
    assert b == {"construction_type": "IIA", "sprinkler_system": "NFPA 13", "stories_above_grade": 2, "building_height_ft": 30}
    assert [s["setup"] for s in shown][:3] == list(mixed_use.SETUP.values())
    rd["building"]["setup"]["construction_type"] = "More than one type"            # 503.1: not this step's to say
    assert mixed_use.building(rd)[0]["construction_type"] == "VB"
    rd["levels"][0]["floor_sf"] = 2000
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == NEEDS                # a person's check, not the local VB


def test_h_groups_are_separated_all_the_same():
    rooms = (room("Office", use="office", area=1900, group="B"), room("Paint", use=None, area=50, group="H-3"))
    _, c = story(*rooms, facts=IIA_13, floor=2000)
    assert any("508.2.4" in n and "1-hour" in n for n in c["approaches"][0]["notes"])


def test_never_shown_under_a_limit_it_is_over():
    assert mixed_use.dec(0.1004, 0.10) == "0.1004" and mixed_use.dec(0.0996, 0.10) == "0.10" and mixed_use.dec(1.002, 1) == "1.002"


def test_picks_read_back():
    text = mixed_use.write_picks({"Level 1": {"approach": "separated", "main": "A-2", "area": 3120}, "Mezz: 2": {"main": "B"}})
    assert text == "Level 1: approach=separated, main=A-2, area=3120; Mezz  2: main=B"
    assert mixed_use.picks(text)["Level 1"] == {"approach": "separated", "main": "A-2", "area": 3120}
    assert mixed_use.picks("Level 1: approach=whatever") == {"Level 1": {}}


IIA_NONE = "construction_type=IIA; sprinkler_system=None; stories_above_grade=1; building_height_ft=20"
IIA_13R = "construction_type=IIA; sprinkler_system=NFPA 13R; stories_above_grade=2; building_height_ft=20"


def statuses(c):
    return [a["status"] for a in c["approaches"]]


def test_an_accessory_h_i_or_r_group_is_never_passed_unsprinklered():
    """Note d and Table 508.4 hold for the accessory groups too, not just the main one (review round 1, F1)."""
    _, c = story(room("Hall", use="dining", area=2900, group="A-2"), room("Flat", use="dwelling_unit", area=200, group="R-2"), floor=3120)
    assert c["approaches"][0]["status"] == "review" and any("note d" in n for n in c["approaches"][0]["notes"])
    _, c = story(room("Office", use="office", area=1900, group="B"), room("Paint", use=None, area=100, group="H-5"), facts=IIA_NONE, floor=2000)
    assert c["approaches"][0]["status"] == "fail"                          # B and H-5 not sprinklered: NP


def test_13r_and_13d_count_only_where_903_says():
    """An NFPA 13R or 13D system on a group whose row it doesn't name is a person's check, as in the rulebook (F2)."""
    for groups, facts in ((("B", "I-1"), IIA_13R), (("M", "R-2"), IIA_13R.replace("13R", "13D").replace("IIA", "VA")),
                          (("B", "H-3"), IIA_13R), (("B", "M"), IIA_13R)):
        _, c = story(*(room(g, area=1000, group=g) for g in groups), facts=facts, floor=2100)
        assert "pass" not in statuses(c), (groups, facts, statuses(c))
    _, c = story(room("A", use=None, area=1000, group="R-2"), room("B", use=None, area=1000, group="R-1"), facts=IIA_13R, floor=2100)
    assert statuses(c) == ["fail", "review", "review"] and all("903.3.1.2" in a["notes"][0] for a in c["approaches"])   # its heights aren't asked


def test_h_separation_is_looked_up_not_just_noted():
    """B with H-5 not sprinklered is NP in Table 508.4: nonseparated can't pass (508.3.3 exception 1, F3)."""
    _, c = story(room("Office", use="office", area=1000, group="B"), room("Lab", use=None, area=1000, group="H-5"), facts=IIA_13R, floor=2100)
    assert c["approaches"][1]["status"] == "fail"


def test_h3_with_h4_is_two_classifications():
    """Table 508.4 note d excuses H-3 from H-3, not H-3 from H-4 (F4)."""
    _, c = story(room("A", use=None, area=1000, group="H-3"), room("B", use=None, area=1000, group="H-4"), facts=IIA_13R, floor=2100)
    assert c["approaches"][2]["status"] == "fail"
    _, c = story(room("A", use=None, area=1000, group="H-3"), room("B", use=None, area=1000, group="H-4"), facts=IIA_13, floor=2100)
    assert any("H-3 and H-4" in n and "1-hour" in n for n in c["approaches"][2]["notes"])


def test_h1_stands_alone():
    """415.7: H-1 in a detached building not used for other purposes (F5)."""
    _, c = story(room("Office", use="office", area=1900, group="B"), room("Store", use=None, area=100, group="H-1"),
                 facts=IIA_13.replace("stories_above_grade=2", "stories_above_grade=1"), floor=2000)
    assert statuses(c) == ["fail", "fail", "fail"]


def test_story_number_is_stated_or_the_top():
    """Never the order of the plans ticked (F6): stated, else the building's top story, which can only be stricter."""
    rooms = (room("Hall", use="dining", area=1000, group="A-2"), room("Shop", use="retail", area=1000, group="M"))
    two_ = "construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=2; building_height_ft=30"
    _, c = story(*rooms, facts=two_, floor=2100, number=False)
    assert c["filter"] == NEEDS and "story above grade plane" in c["reason"]           # never guessed from the plan order
    _, c = story(*rooms, facts=two_, floor=2100)
    assert c["story"] == {"number": 1, "stated": True, "ask": True}
    _, c = story(*rooms, facts=two_, floor=2100, mixed="Level 1: story=1")
    assert c["approaches"][2]["status"] == "pass" and c["story"] == {"number": 1, "stated": True, "ask": True}
    assert story(*rooms, facts=two_, floor=2100, mixed="Level 1: story=3")[1]["filter"] == NEEDS
    rd = read(*rooms, facts=two_)
    got = actions.writes(rd, {"do": "mixed", "level": "L1", "key": "story", "value": "2"})
    assert got["writes"][0]["text"] == "Level 1: story=2"


def test_mixed_is_the_buildings_not_the_storys():
    """508.1: a story of M under a story of A-2 is a mixed building, each story with one group (F7)."""
    rd = read(room("Shop", use="retail", area=2000, group="M"), room("Hall", use="dining", area=2000, group="A-2", level="L2"), facts=VB_NONE.replace("=1;", "=2;"))
    rd["levels"][0]["floor_sf"] = rd["levels"][1]["floor_sf"] = 2100
    rd["building"]["mixed_use"] = "Level 1: story=1; Level 2: story=2"
    m = stage1.check(rd)["mixed"]
    assert not m["done"] and all(c["approaches"] for c in m["levels"])
    shop = m["levels"][0]
    assert shop["approaches"][0]["status"] == "fail" and any("Level 2: not M, 1.00" in l for l in shop["approaches"][0]["math"])
    assert "M and A-2 on Level 2, where they meet: 2-hour (Table 508.4)" in shop["approaches"][2]["notes"]
    assert "Least allowed area of the building's groups: A-2, 6,000 sf" in shop["approaches"][1]["math"]       # the floor above's group


def test_another_storys_waiting_rooms_hold_this_one():
    rd = read(room("Office", use="office", area=1500, group="B"), room("Up", use="office", area=None, group="M", level="L2"), facts=IIA_13)
    rd["levels"][0]["floor_sf"] = 1600
    rd["building"]["mixed_use"] = "Level 1: story=1"            # a grouped room with no area: its group's share isn't known
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["filter"] == NEEDS and "Level 2" in c["reason"]


def test_a_room_with_no_area_holds_the_story():
    """A room not enclosed has no area: never "one group" without it (F8)."""
    _, c = story(room("Office", use="office", area=1500, group="B"), room("Store", use="retail", group="M", state="not_enclosed", area_sf=None), floor=1600)
    assert c["filter"] == NEEDS


def test_area_in_no_group_counts_with_the_strictest():
    """508.4.2 is building area: walls and halls count too, with the strictest group (F9)."""
    _, c = story(room("Office", use="office", area=4000, group="B"), room("Shop", use="retail", area=4000, group="M"), facts=VB_NONE, floor=10000)
    sep = c["approaches"][2]
    assert sep["status"] == "fail" and any(l.startswith("In no group's rooms (walls, halls): 2,000 ÷ 9,000") for l in sep["math"])
    assert "Sum: 1.10 > 1.00" in sep["math"]


def test_one_story_column_only_with_one_level_of_rooms():
    """Stated one story, rooms on two levels: the multistory column, never the larger one-story one (F10)."""
    b = {"construction_type": "VB", "sprinkler_system": "NFPA 13", "stories_above_grade": 1}
    assert mixed_use.allowed_area("A-2", b) == 24000 and mixed_use.allowed_area("A-2", {**b, "one_level": False}) == 18000


def test_a_walls_area_far_over_the_rooms_is_asked():
    rooms = (room("Office", use="office", area=1500, group="B"), room("Store", use="retail", area=500, group="M"))
    _, c = story(*rooms, facts=IIA_13, floor=7500)
    assert c["filter"] == NEEDS and c["area"]["ask"] and "3.8 times" in c["reason"]
    assert story(*rooms, facts=IIA_13, floor=7500, mixed="Level 1: area=2200")[1]["area"]["sf"] == 2200


def test_a_failing_limit_never_reads_as_under_it():
    _, c = story(*restaurant(), facts=VB_NONE.replace("stories_above_grade=1", "stories_above_grade=2"), floor=3120)
    lines = " ".join(l for a in c["approaches"] for l in a["math"])
    assert "stories 2 ≤ 1" not in lines and "story 2 ≤ 1" not in lines and "stories 2 > 1" in lines


def test_four_stories_is_a_persons_check():
    rooms = (room("Office", use="office", area=1900, group="B"), room("Store", use="retail", area=100, group="M"))
    _, c = story(*rooms, facts=IIA_13.replace("=2;", "=4;"), floor=2000, mixed="Level 1: story=1")
    assert "pass" not in statuses(c) and all(any("506.2" in n for n in a["notes"]) for a in c["approaches"])


def two(l1, l2, facts=IIA_13, floors=(2100, 2100), mixed=None, names=None, number=True):
    rd = read(*l1, *(dict(r, level="L2") for r in l2), facts=facts)
    rd["building"]["mixed_use"] = numbered(mixed, names or ("Level 1", "Level 2")) if number else mixed
    if names:
        rd["levels"][0]["name"], rd["levels"][1]["name"] = names
    rd["levels"][0]["floor_sf"], rd["levels"][1]["floor_sf"] = floors
    return stage1.check(rd)["mixed"]


def test_rooms_on_plans_not_checked_hold_step_03():
    """Every story's groups decide whether the building is mixed (508.1): a plan with rooms not ticked is asked for."""
    rd = read(room("Office", use="office", area=1900, group="B"), facts=IIA_13)
    rd["levels"][0]["floor_sf"], rd["unread_levels"] = 2000, ["Level 3"]
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["filter"] == NEEDS and "Level 3" in c["reason"]


def test_h1_on_another_story_fails_accessory_here():
    m = two([room("B", use="office", area=1900, group="B"), room("M", use="retail", area=100, group="M")],
            [room("B2", use="office", area=1900, group="B"), room("H", use=None, area=100, group="H-1")],
            facts=IIA_13, mixed="Level 1: approach=accessory, story=1; Level 2: story=2")
    assert m["levels"][0]["approaches"][0]["status"] == "fail" and m["levels"][0]["filter"] == FAIL


def test_h2_or_h3_takes_the_separated_sum_whatever_the_approach():
    """506.2.2.1: a building with H-2 or H-3 has its allowable area by 508.4.2."""
    _, c = story(room("B", use="office", area=100000, group="B"), room("H", use=None, area=5000, group="H-3"),
                 facts=IIA_13, floor=105000, mixed="Level 1: story=1")
    acc = c["approaches"][0]
    assert acc["status"] == "fail" and any(l.startswith("H-2 or H-3 in the building: area by 508.4.2 (506.2.2.1): sum 1.08 >") for l in acc["math"])


def test_a_story_of_only_none_rooms_in_a_mixed_building_is_a_persons_check():
    m = two([room("A", use="dining", area=1000, group="A-2"), room("M", use="retail", area=1000, group="M")],
            [room("Plant", area=50000, group="none")], floors=(2100, 51000))
    assert m["levels"][1]["filter"] == ARCHITECT and not m["done"]


def test_the_walls_area_wins_over_a_smaller_stated_one():
    _, c = story(room("A", use="dining", area=9000, group="A-2"), room("M", use="retail", area=9000, group="M"),
                 facts="construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20", floor=26000, mixed="Level 1: area=18000")
    assert c["area"]["sf"] == 26000 and "larger is used" in c["area"]["source"]


def test_setup_text_is_read_loosely_and_never_dropped_silently():
    rooms = (room("Office", use="office", area=1500, group="B"), room("Store", use="retail", area=500, group="M"))
    for setup, words in (({"construction_type": "more than one type "}, "more than one type"), ({"sprinkler_system": "13R please"}, "isn't an answer")):
        rd = read(*rooms, facts="construction_type=IA; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20")
        rd["building"]["setup"], rd["levels"][0]["floor_sf"] = setup, 2100
        c = stage1.check(rd)["mixed"]["levels"][0]
        assert c["filter"] == NEEDS and words in c["reason"], c["reason"]
    rd["building"]["setup"] = {"sprinkler_system": "nfpa 13r"}
    assert mixed_use.building(rd)[0]["sprinkler_system"] == "NFPA 13R"


def test_a_floor_area_that_isnt_a_number_is_no_area():
    rooms = (room("Office", use="office", area=1500, group="B"), room("Store", use="retail", area=500, group="M"))
    for bad in (float("nan"), "2000", -5, float("inf")):
        assert story(*rooms, facts=IIA_13, floor=bad)[1]["filter"] == NEEDS, bad


def test_a_room_not_placed_anywhere_holds_step_03():
    rd = read(room("Office", use="office", area=1500, group="B"), room("Lost", use="office", group="H-1", state="not_placed", level=None, area_sf=None), facts=IIA_13)
    rd["levels"][0]["floor_sf"] = 1600
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == NEEDS


def test_rounding_never_shows_equal_figures_either_side():
    assert mixed_use._le(9000.4, 9000, " sf") == "9,000.40 sf > 9,000 sf" and mixed_use._le(500, mixed_use.UL, " sf") == "500 sf, no limit"


def test_levels_sharing_a_story_are_a_persons_check():
    """A split level: each level's own area would understate the story (review round 2)."""
    rooms = lambda: [room("A", use="dining", area=9500, group="A-2"), room("M", use="retail", area=500, group="M")]
    m = two(rooms(), rooms(), facts="construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20",
            floors=(10000, 10000), mixed="Level 1: approach=nonseparated, story=1; Level 2: approach=nonseparated, story=1")
    assert all(c["filter"] != PASS and "pass" not in statuses(c) for c in m["levels"])
    assert "shared with Level 2" in m["levels"][0]["approaches"][1]["notes"][0]


def test_a_room_with_no_area_on_another_story_holds_this_one():
    rd = read(room("B", use="office", area=2000, group="B"), room("M", use="retail", group="M", level="L2", area_sf=None), facts=IIA_13)
    rd["levels"][0]["floor_sf"], rd["building"]["mixed_use"] = 2000, "Level 1: approach=accessory, story=1"
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["filter"] == NEEDS and "Level 2" in c["reason"]


def test_the_accessory_share_is_of_the_storys_floor_area():
    """508.2.3: "10 percent of the floor area of the story", not of its rooms."""
    _, c = story(room("B", use="office", area=1620, group="B"), room("M", use="retail", area=190, group="M"),
                 facts=IIA_13.replace("=2;", "=1;"), floor=2100, mixed="Level 1: story=1")
    assert "190 ÷ 2,100 = 0.09; 0.09 ≤ 0.10" in c["approaches"][0]["math"]


def test_i1_between_its_conditions_is_a_persons_check():
    _, c = story(room("B", use="office", area=1000, group="B"), room("Care", use=None, area=1000, group="I-1"),
                 facts="construction_type=IIB; sprinkler_system=NFPA 13; stories_above_grade=2; building_height_ft=60", floor=2100, mixed="Level 1: story=1")
    assert c["approaches"][1]["status"] == "review" and any("Condition 1 or 2" in n for n in c["approaches"][1]["notes"])


def test_one_group_needs_the_stories_and_every_story_read():
    office = room("Office", use="office", area=1900, group="B")
    assert story(office, facts=None, floor=2000)[1]["filter"] == NEEDS
    rd = read(office, facts=IIA_13)
    rd["levels"][0]["floor_sf"] = 2000
    del rd["unread_levels"]
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == NEEDS          # an older read: other levels unknown


def test_other_groups_add_up_as_shown():
    _, c = story(room("B", use="office", area=5000, group="B"), room("M", use="retail", area=100.4, group="M"),
                 room("F", use=None, area=100.4, group="F-1"), facts=IIA_13, floor=5300)
    assert "Other groups: 100.4 + 100.4 = 201 sf" in c["approaches"][0]["math"]


def test_a_basement_is_not_a_story_for_the_area_column_or_the_count():
    """Round 2: story 0 below grade plane leaves one story above it: S1 is the column, and the one group passes."""
    rooms1 = [room("A", use="dining", area=1000, group="A-2"), room("M", use="retail", area=1000, group="M")]
    rooms2 = [room("A2", use="dining", area=1000, group="A-2"), room("M2", use="retail", area=1000, group="M")]
    m = two(rooms1, rooms2, facts="construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20", mixed="Level 1: story=0; Level 2: story=1")
    assert "Least allowed area of the building's groups: A-2, 24,000 sf" in m["levels"][1]["approaches"][1]["math"]


def test_a_stated_area_stays_in_its_box():
    _, c = story(room("A", use="dining", area=500, group="A-2"), room("M", use="retail", area=400, group="M"), facts=IIA_13, floor=1000, mixed="Level 1: area=900")
    assert c["area"]["stated_sf"] == 900 and c["area"]["sf"] == 1000 and c["area"]["ask"]


def test_a_stated_area_far_over_the_walls_is_asked():
    _, c = story(room("B", use="office", area=7000, group="B"), room("A", use="religious_education", area=3000, group="A-3"),
                 facts=IIA_13.replace("=2;", "=1;"), floor=10500, mixed="Level 1: approach=accessory, main=B, area=37000")
    assert c["filter"] == NEEDS and "check it" in c["reason"]


def test_level_names_that_read_the_same_are_asked():
    m = two([room("B", use="office", area=1900, group="B")], [room("B2", use="office", area=1900, group="B")], facts=IIA_13,
            names=("Level:1", "Level 1"))
    assert all(c["filter"] == NEEDS and "rename" in c["reason"] for c in m["levels"])


def test_a_huge_number_in_the_mark_is_ignored_not_a_crash():
    assert mixed_use.picks("Level 1: area=1" + "0" * 400 + ", story=" + "9" * 5000) == {"Level 1": {}}


def test_separated_addends_add_up_as_shown():
    _, c = story(room("A", use="dining", area=600, group="A-2"), room("B", use="office", area=140, group="B"),
                 room("M", use="retail", area=40, group="M"), facts=IIA_13, floor=800, mixed="Level 1: story=1")
    math_ = "\n".join(c["approaches"][2]["math"])
    shown = [float(x.rsplit("= ", 1)[1]) for x in c["approaches"][2]["math"] if "÷" in x and "= " in x and "no limit" not in x]
    total = float(next(l for l in c["approaches"][2]["math"] if l.startswith("Sum")).split()[1])
    assert abs(sum(shown) - total) < 1e-9, math_


def test_only_rooms_given_a_group_count():
    """Luke, 2026-12-20: leftover rooms not placed, and spaces no room covers, have no group and don't hold step 03;
    their floor area is in the walls'. Only placed rooms with a group make the building mixed."""
    office = room("Office", use="office", area=1900, group="B")
    rd = read(office, room("Room", area=None, state="not_placed", level=None), facts=IIA_13.replace("=2;", "=1;"),
              spaces=[{"id": "s1", "level": "L1", "area_sf": 80}])
    rd["levels"][0]["floor_sf"] = 2000
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == PASS
    rd["rooms"][1]["group"] = "M"                         # a group on a room on no level: still not in the building
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == PASS
    rd["rooms"].append(room("Shop", area=300, group="M"))     # placed with a group: the building is mixed
    rd["levels"][0]["floor_sf"] = 2300
    assert stage1.check(rd)["mixed"]["levels"][0]["approaches"]


def test_the_share_takes_the_smaller_of_the_walls_and_a_stated_area():
    _, c = story(room("B", use="office", area=8600, group="B"), room("M", use="retail", area=1400, group="M"),
                 facts=IIA_13.replace("=2;", "=1;"), floor=10000, mixed="Level 1: approach=accessory, main=B, area=15000")
    assert "1,400 ÷ 10,000 = 0.14; 0.14 > 0.10" in c["approaches"][0]["math"] and c["filter"] == FAIL


def test_a_huge_number_in_the_facts_is_no_answer():
    from documentation_steps import stated
    assert stated.value_of(tables.facts()["stories_above_grade"], "9" * 5000) is None


def test_setup_problems_hold_one_group_too():
    rd = read(room("Office", use="office", area=1900, group="B"), facts=IIA_13.replace("=2;", "=1;"))
    rd["levels"][0]["floor_sf"] = 2000
    rd["building"]["setup"] = {"stories_above_grade": "three"}
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == NEEDS


def test_a_stated_share_the_walls_dont_confirm_is_a_persons_check():
    _, c = story(room("B", use="office", area=8600, group="B"), room("M", use="retail", area=1400, group="M"),
                 facts=IIA_13.replace("=2;", "=1;"), floor=None, mixed="Level 1: approach=accessory, main=B, area=15000")
    assert c["approaches"][0]["status"] == "review" and c["filter"] != PASS


def test_the_exact_sum_is_of_the_exact_addends():
    b = {"construction_type": "VB", "sprinkler_system": "NFPA 13", "stories_above_grade": 1, "building_height_ft": 20, "one_level": True}
    sep = mixed_use._separated({"B": 18000.0108, "M": 18000.0108}, 36000.0216, 36000.0216, 1, b, {"B", "M"}, {})
    shown = [float(l.rsplit("= ", 1)[1]) for l in sep["math"] if "÷" in l and "no limit" not in l]
    total = float(next(l for l in sep["math"] if l.startswith("Sum")).split()[1])
    assert abs(sum(shown) - total) < 1e-12 and sep["status"] == "fail"


def test_the_card_share_is_over_what_the_math_divides_by():
    _, c = story(room("B", use="office", area=8600, group="B"), room("M", use="retail", area=1400, group="M"),
                 facts=IIA_13.replace("=2;", "=1;"), floor=10000, mixed="Level 1: approach=accessory, main=B, area=15000")
    assert c["area"]["share_sf"] == 10000 and c["area"]["sf"] == 15000


def test_floor_by_floor_each_floor_gives_only_its_own_story():
    """Luke, 2026-12-20: a floor needs only its own story number, and only in a building of more than one story."""
    rooms1 = [room("A", use="dining", area=1000, group="A-2"), room("M", use="retail", area=1000, group="M")]
    rooms2 = [room("A2", use="dining", area=1000, group="A-2")]
    m = two(rooms1, rooms2, facts=IIA_13, mixed="Level 1: story=1", number=False)
    assert m["levels"][0]["approaches"] and m["levels"][0]["filter"] != NEEDS               # Level 2 unnumbered: no matter here
    assert m["levels"][1]["filter"] == NEEDS and "Give this floor its story" in m["levels"][1]["reason"]
    m = two(rooms1, rooms2, facts=IIA_13, mixed="Level 1: story=3", number=False)
    assert "Story 3 is above" in m["levels"][0]["reason"]
    _, c = story(*rooms1, facts=IIA_13.replace("=2;", "=1;"), floor=2100, number=False)
    assert c["approaches"]                                                                    # one story: it is story 1


def test_groups_on_floors_not_ticked_count_for_the_building():
    """Floor by floor: a group given on another floor, its plan not ticked, makes the building mixed (508.1)."""
    rd = read(room("Hall", use="dining", area=2000, group="A-2"), facts=IIA_13.replace("=2;", "=1;"))
    rd["levels"][0]["floor_sf"] = 2100
    rd["unread_levels"] = ["Basement"]
    rd["groups_elsewhere"] = [{"level": "Basement", "group": "M", "area_sf": 400}, {"level": "Basement", "group": "none", "area_sf": 50}]
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["approaches"] and any("Basement: not A-2, 1.00" in l for l in c["approaches"][0]["math"])
    rd["groups_elsewhere"] = []
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == PASS                   # its rooms there have no group


def test_a_drawn_outline_takes_the_place_of_the_walls_found():
    """Luke, 2026-12-20: the architect picks the walls around the area; their outline's area is the story's."""
    rooms = (room("Dining", use="dining", area=1500, group="A-2"), room("Shop", use="retail", area=500, group="M"))
    rd = read(*rooms, facts=IIA_13.replace("=2;", "=1;"))
    rd["levels"][0]["floor_sf"] = 2100
    rd["building"]["mixed_use"] = "Level 1: walls=11/12/13/14"
    rd["levels"][0]["drawn"] = {"closed": True, "sf": 2400, "missing": 0}
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["area"]["sf"] == 2400 and c["area"]["drawn"] and not c["area"]["ask"] and c["area"]["source"].startswith("inside the walls picked")
    rd["levels"][0]["drawn"] = {"closed": True, "sf": 2050, "missing": 0}      # less than the walls found: passes are a person's check
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["area"]["sf"] == 2050 and all(a["status"] != "pass" for a in c["approaches"])
    assert any("leaves out 50 sf" in n for n in c["approaches"][1]["notes"])
    for drawn, says in (({"closed": False, "sf": None, "missing": 0}, "don't close"), ({"closed": True, "sf": 2400, "missing": 2}, "2 of the walls"),
                        ({"closed": True, "sf": 1200, "missing": 0}, "less than its rooms with a group")):
        rd["levels"][0]["drawn"] = drawn
        c = stage1.check(rd)["mixed"]["levels"][0]
        assert c["filter"] == NEEDS and says in c["reason"] and not c["approaches"]
    rd["building"]["mixed_use"] = ""                                            # cleared: the walls Gordium found again
    assert stage1.check(rd)["mixed"]["levels"][0]["area"]["sf"] == 2100


def test_outline_walls_are_kept_and_checked():
    from documentation_steps import actions, mixed_use
    assert mixed_use.picks("L1: walls=5/6/5, story=1")["L1"] == {"walls": "5/6", "story": 1}
    assert "walls" not in mixed_use.picks("L1: walls=5/x")["L1"] and "walls" not in mixed_use.picks("L1: walls=0")["L1"]
    rd = read(room("A", area=100, group="B"))
    got = actions.writes(rd, {"do": "mixed", "level": rd["levels"][0]["id"], "key": "walls", "value": "7/8/9"})
    assert "walls=7/8/9" in got["writes"][0]["text"]
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "mixed", "level": rd["levels"][0]["id"], "key": "walls", "value": "7/eight"})


def test_a_drawn_outline_larger_than_the_walls_found_keeps_the_stricter_share():
    rooms = (room("Dining", use="dining", area=1500, group="A-2"), room("Shop", use="retail", area=190, group="M"))
    rd = read(*rooms, facts=IIA_13.replace("=2;", "=1;"))
    rd["levels"][0]["floor_sf"] = 1800
    rd["building"]["mixed_use"] = "Level 1: walls=11/12"
    rd["levels"][0]["drawn"] = {"closed": True, "sf": 2000, "missing": 0}
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["area"]["sf"] == 2000 and c["area"]["share_sf"] == 1800            # 190/1800 = 0.106 > 0.10, not 190/2000 = 0.095
    assert c["approaches"][0]["status"] == "fail"


def test_a_room_with_a_group_and_no_area_on_a_floor_not_ticked_still_counts():
    """Review round 1: a grouped room with no area on a floor not ticked makes the building mixed, its area unknown."""
    rd = read(room("Shop", use="retail", area=2000, group="M"), facts=IIA_13.replace("=2;", "=1;"))
    rd["levels"][0]["floor_sf"] = 2100
    rd["groups_elsewhere"] = [{"level": "Level 2", "group": "A-2", "area_sf": None}]
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["filter"] == NEEDS and "Level 2" in c["reason"] and "no area" in c["reason"]


def test_a_drawn_outline_smaller_than_loose_walls_is_still_a_persons_check():
    """Review round 1: walls far beyond the rooms don't let a small drawn outline pass unchecked."""
    rooms = (room("Shop", use="retail", area=900, group="M"), room("Office", use="office", area=100, group="B"))
    rd = read(*rooms, facts=IIA_13.replace("=2;", "=1;"))
    rd["levels"][0]["floor_sf"] = 3000                                       # 3 times the rooms: not "good" walls
    rd["building"]["mixed_use"] = "Level 1: walls=11/12/13/14"
    rd["levels"][0]["drawn"] = {"closed": True, "sf": 1000, "missing": 0}
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["approaches"] and all(a["status"] != "pass" for a in c["approaches"])
    assert any("leaves out 2,000 sf" in n for n in c["approaches"][1]["notes"])


def test_a_floor_not_ticked_with_groups_is_another_story_for_the_one_story_column():
    """Review round 1: the one-story column (S1) needs every other story empty, ticked or not."""
    F = "governing_code=Building Code; construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20"
    rd = read(room("Hall", use="dining", area=20000, group="A-2"), room("Office", use="office", area=1000, group="B"), facts=F)
    rd["levels"][0]["floor_sf"] = 21500
    rd["building"]["mixed_use"] = "Level 1: approach=nonseparated"
    rd["groups_elsewhere"] = [{"level": "Level 2", "group": "B", "area_sf": 1000}]
    c = stage1.check(rd)["mixed"]["levels"][0]
    non = next(a for a in c["approaches"] if a["id"] == "nonseparated")
    assert non["status"] == "fail" and any("18,000" in m for m in non["math"])


def test_a_drawn_outline_far_beyond_the_rooms_doesnt_pass_the_share_unchecked():
    """Review round 2: an outline drawn around a yard shrinks the 10 percent share (508.2.3): a person checks it."""
    rooms = (room("Shop", use="retail", area=1000, group="M"), room("Office", use="office", area=140, group="B"))
    rd = read(*rooms, facts=IIA_13.replace("=2;", "=1;"))
    rd["levels"][0]["floor_sf"] = None
    rd["building"]["mixed_use"] = "Level 1: approach=accessory, walls=11/12/13/14"
    rd["levels"][0]["drawn"] = {"closed": True, "sf": 3000, "missing": 0}
    c = stage1.check(rd)["mixed"]["levels"][0]
    acc = c["approaches"][0]
    assert acc["status"] == "review" and c["filter"] != PASS and "2.6 times" in acc["notes"][0]


def test_a_basement_not_ticked_leaves_a_one_story_building_on_its_column():
    """Review round 2: a level below every ticked story is a basement, not another story above grade plane."""
    F = "governing_code=Building Code; construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20"
    rd = read(room("Hall", use="dining", area=20000, group="A-2"), room("Office", use="office", area=1000, group="B"), facts=F)
    rd["levels"][0]["floor_sf"] = 21500
    rd["building"]["mixed_use"] = "Level 1: approach=nonseparated"
    rd["groups_elsewhere"] = [{"level": "Basement", "elevation_ft": -10, "group": "B", "area_sf": 1000}]
    non = next(a for a in stage1.check(rd)["mixed"]["levels"][0]["approaches"] if a["id"] == "nonseparated")
    assert non["status"] == "fail"                                           # where grade plane is isn't known: it counts
    rd["building"]["mixed_use"] = "Level 1: approach=nonseparated, story=1"  # Level 1 is story 1: the level below is a basement
    non = next(a for a in stage1.check(rd)["mixed"]["levels"][0]["approaches"] if a["id"] == "nonseparated")
    assert non["status"] == "pass" and any("24,000" in m for m in non["math"])
    rd["groups_elsewhere"][0]["elevation_ft"] = 12                              # above it: another story
    non = next(a for a in stage1.check(rd)["mixed"]["levels"][0]["approaches"] if a["id"] == "nonseparated")
    assert non["status"] == "fail"


def test_a_room_with_no_area_on_a_floor_not_ticked_says_to_tick_it():
    rd = read(room("Shop", use="retail", area=2000, group="M"), facts=IIA_13.replace("=2;", "=1;"))
    rd["groups_elsewhere"] = [{"level": "Level 2", "group": "A-2", "area_sf": None}]
    assert "tick its floor plan" in stage1.check(rd)["mixed"]["levels"][0]["reason"]
