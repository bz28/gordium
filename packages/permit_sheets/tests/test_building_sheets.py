"""A Building Code building's permit sheets (permit_sheets/building.py): a compact G-001, LS-101 for each story, A-601
only where there are sleeping rooms or dwellings. Never a figure Gordium didn't measure, the architect didn't state,
or the check didn't give.

What is pinned here (each test fails when the rule it names is undone):
- the set's shape: G-001 is at most three sheets, LS one per story, A-601 only with sleeping rooms or dwellings;
- an occupant load is the check's (its measure, its higher reading, or its own-load record), rounded up to whole
  persons, never down; one not given is NEEDS REVIEW, never a number, and "none of its own" only in the check's words;
- a story's total is never less than its rooms' rounded-up sum, nor than the check's own figure; with a room not
  worked out it is "at least", NEEDS REVIEW;
- a limit beside a measured figure only where the rule is that one comparison; nothing measured, no limit;
- every fail and needs-review row of the check is on G-001's summary (by its workbook line), none dropped;
- the plan draws a route's figure only where the check measured it, says so where it didn't, and its words stay
  inside the frame;
- a house's set is unchanged (its goldens, test_permit_sheets.py).
"""

import copy
import math
from functools import lru_cache

import pytest

from design_checker import occupant_load, present
from permit_sheets import building, goldens, plan, sheets, tables
from permit_sheets.words import NOT_MEASURED

FOUR, EUROPA = "four_unit_apartment", "europa_round_6"


@lru_cache(maxsize=None)
def _got(name: str) -> dict:
    return goldens.gathered(name)


def got(name: str) -> dict:
    """The golden's check, gathered once; each test gets its own copy."""
    return copy.deepcopy(_got(name))


def pages(name: str) -> list:
    return sheets.sheets(got(name), goldens.project_of(name))


def texts(page) -> str:
    return " ".join(page.texts())


# ---- the set ---------------------------------------------------------------------------------------------------------

def test_a_building_set_is_a_short_g001_a_plan_per_story_and_a601_only_with_sleeping_rooms():
    for name, schedule in ((FOUR, True), (EUROPA, False)):
        g = got(name)
        assert building.is_building(g)
        numbers = [n for n, _, _ in pages(name)]
        # Europa's code analysis runs onto a fourth G sheet since Chapters 5 and 6 came in labeled before their rules
        # (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, B1): their sections wait on one more line
        assert 1 <= sum(n.startswith("G-") for n in numbers) <= (4 if name == EUROPA else 3), numbers
        assert sum(n.startswith("LS-") for n in numbers) == len(g["measured"]["parts"]["story"])
        assert any(n.startswith("A-") for n in numbers) is schedule, numbers


def test_why_there_is_no_escape_window_schedule_is_said_on_g001():
    g001 = texts(pages(EUROPA)[0][2])
    assert "No A-601 escape-window schedule: every Room says it is not a sleeping room" in g001
    assert "escape-opening rows (1031) are in the summary below" in g001     # the areas with no Room still ask


@pytest.mark.parametrize("change, wanted", [
    ({"sleeping": None}, True),                    # a Room that doesn't say: it may be a sleeping room
    ({"sleeping": True}, True),
    ({}, False)])
def test_the_schedule_is_printed_wherever_a_room_is_or_may_be_a_sleeping_room(change, wanted):
    g = got(EUROPA)
    g["interior"]["rooms"][0].update(change)
    assert building.schedule_wanted(g)[0] is wanted


@pytest.mark.parametrize("groups, wanted", [(["A-2", "R-2"], True), (["I-1"], True), (None, True), (["B"], False)])
def test_the_schedule_is_printed_for_a_group_that_sleeps_or_groups_not_stated(groups, wanted):
    g = got(EUROPA)
    if groups is None:
        g["interior"]["building"].pop("occupancy_groups")
    else:
        g["interior"]["building"]["occupancy_groups"] = groups
    assert building.schedule_wanted(g)[0] is wanted


def test_a_house_keeps_its_own_set():
    g = goldens.gathered("1_ranch_compliant")
    assert not building.is_building(g)
    numbers = [n for n, _, _ in sheets.sheets(g, goldens.project_of("1_ranch_compliant"))]
    assert "A-601" in numbers and "CODE ANALYSIS: EGRESS" in texts(sheets.sheets(g, goldens.project_of(
        "1_ranch_compliant"))[0][2])


# ---- occupant loads --------------------------------------------------------------------------------------------------

def test_whole_persons_round_up_never_down():
    assert building.persons(90.2) == 91 and building.persons(3.45) == 4 and building.persons(3.0000000004) == 3
    assert building.persons(0) == 0


def _space(**kw):
    return {"id": "r", "name": "Room", "measures": {}, "not_measured": {}, "more": {}, **kw}


def test_a_rooms_load_is_the_checks_rounded_up_the_higher_reading_shown():
    assert building.room_load(_space(measures={"space_occupant_load": 22.1}))["load"] == 23
    two = building.room_load(_space(readings={"space_occupant_load": [{"value": 3.45}, {"value": 98.57}]}))
    # two readings: the higher shown, NEEDS REVIEW (which applies isn't known), the lower named in the footnote
    assert two["load"] == 99 and "4 by Table 1004.5" in two["footnote"] and two["status"] == present.REVIEW


def test_a_rooms_own_load_record_with_no_upper_reading_is_at_least_needs_review():
    p = _space(more={occupant_load.OWN_LOAD: {"area_sf": 591.2, "factor": 200, "area_basis": "gross",
                                              "lower": 2.96, "upper": None}})
    r = building.room_load(p)
    assert r["load"] is None and r["at_least"] == 3 and r["status"] == present.REVIEW
    assert building.load_words(r) == "at least 3: NEEDS REVIEW"
    both = building.room_load(_space(more={occupant_load.OWN_LOAD: {"lower": 22.7, "upper": 48.6}}))
    assert both["load"] == 49 and "23 by Table 1004.5" in both["footnote"]
    # the room's own load only (others whose way out passes through it would add, 1004.2): never a settled figure
    assert both["status"] == present.REVIEW and both["own"] and building.load_words(both) == "49 own: NEEDS REVIEW"
    assert both["low"] == 23


@pytest.mark.parametrize("why, load", [
    (occupant_load.NO_LOAD.format(use="toilet"), 0),
    (occupant_load.IS_EXIT, 0),
    (occupant_load.VESTIBULE_LOAD, 0),
    # whether it is an exit isn't known: never "none of its own"
    (occupant_load.EXIT_UNKNOWN.format(why="the story's routes aren't measured"), None),
    (occupant_load.NOT_GIVEN, None),
    ("", None)])
def test_none_of_its_own_only_in_the_checks_own_words(why, load):
    r = building.room_load(_space(not_measured={"space_occupant_load": why}))
    assert r["load"] == load
    assert (r["status"] is None) is (load is not None)


@pytest.mark.parametrize("why", [occupant_load.IS_EXIT, occupant_load.NO_LOAD.format(use="closet")])
def test_an_exit_or_closet_that_states_a_function_is_never_none_of_its_own(why):
    """The check holds an exit's (or a closet's) load at none only where it states no function; one stating a
    function is a clash it leaves open (EXIT_FUNCTION), so the sheet never prints 0 beside the function's factor."""
    r = building.room_load(_space(not_measured={"space_occupant_load": why}), "business")
    assert r["load"] is None and r["status"] == present.REVIEW and r["low"] is None


def test_an_exit_stating_a_function_prints_needs_review_on_the_sheets():
    from design_checker.check import check_description
    from permit_sheets.source import checked
    where, facts, house = goldens.building_inputs(FOUR)
    for r in house["rooms"]:
        if r["id"] == "L1SE":
            r["function"] = "business"
    g = checked(lambda: check_description(where, facts, today=goldens.DATE, interior=house), house)
    row = next(r for s in building.occupant_loads(g) for r in s["rows"] if r["id"] == "L1SE")
    assert row["load"] is None and building.load_words(row) == "NEEDS REVIEW"


def test_a_function_spelt_another_way_prints_the_same_row_as_the_check_reads_it():
    """A room's Function in another case or with spaces ("Residential", " residential ") is read by the check as
    residential (floor.function_of), so its sheet row prints the same Table 1004.5 words and factor (#432 round 4)."""
    from design_checker.check import check_description
    from permit_sheets.source import checked
    where, facts, house = goldens.building_inputs(FOUR)
    target = next(r for r in house["rooms"] if r.get("function") == "residential")

    def row_for(spelt):
        h = copy.deepcopy(house)
        next(r for r in h["rooms"] if r["id"] == target["id"])["function"] = spelt
        g = checked(lambda: check_description(where, facts, today=goldens.DATE, interior=h), h)
        return next(r for s in building.occupant_loads(g) for r in s["rows"] if r["id"] == target["id"])

    plain = row_for("residential")
    assert plain["factor"], plain
    for spelt in ("Residential", " residential "):
        got_row = row_for(spelt)
        assert (got_row["factor"], got_row["function"], got_row["load"]) == \
            (plain["factor"], plain["function"], plain["load"]), (spelt, got_row, plain)


