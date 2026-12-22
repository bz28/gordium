"""Step 06, Set room exit limits: every value of Table 1006.2.1 is the code's own, the paths are the route code's on rooms
worked by hand, and nothing passes that isn't known."""
import json
import math
import random
import re
from pathlib import Path

import pytest
import yaml
from documentation_steps import actions, exit_limits, stage1, tables
from documentation_steps.exit_limits import limit, rows, verdict
from documentation_steps.finding import FAIL, NEEDS, PASS
from exit_plans import corridor, door, geo, office, on_a_corridor, rect, said
from rule_format.rulebook import code_cache
from steps_model import read, room

REPO = Path(__file__).resolve().parents[3]
CHAPTER_10 = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general/chapter_10.yaml"
# the code's text, kept outside the repo (copyright): the Building Code rulebook's own extraction of the 2025 BCNYS
BOOK = code_cache() / "729d2db7ca361764cc8ce131f89a42a5fef5b22ce819fa96f428865aaacc4ca9" / "gov.ny.building.2025.text_5d7ccd91035b1321.jsonl"
T = tables._read("exit_limits")


def stated(r) -> dict:
    """The people the room is drawn with (its area over its factor), as an entry of Step 05's."""
    return {"room": r.id, "people": r.load[0] if r.load and r.load[0] is not None and r.load[0] == r.load[1] else None,
            "group": r.approved if r.approved and r.approved != "none" else None, "review": False, "scheduled": None, "scheduled_over": False}


@pytest.fixture(autouse=True)
def people(request, monkeypatch):
    """These tests are about paths and the table, on small floors that state no floor area, so Step 05 would count no gross
    room on them: each room has the people it is drawn with. The tests with step_05 in their name use Step 05's own count."""
    if "step_05" in request.node.name:
        return
    real = stage1.occupant_count.check
    monkeypatch.setattr(stage1.occupant_count, "check", lambda read, levels, rooms, mixed: {**real(read, levels, rooms, mixed), "rooms": [stated(r) for r in rooms]})


def page(n: int) -> list:
    if not BOOK.exists():
        pytest.skip(f"the code's text isn't here ({BOOK})")
    with BOOK.open(encoding="utf-8") as f:
        return [r["text"] for r in map(json.loads, f) if r.get("page") == n]


def plain(s):
    return re.sub(r"[^a-z0-9.]+", "", s.lower().replace("- ", ""))


# ---- the table and the words are the code's ---------------------------------------------------------------------------

def test_every_row_of_table_1006_2_1_is_read_back_from_the_code():
    """Each row's line is on the table's page word for word, and its four cells are that line's, the footnote letters
    the extraction runs into them taken off ("75a" is 75 with note a; "I-2d" is I-2 with note d)."""
    lines = page(T["page"])
    start = lines.index("TABLE 1006.2.1—SPACES WITH ONE EXIT OR EXIT ACCESS DOORWAY")
    end = lines.index("NP = Not Permitted.")
    printed = [l for l in lines[start:end] if re.match(r"^[A-Z](-\d)?[a-z]?(\[fn[a-z]\])?[, ]", l) and re.search(r" \d+ ", l)]
    assert printed == [row["line"] for row in T["table_1006_2_1"].values()]          # all 13, in the code's order
    for name, row in T["table_1006_2_1"].items():
        head, most, a, b, s = re.fullmatch(r"(.+?) (\d+) (NP|\d+) (NP|\d+) (\d+)(?:[a-z]|\[fn[a-z],?\]| )*", row["line"]).groups()
        assert f"{most} {a} {b} {s}" == row["cells"], name
        groups = [re.sub(r"(?<=\d)[a-z]$", "", g) for g in re.sub(r"\[fn[a-z]\]", "", head).split(", ")]
        assert ", ".join(groups) == name, name


def test_the_table_as_the_second_reader_read_it_from_the_page_picture():
    """The answer key (an independent reader, from the picture of PDF page 315): 13 rows, 16 NP cells, none sprinklered."""
    key = {"A, E, M": "49 75 75 75", "B": "49 100 75 100", "F": "49 75 75 100", "H-1, H-2, H-3": "3 NP NP 25", "H-4, H-5": "10 NP NP 75",
           "I-1, I-2, I-4": "10 NP NP 75", "I-3": "10 NP NP 100", "R-1": "10 NP NP 75", "R-2": "20 NP NP 125", "R-3": "20 NP NP 125",
           "R-4": "20 NP NP 125", "S": "29 100 75 100", "U": "49 100 75 75"}
    assert {n: r["cells"] for n, r in T["table_1006_2_1"].items()} == key
    cells = [c for r in key.values() for c in r.split()]
    assert len(key) == 13 and cells.count("NP") == 16 and all(r.split()[3] != "NP" for r in key.values())


def test_every_group_has_one_row():
    listed = [g for r in T["table_1006_2_1"].values() for g in r["groups"]]
    assert sorted(listed) == sorted(tables.groups()) and len(set(listed)) == len(listed)


def test_every_quote_is_the_codes_own_words():
    for key, q in T["quotes"].items():
        assert plain(q["text"]) in plain(" ".join(page(q["page"]))), key
    assert T["printed_page"] == T["page"] - 21
    assert f"{T['printed_page']} 2025 BUILDING CODE OF NEW YORK STATE" in page(T["page"])
    assert str(T["open_garage_ft"]) in T["quotes"]["note f"]["text"] and str(T["boiler_room_sf"]) in T["quotes"]["1006.2.2.1"]["text"]


def test_the_table_is_the_building_code_rulebooks():
    """The rulebook's drafted rules for Table 1006.2.1 (chapter_10.yaml) hold the same people and the same feet."""
    rules = yaml.safe_load(CHAPTER_10.read_text(encoding="utf-8"))
    rules = rules if isinstance(rules, list) else [r for v in rules.values() if isinstance(v, list) for r in v]
    seen = set()
    for r in rules:
        if not (isinstance(r, dict) and re.match(r"general\.bc_table_1006_2_1_(?!other)", r.get("id", ""))):
            continue
        check = " ".join(r["check"].split())
        most = int(re.search(r"space_occupant_load <= (\d+)", check).group(1))
        open_ = re.search(r"space_common_path <= \((\d+) if .*? else \((\d+) if space_occupant_load <= 30 else (\d+)\)\)", check)
        feet = (int(open_.group(2)), int(open_.group(3)), int(open_.group(1))) if open_ else \
            (None, None, int(re.search(r"space_common_path <= (\d+)\)", check).group(1)))
        for g in re.findall(r'"([A-Z](?:-\d)?)"', r["applies_when"]):
            assert rows()[g][1:] == (most, *feet), (r["id"], g)
            seen.add(g)
    assert seen == set(tables.groups()) - {"I-4"}          # I-4's rule is 1006.2.1's own, below
    i4 = " ".join(next(r for r in rules if r.get("id") == "general.bc_1006_2_1_two_exits")["check"].split())
    assert "space_occupant_load <= 10" in i4 and i4.endswith("space_common_path <= 75)") and rows()["I-4"][1:] == (10, None, None, 75)


# ---- the table's columns ----------------------------------------------------------------------------------------------

def test_rows_that_look_alike_but_are_not():
    assert rows()["U"][1:] == (49, 100, 75, 75) and rows()["B"][1:] == (49, 100, 75, 100) and rows()["S-1"][1:] == (29, 100, 75, 100)
    assert rows()["F-1"][1:] == (49, 75, 75, 100) and rows()["A-2"][1:] == (49, 75, 75, 75)


def test_columns_by_people_and_sprinkler_system():
    assert (limit("B", 30, "None").best, limit("B", 31, "None").best, limit("B", 31, "NFPA 13").best) == (100, 75, 100)
    assert limit("R-2", 4, "None").best is None and limit("R-2", 4, "NFPA 13").best == 125
    assert limit("R-2", 4, "NFPA 13D").best is None                      # note a: 903.3.1.3 never counts for R-2
    r = limit("R-2", 4, "NFPA 13R")                                      # counts only where 903.3.1.2 allows: a person's check
    assert (r.best, r.worst) == (125, None) and r.check
    b = limit("B", 31, "NFPA 13R")
    assert (b.best, b.worst) == (100, 75) and b.check
    assert limit("H-3", 2, "NFPA 13R").best is None and limit("H-3", 2, "NFPA 13").best == 25      # note b


# ---- the answer key's worked examples (gordium_archive/briefs/steps_03_07/answer_keys/egress.md, examples 6 to 10) ----------

def v(**kw):
    base = dict(group="B", people=10, system="NFPA 13", used_ft=20.0, doors=1, confirmed=True, mixed=True)
    return verdict(**{**base, **kw})


def test_example_6_an_a2_room_with_49_people_and_with_50():
    for system in ("None", "NFPA 13"):
        assert v(group="A-2", people=49, used_ft=75.0, system=system)["k"] == "pass"          # "exceeds": 49 and 75 are within
        assert v(group="A-2", people=50, used_ft=10.0, system=system)["k"] == "fail"
        assert v(group="A-2", people=49, used_ft=75.01, system=system)["k"] == "fail"          # either one alone is enough


def test_example_7_an_r2_dwelling_unit():
    for people, feet in ((1, 0.0), (4, 40.0), (20, 125.0)):
        got = v(group="R-2", people=people, used_ft=feet, system="None")
        assert got["k"] == "fail" and "Not permitted" in got["why"]            # NP is never 0 ft, nor missing data
    assert v(group="R-2", people=20, used_ft=125.0)["k"] == "pass"
    assert v(group="R-2", people=21, used_ft=10.0)["k"] == "fail" and v(group="R-2", people=20, used_ft=125.1)["k"] == "fail"
    assert v(group="R-2", people=4, used_ft=40.0, system="NFPA 13D")["k"] == "fail"           # a 13D system doesn't meet note a
    assert v(group="R-2", people=4, used_ft=40.0, system="NFPA 13R")["k"] == "person"         # never a pass on a 13R not checked


def test_example_8_a_mercantile_room_with_9_people_and_76_ft():
    for system in ("None", "NFPA 13"):
        assert v(group="M", people=9, used_ft=76.0, system=system)["k"] == "fail"
        assert v(group="M", people=9, used_ft=75.0, system=system)["k"] == "pass"


def test_example_9_a_group_b_room_at_80_ft():
    assert v(people=30, used_ft=80.0, system="None")["k"] == "pass"        # up to 30 people: 100 ft
    assert v(people=31, used_ft=80.0, system="None")["k"] == "fail"        # over 30: 75 ft
    assert v(people=30, used_ft=80.0)["k"] == "pass" and v(people=31, used_ft=80.0)["k"] == "pass"       # sprinklered: 100 ft
    assert v(people=31, used_ft=80.0, system="NFPA 13R")["k"] == "person"  # between the two columns: a person's check


def test_example_10_an_unoccupied_mechanical_room():
    mech = tables.uses()["mechanical"]
    held = dict(group="B", use=mech, area=300.0, unoccupied=True)
    got = v(**held, people=1, used_ft=140.0)
    assert got["k"] == "exempt" and "exception 3" in got["why"]            # the path isn't tested
    assert v(**held, people=50, used_ft=10.0)["k"] == "fail"               # the people still are
    assert v(**{**held, "unoccupied": False}, people=1, used_ft=140.0)["k"] == "fail"
    assert v(**{**held, "area": 600.0}, people=2, used_ft=10.0)["k"] == "person"       # 1006.2.2.1: over 500 sq ft, never passed here
    assert v(group="B", use=tables.uses()["office"], unoccupied=True, used_ft=140.0)["k"] == "fail"      # only a mechanical room


def test_s_holds_29_and_u_is_not_b():
    assert v(group="S-1", people=29, used_ft=100.0)["k"] == "pass" and v(group="S-1", people=30, used_ft=10.0)["k"] == "fail"
    assert v(group="U", people=5, used_ft=80.0)["k"] == "fail" and v(group="U", people=5, used_ft=80.0, system="None")["k"] == "pass"
    assert v(group="F-1", people=5, used_ft=80.0, system="None")["k"] == "fail" and v(group="F-1", people=5, used_ft=80.0)["k"] == "pass"


