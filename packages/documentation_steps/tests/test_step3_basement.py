"""Step 03's basement question (2025 BCNYS Section 202): a floor is never a basement on the architect's bare 0. A 0 takes
the floor out of the stories above grade plane (Table 506.2's one-story column, Table 504.4's story limit), so each of
202's tests is ticked for it first; until then the floor needs input and still counts as a story."""
import itertools
import json
import random
import re

import pytest
from documentation_steps import actions, mixed_use, stage1, tables
from documentation_steps.finding import NEEDS, PASS
from rule_format.rulebook import code_cache
from steps_model import read, room

ALL = "floor+6ft+12ft+half"
ONE_13 = "construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=1; building_height_ft=20"
T = tables._read("heights_areas")["basement"]


def plain(s):
    return re.sub(r"[^a-z0-9]+", "", s.lower())


# ---- the code's own words -------------------------------------------------------------------------------------------------

def code_lines():
    """The code's text, line by line (kept outside the repo: copyrighted). Without it the quote tests are skipped."""
    found = sorted(code_cache().glob("*/gov.ny.building.2025.text_*.jsonl"))
    if not found:
        pytest.skip(f"the code's text isn't here ({code_cache()})")
    rows = [json.loads(l) for l in found[0].read_text(encoding="utf-8").splitlines()]
    return [r for r in rows if "text" in r]


def after(heading: str, lines: int) -> str:
    """The lines from the one that starts with `heading` (after its [BG] or [NY] tag), joined."""
    rows = code_lines()
    at = [i for i, r in enumerate(rows) if re.match(rf"(\[[A-Z]+\] )?{re.escape(heading)}", r["text"])]
    assert len(at) == 1, (heading, len(at))
    return plain(re.sub(r"^\[[A-Z]+\] ", "", " ".join(r["text"] for r in rows[at[0]:at[0] + lines])))


@pytest.mark.parametrize("term,lines", [("BASEMENT", 2), ("STORY ABOVE GRADE PLANE", 5), ("GRADE PLANE", 4)])
def test_202s_definitions_are_the_codes_words(term, lines):
    got, mine = after(term + ". ", lines), plain(term + ". " + T["quotes"][term])
    # the whole definition, word for word (BASEMENT's goes on to say it isn't Section 1612's, for flood loads)
    assert got == mine + ("thisdefinitionofbasementdoesnotapplytotheprovisionsofsection1612forfloodloads" if term == "BASEMENT" else ""), term


def test_what_a_basement_turns_on_is_the_codes_words():
    assert after("506.1.3 Basements. ", 2) == plain("506.1.3 Basements. " + mixed_use.quote("506.1.3"))
    rows = code_lines()
    legend = plain(" ".join(r["text"] for r in rows if r["page"] == 143 and 16 <= r["line"] <= 19))
    assert plain(T["turns_on"]["Table 506.2 S1"]) in legend and plain(T["turns_on"]["Table 506.2 SM"]) in legend
    assert sum(plain("TABLE 504.4—" + T["turns_on"]["Table 504.4"]) in plain(r["text"]) for r in rows) == 2      # its two pages


def test_table_506_2_has_no_note_of_its_own_on_basements():
    """Checked 2026-12-21: basements come into the area only by 506.1.3 and 202; the table and its notes a to i say nothing."""
    rows = code_lines()
    start = next(i for i, r in enumerate(rows) if r["text"].startswith("TABLE 506.2—"))
    end = next(i for i, r in enumerate(rows) if r["text"].startswith("506.2.1 Single-occupancy buildings."))
    table = " ".join(r["text"] for r in rows[start:end])
    assert "i. The maximum allowable area for a single-story nonsprinklered Group U greenhouse" in table and "asement" not in table