def test_every_load_printed_is_the_checks_own_figure_rounded_up():
    """Each room's printed load, on the four-unit apartment (routes measured: two readings) and Europa (routes not
    measured: each room's own-load record), is the ceiling of the check's own higher figure."""
    for name in (FOUR, EUROPA):
        g = got(name)
        parts = {p["id"]: p for p in g["measured"]["parts"]["space"]}
        for story in building.occupant_loads(g):
            for row in story["rows"]:
                p = parts[row["id"]]
                vals = [r["value"] for r in (p.get("readings") or {}).get("space_occupant_load") or []]
                own = (p.get("more") or {}).get(occupant_load.OWN_LOAD) or {}
                m = p["measures"].get("space_occupant_load")
                if row["load"] is None:
                    continue
                expected = (math.ceil(m) if m is not None else math.ceil(max(vals)) if vals else
                            math.ceil(own["upper"]) if own.get("upper") is not None else 0)
                assert row["load"] == expected, (name, row)


def test_europas_loads_are_the_rooms_own():
    rows = {r["name"]: r for s in building.occupant_loads(got(EUROPA)) for r in s["rows"]}
    # its own load only (the routes aren't measured), and its most at 1004.5.1's increase, averaged over the story,
    # waits on the story's floor, not measured (review round 3 of #677): at least its own count, never a figure
    assert rows["Bar (18)"]["load"] is None and rows["Bar (18)"]["at_least"] == 91
    assert rows["Bar (18)"]["factor"] == "5 net" and rows["Bar (18)"]["status"] == present.REVIEW
    assert rows["Dining (19)"]["load"] is None and rows["Dining (19)"]["at_least"] == 23
    # a net room is never grossed up: its note says what its most waits on (review round 4 of #677)
    assert rows["Bar (18)"]["note"] == building.FLOOR_LOWER.format(low=91, whose="its own area"), rows["Bar (18)"]
    assert rows["Commercial Kitchen (7)"]["load"] is None and rows["Commercial Kitchen (7)"]["at_least"] == 3


def test_a_storys_total_is_never_less_than_its_rooms_nor_the_checks():
    g = got(FOUR)
    for s in building.occupant_loads(g):
        # a room whose most is the story's floor averaged (review round 2 of #677) adds its own area at 7, never the
        # story's floor once per room: the apartments print 254 each, the story 258, never 508
        rooms = sum(r.get("sum_load", r["load"]) for r in s["rows"])
        assert any(r.get("sum_load") is not None and r["sum_load"] < r["load"] for r in s["rows"]), s["rows"]
        assert s["total"] < sum(r["load"] for r in s["rows"])
        part = s["story"]
        check = max(r["value"] for r in part["readings"]["story_occupant_load"])
        assert s["total"] == max(rooms, math.ceil(check)) and s["status"] == present.REVIEW
    # a room whose load isn't known: "at least" the known sum, NEEDS REVIEW, never a total
    for p in g["measured"]["parts"]["space"]:
        p.pop("readings", None)
        p["not_measured"]["space_occupant_load"] = occupant_load.NOT_GIVEN
    for s in g["measured"]["parts"]["story"]:
        s.pop("readings", None)
    for s in building.occupant_loads(g):
        assert s["total"] is None and s["status"] == present.REVIEW and s["total_words"].endswith("NEEDS REVIEW")


def test_with_no_story_figure_from_the_check_there_is_no_total_only_what_it_cant_be_less_than():
    """Every room with a load but no story figure from the check: still NEEDS REVIEW, never a total the sheet made
    up; its "at least" adds each room's lower reading (Dining's 23, never its 49)."""
    g = got(FOUR)
    for s in g["measured"]["parts"]["story"]:
        s.pop("readings", None)
        s["measures"].pop("story_occupant_load", None)
    for s in building.occupant_loads(g):
        assert s["total"] is None and s["total_words"] == "at least 8: NEEDS REVIEW"     # 4 + 4 + 0 + 0, not 99 + 99
    first = next(s for s in building.occupant_loads(got(EUROPA)) if s["story"]["name"] == "1st floor")
    assert first["total"] is None
    assert first["total_words"] == f"at least {sum(r['low'] for r in first['rows'] if r['low'] is not None)}: NEEDS REVIEW"


# ---- exits by story ---------------------------------------------------------------------------------------------------

def test_a_limit_is_shown_only_for_a_rule_that_is_that_one_comparison():
    simple = {"check": "story_exit_count >= (2 if story_occupant_load <= 500 else 3)"}
    assert building.limit_of(simple, "story_exit_count", {"story_occupant_load": 120}, "story") == 2
    assert building.limit_of(simple, "story_exit_count", {"story_occupant_load": 501}, "story") == 3
    assert building.limit_of(simple, "story_exit_count", {}, "story") is None              # a value it needs: none
    assert building.limit_of({"check": "egress_travel_distance <= 200"}, "egress_travel_distance", {}, "story") == 200
    either = {"check": "space_exit_count >= 2 or space_common_path <= 125"}
    assert building.limit_of(either, "space_common_path", {"space_exit_count": 1}, "space") is None


def test_the_exits_table_never_reads_kinder_than_the_check():
    for name in (FOUR, EUROPA):
        g = got(name)
        rows = building.exits(g, building.occupant_loads(g))
        for r in rows:
            for col in ("exits", "travel", "common", "width"):
                c = r[col]
                if c["have"] == NOT_MEASURED:
                    assert c["limit"] == "" and c["status"] != present.COMPLIES
    four = {r["story"]: r for r in building.exits(got(FOUR), building.occupant_loads(got(FOUR)))}
    assert four["Level 1"]["exits"]["have"] == "2 provided"
    assert four["Level 1"]["travel"]["have"] == "53'-11 1/2\""                  # 53.954 ft, rounded up to 1/8 in
    europa = building.exits(got(EUROPA), building.occupant_loads(got(EUROPA)))
    assert all(r[c]["status"] == present.REVIEW for r in europa for c in ("exits", "travel", "common"))


def test_a_column_with_no_rule_of_the_check_is_needs_review(monkeypatch):
    monkeypatch.setattr(building, "_items_for", lambda *a, **k: [])
    g = got(FOUR)
    for r in building.exits(g, building.occupant_loads(g)):
        assert all(r[c]["status"] == present.REVIEW for c in ("exits", "travel", "common", "width"))


# ---- the summary ------------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("name", [FOUR, EUROPA])
def test_every_fail_and_needs_review_row_is_on_the_summary(name):
    g = got(name)
    rows = tables.code_rows(g)
    wanted = {r["Line"] for r in rows if r["status"] in (present.FAILS, present.REVIEW, present.NOT_CHECKED)
              and sheets.not_checked_yet(r) == []}
    shown = set()
    for law in building.summary(g):
        for ch in law["chapters"]:
            shown |= {r["Line"] for _, r in ch["fails"]}
            shown |= {n for v in ch["review"] for n in v["line_numbers"]}
            shown |= set(ch["person_lines"])
    assert shown == wanted


def test_no_formula_is_printed_on_a_building_set():
    for name in (FOUR, EUROPA):
        for _, _, page in pages(name):
            assert "per formula" not in texts(page), name


def test_the_summary_points_each_line_at_its_workbook_line():
    g001 = " ".join(texts(p) for n, _, p in pages(FOUR) if n.startswith("G-"))
    assert "Workbook line" in g001 and "A person checks these (Gordium doesn't decide them)" in g001


# ---- the life-safety plan ---------------------------------------------------------------------------------------------

def test_a_route_is_drawn_only_where_measured():
    g = got(FOUR)
    loads = building.occupant_loads(g)
    lv = plan.building_levels(g, loads, building.exits(g, loads))
    for level in lv["levels"]:
        kinds = {m["kind"] for m in level["markers"]}
        assert kinds == {"travel", "common"}
        assert level["routes"][1] is None and "The routes read 2 exits" in level["routes"][0]
    g = got(EUROPA)
    loads = building.occupant_loads(g)
    lv = plan.building_levels(g, loads, building.exits(g, loads))
    for level in lv["levels"]:
        assert level["markers"] == [] and level["routes"][1] == present.REVIEW


def test_europas_marked_exits_are_on_its_first_floor_plan():
    g = got(EUROPA)
    loads = building.occupant_loads(g)
    first = next(lv for lv in plan.building_levels(g, loads, building.exits(g, loads))["levels"]
                 if lv["name"] == "1st floor")
    names = {e["name"]: e for e in first["exits"]}
    assert set(names) == {"Door 1", "Door 3", "Door 26"}
    assert names["Door 1"]["at"] is None and names["Door 3"]["at"] is not None     # door 1's plan isn't given
    assert names["Door 26"]["width"] == "3'-6\" clear"