def test_notes_c_d_e_f_and_g():
    assert v(group="A-1", use=tables.uses()["theater"])["k"] == "input"                       # c: fixed seats, 1030.8
    assert v(group="I-2")["k"] == "input"                                                    # d: 407.4
    assert v(group="R-3", used_ft=200.0, mixed=False)["k"] == "exempt"                       # e: only in a mixed building
    assert v(group="R-3", used_ft=200.0, mixed=True)["k"] == "fail"
    assert v(group="R-3", used_ft=200.0, mixed=None)["k"] == "input"                         # not known yet: never a pass
    assert v(group="R-3", people=21, mixed=False)["k"] == "fail"                             # the people still count
    assert v(group="R-4", used_ft=200.0, mixed=False)["k"] == "input"                        # the note speaks only of R-3
    assert v(group="R-4", used_ft=120.0, mixed=False)["k"] == "pass"
    park = tables.uses()["parking"]
    assert v(group="S-2", people=29, system="None", used_ft=90.0, use=park)["k"] == "pass"
    assert v(group="S-2", people=29, system="NFPA 13", used_ft=100.1, use=park)["k"] == "fail"
    assert v(group="R-3", system="NFPA 13D")["k"] == "input" and v(group="R-4", system="NFPA 13D")["k"] == "input"       # g


def test_the_verdicts_words_are_the_designs():
    assert v()["title"] == "One way out works" and v(used_ft=101.0)["title"] == "Needs two ways out"
    assert v(used_ft=101.0, doors=2)["title"] == "Handed on to Step 09" and v(used_ft=101.0, doors=2)["filter"] == "handed"
    assert v(people=50, doors=3)["k"] == "doors" and v(group="R-2", system="None", doors=2)["k"] == "doors"
    assert v(confirmed=False)["title"] == "Confirm the choice" and v(confirmed=False)["filter"] == NEEDS
    assert v(group=None)["k"] == v(people=None)["k"] == v(system=None)["k"] == v(used_ft=None)["k"] == v(problem="No door found.")["k"] == "input"
    for got in (v(used_ft=101.0), v(people=50), v(group="R-2", system="None")):
        assert "fails" not in got["why"].lower() and "fail" not in got["title"].lower()      # the open question: never "fails the limit"


def test_random_rooms_never_pass_on_a_missing_figure():
    """Whatever else is said, a room with no group, no people count, no sprinkler answer or no path measured (no door,
    no corridor) never passes; and one that passes is within the table, written again here on its own."""
    rnd = random.Random(6)
    table = {"A": (49, 75, 75, 75), "E": (49, 75, 75, 75), "M": (49, 75, 75, 75), "B": (49, 100, 75, 100), "F": (49, 75, 75, 100),
             "H-1": (3, 0, 0, 25), "H-2": (3, 0, 0, 25), "H-3": (3, 0, 0, 25), "H-4": (10, 0, 0, 75), "H-5": (10, 0, 0, 75), "I-1": (10, 0, 0, 75),
             "I-2": (10, 0, 0, 75), "I-4": (10, 0, 0, 75), "I-3": (10, 0, 0, 100), "R-1": (10, 0, 0, 75), "R-2": (20, 0, 0, 125),
             "R-3": (20, 0, 0, 125), "R-4": (20, 0, 0, 125), "S": (29, 100, 75, 100), "U": (49, 100, 75, 75)}
    uses = [None, tables.uses()["office"], tables.uses()["mechanical"], tables.uses()["parking"], tables.uses()["theater"]]
    passed = 0
    for _ in range(40000):
        kw = dict(group=rnd.choice([None, *tables.groups()]), people=rnd.choice([None, 0, 1, 3, 4, 10, 11, 20, 21, 29, 30, 31, 49, 50, 300]),
                  system=rnd.choice([None, "None", "NFPA 13", "NFPA 13R", "NFPA 13D"]), used_ft=rnd.choice([None, 0.0, 24.9, 25.0, 25.1, 74.0, 75.0, 75.2, 99.0, 100.0, 100.4, 125.0, 126.0, 400.0]),
                  doors=rnd.choice([0, 1, 1, 2, 3]), unoccupied=rnd.random() < .3, confirmed=rnd.random() < .7, mixed=rnd.choice([None, True, False]),
                  use=rnd.choice(uses), area=rnd.choice([None, 80.0, 500.0, 501.0]), problem=rnd.choice([None, None, "No door found."]))
        got = verdict(**kw)
        if got["filter"] != PASS:
            continue
        passed += 1
        g = kw["group"]
        free = g == "R-3" and kw["mixed"] is False        # note e: no path column is this room's, so no sprinkler answer is needed
        assert None not in (g, kw["people"], kw["used_ft"]) and (kw["system"] is not None or free) and kw["problem"] is None, kw
        u = kw["use"].id if kw["use"] else None
        assert not (u == "mechanical" and not kw["unoccupied"]) and not (u == "cold_storage" and kw["area"] not in (80.0, 500.0)), kw
        if free:
            continue
        most, a, b, s = table[g if g in table else g[0]]
        assert kw["people"] <= most, kw
        # NFPA 13R and 13D alone never earn the sprinkler column: such a room passes only within the other one
        feet = s if kw["system"] == "NFPA 13" else a if kw["people"] <= 30 else b
        assert feet > 0, kw                                                                 # NP never passes
        off_the_path = kw["unoccupied"] and kw["use"] is uses[2] or g == "R-3" and kw["mixed"] is False
        assert off_the_path or kw["used_ft"] <= feet and kw["confirmed"], kw
        assert not (kw["use"] is uses[2] and (kw["area"] is None or kw["area"] > 500)), kw
        assert kw["use"] is not uses[4] and g != "I-2", kw
    assert passed > 300


# ---- rooms worked by hand: the path is the route code's --------------------------------------------------------------

def exits(rd):
    return stage1.check(rd)["exits"]


def card(rd, r):
    return next(c for c in exits(rd)["rooms"] if c["room"] == r["id"])


def click(rd, **action):
    """A click, written into the read as Revit would write it."""
    for w in actions.writes(rd, {"do": "exit", **action})["writes"]:
        assert w["element"] == "project"
        rd["building"][w["mark"]] = w["text"]
    return rd


EW = "@ways: out=e@40.25/19.50 w@-20.25/19.50"      # the test corridor's two end doors, ticked where they stand
HAND = math.hypot(10, 15.25)          # 18.24 ft: from the far corner (0, 0) straight to the middle of the door (10, 15.25)
OVER = 0.5                            # ft: the route code's figure is a proved bound, a few inches over the longest sample


def test_a_room_on_a_corridor_by_hand():
    """The far corner to the middle of the door in a straight line (1 ft clear of the jamb: the line passes 1.12 ft from
    it), where the corridor goes two ways: 18.24 ft."""
    rd, r, _ = on_a_corridor()
    c = card(rd, r)
    assert HAND - 1e-6 <= c["far_ft"] <= HAND + OVER and c["used_ft"] == c["far_ft"]
    line = c["lines"][0]
    assert line["stop"] == [10.0, 15.25] and line["line"][-1] == [10.0, 15.25] and line["from"] in ([0.0, 0.0], [20.0, 0.0])
    assert len(line["ways"]) == 2 and "Door e" in c["stops_at"] and "Door w" in c["stops_at"]
    assert (c["k"], c["limit"]["words"], c["doors"]) == ("confirm", "49 people · 100 ft", 1)
    assert stage1.check(rd)["steps"]["6"] == {"done": False}


def test_the_tick_passes_it_and_holds_only_for_that_decision_point():
    rd, r, _ = on_a_corridor()
    click(rd, room=r["id"], key="confirmed", value=True)
    assert card(rd, r)["k"] == "pass" and exits(rd)["alone"]          # its own verdict: done waits on Step 05 too (test_step6_tick.py)
    moved = json.loads(json.dumps(rd))
    moved["floors"][0]["doors"][0]["at"] = [14, 15.25]           # the door moves 4 ft: another decision point
    assert card(moved, r)["k"] == "confirm" and not card(moved, r)["confirmed"]
    other = json.loads(json.dumps(rd))
    way = next(d for d in other["floors"][0]["doors"] if d["id"] == "e")
    other["building"]["exit_limits"] = other["building"]["exit_limits"].replace("out=e@", "out=another@")
    way["id"] = "another"                                    # the same place to choose, but not the ways that were ticked
    assert card(other, r)["stop"] == card(rd, r)["stop"] and card(other, r)["k"] == "confirm"
    bare = json.loads(json.dumps(rd))
    bare["building"]["exit_limits"] = rd["building"]["exit_limits"].split(", to=")[0]      # a tick that names no ways
    assert card(bare, r)["k"] == "confirm"
    click(rd, room=r["id"], key="confirmed", value=False)
    assert card(rd, r)["k"] == "confirm" and rd["building"]["exit_limits"] == EW


def test_a_side_corridor_that_goes_one_way_runs_the_path_on():
    """The design's Bar: the door opens on a side corridor closed at this end, 20 ft long, with a door to the main
    corridor at its far end. 18.24 ft to the room's door, then 20.5 ft straight to the middle of that door: 38.74 ft.
    The route code's rule for a dead end (one path until the routes leave it, decision 5 of the route note) runs it on
    into the main corridor, never past its middle line, 4.25 ft further: nothing short of 38.74 ft, the cautious side."""
    r, side, main = office(), corridor("Side corridor"), corridor("Main corridor")
    rd = read(r, side, main, facts="sprinkler_system=NFPA 13")
    rd["building"]["exit_limits"] = "@ways: out=e@40.25/40.00 w@-20.25/40.00"
    rd["levels"] = rd["levels"][:1]
    rd["floors"] = [{"level": "L1", "rooms": [geo(r, rect(0, 0, 20, 15)), geo(side, rect(7, 15.5, 13, 35.5)), geo(main, rect(-20, 36, 40, 44))],
                     "doors": [door("d", (10, 15.25), r, side), door("j", (10, 35.75), side, main), door("w", (-20.25, 40), main, None),
                               door("e", (40.25, 40), main, None)], "fixed": []}]
    c = card(rd, r)
    assert HAND + 20.5 - 1e-6 <= c["far_ft"] <= HAND + 20.5 + 4.25 + OVER
    assert 35.75 <= c["lines"][0]["stop"][1] <= 40.0 and "Door e" in c["stops_at"] and "Door w" in c["stops_at"]


def test_a_counter_in_the_way_is_walked_round():
    """A counter 12 ft long across the room, 1 ft clear each end: from below its middle the walk is at least
    9.22 + 3 + 9.38 = 21.6 ft, and no shorter anywhere than with no counter."""
    plain_, r0, _ = on_a_corridor()
    rd, r, _ = on_a_corridor(fixed=[{"id": "k", "name": "Counter", "outline": rect(4, 6, 16, 9)}])
    c = card(rd, r)
    assert c["far_ft"] >= 21.6 and c["far_ft"] > card(plain_, r0)["far_ft"] + 1 and len(c["lines"][0]["line"]) > 2


def test_the_farthest_point_decides_a_nearer_point_never_passes():
    r = room("Office", use="office", area=150.0 * 31, group="B")
    wide = dict(room_loops=[rect(0, 0, 20, 15)], sprinklers="None")
    rd, r, c = on_a_corridor(r, **wide)
    rd["floors"][0]["rooms"][0]["loops"] = [rect(-70, 0, 20, 15)]           # 90 ft long: 81.4 ft from its far corner
    rd["floors"][0]["rooms"][1]["loops"] = [rect(-90, 15.5, 40, 23.5)]
    rd["floors"][0]["doors"][1]["at"] = [-90.25, 19.5]
    rd["building"]["exit_limits"] = FAR = said(rd["floors"][0], "e", "w")      # ticked again where the west door now stands
    far = math.hypot(80, 15.25)
    assert far <= card(rd, r)["far_ft"] <= far + 1.5 and card(rd, r)["k"] == "fail"       # 31 people, no sprinklers: 75 ft
    click(rd, room=r["id"], key="point", value=[10, 12])                    # a point by the door
    got = card(rd, r)
    assert got["start"] == "mine" and got["mine_ft"] < 5 and got["used_ft"] == got["far_ft"] and got["k"] == "fail"
    assert [l["mine"] for l in got["lines"]] == [True, False]
    click(rd, room=r["id"], key="point", value=None)
    assert card(rd, r)["start"] == "far" and rd["building"]["exit_limits"] == FAR