def test_each_way_to_be_a_story_above_grade_plane_has_its_test():
    """202 gives four ways: the floor's own surface entirely above grade plane, or the floor next above by 1, 2 or 3."""
    words = T["quotes"]["STORY ABOVE GRADE PLANE"]
    assert [t["id"] for t in T["tests"]] == ["floor", "6ft", "12ft", "half"]
    assert words.count("More than") == 3 and "entirely above grade plane, or" in words
    floor, six, twelve, half = (t["text"] for t in T["tests"])
    assert "not entirely above grade plane" in floor
    # each says what is true of a basement, in the same shape ("... or less"): none opens with what makes a story above
    # grade plane and turns it round at its end (review round 1)
    assert six == "The finished surface of the floor next above is 6 ft or less above grade plane"
    assert twelve == "The finished surface of the floor next above is 12 ft or less above the finished ground at every point"
    assert half == "Along at least half of the building's perimeter, the finished surface of the floor next above is 6 ft or less above the finished ground"
    assert not any("more than" in t["text"] for t in T["tests"])


# ---- a 0 alone is never a basement ----------------------------------------------------------------------------------------

def rooms_on(level):
    return [room("Hall", use="dining", area=1000, group="A-2", level=level), room("Shop", use="retail", area=1000, group="M", level=level)]


def two(mixed, facts=ONE_13, rd=None):
    rd = rd or read(*rooms_on("L1"), *rooms_on("L2"))
    rd["levels"][0]["floor_sf"] = rd["levels"][1]["floor_sf"] = 2100
    rd["building"]["facts"], rd["building"]["mixed_use"] = facts, mixed
    return rd, stage1.check(rd)["mixed"]


def column(card):
    return next(l for l in card["approaches"][1]["math"] if l.startswith("Least allowed area"))


SHORT = ["+".join(c) for n in range(1, 4) for c in itertools.combinations(ALL.split("+"), n)]


@pytest.mark.parametrize("ticked", [None, *SHORT])
def test_a_zero_without_every_test_ticked_needs_input_and_still_counts_as_a_story(ticked):
    """The false pass this closes: a walk-out floor given as 0 took the building to Table 506.2's one-story column (24,000 sf
    for A-2 in VB) and out of Table 504.4's count. Fails if `above` or `_numbering` go back to trusting the 0."""
    _, m = two("Level 1: story=0" + (f", basement={ticked}" if ticked else "") + "; Level 2: story=1")
    low, up = m["levels"]
    assert low["filter"] == NEEDS and low["reason"] == T["needs"] and low["approaches"] == []
    assert low["basement"]["asked"] and not low["basement"]["confirmed"]
    assert [t["id"] for t in low["basement"]["tests"] if t["confirmed"]] == [i for i in ALL.split("+") if i in (ticked or "").split("+")]
    assert "A-2, 18,000 sf" in column(up) and not m["done"]                 # the multistory column: the floor still counts


def test_every_test_ticked_makes_it_a_basement():
    _, m = two(f"Level 1: story=0, basement={ALL}; Level 2: story=1")
    low, up = m["levels"]
    assert low["basement"]["confirmed"] and low["approaches"] and "A-2, 24,000 sf" in column(up)
    assert any("below grade plane" in l for l in low["approaches"][2]["math"])
    assert [q["term"] for q in low["basement"]["quotes"]] == ["BASEMENT", "STORY ABOVE GRADE PLANE", "GRADE PLANE"]


def test_one_group_still_asks_a_zero_for_its_tests():
    """One group in the building is no mixed use, but a floor's 0 is still an answer not finished: never "done" on it."""
    rd = read(room("Hall", use="dining", area=1000, group="A-2"), room("Hall 2", use="dining", area=1000, group="A-2", level="L2"), facts=ONE_13)
    rd["building"]["mixed_use"] = "Level 1: story=0; Level 2: story=1"
    m = stage1.check(rd)["mixed"]
    assert m["levels"][0]["filter"] == NEEDS and m["levels"][0]["reason"] == T["needs"] and not m["done"]
    rd["building"]["mixed_use"] = f"Level 1: story=0, basement={ALL}; Level 2: story=1"
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == PASS