@pytest.mark.parametrize("name", [FOUR, EUROPA])
def test_every_plan_says_how_its_routes_are_drawn_and_stays_inside_its_frame(name):
    for number, _, page in pages(name):
        if number.startswith("LS-") and "NOTES (CONTINUED)" not in texts(page):
            assert sheets.BUILDING_LEGEND[5][0] in texts(page)
        _inside_frame(number, page)


def _inside_frame(number, page):
    """Every text, start to end, inside the frame; on a plan, the drawing's words end before the side column."""
    from permit_sheets.draw import width
    side = sheets.W_IN * sheets.PT - sheets.EDGE - sheets.TB_W - 3.3 * sheets.PT - 18
    plan_sheet = number.startswith("LS-") and "LIFE-SAFETY PLAN: NOTES (CONTINUED)" not in page.texts()
    title_block = page.w - sheets.EDGE - sheets.TB_W
    for kind, geo, st in page.marks:
        if kind != "text":
            continue
        x, y = geo
        w = width(st["s"], st["size"], st["bold"])
        left = x - (w / 2 if st["anchor"] == "middle" else w if st["anchor"] == "end" else 0)
        assert sheets.EDGE < y < page.h - sheets.EDGE, (number, st)
        assert sheets.LEFT <= left and left + w <= page.w - sheets.EDGE + 0.5, (number, st)
        if left < title_block - 1:                                  # the sheet's own words never reach the title block
            assert left + w <= title_block + 0.5, (number, st)
        if plan_sheet and left < side - 1:                          # a word of the drawing, not the side column's
            assert left + w <= side + 14.5, (number, st)


def test_notes_that_dont_fit_carry_on_never_past_the_frame():
    from permit_sheets.draw import Page
    p = Page(sheets.W_IN, sheets.H_IN)
    items = [(f"note {i}: " + "word " * 30, None) for i in range(200)]
    bottom = p.h - sheets.EDGE - 14
    y, rest = sheets._legend_fit(p, 900, 100, 200, "NOTES", items, bottom)
    assert rest and len(rest) < len(items) and y <= bottom + 6
    assert all(geo[1] <= bottom for kind, geo, _ in p.marks if kind == "text")


def test_a_note_longer_than_a_whole_column_ends_and_stays_inside_the_frame(monkeypatch):
    """A note of hundreds of room names (a building whose rooms have no outline) carries on, split, sheet after sheet:
    the set ends, and every word is inside the frame (review round 1: it looped forever)."""
    real = plan.building_levels

    def long_notes(*a, **k):
        got_ = real(*a, **k)
        got_["notes"].append({"text": "Not drawn: " + ", ".join(f"Room number {i} ({i})" for i in range(900)),
                              "status": present.REVIEW})
        return got_
    monkeypatch.setattr(plan, "building_levels", long_notes)
    made = pages(FOUR)
    notes = [p for n, _, p in made if "NOTES (CONTINUED)" in texts(p)]
    assert notes and "Room number 899 (899)" in " ".join(texts(p) for p in notes)
    for number, _, page in made:
        _inside_frame(number, page)


def test_a_route_tag_at_the_plans_edge_stays_on_the_plan(monkeypatch):
    """The most remote point at the building's east wall: its tag goes to the left, never over the side column."""
    real = plan.building_levels

    def east(*a, **k):
        got_ = real(*a, **k)
        for lv in got_["levels"]:
            right = max(r["poly"].bounds[2] for r in lv["rooms"])
            for m in lv["markers"]:
                m["at"] = (right, m["at"][1])
            for e in lv["exits"]:
                e["at"] = (right, e["at"][1]) if e["at"] else None
        return got_
    monkeypatch.setattr(plan, "building_levels", east)
    for number, _, page in pages(FOUR):
        _inside_frame(number, page)


# ---- review round 2 ---------------------------------------------------------------------------------------------------

def test_a_story_total_above_the_checks_figure_is_called_the_rooms_never_the_checks():
    """With 1004.5.1's increase ruled out, the four-unit's story readings are 6.9 and 9.0 while its rooms print 5, 5,
    0 and 0: the 10 printed is the rooms' sum, said so, with the check's own 9 beside it."""
    from design_checker.check import check_description
    from permit_sheets.source import checked
    where, facts, house = goldens.building_inputs(FOUR)
    house["building"]["occupant_load_increased"] = False
    g = checked(lambda: check_description(where, facts, today=goldens.DATE, interior=house), house)
    for s in building.occupant_loads(g):
        assert s["total"] == 10
        # its rooms' loads are each a reading to confirm (two readings), so the total is too
        assert s["total_words"] == "10 (its rooms' loads, each rounded up; the check's own figure: 9): NEEDS REVIEW"
    heads = [r[1] for r in sheets._load_rows(building.occupant_loads(g)) if r[0] == "__group__"]
    assert heads and all("check's own story figure" not in h for h in heads)


def test_a_route_tag_is_its_measured_figure_alone_never_read_as_its_result():
    """The four-unit's common path (32'-6 1/2") is well under Table 1006.2.1's 125 ft; its rows fail because a one-exit
    R-2 space needs sprinklers. A tag in fail colours beside the length would read as the length failing (round 3):
    the tag is the figure, uncoloured; the result and its deciding rule are in the side list."""
    g = got(FOUR)
    loads = building.occupant_loads(g)
    for level in plan.building_levels(g, loads, building.exits(g, loads))["levels"]:
        for m in level["markers"]:
            assert m["status"] is None and (m["text"].endswith("(measured)") or "sampled" in m["text"])   # (GOD-152)
            assert not any(w in m["text"] for w in ("COMPLY", "COMPLIES", "REVIEW")), m["text"]
    side = " ".join(texts(p) for n, _, p in pages(FOUR) if n == "LS-101")
    assert "DOES NOT COMPLY: A space's one exit, R-2" in side


def test_a_rooms_note_says_why_before_it_is_cut():
    rows = {r["name"]: r for s in building.occupant_loads(got(FOUR)) for r in s["rows"]}
    assert "no occupant load of its own" in rows["Stair East L1"]["note"]
    r = building.room_load(_space(not_measured={"space_occupant_load": occupant_load.EXIT_UNKNOWN.format(
        why="the story's routes aren't measured")}))
    assert "isn't known" in r["note"] and "occupant load isn't worked out" in r["note"]


def test_a_legend_box_with_nothing_in_it_prints_nothing():
    from permit_sheets.draw import Page
    p = Page(sheets.W_IN, sheets.H_IN)
    assert sheets._legend_fit(p, 900, 100, 200, "NOTES", [], 700) == (100, []) and p.marks == []


def test_exit_and_route_lines_carried_to_a_notes_sheet_name_their_story(monkeypatch):
    monkeypatch.setattr(sheets, "BUILDING_LEGEND", sheets.BUILDING_LEGEND * 12)      # a legend filling the column
    carried = " ".join(texts(p) for n, _, p in pages(FOUR) if "NOTES (CONTINUED)" in texts(p))
    assert "Level 1: Common path" in carried and "Level 2: Common path" in carried


def test_a_room_too_small_for_its_name_is_shown_by_number_and_keyed():
    made = {n: p for n, _, p in pages(EUROPA)}
    words_ = texts(made["LS-102"])
    assert "1st floor: rooms shown by number" in words_
    assert "30: Furnace (30)" in words_ and "FURNACE (30)" not in words_


@pytest.mark.parametrize("name", [FOUR, EUROPA])
def test_an_exit_tag_never_covers_a_room_label(name):
    from permit_sheets.draw import width

    def box(st, x, y):
        w = width(st["s"], st["size"], st["bold"])
        left = x - (w / 2 if st["anchor"] == "middle" else 0)
        return left, y - st["size"], w, st["size"] + 1
    for number, _, page in pages(name):
        if not number.startswith("LS-"):
            continue
        labels = [box(st, *geo) for k, geo, st in page.marks if k == "text" and st["anchor"] == "middle"
                  and st["bold"] and st["size"] <= 7 and geo[0] < 700]
        tags = [box(st, *geo) for k, geo, st in page.marks if k == "text" and st["s"].startswith("EXIT ")]
        for tx, ty, tw, th in tags:
            for lx, ly, lw, lh in labels:
                assert not (tx < lx + lw and lx < tx + tw and ty < ly + lh and ly < ty + th), (number, tx, lx)


def test_the_common_path_column_is_never_decided_by_the_three_exit_rule():
    g = got(EUROPA)
    for r in building.exits(g, building.occupant_loads(g)):
        assert "1006.2.1.1" not in r["common"]["sections"] and "Three exits" not in r["common"]["deciding"]


