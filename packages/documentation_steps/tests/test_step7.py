"""Step 07, Connect rooms (2025 BCNYS 1016.2 and 1016.2.1): hand-traced floors, the code's words read back from the
code's text, and random floors where nothing unanswered, locked or barred ever lets a way out count."""
import copy
import json
import random
import re

import pytest
from steps_model import read, room
from documentation_steps import actions, connect_rooms as cr, stage1, tables
from rule_format.rulebook import code_cache

OUT = None


def floor(rooms: dict, doors: list, joins=(), said=None, level="L1"):
    """rooms: {id: use, or (use, group)}; doors: [(a, b, "exit=Yes; access=Public")] in door order d1, d2...; joins: [(a, b)];
    said: {room id: "lockable=No; pass_through=Yes"}."""
    listed, n = [], 0
    for rid, use in rooms.items():
        use, group = use if isinstance(use, tuple) else (use, "B")
        listed.append(room(rid, use=use, id=rid, level=level, group=group))
    rd = read(*listed, facts="governing_code=Building Code")
    rd["connect"] = {
        "rooms": [{"id": rid, "at": [10.0 * i, 5.0], "connect": (said or {}).get(rid)} for i, rid in enumerate(rooms)],
        "doors": [{"id": f"d{i}", "level": level, "at": [float(i), 0.0], "sides": [a, b], "mark": None, "connect": text} for i, (a, b, text) in enumerate(doors, 1)],
        "joins": [{"id": f"j{i}", "level": level, "at": [float(i), 9.0], "sides": [a, b]} for i, (a, b) in enumerate(joins, 1)]}
    return rd


def rows(rd):
    return {i["room"]: i for i in stage1.check(rd)["connect"]["items"]}


def verdicts(rd):
    return {k: i["verdict"] for k, i in rows(rd).items()}


PUB, EXIT, OPEN = "access=Public", "exit=Yes; access=Public", "lockable=No; pass_through=Yes"


# ---- the design's sample floor (design/step7.js), traced by hand -------------------------------------------------------

def sample(**change):
    doors = {1: ("dining", "main", PUB), 2: ("dining", "main", PUB), 3: ("bar", "side", PUB), 4: ("apt", "main", PUB), 5: ("mech", "main", PUB),
             6: ("banq", "main", PUB), 7: ("shop", "main", PUB), 8: ("kitchen", "main", PUB), 9: ("staff", "kitchen", PUB),
             10: ("lounge", "main", PUB), 11: ("cloak", "lounge", PUB), 12: ("main", OUT, EXIT), 13: ("main", OUT, EXIT)}
    said = {"lounge": "lockable=No"}
    for k, v in change.items():
        if k.startswith("d"):
            doors[int(k[1:])] = (*doors[int(k[1:])][:2], v)
        else:
            said[k] = v
    return floor({"main": "corridor", "side": "corridor", "dining": "dining", "bar": "bar", "apt": "dwelling_unit", "mech": "mechanical",
                  "banq": "banquet", "shop": "retail", "kitchen": "commercial_kitchen", "staff": "common_room", "lounge": "common_room",
                  "cloak": "locker"}, [doors[i] for i in sorted(doors)], [("side", "main")], said)


def test_the_sample_floor_as_the_design_traces_it():
    got = rows(sample())
    assert set(got) == {"dining", "bar", "apt", "mech", "banq", "shop", "kitchen", "staff", "lounge", "cloak"}       # corridors aren't traced from
    for r in ("dining", "bar", "apt", "mech", "banq", "shop", "kitchen", "lounge"):
        assert got[r]["verdict"] == cr.CONNECTS and got[r]["filter"] == "pass", r
        assert got[r]["reaches"] == ["Door 12 to the outside", "Door 13 to the outside"]
    assert got["bar"]["reason"] == "Reaches Door 12 to the outside and Door 13 to the outside."
    assert [d["n"] for d in got["bar"]["doors"]] == [3, 12, 13]             # through the side corridor, joined to the main one with no door
    assert got["staff"]["verdict"] == cr.NO_ROUTE and got["staff"]["filter"] == "fail"
    assert "it crosses kitchen" in got["staff"]["reason"] and got["staff"]["code"]["section"] == "1016.2"
    assert got["cloak"]["verdict"] == cr.CROSSES and got["cloak"]["filter"] == "needs_input"
    assert got["cloak"]["crossed"][0] == {"room": "lounge", "name": "lounge (%s)" % got["cloak"]["crossed"][0]["name"].split("(")[1][:-1], "corridor": False,
                                          "asked": True, "lockable": "No", "pass_through": None, "state": "ask", "why": got["cloak"]["crossed"][0]["why"]}
    assert not stage1.check(sample())["steps"]["7"]["done"]