def test_the_question_shows_the_tests_before_any_answer():
    _, m = two("Level 2: story=2", ONE_13.replace("stories_above_grade=1", "stories_above_grade=2"))
    b = m["levels"][0]["basement"]
    assert not b["asked"] and b["hint"] == T["hint"] and "202" in b["hint"] and len(b["tests"]) == 4 and b["grade_plane"] == T["grade_plane"]
    assert "0 for a basement" in m["levels"][0]["reason"]


def test_ticks_are_kept_only_beside_a_zero():
    """Read back strictly: a tick that isn't one of the four, or one given twice, is no tick; ticks beside another number, or
    none, aren't kept, so a floor given 0 again starts with none."""
    assert mixed_use.picks(f"L: story=0, basement={ALL}")["L"] == {"story": 0, "basement": ALL.split("+")}
    assert mixed_use.picks("L: story=0, basement=half+floor")["L"]["basement"] == ["floor", "half"]
    for junk in ("yes", "floor+floor", "floor+6ft+12ft+half+more", "", "all", "FLOOR", f"{ALL}, basement=x", f"{ALL}, basement="):
        assert mixed_use.picks(f"L: story=0, basement={junk}")["L"] == {"story": 0}, junk
    assert not mixed_use.is_basement(mixed_use.picks(f"L: story=1, basement={ALL}")["L"])
    assert not mixed_use.is_basement(mixed_use.picks(f"L: basement={ALL}")["L"])
    assert mixed_use.write_picks(mixed_use.picks(f"L: story=1, basement={ALL}")) == "L: story=1"
    assert mixed_use.write_picks(mixed_use.picks(f"L: basement={ALL}, area=900")) == "L: area=900"
    assert mixed_use.write_picks({"L": {"story": 0, "basement": ["half", "junk"]}}) == "L: story=0"


def test_the_clicks():
    """A click ticks or unticks one test; the others are the mark's own as it is read then, never sent by the pane (review
    round 1: a click on a pane not yet redrawn sent the old ticks back, and could bring back one just taken off)."""
    rd, _ = two("Level 1: story=0, basement=6ft+12ft; Level 2: story=1")
    def tick(test, on=True, level="L1"):
        return actions.writes(rd, {"do": "mixed", "level": level, "key": "basement", "value": test, "on": on})
    got = tick("half")
    assert got == {"undo": "Basement tests (202)", "writes": [{"element": "project", "mark": "mixed_use", "text": "Level 1: story=0, basement=6ft+12ft+half; Level 2: story=1"}]}
    assert tick("floor")["writes"][0]["text"] == "Level 1: story=0, basement=floor+6ft+12ft; Level 2: story=1"
    assert tick("6ft")["writes"][0]["text"] == "Level 1: story=0, basement=6ft+12ft; Level 2: story=1"                 # ticked already: as it is
    assert tick("6ft", False)["writes"][0]["text"] == "Level 1: story=0, basement=12ft; Level 2: story=1"
    assert tick("floor", False)["writes"][0]["text"] == "Level 1: story=0, basement=6ft+12ft; Level 2: story=1"         # not ticked: as it is
    for bad in ("yes", "floor+6ft", ALL, "", None, 1):
        with pytest.raises(ValueError):
            tick(bad)
    for on in (None, "true", 1):                                            # on or off is said, never taken for granted
        with pytest.raises(ValueError):
            tick("half", on)
    with pytest.raises(ValueError):                                         # only a floor given as 0 has tests to tick
        tick("half", True, "L2")
    rd["building"]["mixed_use"] = "Level 1: story=0, basement=12ft; Level 2: story=1"
    assert tick("12ft", False)["writes"][0]["text"] == "Level 1: story=0; Level 2: story=1"
    for test in ALL.split("+"):                                             # four clicks, each from what the one before wrote
        rd["building"]["mixed_use"] = tick(test)["writes"][0]["text"]
    assert rd["building"]["mixed_use"] == f"Level 1: story=0, basement={ALL}; Level 2: story=1"
    assert stage1.check(rd)["mixed"]["levels"][0]["basement"]["confirmed"]
    # another number takes the ticks away; 0 again starts with none
    again = actions.writes(rd, {"do": "mixed", "level": "L1", "key": "story", "value": "1"})["writes"][0]["text"]
    assert again == "Level 1: story=1; Level 2: story=1"
    rd["building"]["mixed_use"] = again
    rd["building"]["mixed_use"] = actions.writes(rd, {"do": "mixed", "level": "L1", "key": "story", "value": "0"})["writes"][0]["text"]
    assert stage1.check(rd)["mixed"]["levels"][0]["filter"] == NEEDS
    rd["building"]["mixed_use"] = f"Level 1: story=0, basement={ALL}, approach=separated"
    kept = actions.writes(rd, {"do": "mixed", "level": "L1", "key": "area", "value": "2100"})["writes"][0]["text"]
    assert kept == f"Level 1: approach=separated, story=0, basement={ALL}, area=2100"       # another answer keeps them
    assert actions.writes(rd, {"do": "mixed", "level": "L1", "key": "story", "value": None})["writes"][0]["text"] == "Level 1: approach=separated"