def test_a_reading_that_is_not_a_number_is_needs_review():
    r = building.room_load(_space(readings={"space_occupant_load": [{"value": 3.4}, {"value": None}]}))
    assert r["load"] is None and r["status"] == present.REVIEW


# ---- review round 3: words on a plan never cover each other ----------------------------------------------------------

def _synthetic_level():
    """A made-up floor 74 ft long (it nearly fills the plan at 1/8"): a row of 3 ft WCs whose load words are wider than
    they are, sleeping rooms, a vestibule at the east end with its exit on the east wall, and the most remote point and
    common path beside room labels: every case review round 3 drew words over words in."""
    from shapely.geometry import box
    rooms = []
    for i in range(10):                                 # 3 ft WCs, inches
        rooms.append({"id": f"wc{i}", "name": f"WC ({i})", "poly": box(i * 36, 0, i * 36 + 36, 96), "sleeping": False,
                      "tags": [], "sub": "OL at least 1 ?", "sub_status": present.REVIEW})
    for i in range(3):
        rooms.append({"id": f"b{i}", "name": f"BEDROOM ({10 + i})", "poly": box(360 + i * 120, 0, 480 + i * 120, 144),
                      "sleeping": True, "tags": [], "sub": "OL 2", "sub_status": None})
    rooms.append({"id": "v", "name": "VESTIBULE (2)", "poly": box(768, 0, 888, 144), "sleeping": False, "tags": [],
                  "sub": "OL ?", "sub_status": present.REVIEW})
    for i in range(2):                                  # narrow sleeping rooms: SLEEPING ROOM is wider than they are
        rooms.append({"id": f"n{i}", "name": f"BR ({20 + i})", "poly": box(i * 30, 200, i * 30 + 30, 320),
                      "sleeping": True, "tags": [], "sub": "OL 1", "sub_status": None})
    stair = {"id": "s", "name": "Stair East", "status": present.REVIEW, "way": "UP",
             "nosings": [[(400 + 11 * j, 200, 7 * j), (400 + 11 * j, 236, 7 * j)] for j in range(12)]}
    return {"id": "L", "name": "Level 1", "elevation": 0, "rooms": rooms, "unknown": [], "stairs": [stair],
            "apart": False, "building": True,
            "exits": [{"id": "d", "name": "Door 1", "full": "Door 1", "at": (888, 72), "width": ""},
                      {"id": "d2", "name": "Door 2", "full": "Door 2", "at": (420, 140), "width": ""},
                      {"id": "d3", "name": "Door 3", "full": "Door 3", "at": (460, 218), "width": ""}]
            + [{"id": f"t{i}", "name": f"Door {10 + i}", "full": "", "at": (100 + 14 * i, 320), "width": ""}
               for i in range(8)],                  # eight exits close together on the top wall
            "markers": [{"kind": "travel", "at": (380, 60), "text": "Most remote point: travel 53'-11 1/2\" (measured)",
                         "status": None},
                        {"kind": "common", "at": (30, 50), "text": "Common path 32'-6 1/2\" (measured)",
                         "status": None}]}


def test_no_tag_or_load_on_a_plan_covers_another_word():
    from permit_sheets.draw import Page, width
    p = Page(sheets.W_IN, sheets.H_IN)
    x1 = sheets.W_IN * sheets.PT - sheets.EDGE - sheets.TB_W - 3.3 * sheets.PT - 18
    level = _synthetic_level()
    sheets._draw_level(p, level, sheets.LEFT + 14, 130, x1, p.h - sheets.EDGE - 40)
    boxes = []
    for kind, geo, st in p.marks:
        if kind != "text" or st["s"].startswith(("SCALE", "0", "4'", "8'")):
            continue
        w = width(st["s"], st["size"], st["bold"])
        left = geo[0] - (w / 2 if st["anchor"] == "middle" else 0)
        boxes.append((st["s"], left, geo[1] - st["size"] * 0.75, w, st["size"] * 0.75))
    for i, (a, ax, ay, aw, ah) in enumerate(boxes):
        for b, bx, by, bw, bh in boxes[i + 1:]:
            assert not (ax < bx + bw and bx < ax + aw and ay < by + bh and by < ay + ah), (a, b)
    keyed = [k for k, _ in level["key"]]
    assert any(k.startswith("0: WC (0)") for k in keyed)                       # the WCs by number
    assert any(k.startswith("20: BR (20), sleeping room") for k in keyed)      # a room too narrow for SLEEPING ROOM
    y0, y1 = 130, p.h - sheets.EDGE - 40
    tags = [geo for kind, geo, st in p.marks if kind == "text" and st["s"].startswith("EXIT ")]
    assert len(tags) == 11 and all(y0 <= y - 7.5 and y + 2.5 <= y1 for _, y in tags)    # never above or below the plan
    # every tag on a building's plan is drawn on white: no wall or line runs through its words (round 4)
    for n, (kind, geo, st) in enumerate(p.marks):
        if kind == "text" and (st["s"].startswith("EXIT ") or st["s"].endswith("(measured)")):
            assert p.marks[n - 1][0] == "shape" and p.marks[n - 1][2]["fill"], st["s"]


def test_a_split_note_names_the_note_it_continues():
    from permit_sheets.draw import Page
    p = Page(sheets.W_IN, sheets.H_IN)
    long_ = "1st floor: rooms shown by number: " + "; ".join(f"{i}: Storage unit ({i}), OL at least 1 ?"
                                                           for i in range(400))
    _, rest = sheets._legend_fit(p, 900, 600, 200, "NOTES", [("first", None), (long_, None)], 700)
    assert rest[0][0].startswith('(continued from "1st floor: rooms shown by')


# ---- the coordinator's check (2026-12-02): no sheet cuts a reason short ----------------------------------------------

@pytest.mark.parametrize("name", [FOUR, EUROPA])
def test_no_words_on_any_sheet_are_cut_short(name):
    """A permit sheet never truncates a reason: no line on any sheet ends in an ellipsis (a reason too long for its
    line is said to its first whole clause, the rest in the workbook at the line given)."""
    for number, _, page in pages(name):
        for s in page.texts():
            assert "…" not in s and not s.rstrip().endswith("..."), (number, s)


def test_a_long_reason_is_said_to_a_whole_clause_never_cut():
    long_ = ("the story's routes aren't measured: the room Commercial Kitchen (7) isn't read: what stands on its "
             "floor isn't given; the room Stair Hall (10) has no floor outline")
    # a statement that only leads in ("... aren't measured") keeps the cause it leads into
    assert building.short(long_, 60) == "the story's routes aren't measured: the room Commercial Kitchen (7) isn't read"
    # never cut inside brackets
    assert building.short("A space's one exit (Gordium's reading, to confirm: the stairs discharge; mark each) and "
                          "more words here to pass the room", 40) == ("A space's one exit (Gordium's reading, to "
                                                                       "confirm: the stairs discharge; mark each) and "
                                                                       "more words here to pass the room")
    assert building.short("a short reason", 60) == "a short reason"
    assert building.short("one clause that is long; and another", 25) == "one clause that is long"


def test_a_storys_header_points_at_its_workbook_line_for_the_whole_reason():
    g001 = " ".join(texts(p) for n, _, p in pages(EUROPA) if n.startswith("G-"))
    assert "the check doesn't work the story's load out (why: workbook line" in g001


@pytest.mark.parametrize("name", [FOUR, EUROPA])
def test_every_reason_said_short_keeps_its_brackets_whole(name):
    """Every reason of the check, said in one line: never an open bracket or an ellipsis (wording skeptic: "(Gordium's
    reading, to confirm" and "(work area, Chapters 6 to 12" were cut inside their brackets)."""
    g = got(name)
    reasons = [x["item"].get("reason") or "" for law in g["laws"] for x in law["items"]]
    reasons += [v for p in g["measured"]["parts"].get("space") or [] for v in p["not_measured"].values()]
    for r in reasons:
        s = building.short(r, 100)
        assert s.count("(") == s.count(")") and s.count("[") == s.count("]") and "…" not in s, s


def test_a_plans_unmeasured_routes_point_at_the_workbook_line():
    words_ = " ".join(texts(p) for n, _, p in pages(EUROPA) if n.startswith("LS-"))
    assert "(the whole reason: workbook line" in words_
    assert "drawn: the story's routes aren't measured (the" not in words_     # never the lead-in alone