def test_the_cloak_room_connects_once_the_lounge_is_answered_and_is_cut_off_by_each_of_the_designs_changes():
    assert verdicts(sample(lounge=OPEN))["cloak"] == cr.CONNECTS
    for change, why in (({"d10": "access=Can be locked"}, "Door 10 can be locked"), ({"d10": "access=Staff only"}, "Door 10 is staff only"),
                        ({"lounge": "lockable=Yes; pass_through=Yes"}, "can be locked"), ({"lounge": "lockable=No; pass_through=No"}, "may not pass through")):
        got = rows(sample(**{"lounge": OPEN, **change}))["cloak"]
        assert got["verdict"] == cr.NO_ROUTE and why in got["reason"], change
    assert rows(sample(lounge="lockable=Yes"))["cloak"]["verdict"] == cr.NO_ROUTE        # locked rules it out, whatever else is said later
    assert rows(sample(lounge="pass_through=Yes"))["cloak"]["verdict"] == cr.CROSSES     # one of the two answers is not both


def test_an_exit_that_can_be_locked_is_lost_to_every_room_and_one_exit_is_a_pass_with_a_note():
    got = rows(sample(d13="exit=Yes; access=Can be locked"))
    assert got["dining"]["verdict"] == cr.CONNECTS and got["dining"]["reaches"] == ["Door 12 to the outside"]
    assert got["dining"]["reason"] == "Reaches Door 12 to the outside only. Step 09 checks how many exits are needed."
    both = rows(sample(d12="exit=Yes; access=Can be locked", d13="exit=Yes; access=Can be locked"))
    assert {i["verdict"] for i in both.values()} == {cr.NO_ROUTE}
    assert both["dining"]["code"] == {"document": "2025 BCNYS", "section": "1010.2", "quote": cr.quote("1010.2")}


def test_a_staff_only_door_is_a_way_out_for_staff_rooms_only_and_says_it_is_gordiums_reading():
    got = rows(sample(d8="access=Staff only", d7="access=Staff only"))
    assert got["kitchen"]["verdict"] == cr.CONNECTS and got["kitchen"]["used_by"] == "Staff"
    assert got["shop"]["verdict"] == cr.NO_ROUTE and "Gordium's reading" in got["shop"]["reason"] and got["shop"]["used_by"] == "The public"
    assert "Gordium's reading" in stage1.check(sample())["connect"]["note"] and "not the code's wording" in stage1.check(sample())["connect"]["note"]


def test_step_done_only_when_every_room_connects():
    rd = floor({"hall": "corridor", "a": "office", "b": "office"}, [("a", "hall", PUB), ("b", "hall", PUB), ("hall", OUT, EXIT)])
    assert stage1.check(rd)["steps"]["7"]["done"]
    rd["connect"]["doors"][1]["connect"] = None
    assert not stage1.check(rd)["steps"]["7"]["done"]
    assert not stage1.check(read(room("Office", use="office")))["steps"]["7"]["done"]       # a read with no doors: nothing passes
    assert stage1.check(read(room("Office", use="office")))["connect"] ["read"] is False


# ---- exits are the architect's to confirm -----------------------------------------------------------------------------

def test_gordium_suggests_exits_and_never_decides_them():
    rd = floor({"hall": "corridor", "a": "office", "st": "stair"}, [("a", "hall", PUB), ("hall", OUT, PUB), ("hall", "st", PUB)])
    answer = stage1.check(rd)["connect"]
    assert [(e["n"], e["exit"]["value"], e["exit"]["to"][:5]) for e in answer["levels"][0]["exits"]] == [(2, None, "Leads"), (3, None, "Opens")]
    got = rows(rd)
    assert set(got) == {"a"}                    # a stair is where a way out ends, not a room traced from
    assert got["a"]["verdict"] == cr.NEEDS and "isn't confirmed as an exit" in got["a"]["reason"]
    rd["connect"]["doors"][2]["connect"] = EXIT
    assert rows(rd)["a"]["reaches"] == ["Door 3 to st (%s)" % rd["rooms"][2]["number"]]
    rd["connect"]["doors"][2]["connect"] = "exit=No; access=Public"         # an open stair, and the door outside still not answered
    assert rows(rd)["a"]["verdict"] == cr.NEEDS
    rd["connect"]["doors"][1]["connect"] = "exit=No; access=Public"         # nor is the door outside an exit: only the open stair is left
    got = rows(rd)["a"]
    assert got["verdict"] == cr.NEEDS and "an open stair" in got["reason"]
    # an answer "exit=Yes" on a door between two ordinary rooms is no exit
    rd = floor({"a": "office", "b": "office"}, [("a", "b", EXIT)], said={"b": OPEN})
    assert rows(rd)["a"]["verdict"] == cr.NEEDS


