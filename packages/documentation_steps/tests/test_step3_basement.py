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
    assert after("506.1.3 Basements. ", 2) == plain("506.1.3 Basements. " + T["turns_on"]["506.1.3"])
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
    assert "6 ft or less above grade plane" in six and "floor next above" in six
    assert "12 ft or less above the finished ground at every point" in twelve
    assert "more than 6 ft above the finished ground along half the building's perimeter or less" in half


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
    for junk in ("yes", "floor+floor", "floor+6ft+12ft+half+more", "", "all", "FLOOR"):
        assert mixed_use.picks(f"L: story=0, basement={junk}")["L"] == {"story": 0}, junk
    assert not mixed_use.is_basement(mixed_use.picks(f"L: story=1, basement={ALL}")["L"])
    assert not mixed_use.is_basement(mixed_use.picks(f"L: basement={ALL}")["L"])
    assert mixed_use.write_picks(mixed_use.picks(f"L: story=1, basement={ALL}")) == "L: story=1"
    assert mixed_use.write_picks(mixed_use.picks(f"L: basement={ALL}, area=900")) == "L: area=900"
    assert mixed_use.write_picks({"L": {"story": 0, "basement": ["half", "junk"]}}) == "L: story=0"


def test_the_clicks():
    rd, _ = two("Level 1: story=0; Level 2: story=1")
    tick = lambda value, level="L1": actions.writes(rd, {"do": "mixed", "level": level, "key": "basement", "value": value})
    got = tick("6ft+floor")
    assert got == {"undo": "Basement tests (202)", "writes": [{"element": "project", "mark": "mixed_use", "text": "Level 1: story=0, basement=floor+6ft; Level 2: story=1"}]}
    assert tick(None)["writes"][0]["text"] == "Level 1: story=0; Level 2: story=1"
    for bad in ("yes", "floor+floor", "", 1):
        with pytest.raises(ValueError):
            tick(bad)
    with pytest.raises(ValueError):                                         # only a floor given as 0 has tests to tick
        tick(ALL, "L2")
    rd["building"]["mixed_use"] = tick(ALL)["writes"][0]["text"]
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