def test_one_story_with_more_levels_takes_the_smaller_area():
    """Table 506.2, Group I-4, Type IB: the one-story cell (121,000) is under the multistory one (181,500). A building given
    as one story with rooms on more levels, which column being unsettled, takes the smaller: never the larger by default."""
    b = {"construction_type": "IB", "sprinkler_system": "NFPA 13", "stories_above_grade": 1}
    assert mixed_use.allowed_area("I-4", b) == 121000 and mixed_use.allowed_area("I-4", {**b, "one_level": False}) == 121000
    assert mixed_use.allowed_area("I-4", {**b, "stories_above_grade": 2}) == 181500
    assert mixed_use.allowed_area("A-2", {**b, "construction_type": "VB", "one_level": False}) == 18000
    assert mixed_use.allowed_area("H-1", {**b, "one_level": False}) == 16500                 # a row with no SM column


def test_random_marks_never_make_a_basement_of_a_bare_zero():
    """Whatever the marks say: a floor given as 0 without all four ticks needs input, and every other floor reads exactly as
    if that floor had no number at all."""
    rnd, seen, rd = random.Random(3), 0, read(*rooms_on("L1"), *rooms_on("L2"))
    ids = ALL.split("+")
    for _ in range(400):
        marks = {}
        for name in ("Level 1", "Level 2"):
            m = {"story": rnd.choice([None, 0, 0, 1, 2]), "approach": rnd.choice([None, *mixed_use.APPROACHES])}
            if rnd.random() < .7:
                m["basement"] = rnd.sample(ids, rnd.randint(1, 4))
            marks[name] = m
        text = "; ".join(f"{n}: " + ", ".join(f"{k}={'+'.join(v) if isinstance(v, list) else v}" for k, v in m.items() if v is not None) for n, m in marks.items())
        facts = ONE_13.replace("stories_above_grade=1", f"stories_above_grade={rnd.choice([1, 2])}")
        _, got = two(text, facts, rd)
        bare = [n for n, m in marks.items() if m["story"] == 0 and set(m.get("basement") or ()) != set(ids)]
        without = "; ".join(f"{n}: " + ", ".join(f"{k}={'+'.join(v) if isinstance(v, list) else v}" for k, v in m.items() if v is not None and not (n in bare and k in ("story", "basement")))
                            for n, m in marks.items())
        _, unanswered = two(without, facts, rd)
        for card, same in zip(got["levels"], unanswered["levels"]):
            if card["name"] in bare:
                seen += 1
                assert card["filter"] == NEEDS and not card["approaches"] and not got["done"], text
            else:
                assert card == same, text
    assert seen > 100