def test_an_apartments_load_says_it_is_the_increased_load_and_what_table_1004_5_gives():
    """The four-unit's apartments (690 sq ft, residential, 200 gross) are 4 by Table 1004.5 and 99 at one per 7 sq ft
    (1004.5.1's increase, which the building doesn't rule out): printed "99 at 1 per 7 sq ft: NEEDS REVIEW", the plan
    "OL 99 at 1 per 7 sq ft ?", the footnote naming the 4 and the mark that settles it (coordinator, 2026-12-02: a bare
    "OL 99" for an apartment read as a wrong figure)."""
    rows = {r["name"]: r for s in building.occupant_loads(got(FOUR)) for r in s["rows"]}
    r = rows["Apartment North L1"]
    # (review round 2 of #677: at most the story's floor at 7 less the other apartment, 1004.5.1's limit averaged
    # over the story being open: 1800 / 7 - 3.45 = 253.7, so 254)
    assert r["seven"] and building.load_words(r) == "254 at 1 per 7 sq ft: NEEDS REVIEW", building.load_words(r)
    assert r["footnote"].startswith("4 by Table 1004.5 from the room's own area (690 sq ft / 200 gross); up to 254 "
                                    "at one occupant per 7 sq ft of the story's floor less the other rooms"), r["footnote"]
    assert "Gordium: Occupant load increased: No" in r["footnote"] and "still open" in r["footnote"]
    ls = " ".join(texts(p) for n, _, p in pages(FOUR) if n == "LS-101")
    assert "OL 254 at 1 per 7 sq ft ?" in ls and "OL 254 " not in ls.replace("OL 254 at", "")
    total = building.occupant_loads(got(FOUR))[0]
    assert "one occupant per 7 sq ft, 1004.5.1's increased load" in total["total_words"]


# ---- merge train 9, round 2: #422 beside #423 (two or more groups) and #415's gross-factor readings ----------------

def test_a_gross_rooms_increased_load_footnote_never_names_a_load_the_check_doesnt_give():
    """Round 2 (skeptic A): with the increase ruled out the check grosses a gross-factor room up by the story's share
    of corridors, stairs and walls (the four-unit's apartments: readings 3.45 and 4.5, so 5), so the footnote may not
    say "the load is 4". A net-factor room's own area is its load: said as before."""
    gross = building._two(690 / 200, 690 / 7, 690, 200, "gross")
    assert gross["seven"] and gross["status"] == building.NR
    assert "the load is" not in gross["footnote"] and "at least 4" in gross["footnote"], gross["footnote"]
    net = building._two(451.07 / 15, 451.07 / 7, 451.07, 15, "net")
    assert net["seven"] and net["footnote"].endswith("and the load is 31"), net["footnote"]
    # a room whose routes aren't measured: the check then gives its own load only (round 3, skeptic A): Europa's Dining
    own = building._two(340.28 / 15, 340.28 / 7, 340.28, 15, "net", own=True)
    assert "the load is" not in own["footnote"] and "its own load is then at least 23" in own["footnote"]
    for s in building.occupant_loads(got(EUROPA)):
        for r in s["rows"]:
            assert "and the load is" not in (r.get("footnote") or ""), (r["name"], r["footnote"])


def test_a_moved_rows_person_check_is_counted_as_one_and_a_fail_keeps_its_reading():
    """Round 2 (cold review and skeptic B): #423's moved rows read "<part>: A person checks this ...", so G-001's
    summary missed them as a person's check (the part's name first); a fail under every group resting on Gordium's
    reading lost the reading on G-001's line (a fail's only: a review line stands for many rows, round 3)."""
    element = "1st floor › Vegetables (12)"
    why = ("A person checks this (Gordium doesn't decide it): the building has two or more groups as you stated them "
           "(A-2, F-1 and S-2), and this rule reaches Group A-2 among them. Each portion of the building follows its "
           "own group's requirements (BCNYS 508)")
    item = {"reason": f"{element}: {why}", "element": element}
    assert building._own_reason(item).startswith(building.PERSON)
    reading = "Gordium's reading, to confirm: Office through Lobby"
    fail = {"reason": "Office: Does not comply under any of the groups you stated (A-2 and E): " + "x" * 120,
            "element": "Office"}
    line = building.one_line({"item": fail, "row": {"confirm": [reading]}, "status": present.FAILS})
    assert line.endswith(f"({reading})"), line
    assert reading not in building.one_line({"item": fail, "row": {"confirm": [reading]}, "status": building.NR})
    # Europa: every needs-review item whose own reason is a person's check is counted as one
    g = got(EUROPA)
    by_id = {r["Item id"]: r for r in building.code_rows(g)}
    want = sum(1 for law in g["laws"] for x in law["items"] if x["status"] == building.NR
               and building._own_reason(x["item"]).startswith(building.PERSON)
               and sheets.not_checked_yet(by_id[x["item"]["id"]]) == [])
    counted = sum(ch["person_count"] for law in building.summary(g) for ch in law["chapters"])
    assert counted == want and counted >= 237, (counted, want)       # #423's 237 moved rows among them


def test_a_pass_on_a_reading_says_it_in_the_workbook():
    """Round 2 (skeptic B): on a Building Code building a pass may stand on Gordium's reading (rests_on: a derived door
    out, a plan-only stair); the workbook's "Why" was blank for every pass, so it read as a plain pass. Now it says
    the reason with the reading, as the panel does."""
    g = got(FOUR)
    rows = {r["Item id"]: r for r in building.code_rows(g)}
    noted = [x for law in g["laws"] for x in law["items"] if x["status"] == present.COMPLIES and x["row"]
             and any(x["row"].get(k) for k in ("confirm", "architect_stated", "rests_on"))]
    assert noted
    for x in noted:
        assert rows[x["item"]["id"]]["Why / what to change"], x["item"]["id"]


@pytest.mark.parametrize("kind, shown, status", [
    ("VB", "Type VB (stated)", None), ("IV-HT", "Type IV-HT (stated)", None),
    (None, building.CONSTRUCTION, building.NR), ("Type 5B", building.CONSTRUCTION, building.NR)])
def test_g001_gives_the_construction_type_only_as_stated_and_one_of_602s(kind, shown, status):
    """B2 (docs/decisions/2026-12-15_ny_building_chapters_5_6.md): G-001 says the stated type of construction, and
    "not stated" (NEEDS REVIEW) for a blank or a word that is none of 602's types, never a guess."""
    g = got(FOUR)
    block = g.setdefault("interior", {}).setdefault("building", {})
    block.pop("construction_type", None)
    if kind is not None:
        block["construction_type"] = kind
    rows = building.project_data(g, goldens.project_of(FOUR), (False, ""))
    assert ("Construction type", shown, status) in rows


def test_g001_says_why_a_storys_gross_floor_area_isnt_measured():
    """GOD-173: a story whose gross floor area the check withholds (a room outside its outline) is said not measured
    with the check's own reason, naming the room, and NEEDS REVIEW; the stories measured keep their figures. Stories
    not measured for one reason are named together, the reason said once (Europa: none of its six has an outline)."""
    g = got(FOUR)
    stories = [s for s in g["measured"]["parts"]["story"] if isinstance(s, dict)]
    first = stories[0]
    why = "a room or enclosed space (Apartment North L1) lies partly or wholly outside the story's inner outline"
    first["measures"].pop("story_gross_floor_area")
    first.setdefault("not_measured", {})["story_gross_floor_area"] = why
    rows = building.project_data(g, goldens.project_of(FOUR), (False, ""))
    label, value, status = next(r for r in rows if r[0] == "Gross floor area")
    said = value.split("; ")
    assert said[0] == f"{first.get('name')} not measured ({why})" and status == building.NR, value
    assert len(said) == len(stories) and all(x.startswith(f"{s.get('name')} ") and x.endswith("(measured)")
                                             for x, s in zip(said[1:], stories[1:])), value
    for s in stories:
        s["measures"].pop("story_gross_floor_area", None)
        s.setdefault("not_measured", {})["story_gross_floor_area"] = why
    rows = building.project_data(g, goldens.project_of(FOUR), (False, ""))
    value = next(r for r in rows if r[0] == "Gross floor area")[1]
    assert value == ", ".join(s.get("name") for s in stories) + f" not measured ({why})", value


def test_g001_reads_a_withheld_gross_floor_area_for_the_increase_note():
    """GOD-173 review round 2: where the check withholds a story's gross floor area from the rules, the occupant loads
    were still worked from it, so G-001's note that the upper load is 1004.5.1's 7 sq ft reads it from the check's
    `more` (outline_areas.WITHHELD); a measured one still comes first."""
    from design_checker import outline_areas
    assert building._gross({"measures": {}, "more": {outline_areas.WITHHELD: {"story_gross_floor_area": 1800.0}}}) == 1800.0
    assert building._gross({"measures": {"story_gross_floor_area": 900.0},
                            "more": {outline_areas.WITHHELD: {"story_gross_floor_area": 1800.0}}}) == 900.0
    assert building._gross({"measures": {}, "more": {}}) is None
    assert building._increased(1800.0 / 7, building._gross(
        {"measures": {}, "more": {outline_areas.WITHHELD: {"story_gross_floor_area": 1800.0}}}))