def test_a_point_is_kept_while_the_room_keeps_its_shape():
    rd, r, _ = on_a_corridor()
    click(rd, room=r["id"], key="point", value=[3, 3])
    assert card(rd, r)["start"] == "mine" and "at=3.00 3.00" in rd["building"]["exit_limits"]
    assert math.hypot(7, 12.25) - 1e-6 <= card(rd, r)["mine_ft"] <= math.hypot(7, 12.25) + 1e-6       # straight to the door
    rd["floors"][0]["rooms"][0]["loops"] = [rect(0, -5, 20, 15)]            # the room grows: back to the farthest point
    assert card(rd, r)["start"] == "far" and card(rd, r)["mine_ft"] is None
    with pytest.raises(ValueError):
        click(rd, room=r["id"], key="point", value=[50, 50])                # not in the room
    with pytest.raises(ValueError):
        click(rd, room=r["id"], key="unoccupied", value=True)               # not a mechanical room


def test_two_doors_over_a_limit_go_to_step_09():
    r = room("Hall", use="office", area=150.0 * 50, group="B")
    rd, r, c = on_a_corridor(r, extra_doors=[])
    rd["floors"][0]["doors"].append(door("d2", (4, 15.25), r, c))
    got = card(rd, r)
    assert (got["k"], got["title"], got["filter"], got["doors"]) == ("doors", "Handed on to Step 09", "handed", 2)
    one, r1, _ = on_a_corridor(room("Hall", use="office", area=150.0 * 50, group="B"))
    assert card(one, r1)["k"] == "fail"


def test_an_unsprinklered_apartment_needs_two_ways_out():
    r = room("Unit 1", use="dwelling_unit", area=800.0, group="R-2")
    rd, r, _ = on_a_corridor(r, sprinklers="None", facts_more="governing_code=Building Code")
    got = card(rd, r)
    assert got["k"] == "fail" and got["limit"]["words"] == "20 people · not permitted"


def test_a_mechanical_room_ticked_unoccupied():
    r = room("Mechanical", use="mechanical", area=300.0, group="B")
    rd, r, _ = on_a_corridor(r)
    assert card(rd, r)["mechanical"] and card(rd, r)["k"] == "confirm"
    click(rd, room=r["id"], key="unoccupied", value=True)
    got = card(rd, r)
    assert got["k"] == "exempt" and got["used_ft"] is not None and got["lines"]          # still measured and drawn
    assert "un=1" in rd["building"]["exit_limits"]


WHY = {"no_door": "No door found", "outside": "has no room beyond (Door d): tick it", "curved": "curved walls", "open": "room separation line",
       "no_ways": "No way out of the corridors", "one_way": "reach one way out", "no_plan": "weren't read", "bad_door": "doesn't sit in a wall"}


def broken(how):
    rd, r, c = on_a_corridor()
    click(rd, room=r["id"], key="confirmed", value=True)
    plan = rd["floors"][0]
    if how == "no_door":
        plan["doors"] = plan["doors"][1:]
    elif how == "outside":
        plan["doors"][0]["rooms"] = [r["id"], None]
    elif how == "curved":
        plan["rooms"][0]["curved"] = True
    elif how == "open":
        plan["rooms"][0]["open"] = [[[0, 0], [20, 0]]]
    elif how == "no_ways":
        plan["doors"] = plan["doors"][:1]
    elif how == "one_way":
        plan["doors"] = plan["doors"][:2]
    elif how == "no_plan":
        del rd["floors"]
    elif how == "bad_door":
        plan["doors"][0]["at"] = [19.5, 15.25]            # its jamb runs past the end of the wall
    return rd, r


@pytest.mark.parametrize("how", sorted(WHY))
def test_what_cant_be_measured_needs_input_with_its_reason(how):
    rd, r = broken(how)
    got = card(rd, r)
    assert got["k"] == "input" and got["filter"] == NEEDS and WHY[how] in got["why"], got["why"]
    assert not exits(rd)["done"]


def test_a_room_reached_only_through_another():
    """The inner room is Step 07's (needs input); its people leave through the outer room, so they count there (1004.2.1)."""
    outer, inner = office("Open office", people=40), office("Back office", people=15)
    rd, outer, c = on_a_corridor(outer, extra_rooms=[inner])
    rd["floors"][0]["rooms"].append(geo(inner, rect(0, -12.5, 20, -0.5)))
    rd["floors"][0]["doors"].append(door("i", (10, -0.25), inner, outer))
    got = card(rd, inner)
    # its own path is measured on through the open office to the corridor: 15.8 ft to its door, then 15.5 ft across
    assert got["k"] == "confirm" and 31.3 <= got["used_ft"] <= 32 and "through Open office" in got["note"] and got["people"] == 15
    got = card(rd, outer)
    assert got["people"] == 55 and got["doors"] == 1 and "55 people is over the 49" in got["why"]
    assert got["k"] == "fail"                 # the door to the back office is no way out: never "Two doors: see Step 09"
    inner["use"] = None                                    # its people aren't known: the outer room can't pass on its own 40
    assert card(rd, outer)["people"] is None and card(rd, outer)["k"] == "input"


def test_rooms_wait_their_turn_when_measuring_takes_long():
    rd, r, _ = on_a_corridor()
    rooms = stage1_rooms(rd)
    rd["floors"][0]["rooms"][0]["loops"] = [rect(0, 0.125, 20, 15)]         # a plan not measured before
    got = exit_limits.check(rd, rd["levels"], rooms, budget=-1.0)
    assert got["more"] and not got["done"] and got["rooms"][0]["measuring"] and got["rooms"][0]["filter"] == NEEDS
    assert not exits(rd)["more"] and card(rd, r)["used_ft"]


def stage1_rooms(rd):
    seen = []
    keep = exit_limits.check
    exit_limits.check = lambda read, levels, rooms, **kw: seen.append(rooms) or keep(read, levels, rooms, **kw)
    try:
        stage1.check(rd)
    finally:
        exit_limits.check = keep
    return seen[0]


def test_random_plans_with_something_missing_never_pass():
    rnd = random.Random(66)
    for _ in range(40):
        how = rnd.choice([*WHY, "no_group", "no_people", "no_sprinklers"])
        rd, r = broken(how) if how in WHY else on_a_corridor(sprinklers=None if how == "no_sprinklers" else "NFPA 13")[:2]
        if how == "no_group":
            r["group"] = None
        elif how == "no_people":
            r["use"] = None
        if how not in WHY:
            rd["building"]["exit_limits"] = f"{r['id']}: ok=10.00 15.25"
        if rnd.random() < .5:
            rd["building"]["exit_limits"] = f"{r['id']}: at={rnd.uniform(1, 19):.2f} {rnd.uniform(1, 14):.2f}, shape=300/70, ok=10.00 15.25"
        got = card(rd, r)
        assert got["filter"] == NEEDS and got["k"] == "input", (how, got)


def test_what_is_set_is_kept_as_text():
    text = "r1: at=12.50 8.25, shape=240/62, un=1, ok=40.00 12.00, to=1f3a9c02; r2: un=1; junk; r3: at=x y, ok=1.00 2.00"
    got = exit_limits.picks(text)
    assert got == {"r1": {"at": (12.5, 8.25), "shape": "240/62", "un": True, "ok": (40.0, 12.0), "to": "1f3a9c02"}, "r2": {"un": True},
                   "r3": {"ok": (1.0, 2.0)}}
    assert exit_limits.write_picks(got) == "r1: at=12.50 8.25, shape=240/62, un=1, ok=40.00 12.00, to=1f3a9c02; r2: un=1"   # a tick with no ways isn't one
    assert exit_limits.picks(None) == {} and exit_limits.write_picks({"r": {}}) == ""


def test_the_way_out_itself_is_not_listed_and_the_step_is_live():
    rd, r, c = on_a_corridor()
    got = exits(rd)
    assert [x["room"] for x in got["rooms"]] == [r["id"]] and "1 corridor" in got["left_out"]
    assert got["counts"] == {FAIL: 0, NEEDS: 1, PASS: 0, "handed": 0, "all": 1}
    assert [q["section"] for q in got["code"]] == ["202", "1006.2.1", "1006.2.1 exception 3"]
    assert any(s["n"] == 6 and s["title"] == "Set room exit limits" for stage in stage1.check(rd)["tree"] for s in stage["steps"])


# ---- when the measuring itself goes wrong: never a crash, never a pass ---------------------------------------------------

def test_the_route_code_failing_is_a_room_not_measured(monkeypatch):
    from model_measurement.routes import decision_point
    rd, r, _ = on_a_corridor()
    click(rd, room=r["id"], key="confirmed", value=True)
    rd["floors"][0]["rooms"][0]["loops"] = [rect(0, 0.25, 20, 15)]           # a plan not measured before
    monkeypatch.setattr(decision_point, "to_decision_point", lambda *a, **k: 1 / 0)
    c = card(rd, r)
    assert (c["k"], c["filter"], c["used_ft"], c["lines"]) == ("input", NEEDS, None, []) and "ZeroDivisionError" in c["why"]
    assert stage1.check(rd)["steps"]["6"] == {"done": False}


def test_route_code_that_isnt_there_is_said_not_crashed_on(monkeypatch):
    import sys
    rd, r, _ = on_a_corridor()
    rd["floors"][0]["rooms"][0]["loops"] = [rect(0, 0.375, 20, 15)]
    monkeypatch.setitem(sys.modules, "model_measurement.routes", None)        # as on a machine without it
    c = card(rd, r)
    assert c["k"] == "input" and "route code isn't installed" in c["why"]


@pytest.mark.parametrize("floors", [
    "walls", {"level": "L1"}, [None, 7, {"level": "L1", "rooms": "x", "doors": 3, "fixed": None}],
    [{"level": "L1", "rooms": [{"id": "r1", "loops": [[["a", None], [1], 5]]}], "doors": [{"id": 1, "at": "here", "rooms": 4}], "fixed": [{}]}],
    [{"level": "L1", "rooms": [{"id": "r1", "loops": [rect(0, 0, 20, 15)]}], "doors": [{"id": "d", "at": [10, 15.25], "rooms": ["r1", "nobody"]}]}],
])
def test_a_read_that_isnt_as_written_never_crashes_or_passes(floors):
    rd, r, _ = on_a_corridor()
    rd["floors"] = floors
    got = exits(rd)
    assert got["rooms"] and all(c["filter"] == NEEDS and c["why"] for c in got["rooms"]) and not got["done"]


def test_one_person_is_not_one_people():
    assert "1 person within 49" in verdict(group="B", people=1, system="NFPA 13", used_ft=10, doors=1, confirmed=True)["why"]


# ---- review round 1 ---------------------------------------------------------------------------------------------------

def test_a_floor_not_read_may_hold_another_group():
    """Note e frees Group R-3 from the path limit only in a building that isn't mixed: not known while a floor is unread."""
    flat = room("Flat", use="office", area=300.0, group="R-3")
    rd, flat, c = on_a_corridor(flat, room_loops=[rect(0, -150, 20, 15)])
    for r in rd["rooms"]:
        r["group"] = "R-3"
    click(rd, room=flat["id"], key="confirmed", value=True)
    assert card(rd, flat)["used_ft"] > 125 and card(rd, flat)["k"] == "exempt"
    for unread in (["Level 2"], None):
        rd["unread_levels"] = unread
        assert card(rd, flat)["k"] == "input" and "mixed" in card(rd, flat)["why"]
    rd["unread_levels"] = []
    del rd["groups_elsewhere"]
    assert card(rd, flat)["k"] == "input"