def test_levels_whose_names_read_the_same_are_never_basements():
    """Two levels read under one name where answers are kept ("Lower:A", "Lower A") can't each be told a basement: both
    need renaming, and until then both count as stories, so a third floor never takes the one-story column from them."""
    rd = read(*rooms_on("L1"), *rooms_on("L2"), *rooms_on("L3"))
    rd["levels"] = [{"id": "L1", "name": "Lower:A", "elevation_ft": -10, "floor_sf": 2100}, {"id": "L2", "name": "Lower A", "elevation_ft": -5, "floor_sf": 2100},
                    {"id": "L3", "name": "Level 1", "elevation_ft": 0, "floor_sf": 2100}]
    rd["building"]["facts"], rd["building"]["mixed_use"] = ONE_13, f"Lower A: story=0, basement={ALL}; Level 1: story=1"
    a, b, up = stage1.check(rd)["mixed"]["levels"]
    assert a["filter"] == b["filter"] == NEEDS and "rename one" in a["reason"]
    assert "A-2, 18,000 sf" in column(up)


# ---- the floors that count as stories, against the stories the building is given (504.4) ----------------------------------

SCHOOL = "construction_type=VB; sprinkler_system=None; stories_above_grade=1; building_height_ft=20"        # E: one story in VB


def school(mixed, facts=SCHOOL):
    rd = read(*(room(n, use=u, area=1000, group=g, level=l) for l in ("L1", "L2") for n, u, g in (("Class", "classroom", "E"), ("Office", "office", "B"))))
    return two(mixed, facts, rd)[1]


def test_a_floor_that_still_counts_holds_the_other_floors_story_limit():
    """Review round 1: a bare 0 "still counts as a story" for Table 504.4 too, not only for Table 506.2's column. Group E
    is allowed one story in Type VB: with two floors that count and the building given as one, no card passes."""
    m = school("Level 1: story=0; Level 2: story=1, approach=separated")
    up = m["levels"][1]
    assert up["filter"] != PASS and [a["status"] for a in up["approaches"]].count("pass") == 0
    assert all("2 floors with rooms count as stories above grade plane and the building is given as 1 (504.4)" in a["notes"][0] for a in up["approaches"])
    # no numbers at all: the same (before, both cards passed at "stories 1 ≤ 1" and the step was done)
    m = school("Level 1: approach=separated; Level 2: approach=separated")
    assert not m["done"] and all(c["filter"] != PASS for c in m["levels"])
    # the lower floor a basement by its tests: one story above grade plane, as the building is given
    m = school(f"Level 1: story=0, basement={ALL}, approach=separated; Level 2: story=1, approach=separated")
    assert [c["filter"] for c in m["levels"]] == [PASS, PASS] and m["done"]
    assert not any("floors with rooms count" in n for c in m["levels"] for a in c["approaches"] for n in a["notes"])


def test_floors_of_one_story_count_once_and_more_stories_given_is_no_mismatch():
    m = school("Level 1: story=1; Level 2: story=1")                         # one story on two levels: its own person's check
    assert not any("floors with rooms count" in n for c in m["levels"] for a in c["approaches"] for n in a["notes"])
    assert all(c["filter"] != PASS and any("shared with" in n for a in c["approaches"] for n in a["notes"]) for c in m["levels"])
    m = school("Level 1: story=1; Level 2: story=2", SCHOOL.replace("stories_above_grade=1", "stories_above_grade=2"))
    assert not any("floors with rooms count" in n for c in m["levels"] for a in c["approaches"] for n in a["notes"])


# ---- 506.1.3: basements' area in all ----------------------------------------------------------------------------------------

def big(group, use, area, mixed, facts):
    rd = read(*(room(n, use=u, area=a, group=g, level=l) for l in ("L1", "L2") for n, u, g, a in ((group, use, group, area - 1100), ("Office", "office", "B", 1000))))
    rd["levels"][0]["floor_sf"] = rd["levels"][1]["floor_sf"] = area
    rd["building"]["facts"], rd["building"]["mixed_use"] = facts, mixed
    return stage1.check(rd)["mixed"]