def test_a_sampled_common_path_is_shown_only_where_the_rules_read_it_as_at_most():
    """GOD-152: "at most X (sampled Y)" where a ceiling is sent; "Y sampled, not proved" where none is; and nothing
    where the figure was withheld for another reason (exits joined, merging below, untraced: its figure is wrong),
    never the withheld figure (review round 3 of #606)."""
    m = "common_path_of_travel"
    bounded = {"more": {m: {"figure": 30.0, "proved": {"at_most": 40.0}}}, "bounds": {m: {"at_most": 40.0}}}
    assert building.sampled_common(bounded, m) == f"at most {building.feet(40.0)} (sampled {building.feet(30.0)})"
    unproved = {"more": {m: {"figure": 30.0, "proved": {"not_proved": "why"}}}}
    assert building.sampled_common(unproved, m) == f"{building.feet(30.0)} sampled, not proved"
    withheld = {"more": {m: {"figure": 13.4}}}                     # no `proved`: withheld before the last step
    assert building.sampled_common(withheld, m) is None


def _class_b_words() -> str:
    """The words occupant_load.apply gives a real class B story (a classroom's net area beside a residential gross
    use) for the reading its count stands on (`rests_on`)."""
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    factors = occupant_load.factors_of(goldens.REPO / "regulations/jurisdictions/new_york/new_york_state_building"
                                       / OCCUPANT_LOAD_FACTORS)
    parts = {"story": [{"id": "L1", "measures": {"story_gross_floor_area": 1800.0}, "not_measured": {}}],
             "space": [{"id": f"r{i}", "name": f"Room {i}", "within": "L1", "not_measured": {},
                        "measures": {"space_floor_area": 690.0, "space_is_exit": False}} for i in range(2)]}
    desc = {"rooms": [{"id": "r0", "function": "classroom"}, {"id": "r1", "function": "residential"}]}
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False})
    words = parts["story"][0]["rests_on"]["story_occupant_load"]
    assert "Gordium's reading, to confirm" in words
    return words


def test_a_class_b_storys_load_is_said_as_gordiums_reading_to_confirm_as_the_check_says_it():
    """Review round 5 of #602: a story whose net-factor rooms sit beside a gross use is Gordium's reading, to confirm
    (occupant_load._give_story's `rests_on`); the sheet says so beside its total, as the check does, and a story of one
    gross use alone (the four-unit's) stays the law's count, plain. No golden house has such a story yet, so the
    four-unit's stories are given the check's words."""
    from rule_format import parts as part_rules
    g = got(FOUR)
    # (GOD-201: a story whose most at 1004.5.1's increase is its whole floor at 7 says that reading too; the count
    # itself, of one gross use, is the law's: no other reading)
    seven = {s["id"] for s in g["measured"]["parts"]["story"]
             if (s.get("rests_on") or {}).get("story_occupant_load") ==
             part_rules.question_words([occupant_load.FLOOR_AT_SEVEN])}
    plain = [s for s in g["measured"]["parts"]["story"] if not (s.get("rests_on") or {}).get("story_occupant_load")]
    assert len(seven) + len(plain) == len(g["measured"]["parts"]["story"])
    assert all((building.STORY_READ in s["total_words"]) == (s["story"]["id"] in seven)
               for s in building.occupant_loads(g))
    for s in g["measured"]["parts"]["story"]:
        s.setdefault("rests_on", {})["story_occupant_load"] = _class_b_words()
    loads = building.occupant_loads(g)
    assert loads and all(building.STORY_READ in s["total_words"] and s["status"] == present.REVIEW for s in loads)


def test_a_storys_reading_is_said_when_its_rooms_loads_add_to_more_too():
    """Review round 6 of #602: where the rooms' printed loads add to more than the check's story figure, the sheet's
    total still says the story's count is Gordium's reading, to confirm."""
    g = got(FOUR)
    for s in g["measured"]["parts"]["story"]:
        s.setdefault("rests_on", {})["story_occupant_load"] = _class_b_words()
        s.pop("readings", None)
        s["measures"]["story_occupant_load"] = 1.0           # less than its rooms' printed loads
    loads = building.occupant_loads(g)
    assert loads and all("its rooms' loads" in s["total_words"] and building.STORY_READ in s["total_words"]
                         for s in loads), [s["total_words"] for s in loads]


def test_a_room_others_pass_through_adds_its_own_load_to_the_storys_sum_never_theirs_twice():
    """Review round 1 of #598, finding 1: a kitchen (100 sq ft, classroom, 20 net: 5) a closet (12 sq ft, exhibit
    gallery, 30 net: 0.4) egresses through prints 1004.2's sum, 5.4, rounded up to 6, and says its own is 5. The
    story's total is the check's own figure, 6 (5.4): the closet's 1 and the kitchen's own 5, never the kitchen's 6 and
    the closet's 1 again (7)."""
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    corridor = room("c", rect(0, 0, 40, 6))
    exit_door = door("x", (20, -0.25), (1, 0), ("c", "outside"), exit_id="A")
    k = room("k", rect(10, 6.5, 20, 16.5), use="kitchen", lockable=False, function="classroom")
    cl = room("cl", rect(10, 17, 14, 20), use="closet", lockable=True, function="exhibit_gallery_museum")
    desc = description([corridor, k, cl], [exit_door, door("kc", (15, 6.25), (1, 0), ("k", "c")),
                                           door("clk", (12, 16.75), (1, 0), ("cl", "k"))])
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    rows = {r["id"]: r for r in story["rows"]}
    assert rows["k"]["load"] == 6 and "its own: 5" in rows["k"]["footnote"]
    assert rows["cl"]["load"] == 1
    assert story["total"] == 6 and story["total_words"] == "6"


def _kitchen_and_closet(closet_function="exhibit_gallery_museum", increased=False):
    """The kitchen (100 sq ft, classroom, 20 net) off a corridor, and a closet (12 sq ft) whose only way out is through
    the kitchen: the story's occupant loads as the sheets print them."""
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    corridor = room("c", rect(0, 0, 40, 6))
    exit_door = door("x", (20, -0.25), (1, 0), ("c", "outside"), exit_id="A")
    k = room("k", rect(10, 6.5, 20, 16.5), use="kitchen", lockable=False, function="classroom")
    cl = room("cl", rect(10, 17, 14, 20), use="closet" if closet_function else "other", lockable=True,
              function=closet_function)
    desc = description([corridor, k, cl], [exit_door, door("kc", (15, 6.25), (1, 0), ("k", "c")),
                                           door("clk", (12, 16.75), (1, 0), ("cl", "k"))])
    if increased is None:     # (GOD-201: the floor outside the rooms, taken at 7 where the increase isn't ruled out)
        desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [40.5, -0.5], [40.5, 20.5], [-0.5, 20.5]],
                                   "inner": [[0, 0], [40, 0], [40, 20], [0, 20]]}]
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": increased, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    return story, {r["id"]: r for r in story["rows"]}


def test_a_passed_rooms_own_load_still_counts_toward_the_storys_at_least_where_its_sum_isnt_worked_out():
    """Review round 2 of #598, finding 3: the closet (an ordinary room, not a closet) has no function stated, so neither its load nor the kitchen's sum
    with it is worked out, and neither is the story's. The kitchen's own load (5) is still known: the story is at
    least 5, never only "NEEDS REVIEW" (and never the sum, which isn't known)."""
    story, rows = _kitchen_and_closet(closet_function=None)
    assert rows["k"]["load"] is None and rows["cl"]["load"] is None
    assert story["total"] is None and story["total_words"] == "at least 5: NEEDS REVIEW"


def test_a_passed_rooms_two_readings_from_1004_5_1_say_so_never_who_passes():
    """Review round 2 of #598, finding 2: with 1004.5.1's increased load not ruled out, the kitchen's two readings
    differ because of it (100 / 20 = 5 or 100 / 7 = 14.3, with the closet's), while the same closet passes in both:
    the footnote says the higher is the increase (or a gross share), gives the kitchen's own as both its readings, 5
    to 15, and never says "every room whose way out may" as though who passes differed."""
    story, rows = _kitchen_and_closet(increased=None)
    k = rows["k"]
    assert k["low"] < k["load"]
    assert k["footnote"].startswith(f"{k['low']} to {k['load']} with the rooms whose egress passes through it")
    assert "1004.5.1" in k["footnote"] and k["footnote"].endswith("its own: 5 to 15" + building.PASSED_AVERAGED)
    assert "way out may" not in k["footnote"]


def test_a_discharging_exit_among_the_passers_is_not_who_differs():
    """Review round 3 of #598, finding 1: the routes list a stair discharging through the room among those who may
    pass, never among those who must, while the sum leaves exit rooms out. With the same rooms passing otherwise, the
    readings differ by the room's own 1004.5.1 readings: the footnote says so (the checker's `who`, exit rooms left
    out), never "every room whose way out may"."""
    r = {"load": 20, "low": 15, "footnote": None, "seven": False}
    more = {"passed_by": {"may": ["D", "S"], "must": ["D"]},
            occupant_load.PASSED_OWN: {"lower": 5, "upper": 10, "who": False}}
    building._passed_own(r, more)
    assert r["footnote"].startswith("15 to 20 with the rooms whose egress passes through it")
    assert "way out may" not in r["footnote"] and r["footnote"].endswith("its own: 5 to 10")
    more[occupant_load.PASSED_OWN]["who"] = True
    building._passed_own(r, more)
    assert "every room whose way out may" in r["footnote"]