def test_people_leave_through_the_outer_room_however_the_inner_rooms_join():
    """1004.2.1: the back office has a closet of its own, and still leaves through the open office."""
    outer, inner, closet = office("Open office", people=40), office("Back office", people=15), office("Closet", people=1)
    rd, outer, c = on_a_corridor(outer, extra_rooms=[inner, closet])
    rd["floors"][0]["rooms"] += [geo(inner, rect(0, -12.5, 20, -0.5)), geo(closet, rect(0, -20, 20, -13))]
    rd["floors"][0]["doors"] += [door("i", (10, -0.25), inner, outer), door("k", (10, -12.75), closet, inner)]
    got = card(rd, outer)
    assert got["people"] == 56 and got["k"] == "fail" and "Back office" in got["note"] and "Closet" in got["note"]
    assert card(rd, inner)["used_ft"] and card(rd, closet)["used_ft"] > card(rd, inner)["used_ft"] + 5        # each measured through to the corridor
    assert "reached only through it (§1004.2.1). Measured on through Open office (" in card(rd, inner)["note"], card(rd, inner)["note"]   # r12: a full stop between
    assert card(rd, closet)["note"].startswith("Measured on through Back office") and "then Open office" in card(rd, closet)["note"]
    assert card(rd, closet)["people"] == 1 and card(rd, inner)["people"] == 16           # the closet's person leaves through the back office


def test_two_doors_into_one_stair_are_one_way_out():
    rd, r, c = on_a_corridor()
    stair = room("Stair A", use="stair", area=100.0, group="none")
    rd["rooms"].append(stair)
    rd["floors"][0]["rooms"].append(geo(stair, rect(-20, 24, 40, 34)))
    rd["floors"][0]["doors"] = [d for d in rd["floors"][0]["doors"] if d["id"] == "d"] + \
        [door("w", (-15, 23.75), c, stair), door("e", (35, 23.75), c, stair)]
    got = card(rd, r)
    assert got["filter"] == NEEDS and got["k"] == "input" and "one way out" in got["why"].lower() and not got["can_confirm"]
    rd["building"]["exit_limits"] = "@ways: out=x@40.25/19.50"
    rd["floors"][0]["doors"].append(door("x", (40.25, 19.5), c, None))          # a second, different way: now there is a choice
    assert card(rd, r)["k"] == "confirm" and "Stair A" in card(rd, r)["stops_at"]


def test_the_tick_of_a_room_with_two_corridor_doors_is_for_both_doors_ways():
    rd, r, c = on_a_corridor()
    rd["floors"][0]["doors"].append(door("d2", (4, 15.25), r, c))
    click(rd, room=r["id"], key="confirmed", value=True)
    got = card(rd, r)
    assert got["k"] == "pass" and "each of its 2 corridor doors" in got["note"]
    rd["floors"][0]["doors"][-1]["id"] = "d3"                 # another door: its ways were never ticked
    assert card(rd, r)["k"] == "confirm"


def test_a_floor_with_a_list_missing_blocks():
    for key in ("fixed", "doors", "rooms"):
        for missing in (None, "gone"):
            rd, r, _ = on_a_corridor()
            click(rd, room=r["id"], key="confirmed", value=True)
            if missing is None:
                rd["floors"][0][key] = None
            else:
                del rd["floors"][0][key]
            assert card(rd, r)["k"] == "input" and "missing from the read" in card(rd, r)["why"]


def test_the_seam_takes_step_05s_entry():
    seam = exit_limits.people_and_group
    assert seam({"people": 12, "group": "B", "scheduled": 20}) == (20, "B", False)            # the larger of the two
    assert seam({"people": 12, "group": "B", "scheduled": 8, "scheduled_over": True}) == (12, "B", True)
    assert seam({"people": None, "group": "B", "scheduled": 8}) == (None, "B", False)         # no count is no count
    assert seam({"people": 3, "group": "none"}) == (3, None, False) and seam(None) == (None, None, False)
    assert seam({"people": 3, "group": "B", "review": True})[2] and seam({"people": True, "group": "B"})[0] is None
    ok = dict(group="B", people=10, system="NFPA 13", used_ft=10, doors=1, confirmed=True)
    assert verdict(**ok)["k"] == "pass" and verdict(**ok, review=True)["k"] == "person"
    rd, r, _ = on_a_corridor()
    click(rd, room=r["id"], key="confirmed", value=True)
    rooms = stage1_rooms(rd)
    with_ = lambda rows: exit_limits.check(rd, rd["levels"], rooms, occupants=rows)["rooms"][0]
    assert with_([{"room": r["id"], "people": 2, "group": "B"}])["k"] == "pass"
    assert with_([{"room": r["id"], "people": 2, "group": "B", "review": True}])["k"] == "person"
    assert with_([{"room": r["id"], "people": 2, "group": "B", "scheduled": 60}])["k"] == "fail"
    assert with_([])["k"] == "input" and with_([{"room": r["id"], "people": None, "group": "B"}])["k"] == "input"   # no row: reported, not passed


# ---- review round 2 ---------------------------------------------------------------------------------------------------

def test_egress_based_on_use_is_never_passed_on_the_table_alone():
    """1006.2.2.1 to .4: sizes read back from the code's words; what the read can't answer is a person's check."""
    uses = tables.uses()
    assert (T["boiler_room_sf"], T["boiler_btu"], T["refrigeration_machinery_sf"], T["refrigerated_sf"]) == (500, 400000, 1000, 1000)
    assert "over 500 square feet" in T["quotes"]["1006.2.2.1"]["text"] and "400,000 British" in T["quotes"]["1006.2.2.1 btu"]["text"]
    assert "larger than 1,000 square feet" in T["quotes"]["1006.2.2.2"]["text"] and "larger than 1,000 square feet" in T["quotes"]["1006.2.2.3"]["text"]
    cold = lambda area: v(group="S-1", people=4, used_ft=60.0, use=uses["cold_storage"], area=area)
    assert cold(1000.0)["k"] == "pass" and cold(1000.5)["k"] == cold(None)["k"] == "person" and "1006.2.2.3" in cold(1200.0)["why"]
    plant = lambda area, **kw: v(use=uses["mechanical"], area=area, **kw)
    for area in (80.0, 450.0, 501.0, None):                    # it may be an electrical room: NFPA 70 decides, not the table
        got = plant(area)
        assert got["k"] == "person" and got["filter"] == NEEDS and "1006.2.2.4" in got["why"]
    assert "1006.2.2.1" in plant(501.0)["why"] and "1006.2.2.1" not in plant(450.0)["why"] and "1006.2.2.2" in plant(1001.0)["why"]
    assert plant(450.0, unoccupied=True)["k"] == "exempt" and plant(501.0, unoccupied=True)["k"] == plant(None, unoccupied=True)["k"] == "person"
    assert plant(450.0, unoccupied=True, people=50)["k"] == "fail"           # exception 3 lifts the path, never the people


def test_a_door_to_nothing_known_keeps_the_inner_rooms_people_on_the_outer_room():
    outer, inner = office("Open office", people=40), office("Back office", people=15)
    rd, outer, c = on_a_corridor(outer, extra_rooms=[inner])
    rd["floors"][0]["rooms"].append(geo(inner, rect(0, -12.5, 20, -0.5)))
    rd["floors"][0]["doors"] += [door("i", (10, -0.25), inner, outer), door("closet", (-0.25, -6), inner, None)]
    click(rd, room=outer["id"], key="confirmed", value=True)
    got = card(rd, outer)
    assert got["people"] == 55 and got["k"] == "fail"


def test_a_corridor_door_with_nothing_known_beyond_is_no_way_out_until_that_door_is_confirmed():
    rd, r, c = on_a_corridor(ways=())
    got = exits(rd)
    assert [(w["id"], w["name"], w["confirmed"]) for w in got["ways"]] == [("w", "Door w", False), ("e", "Door e", False)] and got["ways_ask"]
    one = card(rd, r)
    assert one["k"] == "input" and not one["can_confirm"] and "Door w" in one["why"] and "Door e" in one["why"]
    click(rd, key="way", door="w", value=True)
    one = card(rd, r)
    assert rd["building"]["exit_limits"] == "@ways: out=w@-20.25/19.50" and one["k"] == "input" and "one way out" in one["why"] and "Door e" in one["why"]
    click(rd, key="way", door="e", value=True)
    assert card(rd, r)["k"] == "confirm" and all(w["confirmed"] for w in exits(rd)["ways"])
    click(rd, room=r["id"], key="confirmed", value=True)
    assert card(rd, r)["k"] == "pass"
    click(rd, key="way", door="e", value=False)                # taken back: the pass goes with it
    assert card(rd, r)["k"] == "input" and "out=w@" in rd["building"]["exit_limits"]
    with pytest.raises(Exception):
        click(rd, key="way", door="d", value=True)             # a door into a room is never one of them


@pytest.mark.parametrize("thing", ["junk", {"id": "k", "name": "Bar counter"}, {"id": "k", "name": "Bar counter", "outline": [[2, 6], [18, None], [18, 14], [2, 14]]}])
def test_a_fixed_thing_that_cant_be_placed_is_never_nothing_in_the_way(thing):
    rd, r, _ = on_a_corridor(fixed=[thing])
    click_ok = json.loads(json.dumps(rd))
    got = card(rd, r)
    assert got["k"] == "input" and "fixed" in got["why"] and ("Bar counter" in got["why"] or thing == "junk")


def test_an_r3_house_with_no_sprinklers_is_held_to_its_people_not_the_path():
    """Note e: the path columns, NP with them, apply to Group R-3 only in a mixed occupancy building."""
    assert v(group="R-3", people=4, system="None", used_ft=40.0, mixed=False)["k"] == "exempt"
    assert v(group="R-3", people=4, system=None, used_ft=40.0, mixed=False)["k"] == "exempt"
    assert v(group="R-3", people=21, system="None", used_ft=40.0, mixed=False)["k"] == "fail"
    assert v(group="R-3", people=4, system="None", used_ft=40.0, mixed=True)["k"] == "fail"
    assert v(group="R-3", people=4, system="None", used_ft=40.0, mixed=None)["k"] == "fail"
    assert v(group="R-3", people=4, system="None", used_ft=None, mixed=False)["k"] == "input"
    assert v(group="R-2", people=4, system="None", used_ft=40.0, mixed=False)["k"] == "fail"


def test_rooms_handed_on_dont_hold_the_step_open_and_are_never_passes():
    big = room("Hall", use="office", area=150.0 * 50, group="B")
    rd, big, c = on_a_corridor(big)
    rd["floors"][0]["doors"].append(door("d2", (4, 15.25), big, c))
    got = exits(rd)
    assert got["rooms"][0]["filter"] == "handed" and got["alone"] and got["counts"] == {FAIL: 0, NEEDS: 0, PASS: 0, "handed": 1, "all": 1}
    assert "1 room is handed on" in got["handed"] and "not passes" in got["handed"]


def side_lobby(*more_doors):
    """The test room on its corridor (an exit at each end), and a lobby 20 ft by 6 ft across the corridor from it, its
    door into the corridor. With no other door, no way out can run through the lobby."""
    rd, r, c = on_a_corridor()
    lobby = room("Reception", use="lobby", area=120.0, group="B")
    rd["rooms"].append(lobby)
    plan = rd["floors"][0]
    plan["rooms"].append(geo(lobby, rect(-20, 24, 0, 30)))
    plan["doors"] += [door("l", (-10, 23.75), lobby, c), *(door(did, at, lobby, None) for did, at in more_doors)]
    rd["building"]["exit_limits"] = said(plan, "w", "e")
    return rd, r, lobby