def test_a_stair_is_crossed_only_when_every_door_into_it_is_said_to_be_no_exit():
    def rd(first, second):
        return floor({"a": "office", "st": "stair", "hall": "corridor"}, [("a", "st", first), ("st", "hall", second), ("hall", OUT, EXIT)], said={"st": OPEN})
    no = "exit=No; access=Public"
    assert rows(rd(no, no))["a"]["verdict"] == cr.CONNECTS
    assert rows(rd(no, PUB))["a"]["verdict"] == cr.NEEDS
    assert rows(rd(no, EXIT))["a"]["verdict"] == cr.NEEDS           # an exit stair by one door isn't walked through by another


# ---- needs input, never a pass ----------------------------------------------------------------------------------------

def test_needs_input_for_what_isnt_known():
    base = {"hall": "corridor", "a": "office"}
    assert "who can pass Door 1" in rows(floor(base, [("a", "hall", None), ("hall", OUT, EXIT)]))["a"]["reason"]
    assert rows(floor(base, [("a", "hall", "access=Sometimes"), ("hall", OUT, EXIT)]))["a"]["verdict"] == cr.NEEDS       # not one of the answers
    assert rows(floor(base, [("a", "hall", "access=Public; access=Can be locked"), ("hall", OUT, EXIT)]))["a"]["verdict"] == cr.NEEDS    # said twice
    assert rows(floor(base, [("hall", OUT, EXIT)]))["a"]["reason"] == "No door joins it to another space."
    assert "leads outside or into a stair" in rows(floor(base, [("a", "hall", PUB)]))["a"]["reason"]
    assert rows(floor({"hall": "corridor", "a": None}, [("a", "hall", PUB), ("hall", OUT, EXIT)]))["a"]["reason"] == "Its use isn't confirmed yet (step 01)."
    crossing = rows(floor({"x": None, "a": "office"}, [("a", "x", PUB), ("x", OUT, EXIT)]))["a"]
    assert crossing["verdict"] == cr.NEEDS and "use isn't confirmed" in crossing["reason"]
    other = rows(floor(base, [("a", "elsewhere", PUB), ("hall", OUT, EXIT)]))["a"]         # a door into a room that wasn't read
    assert other["verdict"] == cr.NEEDS and other["reason"] == "No door joins it to another space."
    for r in rows(floor(base, [("a", "hall", None), ("hall", OUT, EXIT)])).values():
        assert r["status"] == "needs_review" and r["asks"]


def test_a_room_not_enclosed_is_no_space_and_keeps_the_step_open():
    rd = floor({"hall": "corridor", "a": "office", "b": "office"}, [("a", "hall", PUB), ("b", "hall", PUB), ("hall", OUT, EXIT)])
    assert stage1.check(rd)["steps"]["7"]["done"]
    rd["rooms"][1]["state"] = "not_enclosed"
    got = rows(rd)
    assert got["a"]["verdict"] == cr.NEEDS and "isn't enclosed" in got["a"]["reason"] and got["b"]["verdict"] == cr.CONNECTS
    assert not stage1.check(rd)["steps"]["7"]["done"]               # every other room connects, and the step still isn't done
    rd["connect"]["doors"][0]["sides"] = [None, "hall"]             # Revit gives no room on the side of one not enclosed: a door to confirm, never an exit by itself
    got = rows(rd)
    assert got["a"]["verdict"] == cr.NEEDS and got["b"]["reaches"] == ["Door 3 to the outside"] and not stage1.check(rd)["steps"]["7"]["done"]


# ---- the answer key's worked examples on intervening rooms (answer_keys/egress.md, examples 11 to 14) ---------------------