@pytest.mark.parametrize("outside, names", [(["k2"], "(k2)"), (["k2", "k3", "k4", "k5"], "(k2, k3, k4 and 1 more)")])
def test_the_sheet_names_the_rooms_outside_the_outline_as_the_checks_reason_does(outside, names):
    """GOD-173: where no load is worked out because rooms lie outside the story's inner outline, the check's reason
    names them in brackets ("a room or enclosed space (k2) lies ..."). That bracket is no aside: the sheet's note
    keeps it, so it says which room to fix, while the reason's asides ("(its exterior walls' inside faces)") still go."""
    why = occupant_load._outside_words(outside)
    r = building.room_load(_space(not_measured={"space_occupant_load": why}))
    assert r["load"] is None and r["status"] == present.REVIEW
    assert names in r["note"], r["note"]
    assert "inside faces" not in r["note"], r["note"]
    assert building._plain(f"x (an aside) and {why}").startswith("x and " + (
        "a room or enclosed space" if len(outside) == 1 else "rooms or enclosed spaces") + f" {names} ")


def test_a_room_outside_the_outline_named_with_brackets_of_its_own_keeps_its_whole_name():
    """The Revit reader names a space with no Room by its level, size and place in brackets; the sheet keeps that
    whole name, never a cut one (review of #634's sheet note), and the reason's asides still go."""
    name = "An enclosed area on L1 has no Room (12.0 sq ft, around x 1, y 2)"
    why = occupant_load._outside_words([name, "Kitchen (k2)"])
    note = building._plain(why)
    assert f"rooms or enclosed spaces ({name}, Kitchen (k2)) lie" in note, note
    assert "inside faces" not in note, note