def test_a_lobby_gets_a_card_like_any_room():
    """Review r12: a lobby no way out runs through is a room on its corridor like any other. Taken as part of the hall
    it left the hall's dead ends unknown, and every room on the corridor needed input."""
    plain, r0, _ = on_a_corridor()
    rd, r, lobby = side_lobby()
    got = card(rd, lobby)
    assert got["used_ft"] and 6 <= got["used_ft"] <= 14 and got["stop"] and got["k"] in ("confirm", "input")
    assert "lobby" not in (exits(rd)["left_out"] or "")
    mine = card(rd, r)                                         # the room across the corridor: as with no lobby there
    assert mine["k"] == card(plain, r0)["k"] == "confirm" and mine["used_ft"] == pytest.approx(card(plain, r0)["used_ft"]) and 18 < mine["used_ft"] < 19


def test_an_elevator_lobby_is_a_room_like_any_other_and_serves_nobody_in_the_elevator():
    """Review r13: the side lobby's other door opens into an Elevator. No way out runs through an elevator, so the room
    across the corridor still measures as with no lobby there; and the elevator's "people" don't leave through the lobby."""
    plain, r0, _ = on_a_corridor()
    rd, r, lobby = side_lobby()
    lift = room("Elevator", use="elevator", area=36.0, group="none")
    rd["rooms"].append(lift)
    rd["floors"][0]["rooms"].append(geo(lift, rect(-14, 30.5, -6, 36)))
    rd["floors"][0]["doors"].append(door("le", (-10, 30.25), lobby, lift))
    mine = card(rd, r)
    assert mine["k"] == "confirm" and mine["used_ft"] == pytest.approx(card(plain, r0)["used_ft"]) and 18 < mine["used_ft"] < 19
    got = card(rd, lobby)
    assert got["used_ft"] and 6 <= got["used_ft"] <= 14 and "Elevator" not in (got["note"] or "") and "Elevator" not in got["why"], (got["note"], got["why"])


def test_a_lobby_with_a_door_of_its_own_stays_part_of_the_way_out():
    """The other side of r12's fix: a lobby with any door on besides its one into the hall (here one with no room beyond, not
    yet ticked as a way out) may have a way out run through it, so it is still read with the hall's dead-end rule. This shallow one
    leaves the dead ends unknown: the room needs input, with words that don't claim the ways do run together."""
    rd, r, lobby = side_lobby(("x", (-10, 30.25)))
    got = card(rd, r)
    assert got["k"] == "input" and got["used_ft"] is None, (got["k"], got["used_ft"])
    assert "both ways out may run on together along" in got["why"] and "by hand" in got["why"], got["why"]


def test_measuring_in_the_child_process(tmp_path, monkeypatch):
    """The pane's checker: a room is measured in one separate process, the answer never waits on it, and it is kept on disk."""
    from documentation_steps import exit_measure
    monkeypatch.setattr(exit_measure, "BACKGROUND", True)
    monkeypatch.setattr(exit_measure, "CACHE_DIR", tmp_path)
    monkeypatch.setattr(exit_limits, "WAIT", 0.0)
    try:
        rd, r, _ = on_a_corridor(room_loops=[rect(0, 0.0625, 20, 15)])        # a plan not measured before
        first = card(rd, r)
        assert first["measuring"] and first["filter"] == NEEDS and "Still measuring" in first["why"] and exits(rd)["more"]
        monkeypatch.setattr(exit_limits, "WAIT", 9.0)
        done = card(rd, r)
        assert done["used_ft"] and not done["measuring"] and len(list(tmp_path.glob("*.json"))) == 1
        exit_measure._MEM.clear()                                # as after the checker starts again: read back from disk
        monkeypatch.setattr(exit_limits, "WAIT", 0.0)
        assert card(rd, r)["used_ft"] == done["used_ft"]
        monkeypatch.setattr(exit_measure, "ROOM_LIMIT", 0.001)   # a room that takes too long is stopped, and says so
        monkeypatch.setattr(exit_limits, "WAIT", 9.0)
        rd["floors"][0]["rooms"][0]["loops"] = [rect(0, 0.1875, 20, 15)]
        slow = card(rd, r)
        assert slow["k"] == "input" and "Too complex to measure" in slow["why"] and len(list(tmp_path.glob("*.json"))) == 1
        assert exit_measure._CHILD is None                       # and its process ended
    finally:
        exit_measure.stop()


def test_the_words_say_what_is_meant():
    assert "if both ways are real exits" in v(confirmed=False)["why"]


# ---- step 05's own count ----------------------------------------------------------------------------------------------

@pytest.mark.parametrize("area, people, over", [(735.0, 49, False), (736.0, 50, True)])
def test_the_people_are_step_05s_count(area, people, over):
    """A dining room at 15 net sq ft a person: 49 may have one way out, 50 may not (Table 1006.2.1, Group A)."""
    rd, r, _ = on_a_corridor(room("Dining", use="dining", area=area, group="A-2"))
    assert next(o for o in stage1.check(rd)["occupants"]["rooms"] if o["room"] == r["id"])["people"] == people
    c = card(rd, r)
    assert c["people"] == people and (c["filter"] == "fail") is over


def test_a_room_step_05_has_no_count_for_never_passes():
    """An office counts a share of its floor's corridors and walls (gross), and this floor's area isn't known."""
    rd, r, _ = on_a_corridor()
    assert next(o for o in stage1.check(rd)["occupants"]["rooms"] if o["room"] == r["id"])["people"] is None
    c = card(rd, r)
    assert c["filter"] == "needs_input" and "No people count yet" in str(c)


def test_no_counts_given_is_no_count_for_any_room():
    rd, r, _ = on_a_corridor()
    assert all(c["filter"] != "pass" for c in exit_limits.check(rd, rd["levels"], stage1_rooms(rd))["rooms"])


# ---- the stacked review ---------------------------------------------------------------------------------------------------

def test_a_door_to_nothing_known_never_turns_a_fail_into_a_hand_off():
    big = room("Hall", use="office", area=150.0 * 60, group="B")
    rd, big, c = on_a_corridor(big)
    assert card(rd, big)["k"] == "fail"
    rd["floors"][0]["doors"].append(door("closet", (-0.25, 6), big, None))
    got = exits(rd)
    assert card(rd, big)["k"] == "fail" and card(rd, big)["doors"] == 1 and got["alone"] and got["counts"]["handed"] == 0
    click(rd, key="way", door="closet", value=True)            # the architect says that very door leads to an exit: now two doors out
    assert card(rd, big)["k"] == "doors" and card(rd, big)["doors"] == 2


def test_a_room_reached_only_through_another_is_measured_through_it_or_waited_on():
    """The stacked review's case: no sprinklers, Group B (75 ft with over 30 people, 100 ft otherwise): a back office
    170 ft deep opening only into the test office."""
    outer, inner = office("Front office", people=2), office("Back office", people=2)
    rd, outer, c = on_a_corridor(outer, sprinklers="None", extra_rooms=[inner])
    rd["floors"][0]["rooms"].append(geo(inner, rect(0, -170.5, 20, -0.5)))
    rd["floors"][0]["doors"].append(door("i", (10, -0.25), inner, outer))
    click(rd, room=outer["id"], key="confirmed", value=True)
    got = card(rd, inner)
    assert got["used_ft"] > 185 and got["k"] == "fail" and "over the 100 ft" in got["why"] and not exits(rd)["handed"]
    rd["floors"][0]["rooms"][0]["curved"] = True               # the outer room can't be read: the inner one's path isn't measured
    got = card(rd, inner)
    assert (got["k"], got["title"], got["filter"]) == ("person", "A person's check", NEEDS) and "was not measured" in got["why"]
    assert not exits(rd)["done"]


def test_fixed_things_clear_of_a_room_are_not_cut_against_it(monkeypatch):
    from shapely.geometry import Polygon
    cut = []
    keep = Polygon.intersection
    monkeypatch.setattr(Polygon, "intersection", lambda a, b: cut.append(1) or keep(a, b))
    shape = (exit_limits._ring(rect(0, 0, 20, 15)), [])
    things = [{"outline": rect(100 + i, 100, 101 + i, 101)} for i in range(50)] + [{"outline": rect(18, 13, 25, 20)}]
    assert len(exit_limits._fixed_in(shape, things)) == 1 and len(cut) == 1


def test_a_room_whose_own_door_leads_outside_is_measured_to_that_door_once_it_is_confirmed():
    rd, r, c = on_a_corridor()
    rd["floors"][0]["doors"][0]["rooms"] = [r["id"], None]         # the shop's one door opens straight outside
    got = card(rd, r)
    assert got["k"] == "input" and "tick it at the top" in got["why"] and "Door d" in [w["name"] for w in exits(rd)["ways"]]
    click(rd, key="way", door="d", value=True)
    got = card(rd, r)
    assert got["k"] == "pass" and HAND - 1e-6 <= got["used_ft"] <= HAND + OVER + 0.25 and not got["can_confirm"] and "Door d" in got["stops_at"]
    big = json.loads(json.dumps(rd))
    big["floors"][0]["rooms"][0]["loops"] = [rect(-100, 0, 20, 15)]      # 111 ft to that door: over the 100 ft
    assert card(big, r)["k"] == "fail"


def test_a_measuring_that_stopped_is_measured_again_and_never_kept(tmp_path, monkeypatch):
    from documentation_steps import exit_measure as m
    monkeypatch.setattr(m, "CACHE_DIR", tmp_path)
    job = {"n": 1}
    m._store(m.key(job), {"problem": "the measuring stopped unexpectedly"}, disk=False, again=True)
    assert m.get(job)["problem"] and m.key(job) not in m._MEM          # said once, then asked for again
    monkeypatch.setattr(m, "measure", lambda j: {"problem": "MemoryError", "keep": False})
    assert m.get({"n": 2})["problem"] and not list(tmp_path.glob("*.json"))      # a failure that may pass next time isn't kept
    monkeypatch.setattr(m, "measure", lambda j: {"far_ft": 12.0})
    assert m.get({"n": 3}) == {"far_ft": 12.0} and len(list(tmp_path.glob("*.json"))) == 1


def test_what_is_kept_on_disk_is_cleared(tmp_path, monkeypatch):
    import os, time as clock
    from documentation_steps import exit_measure as m
    monkeypatch.setattr(m, "CACHE_DIR", tmp_path)
    monkeypatch.setattr(m, "KEEP_FILES", 3)
    for i in range(6):
        f = tmp_path / f"{i}.json"
        f.write_text("{}")
        os.utime(f, (clock.time() - i * 3600,) * 2)
    old = tmp_path / "old.json"
    old.write_text("{}")
    os.utime(old, (clock.time() - 40 * 86400,) * 2)
    m.tidy()
    assert sorted(f.name for f in tmp_path.iterdir()) == ["0.json", "1.json", "2.json"]


def test_a_door_ticked_as_an_exit_is_asked_again_when_it_moves():
    rd, r, c = on_a_corridor()
    click(rd, room=r["id"], key="confirmed", value=True)
    assert card(rd, r)["k"] == "pass"
    way = next(d for d in rd["floors"][0]["doors"] if d["id"] == "w")
    way["at"] = [-10, 23.75]                                       # moved from the west end to the north wall
    asks = {w["id"]: w["confirmed"] for w in exits(rd)["ways"]}
    assert asks == {"w": False, "e": True} and card(rd, r)["k"] == "input"
    rd["building"]["exit_limits"] = "@ways: out=e w"               # a tick with no place is no tick
    assert not any(w["confirmed"] for w in exits(rd)["ways"])


def test_a_rooms_own_door_is_asked_apart_and_its_card_says_the_path_ends_there():
    """Review of the stack, round 2 (3): a room's own door into a corridor with no Room is not an outside exit: the
    question says which doors are ticked, and the card says nothing past the door is measured."""
    rd, r, c = on_a_corridor(ways=())
    got = exits(rd)
    assert not any(w["own"] or w["says"] for w in got["ways"]) and "A room's own door" not in got["ways_ask"]      # corridor doors: asked as before
    rd["floors"][0]["doors"][0]["rooms"] = [r["id"], None]
    got = exits(rd)
    own = next(w for w in got["ways"] if w["id"] == "d")
    assert own["own"] and own["says"] == "opens straight to the outside, or into an exit stair"
    assert "only where it opens straight to the outside or into an exit stair" in got["ways_ask"] and "place a Room there" in got["ways_ask"]
    assert "only if it opens straight to the outside or into an exit stair" in card(rd, r)["why"] and "place a Room there" in card(rd, r)["why"]
    click(rd, key="way", door="d", value=True)
    assert "The path ends at Door d" in card(rd, r)["note"] and "nothing beyond it is measured" in card(rd, r)["note"]