def test_two_basements_over_a_one_story_buildings_area_are_a_persons_check():
    """506.1.3 is of the basements' total: 20,100 sf each is within A-2's 24,000 (VB, S1), 40,200 in all is not."""
    m = big("A-2", "dining", 20100, f"Level 1: story=0, basement={ALL}, approach=nonseparated; Level 2: story=0, basement={ALL}, approach=nonseparated", ONE_13)
    assert not m["done"]
    for c in m["levels"]:
        non = c["approaches"][1]
        assert c["filter"] != PASS and non["status"] == "review"
        assert "2 basements, 40,200 sf in all, over the 24,000 sf a one-story building may have" in non["notes"][0]
        assert mixed_use.quote("506.1.3") in non["notes"][0]
    # one basement under one story: its own card holds it to the one-story area, nothing more to say
    m = big("A-2", "dining", 20100, f"Level 1: story=0, basement={ALL}, approach=nonseparated; Level 2: story=1, approach=nonseparated", ONE_13)
    assert [c["filter"] for c in m["levels"]] == [PASS, PASS] and not any("506.1.3" in n for c in m["levels"] for a in c["approaches"] for n in a["notes"])


def test_a_basement_over_the_one_story_area_where_that_is_the_smaller_is_a_persons_check():
    """Group I-4, Type IB: a one-story building may have 121,000 sf, a taller one 181,500 a story. A 140,100 sf basement
    is within this building's own area and over the one 506.1.3 names."""
    two_ib = "construction_type=IB; sprinkler_system=NFPA 13; stories_above_grade=2; building_height_ft=30"
    marks = f"Level 1: story=0, basement={ALL}, approach=nonseparated; Level 2: story=1, approach=nonseparated"
    low, up = big("I-4", "day_care", 140100, marks, two_ib)["levels"]
    assert low["filter"] != PASS and low["approaches"][1]["status"] == "review"
    assert "over the 121,000 sf a one-story building may have, which for I-4 is less" in low["approaches"][1]["notes"][0]
    assert not any("506.1.3" in n for a in up["approaches"] for n in a["notes"])
    low, _ = big("I-4", "day_care", 120000, marks, two_ib)["levels"]
    assert not any("506.1.3" in n for a in low["approaches"] for n in a["notes"])


# ---- review round 2 -----------------------------------------------------------------------------------------------------------

def test_one_answer_is_never_read_for_two_levels():
    """Two levels read under one name: whose answer the kept one is isn't known, so it is neither's. Each counts as a story
    of its own, whatever number the name was given (round 1 covered a 0; a shared story=1 still made one story of two)."""
    rd = read(*rooms_on("L1"), *rooms_on("L2"), *rooms_on("L3"))
    rd["levels"] = [{"id": "L1", "name": "Lower:A", "elevation_ft": 0, "floor_sf": 2100}, {"id": "L2", "name": "Lower A", "elevation_ft": 10, "floor_sf": 2100},
                    {"id": "L3", "name": "Top", "elevation_ft": 20, "floor_sf": 2100}]
    rd["building"]["facts"] = "construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=2; building_height_ft=30"
    rd["building"]["mixed_use"] = "Lower A: story=1; Top: story=2, approach=nonseparated"
    a, b, top = stage1.check(rd)["mixed"]["levels"]
    assert a["filter"] == b["filter"] == NEEDS and top["filter"] != PASS
    assert all("3 floors with rooms count as stories above grade plane and the building is given as 2" in x["notes"][0] for x in top["approaches"])
    # round 3: the note says what to do first, since no number can be given to those two until one is renamed
    assert all("Lower:A, Lower A read as one name where answers are kept: rename one in Revit first. Give each floor" in x["notes"][0] for x in top["approaches"])
    assert not any("rename" in n for c in school("Level 1: approach=separated; Level 2: approach=separated")["levels"] for x in c["approaches"] for n in x["notes"])