def test_overlapping_rooms_floor_is_added_once_to_the_storys_at_least():
    """GOD-194 review round 1: two library reading rooms (50 net) overlap by 1000 sq ft (A 70 by 50 ft, B 50 by 50 ft),
    the increase ruled out. Each room prints its whole outline (70, 50: never under it), but the story's "at least"
    adds each one's least (its area less the floor it shares, 50 and 30): 80, the check's own lower reading, never the
    120 that counts the shared floor twice (whoever's it is, the rooms hold 100)."""
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    desc = description([room("A", rect(0, 0, 70, 50), use="other", lockable=False, function="library_reading_room"),
                        room("B", rect(50, 0, 100, 50), use="other", lockable=False, function="library_reading_room")],
                       [door("x", (-0.25, 25), (0, 1), ("A", "outside"), exit_id="A"),
                        door("y", (100.25, 25), (0, 1), ("B", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    rows = {r["id"]: r for r in story["rows"]}
    assert (rows["A"]["load"], rows["B"]["load"]) == (70, 50), rows
    assert story["total"] is None and story["total_words"] == "at least 80: NEEDS REVIEW", story["total_words"]



def test_where_its_rooms_overlap_isnt_read_the_storys_at_least_isnt_said(monkeypatch):
    """GOD-194 review round 2: whether the rooms overlap couldn't be read, so their outlines may share floor: the
    story prints NEEDS REVIEW alone, never "at least" their whole outlines added (120, where they may hold 100)."""
    import sys
    import model_measurement.routes as routes
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room

    def unreadable(*_):
        raise ValueError("no")
    monkeypatch.setattr(routes, "_overlapping", unreadable)
    desc = description([room("A", rect(0, 0, 70, 50), use="other", lockable=False, function="library_reading_room"),
                        room("B", rect(50, 0, 100, 50), use="other", lockable=False, function="library_reading_room")],
                       [door("x", (-0.25, 25), (0, 1), ("A", "outside"), exit_id="A"),
                        door("y", (100.25, 25), (0, 1), ("B", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    parts = routes.measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    assert story["total"] is None and story["total_words"] == "NEEDS REVIEW", story["total_words"]



def test_a_passed_through_room_overlapping_another_adds_its_least_to_the_storys_at_least():
    """GOD-194 review round 2 (skeptic): two standing-space rooms (5 net), 2500.5 sq ft each, share 0.8 sq ft (a sliver,
    under the routes' stop), each with a library room (50 net, 16 persons) behind it passing through. The story's "at
    least" adds each room's least (its area less the floor it shares, 499.9: 500) and the libraries' 16 each: 1032,
    under the 1033 the shared floor counted once gives, never each room's whole outline again as a passer's own (1034)."""
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    w, h, fn = 0.016, 50.01, "assembly_standing"
    rooms = [room("A", rect(w, 0, 50 + w, h), use="other", function=fn),
             room("B", rect(50, 0, 100, h), use="other", function=fn),
             room("C", rect(0, 51, 40, 70), use="other", function="library_reading_room"),
             room("D", rect(60, 51, 100, 70), use="other", function="library_reading_room")]
    doors = [door("x", (w - 0.25, 25), (0, 1), ("A", "outside"), exit_id="A"),
             door("y", (100.25, 25), (0, 1), ("B", "outside"), exit_id="B"),
             door("c", (20, h + (51 - h) / 2), (1, 0), ("C", "A"), thickness=51 - h),
             door("d", (80, h + (51 - h) / 2), (1, 0), ("D", "B"), thickness=51 - h)]
    desc = description(rooms, doors)
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    assert story["total_words"] == "at least 1032: NEEDS REVIEW", story["total_words"]



def _overlap_sheet(width):
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    desc = description([room("A", rect(0, 0, 50 + width, 50), use="other", lockable=False, function="business"),
                        room("B", rect(50, 0, 100, 50), use="other", lockable=False, function="library_reading_room")],
                       [door("x", (-0.25, 25), (0, 1), ("A", "outside"), exit_id="A"),
                        door("y", (100.25, 25), (0, 1), ("B", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    return story, {r["id"]: r for r in story["rows"]}


def test_a_gross_room_overlapping_another_says_why_its_share_isnt_worked_out():
    """GOD-194 review round 3: A (business, 150 gross, 3500 sq ft) shares 1000 sq ft with B; the routes stop. A's note
    says its least is its area less the floor it shares (2500 / 150: 17) and that the rooms must be drawn apart,
    never that the story's gross area isn't measured (it is: 7000 sq ft)."""
    story, rows = _overlap_sheet(20.0)
    assert rows["A"]["note"] == building.OVERLAP_LOWER.format(
        low=17, whose="its area less the floor its outline shares with another room's"), rows["A"]["note"]


def test_a_gross_room_overlapping_by_a_sliver_still_counts_toward_the_storys_at_least():
    """GOD-194 review round 3: A (business, gross) shares 0.2 sq ft with B (library, 50 net; the routes measured): A
    has no load of its own (no share), but its least (2500/150: 17) is in the story's "at least" with B's 50."""
    story, rows = _overlap_sheet(0.004)
    assert story["total_words"] == "at least 67: NEEDS REVIEW", (story["total_words"], rows)



def test_a_gross_room_beside_overlapping_rooms_says_the_overlap_not_the_storys_area():
    """GOD-194 review round 4: A and B (business) overlap, C (business) overlaps nothing: C's note says its grossed-up
    reading waits on the story's overlapping rooms, never that the story's gross area isn't measured (it is)."""
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    desc = description([room("A", rect(0, 0, 40, 30), use="other", lockable=False, function="business"),
                        room("B", rect(30, 0, 60, 30), use="other", lockable=False, function="business"),
                        room("C", rect(70, 0, 100, 30), use="other", lockable=False, function="business")],
                       [door("x", (-0.25, 15), (0, 1), ("A", "outside"), exit_id="A"),
                        door("z", (100.25, 15), (0, 1), ("C", "outside"), exit_id="C")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    rows = {r["id"]: r for r in story["rows"]}
    assert rows["C"]["note"] == building.OVERLAP_LOWER.format(low=6, whose="its own area"), rows["C"]["note"]


def test_where_its_rooms_overlap_isnt_read_a_gross_rooms_least_isnt_said():
    """GOD-194 review round 4 (skeptic): a corridor whose outline isn't read beside G (airport waiting, 15 gross) and N:
    another room may take in some of G's floor, so G's row says its load isn't worked out, never "at least 167"."""
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    hall = room("C", rect(60, 40, 100, 70), use="corridor")
    hall.pop("floor", None)
    desc = description([room("G", rect(0, 0, 50, 50), use="other", lockable=False, function="airport_waiting"),
                        room("N", rect(50, 0, 100, 50), use="other", lockable=False, function="library_reading_room"),
                        hall],
                       [door("x", (-0.25, 25), (0, 1), ("G", "outside"), exit_id="G"),
                        door("y", (100.25, 25), (0, 1), ("N", "outside"), exit_id="N")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    rows = {r["id"]: r for r in story["rows"]}
    assert rows["G"]["low"] is None and rows["G"].get("at_least") is None, rows["G"]
    assert "at least" not in (rows["G"]["note"] or ""), rows["G"]
    assert story["total_words"] == "NEEDS REVIEW", story["total_words"]


@pytest.mark.parametrize("width", [0.0, 5.0])
def test_a_room_on_no_story_leaves_the_storys_at_least_unsaid(width):
    """GOD-194 review round 5 (skeptic): a corridor Z on a level no story holds may lie in N (library, 50 net): N's
    whole outline isn't its least, so the story's total is NEEDS REVIEW with no "at least" (it printed "at least 50"
    or 55), whether or not N and G overlap."""
    import sys
    from rule_format.rulebook import REPO
    from design_checker.egress import OCCUPANT_LOAD_FACTORS
    from model_measurement.routes import measure
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    hall = room("Z", rect(60, 10, 70, 20), use="corridor")
    hall["level"] = "nowhere"
    desc = description([room("N", rect(0, 0, 50 + width, 50), use="other", lockable=False,
                             function="library_reading_room"),
                        room("G", rect(50, 0, 100, 50), use="other", lockable=False, function="airport_waiting"),
                        hall],
                       [door("x", (-0.25, 25), (0, 1), ("N", "outside"), exit_id="N"),
                        door("y", (100.25, 25), (0, 1), ("G", "outside"), exit_id="G")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    parts = measure(desc)["parts"]
    factors = occupant_load.factors_of(REPO / "regulations/jurisdictions/new_york/new_york_state_building" /
                                       OCCUPANT_LOAD_FACTORS)
    occupant_load.apply(parts, desc, factors, {"occupant_load_increased": False, "occupied_outdoor_areas": False,
                                               "mezzanines": False, "loads_not_by_area": False})
    [story] = building.occupant_loads({"interior": desc, "measured": {"parts": parts}})
    assert story["total_words"] == "NEEDS REVIEW", story["total_words"]
    for r in story["rows"]:
        assert r.get("at_least") is None and "at least" not in (r.get("note") or ""), r



def test_an_averaged_rooms_footnote_never_asks_the_increase_where_the_building_states_it_takes_it():
    """Review round 3 of #677 (P3): the building states it takes 1004.5.1's increase; the averaged reading's footnote
    says so, never "mark Gordium: Occupant load increased: No"."""
    from rule_format import parts as part_rules
    p = {"rests_on": {"space_occupant_load": part_rules.question_words([occupant_load.FLOOR_AVERAGED_TAKEN])}}
    two = building._two(3.45, 253.7, 690, 200, "gross", **building._averaged(p))
    assert "states it takes" in two["footnote"] and "mark Gordium" not in two["footnote"], two["footnote"]
    p["rests_on"]["space_occupant_load"] = part_rules.question_words([occupant_load.FLOOR_AVERAGED])
    two = building._two(3.45, 253.7, 690, 200, "gross", **building._averaged(p))
    assert "mark Gordium: Occupant load increased: No" in two["footnote"], two["footnote"]



def test_a_net_rooms_notes_never_say_grossed_up():
    """Review round 5 of #677 (one skeptic each): a net room is never grossed up. Overlapping another, with its most
    at 1004.5.1's increase waiting on the story's floor, its sheet note says that, at the least it doesn't share
    (50, never its whole outline's 70); and its own words, its most its own area at 7, say only that."""
    import sys
    from rule_format.rulebook import REPO
    sys.path.insert(0, str(REPO / "packages/design_checker/tests"))
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    import test_occupant_load as t
    from model_measurement.routes import ROUTES_NOT_MEASURED

    def run(desc):
        parts = t.measure(desc)["parts"]
        for p in parts["space"]:
            p.setdefault("more", {})[ROUTES_NOT_MEASURED] = "the routes aren't measured"
        occupant_load.apply(parts, desc, t.FACTORS, t.INCREASE_OPEN)
        return parts
    fn = "library_reading_room"
    row = building.room_load(t._space(run(t._overlap_layout(20.0, fn, fn)), "A"), fn, t.FACTORS["functions"][fn])
    # its own least is its whole outline, as the check says (70, GOD-194); the story's "at least" adds what it
    # doesn't share (50) (#677's to-do: the sheet and the check agree)
    assert row["at_least"] == 70 and row["low"] == 50 and "grossed" not in row["note"], row
    assert row["note"] == building.FLOOR_LOWER.format(low=70, whose="its own area"), row["note"]
    desc = t.description([t.room("A", t.rect(0, 0, 49.75, 60), use="other", lockable=False, function=fn),
                          t.room("B", t.rect(50.25, 0, 100, 60), use="other", lockable=False,
                                 function="assembly_standing")],
                         [t.door("ab", (50, 30), (0, 1), ("A", "B")),
                          t.door("y", (100.25, 30), (0, 1), ("B", "outside"), exit_id="B")])
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[],
                building={"stories_above_grade_plane": 1})
    desc["story_outlines"] = [{"level": "L1", "outer": [[-0.5, -0.5], [100.5, -0.5], [100.5, 70.5], [-0.5, 70.5]],
                               "inner": [[0, 0], [100, 0], [100, 70], [0, 70]]}]
    said = t._space(run(desc), "A")["not_measured"]["space_occupant_load"]
    assert "up to 426.5 at one occupant per 7 sq ft (1004.5.1)" in said and "grossed" not in said, said


@pytest.mark.parametrize("complete, groups", [(False, None), (True, None), (False, ["R-1"])])
def test_the_openings_the_model_may_leave_out_are_one_statement_never_a_marked_opening(monkeypatch, complete, groups):
    """Review round 2 of GOD-214: the escape openings the model may leave out (a stand-in where the model doesn't say
    its openings are every window and door) were printed on A-601 as an opening, its name as the Mark, every cell
    empty and its own reason lost. One statement in its words instead, needing review; none where they are all, nor
    where 1031 asks the building nothing (Group R-1: its rows not applicable, so no item, review round 4)."""
    from model_measurement.interior import OPENINGS_LEFT_OUT, OPENINGS_LEFT_OUT_WHY
    orig = goldens.building_inputs

    def with_a_bedroom(name):
        site, facts, interior = orig(name)
        interior = copy.deepcopy(interior)
        for r in interior["rooms"]:
            if r["id"] == "L1S":
                r["sleeping"] = True
        k = 12 if interior["units"] in ("ft", "feet") else 1
        interior["openings"] = [{
            "id": "w1", "name": "Bedroom window", "room": "L1S", "escape": True, "operation": "casement",
            "frame": {"left": 0, "right": 30 / k, "bottom": 30 / k, "top": 70 / k},
            "hinged": {"side": "right", "open_angle": 90, "sash_width": 30 / k, "sash_thickness": 1.5 / k,
                       "hinge_offset": 0}, "ground_outside": 0}]
        if complete:
            interior["openings_complete"] = True
        if groups:
            interior["building"]["occupancy_groups"] = groups
        return site, facts, interior

    monkeypatch.setattr(goldens, "building_inputs", with_a_bedroom)
    got_ = goldens.gathered(FOUR)
    rows, _ = tables.schedule_rows(got_)
    assert not [r for r in rows if r.get("Part id") == OPENINGS_LEFT_OUT or "LEAVE OUT" in str(r.get("Mark"))], rows
    said = [r for r in rows if r.get("statement") and "leaves out isn't checked" in r["Why"]]
    assert [r["Mark"] for r in rows if not r.get("statement")] == ["W1 (ESCAPE OPENING)"]
    if complete or groups:
        assert said == []
    else:
        assert [(r["Why"], r["status"]) for r in said] == \
            [(OPENINGS_LEFT_OUT_WHY[:1].upper() + OPENINGS_LEFT_OUT_WHY[1:], present.REVIEW)]
    if complete or groups:
        return
    # review round 5: the statement's result is its items' (fails where one fails, else needs review, never complies
    # nor met), and there is none where every item is not applicable
    mine = [x for law in got_["laws"] for x in law["items"]
            if ((x["item"].get("part") or {}).get("id")) == OPENINGS_LEFT_OUT]
    assert mine
    for statuses, wanted in (([present.COMPLIES], present.REVIEW), ([present.MET], present.REVIEW),
                             ([present.REVIEW, present.FAILS], present.FAILS),
                             ([present.NOT_APPLICABLE], None)):
        for n, x in enumerate(mine):
            x["status"] = statuses[n % len(statuses)]
        got = [r["status"] for r in tables.schedule_rows(got_)[0]
               if r.get("statement") and "leaves out isn't checked" in r["Why"]]
        assert got == ([wanted] if wanted else []), (statuses, got)