def test_an_inner_room_with_a_closet_door_to_nowhere_is_still_measured_through_its_host():
    """Review of the stack, round 2 (4): the closet door (no Room beyond) is never a way out, and no longer leaves the
    room at "Needs input" with nothing to answer."""
    def plan(closet):
        outer, inner = office("Front office", people=2), office("Back office", people=2)
        rd, outer, c = on_a_corridor(outer, sprinklers="None", extra_rooms=[inner])
        rd["floors"][0]["rooms"].append(geo(inner, rect(0, -30.5, 20, -0.5)))
        rd["floors"][0]["doors"] += [door("i", (10, -0.25), inner, outer)] + ([door("cl", (-0.25, -10), inner, None)] if closet else [])
        click(rd, room=outer["id"], key="confirmed", value=True)
        return rd, inner
    rd, inner = plan(False)
    plain = card(rd, inner)
    rd, inner = plan(True)
    got = card(rd, inner)
    assert plain["used_ft"] and got["used_ft"] == plain["used_ft"] and got["k"] == plain["k"] != "input" and got["doors"] == plain["doors"]
    assert "Measured on through Front office" in got["note"] and "Door cl has no room beyond and isn't taken as a way out" in got["note"]
    assert [w["id"] for w in exits(rd)["ways"] if w["own"]] == ["cl"]                  # still asked: it may open outside
    click(rd, key="way", door="cl", value=True)                                        # ticked: it is measured to instead
    assert "The path ends at Door cl" in card(rd, inner)["note"]


def test_a_room_measured_to_its_own_outside_door_never_says_to_the_corridor():
    """Review of the stack, round 2 (5): a shop with one ticked outside door and one unticked."""
    rd, r, c = on_a_corridor()
    rd["floors"][0]["doors"][0]["rooms"] = [r["id"], None]
    rd["floors"][0]["doors"].append(door("d2", (20.25, 7), r, None))
    click(rd, key="way", door="d", value=True)
    note = card(rd, r)["note"]
    assert "2 doors: measured to the door ticked as leading to an exit." in note and "corridor" not in note


def europa_stores(cold_cuts_use="storage"):
    """Europa restaurant's back of house as read in the Revit run (steps_01_07/europa_restaurant, 088_step6_after_step7_read):
    Commercial Kitchen (7) has Door 26 to no room; Door 21 joins it to Vegetables (12), Door 22 joins Vegetables to
    Meat (13), and Cold Cuts (14) lies behind Meat. Cold Cuts had no use, so Step 05 gave it no count."""
    kitchen, veg, meat = office("Commercial Kitchen", people=6), office("Vegetables", people=1), office("Meat", people=1)
    cold = office("Cold Cuts", people=1) if cold_cuts_use else room("Cold Cuts", use=None, area=94.9, group=None)
    rd, kitchen, c = on_a_corridor(kitchen, extra_rooms=[veg, meat, cold])
    plan = rd["floors"][0]
    plan["doors"] = [door("26", (20.25, 7), kitchen, None), door("21", (10, -0.25), kitchen, veg), door("22", (10, -15.75), veg, meat),
                     door("23", (10, -31.25), meat, cold)]
    plan["rooms"] += [geo(veg, rect(0, -15.5, 20, -0.5)), geo(meat, rect(0, -31, 20, -16)), geo(cold, rect(0, -46.5, 20, -31.5))]
    return rd, kitchen, veg, meat, cold


def test_a_room_with_its_own_count_names_the_room_behind_it_that_has_none():
    """Revit run of steps 01 to 07, D5: Step 05 counts Vegetables (12) as 1 and Step 06 said "No people count yet for
    this room". The count missing is Cold Cuts (14)'s, which leaves through Meat and Vegetables: the card says so."""
    rd, kitchen, veg, meat, cold = europa_stores(cold_cuts_use=None)
    for r in (veg, meat):
        got = card(rd, r)
        assert got["k"] == "input" and "for this room" not in got["why"], got["why"]
        assert got["why"].startswith("Cold Cuts") and "reached only through this one, has no people count yet (Step 05)" in got["why"]
    assert "No occupancy group yet" in card(rd, cold)["why"]                         # the room that has none says so itself


def test_a_dead_end_store_room_never_carries_the_kitchens_people():
    """The same rooms with every count there: Vegetables carries Meat and Cold Cuts (they leave through it), never the
    kitchen, which doesn't leave through a room that leads nowhere."""
    rd, kitchen, veg, meat, cold = europa_stores()
    assert (card(rd, veg)["people"], card(rd, meat)["people"], card(rd, cold)["people"]) == (3, 2, 1)
    assert card(rd, kitchen)["people"] == 9                                           # all three leave through the kitchen


def test_the_route_codes_own_reasons_say_what_the_architect_can_do():
    """Revit run, D5: "a point within 12 in of a corner has no walk ... rings' clear edge" tells an architect nothing to do."""
    for why in ("Gordium couldn't measure it: a point within 12 in of a corner has no walk on the floor out to its rings' clear edge.",
                "Gordium couldn't measure it: part of the floor has no route to the exit door Door 3 (a path 12 in clear of every corner)."):
        said = exit_limits._to_do(why, False)
        assert said.startswith(" What to do: check the room's walls close") and "move the point" not in said
        assert "move the point measured from away from the corner" in exit_limits._to_do(why, True)
    assert exit_limits._to_do("Still measuring: Gordium is working through the rooms.", True) == ""


def test_a_door_that_cant_be_placed_is_said_on_its_room_never_dropped():
    """Revit run, D4: a door the add-in can't place (a curtain-wall door with no box) is listed with no place."""
    rd, r, c = on_a_corridor()
    rd["floors"][0]["doors"][0]["at"] = None
    got = card(rd, r)
    assert got["k"] == "input" and "A door of the room couldn't be read. Door d: where it stands isn't read" in got["why"]


def test_the_add_in_reads_a_doors_width_from_its_type_and_the_doors_step_07_reads():
    """Revit run, D1 and D4, as far as they can be held without Revit: the width is the first of the door's and its
    type's parameters that has a value (an instance parameter that is there and empty no longer hides the type's), and
    a door is read on the floor of the rooms it joins, a curtain-wall door at the middle of its box."""
    from pathlib import Path
    src = (Path(__file__).parents[3] / "apps/revit_documentation/src/ExitPlanRead.cs").read_text(encoding="utf-8")
    assert '["width_ft"] = Length(d, BuiltInParameter.DOOR_WIDTH, BuiltInParameter.FAMILY_WIDTH_PARAM, "Width")' in src
    assert "foreach (var e in new Element?[] { d, d.Symbol })" in src and "HasValue: true } && q.AsDouble() > 0" in src
    assert "d.get_Parameter(BuiltInParameter.DOOR_WIDTH) ??" not in src
    assert "d.LevelId != level.Id" not in src and "DoorLevel(d, from, to, on) != level.Id" in src
    assert "d.get_BoundingBox(null) is { } box ? (box.Min + box.Max) / 2" in src and "d.Location is not LocationPoint" not in src


# ---- Revit run part 3 (run_steps_01_07_part3.md): the numbers below are the saved reads' own -------------------------

def showroom(ticked=("11",), held=("7",), walked=False):
    """Europa's Mercantile Showroom (29) as the add-in read it (steps_part3b/europa_restaurant/065_step6_room1_read.json):
    its outline and column, Door 11 to the outside, Door 7 into an enclosed space with no Room, Door 8 at the head of
    the "existing stair" (hosted on another level), whose box reaches 2.4 ft into the room."""
    from exit_plans import said
    r = office("Showroom", people=2)
    rd, r, c = on_a_corridor(r, room_loops=[
        [[0.87392, -8.16384], [0.87392, -11.52842], [13.34267, -11.52842], [13.34267, -11.40342], [29.03017, -11.40342], [29.03017, -11.21649],
         [29.21767, -11.21649], [29.21767, -7.71757], [26.44684, -7.15342], [26.44684, -3.04925], [29.21767, -2.4851], [29.21767, 0.61741],
         [29.03017, 0.61741], [29.03017, 1.13825], [27.78017, 1.13825], [16.86351, 1.13825], [16.86351, 0.07575], [13.61551, 0.07575],
         [13.11351, 0.07575], [0.87392, 0.07575], [0.87392, -4.74717]],
        [[9.25447, -11.52842], [9.25447, -11.21592], [10.48364, -11.21592], [10.48364, -11.52842]]], ways=())
    plan = rd["floors"][0]
    plan["doors"] = [door("7", (4.55622, -12.04925), None, r, width=3, wall=1.0416666666666667),
                     door("8", (0.67601, -10.13259), r, None, width=2.5, wall=0.3958333333333333),
                     door("11", (26.66559, -5.09092), None, r, width=3.0416666666666665, wall=0.4375)]
    plan["fixed"] = [{"id": "stair", "name": "existing stair", "walked": walked,
                      "outline": [[-10.13649, -12.08619], [3.30101, -12.08619], [3.30101, -8.14869], [-10.13649, -8.14869]]}]
    rd["empty_areas"] = [{"id": "area:1", "level": plan["level"], "area_sf": 44.0, "at": [4.5, -14.0], "doors": list(held)}]
    rd["building"]["exit_limits"] = said(plan, *ticked)
    return rd, r


def test_a_door_into_an_enclosed_space_with_no_room_is_never_the_end_of_a_measured_path():
    """N3: Door 7 was ticked, and the far point was found with it counted: 14.8 ft where the walk to Door 11, the only
    door that can count, is 27.2 ft (26.3 ft straight on the plan). Nor is such a door offered as an exit (S1)."""
    rd, r = showroom(ticked=("7", "11"))
    got = card(rd, r)
    assert 26.3 <= got["used_ft"] <= 27.3 and got["doors"] == 1 and "Door 11" in got["stops_at"] and "Door 7" not in got["stops_at"]
    assert "Door 7: it opens into an enclosed space with no Room: place a Room there" in got["note"]
    assert [w["id"] for w in exits(rd)["ways"]] == ["8", "11"]                     # Door 7 isn't asked: no tick can make it a way out
    rd, r = showroom(ticked=("7",))                                                # ticked, and the only one: never measured to
    got = card(rd, r)
    assert got["used_ft"] is None and got["k"] == "input" and got["doors"] == 0
    rd, r = showroom(ticked=("7", "11"), held=())                                  # the read says nothing is walled in there: as ticked
    assert card(rd, r)["used_ft"] < 16
    rd, r = showroom(ticked=("7", "11"))
    del rd["empty_areas"][0]["doors"]                                              # the add-in couldn't tell: every no-Room door is held
    got = card(rd, r)
    assert got["used_ft"] is None and "couldn't tell its doors" in got["why"] and exits(rd)["ways"] == []


STAIR_WORDS = "opens onto a stair that stands in the room's floor: Gordium can't measure past it. Measure this room by hand, or check the stair's outline"


def test_a_ticked_door_at_the_head_of_a_stair_is_never_measured_to():
    """N2, then review rounds 6 and 7: Door 8 stands at the head of a stair whose box reaches into the Showroom. Every
    way of opening the stair for it made some path too short, so the room is not measured and says why."""
    for walked in (True, False):
        rd, r = showroom(ticked=("8", "11"), walked=walked)
        got = card(rd, r)
        assert got["used_ft"] is None and got["k"] == "input" and got["filter"] == NEEDS
        assert (f"Door 8 {STAIR_WORDS}." == got["why"]) is walked                   # an older read (no `walked`): the route code's own refusal
    rd, r = showroom(ticked=("11",), walked=True)                                  # Door 8 not ticked: measured to Door 11, round the stair
    assert 26.3 <= card(rd, r)["used_ft"] <= 27.3