def test_a_bare_zero_on_a_floor_with_no_group_still_asks_for_its_tests():
    """Round 2: a floor of a mixed building whose rooms have no group is a person's check, but its 0 is asked first."""
    rd = read(*rooms_on("L2"), room("Plant", use="storage", area=500, group="none", level="L1"))
    rd["levels"][0]["floor_sf"] = rd["levels"][1]["floor_sf"] = 2100
    rd["building"]["facts"], rd["building"]["mixed_use"] = ONE_13, "Level 1: story=0; Level 2: story=1"
    low = stage1.check(rd)["mixed"]["levels"][0]
    assert low["filter"] == NEEDS and low["reason"] == T["needs"]
    rd["building"]["mixed_use"] = f"Level 1: story=0, basement={ALL}; Level 2: story=1"
    low = stage1.check(rd)["mixed"]["levels"][0]
    assert low["filter"] != NEEDS and "No group on this story" in low["reason"]


def test_a_tick_after_the_floors_number_changed_is_let_go_not_the_number():
    """Round 2: another number typed for a floor at 0, then a click that lands on one of its tick boxes: the number is
    kept and the tick, which no longer means anything, is dropped. Alone, such a tick is still refused."""
    rd, _ = two(f"Level 1: story=0, basement={ALL}; Level 2: story=1")
    story = {"do": "mixed", "level": "L1", "key": "story", "value": "1"}
    tick = {"do": "mixed", "level": "L1", "key": "basement", "value": "half", "on": False}
    got = actions.writes(rd, {"do": "several", "actions": [story, tick]})
    assert got == {"undo": "Story above grade plane", "writes": [{"element": "project", "mark": "mixed_use", "text": "Level 1: story=1; Level 2: story=1"}]}
    with pytest.raises(ValueError):                                         # a tick for another floor not at 0: still refused
        actions.writes(rd, {"do": "several", "actions": [story, {**tick, "level": "L2"}]})
    with pytest.raises(ValueError):                                         # and one that isn't a test
        actions.writes(rd, {"do": "several", "actions": [story, {**tick, "value": "all"}]})
    # the number set to 0 and then a tick, in one go: the tick counts from the 0 just written
    rd["building"]["mixed_use"] = "Level 1: story=1; Level 2: story=1"
    got = actions.writes(rd, {"do": "several", "actions": [{**story, "value": "0"}, {**tick, "on": True}]})
    assert got["writes"][0]["text"] == "Level 1: story=0, basement=half; Level 2: story=1"


# ---- review round 4 -----------------------------------------------------------------------------------------------------------

def test_a_group_not_permitted_never_switches_off_the_basements_check():
    """Round 4: a group that Table 506.2 doesn't permit, anywhere in the building (here on a level not ticked, which has no
    card of its own to fail), left the two basements' 506.1.3 check out: both passed and the step was done."""
    rd = read(*(room(n, use=u, area=a, group=g, level=l) for l in ("L1", "L2") for n, u, g, a in (("A-2", "dining", "A-2", 19000), ("Office", "office", "B", 1000))))
    rd["levels"][0]["floor_sf"] = rd["levels"][1]["floor_sf"] = 20100
    rd["building"]["facts"] = ONE_13
    rd["building"]["mixed_use"] = f"Level 1: story=0, basement={ALL}, approach=separated; Level 2: story=0, basement={ALL}, approach=separated"
    rd["groups_elsewhere"] = [{"level": "Level 3", "group": "I-2", "area_sf": 500}]
    assert mixed_use.allowed_area("I-2", {**mixed_use.building(rd)[0], "stories_above_grade": 1, "one_level": True}) is None   # what the test stands on
    m = stage1.check(rd)["mixed"]
    assert not m["done"]
    for c in m["levels"]:
        assert c["filter"] != PASS and all(a["status"] != "pass" for a in c["approaches"])
        assert all("I-2 in this building is not permitted" in a["notes"][0] and mixed_use.quote("506.1.3") in a["notes"][0] for a in c["approaches"])