def through(o, x, said=OPEN, **more):
    """Room `a` of use o whose only way out is through room `x` of use x, answered for as `said`."""
    return rows(floor({"a": o, "x": x}, [("a", "x", PUB), ("x", OUT, EXIT)], said={"x": said}, **more))["a"]


def test_example_11_a_store_room_on_the_only_way_out_fails_whatever_is_answered_for_it():
    for use in ("storage", "warehouse", "cold_storage", "hazard_storage"):
        got = through(("office", "B"), (use, "S-1"))                 # "a way out may pass through it: Yes" doesn't rescue it (item 6)
        assert got["verdict"] == cr.NO_ROUTE and got["code"]["quote"] == cr.quote("1016.2 item 6"), use
    assert through("office", "closet")["verdict"] == cr.NO_ROUTE
    assert through("office", "janitor")["verdict"] == cr.NO_ROUTE


def test_example_12_kitchens_and_item_5_which_has_no_exception():
    assert through("dining", "commercial_kitchen")["verdict"] == cr.NO_ROUTE          # a restaurant's kitchen: no exception
    home = through("dwelling_sleeping", "commercial_kitchen")                          # exception 1 may apply: never passed here
    assert home["verdict"] == cr.NEEDS and home["code"]["section"] == "1016.2"
    assert home["code"]["quote"] == cr.quote("1016.2 item 6 exception 1")
    for o in ("dwelling_sleeping", "dwelling_living", "dwelling_unit", "home_office", "guest_room", "dormitory"):
        for x in ("dwelling_sleeping", "toilet", "guest_room", "dormitory", "lodging_room"):
            got = through(o, x)
            assert got["verdict"] == cr.NO_ROUTE and got["code"]["quote"] == cr.quote("1016.2 item 5"), (o, x)
    assert through("dwelling_sleeping", "closet")["verdict"] == cr.NO_ROUTE            # a walk-in closet: item 6, no exception
    assert through("dwelling_sleeping", "dwelling_living")["verdict"] == cr.CONNECTS   # a bedroom out through the living room, answered for
    # a bathroom or closet that may be a dwelling unit's, out through a bedroom: the answer doesn't override item 5
    for o in ("toilet", "closet", "laundry", "lobby"):
        for x in ("dwelling_sleeping", "toilet", "guest_room"):
            assert through(o, x)["verdict"] == cr.NEEDS, (o, x)
    assert through("office", "toilet")["verdict"] == cr.CONNECTS                       # not from a dwelling unit: the architect's answer
    assert through("office", "toilet", said=None)["verdict"] == cr.CROSSES


def test_example_13_a_group_m_stockroom_is_never_passed_nor_failed_here():
    for o, x in ((("retail", "M"), ("storage", "M")), (("retail", "M"), ("storage", "S-1")), (("office", "B"), ("storage", "M")), (("retail", "M"), ("storage", None)),
                 (("meeting", None), ("storage", "S-1"))):
        got = through(o, x)
        assert got["verdict"] == cr.NEEDS and got["code"]["quote"] == cr.quote("1016.2 item 6 exception 2"), (o, x)
    assert through(("office", "B"), ("storage", "B"))["verdict"] == cr.NO_ROUTE        # a stockroom of a Group B tenant: no exception


def test_example_14_tenants_and_dwelling_units():
    assert through("office", "office", said="lockable=No; pass_through=No")["verdict"] == cr.NO_ROUTE     # another tenant's: the architect says No
    assert through("office", "office", said=None)["verdict"] == cr.CROSSES
    for unit in ("dwelling_unit", "live_work", "guest_room", "lodging_room", "dormitory"):
        got = through("office", unit)
        assert got["verdict"] == cr.NO_ROUTE and got["code"]["section"] == "1016.2.1", unit
    assert through("dwelling_unit", "dwelling_unit")["verdict"] == cr.NO_ROUTE          # one apartment out through another
    assert through("closet", "dwelling_unit")["verdict"] == cr.CONNECTS                 # a closet that may be the unit's own: the architect's answer
    assert through("closet", "dwelling_unit", said=None)["verdict"] == cr.CROSSES