def stair_room(fixed, doors, ticked):
    """The test room 20 ft by 15 ft with these things fixed in it; its doors are `doors` (to no room), `ticked` of them ticked."""
    rd, r, c = on_a_corridor(fixed=fixed)
    plan = rd["floors"][0]
    plan["doors"][0:1] = [door(i, at, r, None, width=w) for i, at, w in doors]
    rd["building"]["exit_limits"] = said(plan, *ticked)
    return card(rd, r)


def test_a_stair_or_ramp_is_always_a_whole_obstacle_never_a_shorter_path():
    """Review rounds 6 and 7 (stair3.py, narrow.py, angle3.py, ramp.py): each case gives needs input, or a length no
    shorter than the walk round the stair. Nothing of a stair or ramp is ever taken out of the floor."""
    st = lambda y0=8, y1=12, walked=True: [{"id": "st", "name": "stair", "walked": walked, "outline": [[0, y0], [14, y0], [14, y1], [0, y1]]}]
    # stair3: the room's exit is Door d to the corridor; Door s at the stair's foot, ticked or not: 27.6 ft round the stair
    for ticked in (False, True):
        rd, r, c = on_a_corridor(fixed=st())
        rd["floors"][0]["doors"].append(door("s", (-0.25, 10), r, None))
        if ticked:
            rd["building"]["exit_limits"] = said(rd["floors"][0], "w", "e", "s")
        assert 27.5 <= card(rd, r)["used_ft"] <= 27.7
    unmeasured = lambda got, what="stair": got["used_ft"] is None and got["k"] == "input" and STAIR_WORDS.replace("stair", what) in got["why"]
    # narrow: the only door out at the stair's head, the stair 4 ft or 3 ft wide, the door centred, wider, or at its edge (was 22.5 ft; the walk about 33)
    for y0, y1, dy, w in ((8, 12, 10, 3.0), (8, 11, 9.5, 3.0), (8, 11, 9.5, 3.5), (8, 12, 9.5, 3.0)):
        assert unmeasured(stair_room(st(y0, y1), [("s", (-0.25, dy), w)], ("s",)))
    # angle3: a stair running at an angle from the door (was 22.2 ft; the walk 33.2)
    for ang, length in ((-15, 14), (-25, 12), (-35, 10)):
        a = math.radians(ang)
        ux, uy, nx, ny = math.cos(a), math.sin(a), -math.sin(a), math.cos(a)
        h = (abs(math.sin(a)) * 2, 9.0)
        p0, p1 = (h[0] + nx * 2, h[1] + ny * 2), (h[0] - nx * 2, h[1] - ny * 2)
        outline = [list(p0), list(p1), [p1[0] + ux * length, p1[1] + uy * length], [p0[0] + ux * length, p0[1] + uy * length]]
        got = stair_room([{"id": "st", "name": "stair", "walked": True, "outline": outline}], [("s", (-0.25, p1[1]), 3.0)], ("s",))
        assert unmeasured(got), (ang, got["used_ft"], got["why"])
    # ramp: a ramp along the north wall with the door at its top end (was 23.9 ft; the walk about 34); two doors at a stair's head
    ramp = [{"id": "rp", "name": "ramp", "walked": True, "outline": [[2, 11], [16, 11], [16, 15], [2, 15]]}]
    assert unmeasured(stair_room(ramp, [("s", (3.5, 15.25), 3.0)], ("s",)), "ramp")
    assert unmeasured(stair_room(st(), [("s1", (-0.25, 9), 2.0), ("s2", (-0.25, 11), 2.0)], ("s1", "s2")))
    assert unmeasured(stair_room(st(), [("s1", (-0.25, 9), 2.0)], ("s1",)))
    # and with no `walked` word (an older read) the stair is in the way all the same: never a length
    assert stair_room(st(walked=False), [("s", (-0.25, 10), 3.0)], ("s",))["used_ft"] is None
    assert not hasattr(exit_limits, "_doorway")
    # round 8 (1): steps outside the room, beyond the ticked door, are not in its floor: the room measures as without them
    outside = [{"id": "st", "name": "stair", "walked": True, "outline": [[-12, 8], [-0.5, 8], [-0.5, 12], [-12, 12]]}]
    got, bare = stair_room(outside, [("s", (-0.25, 10), 3.0)], ("s",)), stair_room([], [("s", (-0.25, 10), 3.0)], ("s",))
    assert got["used_ft"] == bare["used_ft"] and 22.6 <= got["used_ft"] <= 22.8 and got["k"] == bare["k"] != "input"


def test_a_curtain_wall_door_is_placed_on_the_nearest_edge_of_the_rooms_it_joins():
    """N1: rac_advanced's stair doors stand in a glass panel 0.08 ft thick, 1.2 ft and 1.9 ft from the two rooms'
    outlines; the old test allowed the wall's thickness and a foot. The rooms are Revit's own From and To rooms."""
    rd, r, c = on_a_corridor()
    plain = card(rd, r)["used_ft"]
    plan = rd["floors"][0]
    plan["rooms"][1]["loops"] = [rect(-20, 18.1, 40, 26.1)]                        # the corridor 3.1 ft off the room
    plan["doors"] = [door("d", (10, 16.2), r, c, wall=0.08), door("w", (-20.25, 22.1), c, None), door("e", (40.25, 22.1), c, None)]
    rd["building"]["exit_limits"] = said(plan, "w", "e")
    got = card(rd, r)
    assert got["used_ft"] and plain + 2.5 <= got["used_ft"] <= plain + 3.0           # the 3.1 ft between them is walked in full, never dropped
    assert "Door d stands off the outlines of the rooms it joins" in got["note"]
    out = json.loads(json.dumps(rd))                                               # the same door to no room: walked to where it stands
    out["floors"][0]["doors"][0]["rooms"] = [r["id"], None]
    out["building"]["exit_limits"] = said(out["floors"][0], "d", "w", "e")
    assert HAND + 0.9 <= card(out, r)["used_ft"] <= HAND + 0.95 + OVER
    off = json.loads(json.dumps(rd))                                               # rac_advanced's Door 130A: the nearest edge is round a corner
    off["floors"][0]["doors"][0]["at"] = [19.5, 16.2]                              # its opening runs 1 ft past the end of the room's wall
    got = card(off, r)
    assert got["used_ft"] is None and got["k"] == "input" and "past the end of that wall: check the room's boundary reaches the door" in got["why"]
    plan["rooms"][1]["loops"] = [rect(-20, 19.5, 40, 27.5)]                        # 3.3 ft from the door: past the 3 ft said
    got = card(rd, r)
    assert got["used_ft"] is None and got["k"] == "input" and "more than 3 ft from the outline of a room" in got["why"]


def test_the_route_codes_rings_are_never_shown():
    """Europa Women (17) still read "a point within 12 in of a corner has no walk on the floor out to its rings' clear edge"."""
    theirs = "Gordium couldn't measure it: a point within 12 in of a corner has no walk on the floor out to its rings' clear edge."
    assert exit_limits._plain(theirs) == "Gordium couldn't measure it: a spot of the floor right at a corner is cut off from the rest of the room."
    from model_measurement.routes import stops
    assert "walk on the floor out to its rings' clear edge" in " ".join(str(v) for v in vars(stops).values() if isinstance(v, dict) for v in v.values())
    assert exit_limits._plain("Still measuring.") == "Still measuring."


def test_the_add_in_says_which_things_are_walked_on_and_reads_openings_as_sketched():
    """Revit run part 3, as far as it can be held without Revit: a stair or ramp is marked `walked` (N2); an opening cut
    in a roof, ceiling or wall is no hole in the floor, and a floor opening keeps its sketch, not the box round it
    (rac_advanced: one "Opening Cut" box covered every room of a floor)."""
    src = Path(__file__).parents[3] / "apps/revit_documentation/src"
    read = (src / "ExitPlanRead.cs").read_text(encoding="utf-8")
    assert '["walked"] = e.Category?.BuiltInCategory is BuiltInCategory.OST_Stairs or BuiltInCategory.OST_Ramps' in read
    assert "if (e is Opening { Host: not null and not Floor })" in read and "Footprint(e) ?? Hole(e) ??" in read


def test_a_door_onto_a_court_said_to_be_not_a_room_is_asked_in_step_07s_words():
    """Review of the stack, round 6 (2): the space is walled in, so "opens straight to the outside" isn't the question."""
    rd, r = showroom(ticked=("11",))
    court = rd["empty_areas"][0]
    plain = {w["id"]: w["says"] for w in exits(rd)["ways"]}
    assert "7" not in plain and plain["8"] == "opens straight to the outside, or into an exit stair"      # waiting for a Room: held
    level = next(l["name"] for l in rd["levels"] if l["id"] == court["level"])
    rd["building"]["not_rooms"] = f"{level}@{court['at'][0]:.2f},{court['at'][1]:.2f},{court['area_sf']:.1f}"
    says = {w["id"]: w["says"] for w in exits(rd)["ways"]}
    assert says["7"] == ('opens into an enclosed space marked "Not a room" in Step 01: an exit only if that space is outdoors and leads away '
                         "from the building") and says["8"] == plain["8"]
    rd["building"]["exit_limits"] = said(rd["floors"][0], "7")                     # round 7 (3): ticked, its card says what the tick claims
    note = card(rd, r)["note"]
    assert 'The path ends at Door 7, ticked as leading out through an enclosed space marked "Not a room" in Step 01' in note
    assert "opening straight to the outside" not in note
    rd["building"]["exit_limits"] = said(rd["floors"][0], "7", "11")               # round 8 (2): each ticked door in its own words
    note = card(rd, r)["note"]
    assert ('The path ends at Door 7, ticked as leading out through an enclosed space marked "Not a room" in Step 01 (an exit only if that '
            "space is outdoors and leads away from the building); Door 11, ticked as opening straight to the outside or into an exit stair: "
            "nothing beyond them is measured.") in note


# ---- Revit run part 4 (run_steps_01_07_part4.md) ---------------------------------------------------------------------

def hall(use, far=True):
    """The test room on a hall 60 ft long and 8 ft wide, both of the hall's ways out at its east end (`far`), 30 ft past
    the room's door, or one at each end. The hall is a corridor, or an entry hall the architect called a lobby."""
    rd, r, c = on_a_corridor(ways=())
    next(x for x in rd["rooms"] if x["id"] == c["id"])["use"] = tables.uses()[use].label
    plan = rd["floors"][0]
    plan["doors"] = [door("d", (10, 15.25), r, c), door("e", (40.25, 19.5), c, None), door("n", (37, 23.75) if far else (-17, 23.75), c, None)]
    rd["building"]["exit_limits"] = said(plan, "e", "n")
    return card(rd, r)


@pytest.mark.parametrize("use", ["corridor", "lobby"])
def test_two_ways_that_run_together_down_a_hall_have_not_parted(use):
    """N1, a false-pass risk: rac_basic's Entry Hall (a "lobby", 4.5 ft wide, 29 ft long, Doors 201A and 201B both at
    its far end) had "where the ways part" just outside each bedroom's door: 28.4 ft where the walk is about 58 ft.
    A hall is one path until the two ways really separate; where that can't be found, the room needs input."""
    short = HAND + OVER + 2                                                         # about 20 ft: to just outside the room's door
    got = hall(use)
    assert got["used_ft"] is not None and 45 <= got["used_ft"] <= 49, got["used_ft"]   # a plain hall is still measured, by the route
                                                                                    # code's own dead-end rule: 18.4 ft to the door and 27 ft on
    assert hall(use, far=False)["used_ft"] <= short                                # one way out at each end: they part at the door