def test_a_level_not_ticked_whose_name_reads_the_same_also_takes_the_answer_away():
    """Round 4: the answer kept under a name two levels share may have been ticked for the other one, while its plan was
    the one ticked. The other level being unticked (or ticked with no rooms) changes nothing: rename one first."""
    def low(**more):
        rd = read(*rooms_on("L1"))
        rd["levels"] = [{"id": "L1", "name": "Lower A", "elevation_ft": 0, "floor_sf": 2100}]
        rd["building"]["facts"], rd["building"]["mixed_use"] = ONE_13, f"Lower A: story=0, basement={ALL}, approach=separated"
        rd.update(more)
        m = stage1.check(rd)["mixed"]
        return m, m["levels"][0]
    m, c = low()
    assert c["basement"]["confirmed"]                                       # alone, the answer is its own
    for more in ({"groups_elsewhere": [{"level": "Lower:A", "group": "B", "area_sf": 500}]}, {"unread_levels": ["Lower:A"]}):
        m, c = low(**more)
        assert not m["done"] and c["filter"] == NEEDS and "rename one" in c["reason"]
    rd = read(*rooms_on("L1"))                                              # a ticked level with no rooms on it
    rd["levels"] = [{"id": "L1", "name": "Lower A", "elevation_ft": 0, "floor_sf": 2100}, {"id": "L2", "name": " Lower A", "elevation_ft": 10}]
    rd["building"]["facts"], rd["building"]["mixed_use"] = ONE_13, f"Lower A: story=0, basement={ALL}, approach=separated"
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert c["filter"] == NEEDS and "rename one" in c["reason"]


def test_a_group_not_permitted_on_another_level_fails_every_approach_of_this_story():
    """A level not ticked has no card to fail: I-2 isn't permitted in Type VB (Table 506.2), so no story of the building
    passes as separated or accessory either (nonseparated already took the building's groups)."""
    for where in ("unticked", "ticked"):
        rd = read(*rooms_on("L1"), *(rooms_on("L2") if where == "unticked" else [room("Ward", use="dining", area=500, group="I-2", level="L2")]))
        rd["levels"][0]["floor_sf"] = rd["levels"][1]["floor_sf"] = 2100
        rd["building"]["facts"] = "construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=3; building_height_ft=30"
        rd["building"]["mixed_use"] = "Level 1: story=1, approach=separated; Level 2: story=2, approach=separated"
        if where == "unticked":
            rd["groups_elsewhere"] = [{"level": "Level 3", "group": "I-2", "area_sf": 100}]
        name = "Level 3" if where == "unticked" else "Level 2"
        m = stage1.check(rd)["mixed"]
        c = m["levels"][0]
        assert not m["done"] and c["filter"] != PASS
        assert [a["status"] for a in c["approaches"]] == ["fail", "fail", "fail"], where
        for a in (c["approaches"][0], c["approaches"][2]):
            assert any(l.startswith(f"{name}: I-2 is not permitted in this type of construction (Table") for l in a["math"])
    rd["groups_elsewhere"] = []                                            # a permitted group there: nothing said
    rd = read(*rooms_on("L1"), *rooms_on("L2"))
    rd["levels"][0]["floor_sf"] = rd["levels"][1]["floor_sf"] = 2100
    rd["building"]["facts"] = "construction_type=VB; sprinkler_system=NFPA 13; stories_above_grade=3; building_height_ft=30"
    rd["building"]["mixed_use"] = "Level 1: story=1, approach=separated; Level 2: story=2, approach=separated"
    rd["groups_elsewhere"] = [{"level": "Level 3", "group": "B", "area_sf": 100}]
    c = stage1.check(rd)["mixed"]["levels"][0]
    assert not any("not permitted" in l for a in c["approaches"] for l in a["math"])