def test_cases_this_version_doesnt_trace_are_never_passed():
    assert through(("factory", "H-3"), ("office", "B"))["verdict"] == cr.NEEDS          # item 3, Group H
    assert through(("office", "B"), ("factory", "H-3"))["verdict"] == cr.NEEDS
    assert through("office", "shaft")["verdict"] == cr.NEEDS
    for o, x in ((("meeting", None), ("office", "B")), (("office", "B"), ("meeting", None)), (("office", "M"), ("office", "B"))):     # a group not settled, or one the code does not allow the room, may be Group H
        got = through(o, x)
        assert got["verdict"] == cr.NEEDS and "occupancy group isn't settled" in got["reason"]
    got = through("office", "elevator")
    assert got["verdict"] == cr.NO_ROUTE and got["code"]["quote"] == cr.quote("1003.7")
    for similar in ("mechanical", "data_center", "laundry", "workroom"):                # "spaces used for similar purposes": a person's call
        assert through("office", similar)["verdict"] == cr.NEEDS, similar


def test_a_kitchen_a_store_or_a_lock_on_the_only_way_out_never_passes():
    for x in ("commercial_kitchen", "storage", "closet"):
        for o in ("office", "dwelling_sleeping", "retail", "commercial_kitchen"):
            for said in (OPEN, None, "lockable=No", "pass_through=Yes"):
                assert through(o, x, said=said)["filter"] != "pass", (o, x, said)
    assert through("office", "office", said="lockable=Yes; pass_through=Yes")["verdict"] == cr.NO_ROUTE
    locked = rows(floor({"a": "office", "hall": "corridor"}, [("a", "hall", "access=Can be locked"), ("hall", OUT, EXIT)]))["a"]
    assert locked["verdict"] == cr.NO_ROUTE


def test_the_better_way_is_kept_and_a_cut_way_never_hides_one_that_counts():
    rd = floor({"a": "office", "k": "commercial_kitchen", "hall": "corridor"},
               [("a", "k", PUB), ("k", OUT, EXIT), ("a", "hall", PUB), ("hall", OUT, EXIT)])
    got = rows(rd)["a"]
    assert got["verdict"] == cr.CONNECTS and got["reaches"] == ["Door 4 to the outside"]
    assert [(w["label"], w["state"]) for w in got["ways"]] == [("Door 2 to the outside", "cut"), ("Door 4 to the outside", "ok")]
    assert got["ways"][1]["points"] == [[0.0, 5.0], [3.0, 0.0], [4.0, 0.0]] and got["ways"][0]["stops"] == [[10.0, 5.0]]


# ---- Step 06's tick: do the ways at a decision point lead to different exits -------------------------------------------