def island(form, lane=None, stem=True):
    """Reviews r10 and r11: the test room's door opens into a hall marked as a lobby, with a planter right in front of
    the door (a fixed thing, or a hole in the lobby's outline), and both exits at the far end of a hall 100 ft long
    beyond it. r10: a planter 12 ft wide and a hall 4 ft wide, the two ways meeting again at its mouth. r11 (`lane`,
    the hall's width): a planter 6 ft wide and a hall 10 or 12 ft wide, an exit in each side wall at its far end, the
    two ways running up it side by side a steady 8 ft apart. The true common path is 120 ft or more. Without `stem`
    there is no hall beyond: an exit at each end of the lobby."""
    rd, r, c = on_a_corridor(room("Classroom", use="classroom", area=300.0, group="E"), ways=())   # 15 people, by its own net area
    next(x for x in rd["rooms"] if x["id"] == c["id"])["use"] = tables.uses()["lobby"].label
    plan = rd["floors"][0]
    w, x0, x1 = (20, 10 - lane / 2, 10 + lane / 2) if lane else (10, 8, 12)
    outer = ([[-w, 15.5], [20 + w, 15.5], [20 + w, 35.5], [x1, 35.5], [x1, 135.5], [x0, 135.5], [x0, 35.5], [-w, 35.5]] if stem
             else [[-w, 15.5], [20 + w, 15.5], [20 + w, 35.5], [-w, 35.5]])
    planter = rect(7, 18.5, 13, 31) if lane else rect(4, 18.5, 16, 31)
    lobby = next(x for x in plan["rooms"] if x["id"] == c["id"])
    lobby["loops"] = [outer] if form == "planter" else [outer, planter[::-1]]
    if form == "planter":
        plan["fixed"] = [{"id": "isl", "name": "Planter", "outline": planter}]
    ends = [door("A", (x0 - 0.25, 133), c, None), door("B", (x1 + 0.25, 133), c, None)] if stem else \
        [door("A", (-w - 0.25, 20), c, None), door("B", (20 + w + 0.25, 20), c, None)]
    plan["doors"] = [door("d", (10, 15.25), r, c), *ends]
    rd["building"]["exit_limits"] = said(plan, "A", "B")
    return rd, r


@pytest.mark.parametrize("lane", [None, 10, 12])
@pytest.mark.parametrize("form", ["planter", "hole"])
def test_a_hall_whose_dead_ends_cant_be_worked_out_is_never_measured_short(form, lane):
    """Reviews r10 and r11, two false passes: where the route code couldn't work out a lobby's dead ends (an island in
    it) the hall was measured again as an open room, and 18.4 ft was kept, a pass after the tick, where the walk to
    where the ways really part is 120 ft or more. There is no second measuring now: the room needs input, and can't
    be ticked."""
    rd, r = island(form, lane)
    got = card(rd, r)
    assert got["k"] == "input" and got["used_ft"] is None and got["filter"] != "pass", (got["k"], got["used_ft"])
    assert "by hand" in got["why"] and "really separate" in got["why"], got["why"]
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "exit", "room": r["id"], "key": "confirmed", "value": True})
    rd, r = island(form, lane, stem=False)                     # an exit at each end of the lobby: the route code itself finds the
    away = card(rd, r)                                         # ways part at the room's door, or stops; never more than that
    assert away["used_ft"] is None and away["k"] == "input" or 18 <= away["used_ft"] <= HAND + OVER + 2, (away["k"], away["used_ft"])


def test_a_room_through_a_room_with_a_door_to_nowhere_is_no_program_error():
    """N3: rac_basic's Master Bath (207), through Master Bedroom (206), which also has Door 206B to no room: "KeyError: None"."""
    outer, inner = office("Front office", people=2), office("Back office", people=2)
    rd, outer, c = on_a_corridor(outer, sprinklers="None", extra_rooms=[inner])
    rd["floors"][0]["rooms"].append(geo(inner, rect(0, -30.5, 20, -0.5)))
    rd["floors"][0]["doors"] += [door("i", (10, -0.25), inner, outer)]
    plain = card(rd, inner)
    rd["floors"][0]["doors"] += [door("b", (20.25, 7), outer, None)]                # the outer room's own door to no room, not ticked
    got = card(rd, inner)
    assert "KeyError" not in got["why"] and got["used_ft"] == plain["used_ft"] and got["used_ft"] and got["k"] == plain["k"]


def test_the_route_codes_reasons_are_said_so_an_architect_can_act():
    """N4: the words as the pane showed them on rac_basic Linen (208), Europa Men (16) and 288 Linwood WC (3)."""
    said_ = exit_limits._plain
    linen = said_("Gordium couldn't measure it: the story's routes aren't measured: the door Door 208B's opening doesn't sit in a wall of the "
                  "room Linen (208) (its face, at half the wall's thickness from its centre, isn't on that room's outline within 1/16 in).")
    assert linen == ("Gordium couldn't measure it: this floor's ways out couldn't be followed: Door 208B doesn't sit in a wall of Linen (208) "
                     "(check the door is hosted in the wall that bounds that room, and that the room's boundary runs along that wall).")
    men = said_("Gordium couldn't measure it: part of the floor has no route to the exit door Door 3 (a path 12 in clear of every corner, "
                "through door centres and rooms it may cross).")
    assert men == "Gordium couldn't measure it: part of the room's floor has no way to walk to the exit door Door 3."
    wc = "Gordium couldn't measure it: the door Door 84's centre is within 12 in of a corner other than its jambs: no route through it is defined (decision 2)."
    assert said_(wc) == ("Gordium couldn't measure it: Door 84 stands within 12 in of a corner of the room, too close to walk through it clear "
                         "of that corner (move the door along its wall, or check the room's outline beside it).") and exit_limits._to_do(wc, True) == ""
    both = said_("Gordium couldn't measure it: the routes to two exits from a point both go on along the corridor Entry Hall (201), whose dead "
                 "ends aren't worked out (the corridor's centre lines can't be worked out (it runs round both sides of an island)).")
    assert both == ("Gordium couldn't measure it: both ways out may run on together along Entry Hall (201): Gordium couldn't work out where "
                    "along it they part for good. Measure this room's path by hand, to where the two ways really separate.")
    assert "decision" not in said_("Gordium couldn't measure it: something else (decision 4).")
    narrow = said_("Gordium couldn't measure it: the door Door nt is 18.0 in clear, under 24 in: its centre is inside its jambs' 12-in rings.")
    assert narrow == ("Gordium couldn't measure it: Door nt is 18.0 in clear, under the 24 in Gordium needs to measure a path through a door "
                      "(check the door's width, or measure this room by hand).")
    import string                                                                  # review r12: none of the route code's reasons shows its own terms
    from model_measurement.routes import stops as theirs_

    class Any(dict):
        def __missing__(self, k):
            return 7 if k in ("most", "n", "count") else "18.0" if k == "width" else "Xx"
    for k, v in ((k, v) for d in vars(theirs_).values() if isinstance(d, dict) for k, v in d.items() if isinstance(v, str)):
        if k in ("readings", "readings_both", "symbol_face_may_be_floor", "none_occupied"):
            continue                                                               # "a ring counter", a citation of NFPA 101, the route note's own readings
        ours = said_("Gordium couldn't measure it: " + string.Formatter().vformat(v, (), Any()))
        assert not re.search(r"\bring|decision|open question|NFPA|1e-6|clear edge|cluster", ours), (k, ours)
    from model_measurement.routes import stops                                     # the words matched are the route code's own, still
    theirs = " ".join(str(v) for d in vars(stops).values() if isinstance(d, dict) for v in d.values())
    for part in ("isn't on that room's outline within 1/16 in)", "(a path 12 in clear of every corner, through door centres and rooms it may cross)",
                 "centre is within 12 in of a corner other than its jambs: no route through", "both go on along {name}, whose dead ends"):
        assert part in " ".join(theirs.split()), part


def test_rac_basics_entry_hall_never_measures_short():
    """N1 on the saved read (steps_part4/rac_basic/033_step6_ways_ticked_read.json, Level 2): the Entry Hall (201), called
    a lobby, with its stair and railings, Doors 201A and 201B at its far end. Master Bedroom (206), 29 ft down the hall,
    read 28.4 ft; it needs input now. So does Bedroom (202), whose door is at the hall's end: the hall's dead ends
    can't be worked out (the stair stands in it), and no figure is guessed."""
    master, bed = office("Master Bedroom", people=2), office("Bedroom", people=2)
    rd, master, hall_ = on_a_corridor(master, extra_rooms=[bed], ways=(), room_loops=[
        [[3.28718, 9.18112], [-16.03697, 9.18112], [-16.03697, -10.50392], [-4.71807, -10.50392], [-4.71807, 0.126], [-4.71807, 4.65356],
         [-2.12949, 4.65356], [-2.12949, 4.25986], [-4.32437, 4.25986], [-4.32437, 0.32285], [-0.61702, 0.32285], [3.28718, 0.32285],
         [3.28718, 4.25986], [1.15135, 4.25986], [1.15135, 4.65356], [3.28718, 4.65356]]])
    next(x for x in rd["rooms"] if x["id"] == hall_["id"])["use"] = tables.uses()["lobby"].label
    plan = rd["floors"][0]
    plan["rooms"][1]["loops"] = [[[33.1461, 4.65356], [33.1461, -10.71717], [42.73928, -10.71717], [42.73928, 9.34516], [33.01159, 9.34516],
                                  [33.01159, 9.18112], [3.68088, 9.18112], [3.68088, 4.65356], [13.5234, 4.65356], [21.70876, 4.65356]]]
    plan["rooms"].append(geo(bed, [[32.48337, -10.50392], [32.48337, 4.25986], [21.90562, 4.25986], [21.90562, 2.13388], [21.90562, -3.56166],
                                   [23.16907, -3.56166], [23.16907, -4.80838], [23.16907, -10.50392]]))
    plan["doors"] = [door("201A", (35.50502, 10.72312), hall_, None, width=4.724409448818896, wall=0.08202099737532807),
                     door("201B", (35.63954, -12.09512), None, hall_, width=4.724409448818896, wall=0.08202099737532807),
                     door("206A", (3.48403, 7.5407), hall_, master, width=2.6246719160104988, wall=0.39370078740157477),
                     door("202", (30.84295, 4.45671), bed, hall_, width=2.6246719160104988, wall=0.39370078740157477)]
    box = lambda name, x0, y0, x1, y1: {"id": name, "name": name, "outline": rect(x0, y0, x1, y1)}
    plan["fixed"] = [box("SH_1100mm", 38.15482, -6.30029, 38.40088, 9.2673), box("Stair", 38.06736, -10.50392, 42.85688, 9.18112),
                     box("SH_1100mm 2", 38.02635, -6.46697, 39.09968, 5.11496)]
    rd["building"]["exit_limits"] = said(plan, "201A", "201B")
    got = card(rd, master)
    assert got["used_ft"] is None and got["k"] == "input" and "both ways out may run on together along" in got["why"]
    assert "Measure this room's path by hand, to where the two ways really separate" in got["why"]
    near = card(rd, bed)                                       # its door is where the ways do part, but that was the second measuring's
    assert near["used_ft"] is None and near["k"] == "input"    # figure (review r11: removed), so it needs input too
    assert "Measure this room's path by hand, to where the two ways really separate" in near["why"]
    # Revit part 5, D2: Master Bath (207), reached only through Master Bedroom, gave a reason of its own ("the floor at some
    # corners is shut in") where the cause is the bedroom's: the architect is pointed at the bedroom and its reason
    bath = office("Master Bath", people=1)
    rd["rooms"].append(bath)
    plan["rooms"].append(geo(bath, rect(-26, -5, -16.43067, 5)))
    plan["doors"].append(door("207", (-16.23382, 0), bath, master, width=2.6246719160104988, wall=0.39370078740157477))
    inner, outer = card(rd, bath), card(rd, master)
    assert outer["k"] == "input" and "both ways out may run on together along" in outer["why"]
    assert inner["used_ft"] is None and "It opens only through Master Bedroom" in inner["why"], inner["why"]
    assert "was not measured (see Master Bedroom (" in inner["why"] and "): both ways out may run on together along" in inner["why"], inner["why"]
    assert "really separate): a person's check." in inner["why"] and "shut in" not in inner["why"], inner["why"]
    assert [c["room"] for c in exits(rd)["rooms"]].index(master["id"]) < [c["room"] for c in exits(rd)["rooms"]].index(bath["id"])   # listed as before