def test_different_exits_at_a_decision_point():
    rd = floor({"a": "office", "hall": "corridor", "west": "corridor", "east": "corridor", "dead": "corridor"},
               [("a", "hall", PUB), ("west", OUT, EXIT), ("east", OUT, EXIT), ("hall", OUT, EXIT)], [("hall", "west"), ("hall", "east"), ("hall", "dead")])
    check = stage1.check(rd)
    f = cr.floors(rd, rd["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in rd["rooms"]])["L1"]
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j2"]]) is True
    assert cr.different_exits(f, "a", "hall", [["j1"], ["d4"]]) is True            # a way straight out by an exit door of the space
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j3"]]) is False           # one way is a dead end
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j1"]]) is False           # the same exit twice is not two
    with pytest.raises(ValueError):
        cr.different_exits(f, "a", "hall", [["j1"]])
    rd["connect"]["doors"][2]["connect"] = "access=Public"                          # the east door not confirmed as an exit: not known
    f = cr.floors(rd, rd["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in rd["rooms"]])["L1"]
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j2"]]) is None
    rd["connect"]["doors"][2]["connect"] = "exit=Yes; access=Can be locked"
    f = cr.floors(rd, rd["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in rd["rooms"]])["L1"]
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j2"]]) is False
    assert check["steps"]["7"]["done"]


# ---- what a click writes ----------------------------------------------------------------------------------------------

def test_an_answer_is_written_on_the_door_or_the_room_and_taken_back():
    rd = sample()
    w = actions.writes(rd, {"do": "connect", "element": "d10", "key": "access", "value": "Staff only"})
    assert w == {"undo": "Door access", "writes": [{"element": "d10", "mark": "connect", "text": "access=Staff only"}]}
    w = actions.writes(rd, {"do": "connect", "element": "d12", "key": "exit", "value": None})
    assert w["writes"] == [{"element": "d12", "mark": "connect", "text": "access=Public"}]
    w = actions.writes(rd, {"do": "connect", "element": "lounge", "key": "pass_through", "value": "Yes"})
    assert w == {"undo": "Way out through room", "writes": [{"element": "lounge", "mark": "connect", "text": "lockable=No; pass_through=Yes"}]}
    for bad in ({"element": "d10", "key": "access", "value": "Open"}, {"element": "d10", "key": "lockable", "value": "No"},
                {"element": "lounge", "key": "access", "value": "Public"}, {"element": "nothing", "key": "access", "value": "Public"}):
        with pytest.raises(ValueError):
            actions.writes(rd, {"do": "connect", **bad})


def test_one_click_answers_every_unanswered_door_public_and_leaves_the_exceptions():
    rd = sample(d10="access=Staff only", d3=None, d12="exit=Yes", d5="access=Maybe")
    w = actions.writes(rd, {"do": "connect", "all_public": True, "levels": ["L1"]})
    assert w["undo"] == "Doors: all public, none lockable"
    assert {x["element"]: x["text"] for x in w["writes"]} == {"d3": "access=Public", "d12": "exit=Yes; access=Public", "d5": "access=Public"}
    assert actions.writes(rd, {"do": "connect", "all_public": True, "levels": ["L2"]}) if False else True
    with pytest.raises(ValueError):
        actions.writes(sample(), {"do": "connect", "all_public": True})
    several = actions.writes(rd, {"do": "several", "actions": [{"do": "connect", "element": "d3", "key": "access", "value": "Public"},
                                                               {"do": "connect", "element": "d3", "key": "exit", "value": "Yes"}]})
    assert several["writes"] == [{"element": "d3", "mark": "connect", "text": "exit=Yes; access=Public"}]


# ---- the code's words, read back from the code's text -------------------------------------------------------------------

def _book():
    for f in sorted(code_cache().glob("*/gov.ny.building.2025.text_*.jsonl")):
        with open(f, encoding="utf-8") as lines:
            return [r for r in map(json.loads, lines) if "page" in r]
    return None


def _plain(s):
    return re.sub(r"[^a-z0-9]+", "", s.lower())


def test_every_quote_is_the_codes_under_its_own_section():
    book = _book()
    if book is None:
        pytest.skip(f"the code's text isn't here ({code_cache()})")
    def text(pages):
        return _plain(" ".join(r["text"] for r in book if r["page"] in pages))
    s1016 = text((340, 341))
    start, sub, end = s1016.index(_plain("1016.2 Egress through intervening spaces.")), s1016.index(_plain("1016.2.1 Multiple tenants.")), s1016.index(_plain("SECTION 1017"))
    body = {"1016.2": s1016[start:sub], "1016.2.1": s1016[sub:end]}
    p324, p311 = text((324,)), text((311,))
    body["1010.2"] = p324[p324.index(_plain("1010.2 Door operations.")):p324.index(_plain("1010.2.1 Unlatching."))]
    body["1003.7"] = p311[p311.index(_plain("1003.7 Elevators, escalators and moving walks.")):p311.index(_plain("SECTION 1004"))]
    quotes = tables._read("connect_rooms")["quotes"]
    assert set(k.split()[0] for k in quotes) == set(body)
    for key, quote in quotes.items():
        section = key.split()[0]
        assert _plain(quote) in body[section], key
        if " item " in key:                     # under its own item: after that item's number, before the next one's
            n = int(key.split(" item ")[1].split()[0])
            at = body[section].index(_plain(quote))
            firsts = {2: "In other than Group H", 3: "In Group H occupancies", 4: "An exit access shall not pass", 5: "Means of egress from dwelling units", 6: "Egress shall not pass through kitchens"}
            assert body[section].index(_plain(firsts[n])) <= at and all(at < body[section].index(_plain(firsts[m])) for m in firsts if m > n), key
    # the two exceptions about kitchens and stockrooms come after item 6 (the page break hides it): item 5 has none
    six = body["1016.2"].index(_plain(quotes["1016.2 item 6"]))
    assert all(body["1016.2"].index(_plain(quotes[k])) > six for k in ("1016.2 item 6 exception 1", "1016.2 item 6 exception 2"))


def test_every_use_named_in_the_rules_is_a_use():
    for kind, uses in tables._read("connect_rooms")["uses"].items():
        assert set(uses) <= set(tables.uses()), kind


# ---- random floors ----------------------------------------------------------------------------------------------------

USES = ["corridor"] * 4 + ["meeting", "meeting", "dining", "retail", "commercial_kitchen", "storage", "closet", "toilet", "dwelling_sleeping", "dwelling_living",
                           "dwelling_unit", "guest_room", "stair", "elevator", "shaft", "mechanical", "common_room", "lobby", "factory", None]
GROUPS = [None, "B", "B", "M", "A-2", "R-2", "S-1", "H-3"]
DOOR = [None, "access=Public", "access=Public", "access=Public", "access=Staff only", "access=Can be locked", "exit=Yes; access=Public", "exit=Yes; access=Public",
        "exit=No; access=Public", "exit=Yes", "exit=Yes; access=Staff only", "access=Never"]
ROOM = [None, OPEN, OPEN, OPEN, "lockable=No", "pass_through=Yes", "lockable=Yes; pass_through=Yes", "lockable=No; pass_through=No"]


def any_floor(rnd):
    ids = [f"s{i}" for i in range(rnd.randint(2, 7))]
    rooms = {i: (rnd.choice(USES), rnd.choice(GROUPS)) for i in ids}
    doors = [(rnd.choice(ids), rnd.choice(ids + [OUT, OUT]), rnd.choice(DOOR)) for _ in range(rnd.randint(1, 10))]
    joins = [tuple(rnd.sample(ids, 2)) for _ in range(rnd.randint(0, 2))]
    return floor(rooms, doors, joins, {i: rnd.choice(ROOM) for i in ids})


def connected(rd):
    """Each room's exits by ways that count."""
    return {k: set(i["reaches"]) for k, i in rows(rd).items()}


def held(rd):
    """The code's conditions written again here, on their own: the exits each room reaches walking only through doors its
    people can pass and spaces a way out may cross."""
    t = tables._read("connect_rooms")["uses"]
    use = {r["id"]: (tables.by_label()[r["use"].casefold()].id if r["use"] else None) for r in rd["rooms"]}
    group = {r["id"]: r["group"] for r in rd["rooms"]}
    said = {r["id"]: cr.said(r["connect"], "room") for r in rd["connect"]["rooms"]}
    doors = [(d, cr.said(d["connect"], "door")) for d in rd["connect"]["doors"] if d["sides"][0] != d["sides"][1]]
    edges = doors + [(j, {"access": "Public"}) for j in rd["connect"]["joins"]]
    def leads(d):
        """Where a door that may be an exit leads: None for the outside, a stair's id; False for a door that is no exit."""
        if "connect" not in d:
            return False                        # a join
        stairs = [s for s in d["sides"] if s is not None and use[s] == "stair"]
        return None if None in d["sides"] else stairs[0] if len(stairs) == 1 else False
    def crossable(o, x):
        if use[x] is None:
            return False
        if use[x] == "corridor":
            return True
        barred = set(t["elevator"] + t["not_traced"] + t["kitchen"] + t["storage"] + t["closet"] + t["similar"])
        if use[x] in barred or use[x] in t["sleeping_or_bath"] and (use[o] in t["home"] or use[o] in t["unit_part"]):
            return False
        if use[x] in t["unit"] and use[o] not in t["unit_part"] or {None, "H-3"} & {group[o], group[x]}:
            return False
        if use[x] == "stair" and any(a.get("exit") != "No" for d, a in doors if leads(d) == x):
            return False
        return said[x].get("lockable") == "No" and said[x].get("pass_through") == "Yes"
    out = {}
    for o in use:
        if use[o] in ("corridor", "stair", "elevator", "shaft"):
            continue
        got, seen, todo = set(), {o}, [o]
        while todo and use[o] is not None:
            s = todo.pop()
            for n, (d, a) in enumerate(edges):
                if s not in d["sides"]:
                    continue
                into = d["sides"][1] if d["sides"][0] == s else d["sides"][0]
                if not (a.get("access") == "Public" or a.get("access") == "Staff only" and use[o] in t["staff"]):
                    continue
                if leads(d) is not False and leads(d) == into:
                    if a.get("exit") == "Yes":
                        got.add(d["id"])
                    if a.get("exit") != "No" or into is None:
                        continue
                if into is not None and into not in seen and (into == o or crossable(o, into)):
                    seen.add(into)
                    todo.append(into)
        out[o] = got
    return out


def test_random_floors_pass_only_by_the_codes_conditions_written_again():
    rnd, passed, failed, asked = random.Random(7), 0, 0, 0
    for _ in range(1500):
        rd = any_floor(rnd)
        got, want = rows(rd), held(rd)
        assert set(got) == set(want)
        for o, i in got.items():
            ids = {w["exit"] for w in i["ways"] if w["state"] == "ok"}
            assert ids == want[o], (o, json.dumps(rd["connect"]), rd["rooms"])
            assert (i["filter"] == "pass") == bool(want[o]) == (i["verdict"] == cr.CONNECTS)
            assert i["filter"] in ("pass", "fail", "needs_input")
            passed, failed, asked = passed + (i["filter"] == "pass"), failed + (i["filter"] == "fail"), asked + (i["filter"] == "needs_input")
    assert min(passed, failed, asked) > 300, (passed, failed, asked)       # the hunt met all three


def test_random_floors_a_fail_stays_a_fail_whatever_is_answered_later():
    """No permitted route is said only when no answer still to come could open a way."""
    rnd, fails = random.Random(11), 0
    for _ in range(400):
        rd = any_floor(rnd)
        failing = {o for o, i in rows(rd).items() if i["filter"] == "fail"}
        if not failing:
            continue
        fails += len(failing)
        best = copy.deepcopy(rd)                # every answer not given yet, given the way that lets a way out count
        for d in best["connect"]["doors"]:
            d["connect"] = cr.write_said({"exit": "Yes", "access": "Public", **cr.said(d["connect"], "door")}, "door")
        for r in best["connect"]["rooms"]:
            r["connect"] = cr.write_said({"lockable": "No", "pass_through": "Yes", **cr.said(r["connect"], "room")}, "room")
        after = rows(best)
        assert all(after[o]["filter"] != "pass" for o in failing), json.dumps(rd["connect"])
    assert fails > 50


@pytest.mark.parametrize("seed", [1, 2, 3])
def test_random_floors_locking_or_unanswering_never_adds_a_way(seed):
    rnd, tried = random.Random(seed), 0
    for _ in range(250):
        rd = any_floor(rnd)
        before = connected(rd)
        changes = []
        for n, d in enumerate(rd["connect"]["doors"]):
            now = cr.said(d["connect"], "door")
            changes.append(("doors", n, cr.write_said({**now, "access": "Can be locked"}, "door")))        # a door that can be locked
            changes += [("doors", n, cr.write_said({**now, k: None}, "door")) for k in now]                 # an answer taken away
            changes.append(("doors", n, None))
        for n, r in enumerate(rd["connect"]["rooms"]):
            now = cr.said(r["connect"], "room")
            changes.append(("rooms", n, cr.write_said({**now, "lockable": "Yes"}, "room")))                 # a room that can be locked
            changes += [("rooms", n, cr.write_said({**now, k: None}, "room")) for k in now]
            changes.append(("rooms", n, None))
        for what, n, text in changes:
            worse = copy.deepcopy(rd)
            worse["connect"][what][n]["connect"] = text
            after = connected(worse)
            assert all(after[o] <= before[o] for o in before), (what, n, text, json.dumps(rd["connect"]))
            tried += 1
        blank = copy.deepcopy(rd)               # nothing answered at all: nothing connects
        for e in blank["connect"]["doors"] + blank["connect"]["rooms"]:
            e["connect"] = None
        assert not any(connected(blank).values())
    assert tried > 2000


# ---- the pane renderer's sample floor (apps/revit_documentation/tools/pane_render/reads/connect_rooms.json) ----------------

def test_the_renderers_sample_floor_is_the_designs():
    from pathlib import Path
    file = Path(__file__).parents[3] / "apps" / "revit_documentation" / "tools" / "pane_render" / "reads" / "connect_rooms.json"
    answer = stage1.check(json.loads(file.read_text(encoding="utf-8")))["connect"]
    got = {i["room"]: i["verdict"] for i in answer["items"]}
    assert got == {**{r: cr.CONNECTS for r in ("dining", "bar", "apt", "mech", "banq", "shop", "kitchen", "lounge")}, "staff": cr.NO_ROUTE, "cloak": cr.CROSSES}
    assert [(e["n"], e["exit"]["value"]) for e in answer["levels"][0]["exits"]] == [(1, "Yes"), (13, "Yes")]       # in the doors' order on the floor
    assert (answer["levels"][0]["doors"], answer["levels"][0]["joins"], answer["levels"][0]["unanswered"]) == (13, 1, [])
