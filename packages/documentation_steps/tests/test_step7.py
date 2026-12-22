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


def floor(rooms: dict, doors: list, joins=(), said=None, level="L1", plain=False):
    """rooms: {id: use, or (use, group)}; doors: [(a, b, "exit=Yes; access=Public")] in door order d1, d2...; joins: [(a, b)];
    said: {room id: "lockable=No; pass_through=Yes"}. Unless `plain`, a "pass_through=Yes" with no rooms named is given for
    every other room, and every join is said to be open: what most tests mean."""
    listed, n = [], 0
    said = dict(said or {})
    kind = {rid: (u[0] if isinstance(u, tuple) else u) for rid, u in rooms.items()}
    def door(i, a, b, text):
        """The mark as a click writes it: with the door it was given for, and what an exit answer's door led to."""
        if text and "exit=" in text and "to=" not in text:
            far = [s for s in (a, b) if s is not None and (s not in kind or kind[s] == "stair")]
            text += "; to=" + ("outside" if None in (a, b) else far[0] if len(far) == 1 else "nowhere")
        if text and "exit=" in text and "at=" not in text:
            text += f"; at={float(i):.2f}/0.00"
        return text + f"; on=d{i}" if text and "on=" not in text else text
    if not plain:
        for rid in rooms:
            if kind[rid] == "corridor":
                said[rid] = "; ".join(x for x in ("shared=Yes", said.get(rid)) if x)
        for rid, text in said.items():
            if text and "pass_through=Yes" in text and "from=" not in text:
                said[rid] = text + "; from=" + ",".join(r for r in rooms if r != rid)
        for a, b in joins:
            a, b = sorted((a, b))
            said[a] = "; ".join(x for x in (said.get(a), f"open:{b}=Yes") if x)
    for rid, use in rooms.items():
        use, group = use if isinstance(use, tuple) else (use, "B")
        listed.append(room(rid, use=use, id=rid, level=level, group=group))
    rd = read(*listed, facts="governing_code=Building Code")
    rd["connect"] = {
        "rooms": [{"id": rid, "at": [10.0 * i, 5.0], "connect": said[rid] + f"; on={rid}" if said.get(rid) and "on=" not in said[rid] else said.get(rid)}
                  for i, rid in enumerate(rooms)],
        "doors": [{"id": f"d{i}", "level": level, "at": [float(i), 0.0], "sides": [a, b], "mark": None, "connect": door(i, a, b, text)} for i, (a, b, text) in enumerate(doors, 1)],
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
    assert got["bar"]["doors"] == ["d3", "d12", "d13"]             # through the side corridor, joined to the main one with no door
    assert got["staff"]["verdict"] == cr.NO_ROUTE and got["staff"]["filter"] == "fail"
    assert "it crosses kitchen" in got["staff"]["reason"] and got["staff"]["code"]["section"] == "1016.2"
    assert got["cloak"]["verdict"] == cr.CROSSES and got["cloak"]["filter"] == "needs_input"
    assert got["cloak"]["crossed"][0]["for"] == ["cloak"]
    assert {k: v for k, v in got["cloak"]["crossed"][0].items() if k not in ("for", "ask_pass", "same_unit")} == {"room": "lounge", "name": "lounge (%s)" % got["cloak"]["crossed"][0]["name"].split("(")[1][:-1], "corridor": False,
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
    assert [(e["n"], e["exit"]["value"], e["exit"]["to"][:5]) for e in answer["levels"][0]["exits"]] == [(2, None, "No ro"), (3, None, "Opens")]
    got = rows(rd)
    assert set(got) == {"a"}                    # a stair is where a way out ends, not a room traced from
    assert got["a"]["verdict"] == cr.NEEDS and "isn't confirmed as an exit" in got["a"]["reason"]
    rd["connect"]["doors"][2]["connect"] = EXIT + "; to=st; at=3.00/0.00; on=d3"
    assert rows(rd)["a"]["reaches"] == ["Door 3 to st (%s)" % rd["rooms"][2]["number"]]
    rd["connect"]["doors"][2]["connect"] = "exit=No; access=Public; to=st; at=3.00/0.00; on=d3"         # an open stair, and the door outside still not answered
    assert rows(rd)["a"]["verdict"] == cr.NEEDS
    rd["connect"]["doors"][1]["connect"] = "exit=No; access=Public; to=outside; at=2.00/0.00; on=d2"         # nor is the door outside an exit: only the open stair is left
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
    assert rows(floor(base, [("hall", OUT, EXIT)]))["a"]["reason"].startswith("No door joins it to another space. Where it is open")
    assert "leads outside or into a stair" in rows(floor(base, [("a", "hall", PUB)]))["a"]["reason"]
    assert rows(floor({"hall": "corridor", "a": None}, [("a", "hall", PUB), ("hall", OUT, EXIT)]))["a"]["reason"] == "Its use isn't confirmed yet (step 01)."
    crossing = rows(floor({"x": None, "a": "office"}, [("a", "x", PUB), ("x", OUT, EXIT)]))["a"]
    assert crossing["verdict"] == cr.NEEDS and "use isn't confirmed" in crossing["reason"]
    other = rows(floor(base, [("a", "elsewhere", PUB), ("hall", OUT, EXIT)]))["a"]         # a door into a room that wasn't read
    assert other["verdict"] == cr.NEEDS and other["reason"].startswith("Door 1 on its way can't be followed: a room on one side of it wasn't read")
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
    assert through("closet", "dwelling_unit")["verdict"] == cr.CONNECTS                 # a closet that may be the unit's own: the architect's answer for that closet
    assert through("closet", "dwelling_unit", said=None)["verdict"] == cr.CROSSES
    for x in ("dwelling_living", "dwelling_sleeping", "home_office"):                   # a dwelling modelled room by room is still a dwelling unit
        for o in ("office", "retail", "meeting"):
            got = through((o, "B"), (x, "R-2"))
            assert got["verdict"] == cr.NEEDS and got["code"]["section"] == "1016.2.1", (o, x)
    assert through(("dwelling_sleeping", "R-2"), ("dwelling_living", "R-2"))["verdict"] == cr.CONNECTS      # a bedroom out through its own living room


def test_a_yes_for_one_room_is_no_answer_for_another():
    """Item 2 and 1016.2.1 turn on the two rooms together (the same tenant's, one serving the other): round 1."""
    def rd(text):
        return floor({"a": "office", "b": "office", "c": "office"}, [("c", "b", PUB), ("a", "b", PUB), ("b", OUT, EXIT)], said={"b": text}, plain=True)
    got = rows(rd("lockable=No; pass_through=Yes; from=c"))
    assert (got["c"]["verdict"], got["a"]["verdict"], got["b"]["verdict"]) == (cr.CONNECTS, cr.CROSSES, cr.CONNECTS)
    asked = got["a"]["crossed"][0]
    assert asked["pass_through"] is None and asked["for"] == ["a"] and asked["ask_pass"].startswith("A way out from a (") and "the same tenant's" in asked["ask_pass"]
    assert got["c"]["crossed"][0]["pass_through"] == "Yes"
    for text in ("lockable=No; pass_through=Yes", "lockable=No; pass_through=Yes; from=", "lockable=No; pass_through=Yes; from=c; from=a", "lockable=No; from=a,c"):
        assert {got["verdict"] for k, got in rows(rd(text)).items() if k != "b"} == {cr.CROSSES}, text      # no room named, or named twice: asked again
    assert rows(rd("lockable=No; pass_through=No; from=a,c"))["a"]["verdict"] == cr.NO_ROUTE
    both = rows(rd("lockable=No; pass_through=Yes; from=a, c"))
    assert both["a"]["verdict"] == both["c"]["verdict"] == cr.CONNECTS
    # the click writes the rooms the page named, added to the rooms it was given for before, and never an unknown room
    start = rd("lockable=No; pass_through=Yes; from=c")
    def click(read, value, room):
        return actions.writes(read, {"do": "connect", "element": "b", "key": "pass_through", "value": value, "for": [room]})["writes"][0]["text"]
    assert click(start, "Yes", "a") == "lockable=No; pass_through=Yes; from=a,c; on=b"
    assert actions.writes(start, {"do": "connect", "element": "b", "key": "lockable", "value": "Yes"})["writes"][0]["text"] == "lockable=Yes; pass_through=Yes; from=c; on=b"
    # No for one room and Yes for another both stand (round 2): the No is that room's alone
    assert click(start, "No", "a") == "lockable=No; pass_through=Yes; from=c; not_from=a; on=b"
    got = rows(rd("lockable=No; pass_through=Yes; from=c; not_from=a"))
    assert (got["c"]["verdict"], got["a"]["verdict"]) == (cr.CONNECTS, cr.NO_ROUTE) and got["a"]["crossed"][0]["pass_through"] == "No"
    assert click(rd("lockable=No; pass_through=Yes; from=c; not_from=a"), "Yes", "a") == "lockable=No; pass_through=Yes; from=a,c; on=b"
    assert click(start, "No", "c") == "lockable=No; not_from=c; on=b" and click(start, None, "c") == "lockable=No; on=b"
    assert rows(rd("lockable=No; not_from=c"))["a"]["verdict"] == cr.CROSSES
    assert rows(rd("lockable=No; pass_through=Yes; from=a; not_from=a"))["a"]["verdict"] == cr.NO_ROUTE       # said both: the No stands
    for bad in (None, [], ["b"], ["zz"], "a"):
        with pytest.raises(ValueError):
            actions.writes(start, {"do": "connect", "element": "b", "key": "pass_through", "value": "Yes", "for": bad})


def test_item_5_holds_for_sleeping_areas_outside_dwellings():
    """Patient rooms, residents' bedrooms and cells are sleeping areas too, and item 5 has no exception (round 1)."""
    for o in ("custodial_care", "medical_care", "detention", "dwelling_sleeping", "toilet"):
        for x in ("custodial_care", "medical_care", "detention", "toilet", "dwelling_sleeping"):
            got = through((o, "I-2"), (x, "I-2"))
            assert got["filter"] != "pass" and got["code"]["section"] == "1016.2", (o, x)
            assert got["code"]["quote"] == cr.quote("1016.2 item 5"), (o, x)
    listed = set(tables._read("connect_rooms")["uses"]["sleeping_or_bath"]) | set(tables._read("connect_rooms")["uses"]["may_sleep"])
    words = ("bedroom", "patient", "cell", "sleeping", "guest room", "dorm", "bathroom", "resident room")
    for u in tables.uses().values():
        if any(w in n for n in u.names for w in words):
            assert u.id in listed, u.id


def test_rooms_joined_with_no_door_count_only_once_the_architect_says_no_wall_stands_there():
    """A room separation line both rooms share isn't proof of an opening: a wall that doesn't bound rooms may stand on it (round 1)."""
    def rd(text):
        return floor({"a": "office", "hall": "corridor"}, [("hall", OUT, EXIT)], [("hall", "a")], said={"a": text, "hall": "shared=Yes"}, plain=True)
    got = rows(rd(None))["a"]
    assert got["verdict"] == cr.NEEDS and "open to each other" in got["reason"] and got["asks"][0]["key"] == "connect:opening"
    assert rows(rd("open:hall=Yes"))["a"]["verdict"] == cr.CONNECTS
    assert rows(rd("open:hall=No"))["a"]["verdict"] == cr.NO_ROUTE
    assert rows(rd("open:hall=Yes; open:hall=No"))["a"]["verdict"] == cr.NEEDS
    assert rows(rd("open:other=Yes"))["a"]["verdict"] == cr.NEEDS
    answer = stage1.check(rd(None))["connect"]["levels"][0]["openings"]
    assert [(o["id"], o["element"], o["key"], o["value"]) for o in answer] == [("j1", "a", "open:hall", None)] and " and " in answer[0]["joins"]
    w = actions.writes(rd("lockable=No"), {"do": "connect", "element": "a", "key": "open:hall", "value": "Yes"})
    assert w == {"undo": "Rooms open to each other", "writes": [{"element": "a", "mark": "connect", "text": "lockable=No; open:hall=Yes; on=a"}]}
    for bad in ("open:a", "open:nothing", "open:"):
        with pytest.raises(ValueError):
            actions.writes(rd(None), {"do": "connect", "element": "a", "key": bad, "value": "Yes"})


def test_no_fail_while_a_way_this_version_cant_follow_is_open():
    """An open stair, or a door into a room that wasn't read, beside a way that is ruled out: needs input, not a fail (round 1)."""
    no = "exit=No; access=Public"
    rd = floor({"a": "office", "st": "stair", "hall": "corridor"}, [("a", "st", no), ("a", "hall", "access=Can be locked"), ("hall", OUT, EXIT)])
    got = rows(rd)["a"]
    assert got["verdict"] == cr.NEEDS and "open stair" in got["reason"]
    rd = floor({"a": "office", "hall": "corridor", "k": "commercial_kitchen"}, [("a", "hall", PUB), ("hall", "GONE", PUB), ("a", "k", PUB), ("k", OUT, EXIT)])
    got = rows(rd)["a"]
    assert got["verdict"] == cr.NEEDS and got["reason"].startswith("Door 2 on its way can't be followed") and got["asks"][0]["elements"] == ["d2"]
    rd = floor({"a": "office", "hall": "corridor"}, [("a", "hall", PUB), ("hall", "GONE", PUB)])           # and with no exit at all, the reason names the door
    assert rows(rd)["a"]["reason"].startswith("Door 2 on its way can't be followed")
    rd = floor({"a": "office", "hall": "corridor", "k": "commercial_kitchen", "far": "office"},
               [("a", "k", PUB), ("k", OUT, EXIT), ("k", "far", PUB), ("far", "GONE", PUB)])                # an unread door only past what rules the way out: still a fail
    assert rows(rd)["a"]["verdict"] == cr.NO_ROUTE


def test_a_stair_placed_on_another_level_is_still_a_stair_the_door_opens_into():
    """One stair room placed on a lower level and running up past this floor (round 1)."""
    def rd(text):
        got = floor({"a": "office", "hall": "corridor"}, [("a", "hall", PUB), ("hall", "st", text)])
        got["rooms"].append(room("st", use="stair", id="st", level="L0", group="B"))
        return got
    answer = stage1.check(rd(PUB))["connect"]
    assert [(e["id"], e["exit"]["to"][:13]) for e in answer["levels"][0]["exits"]] == [("d2", "Opens into st")]
    assert answer["items"][0]["verdict"] == cr.NEEDS and "isn't confirmed as an exit" in answer["items"][0]["reason"]
    assert rows(rd(EXIT))["a"]["verdict"] == cr.CONNECTS
    assert rows(rd("exit=No; access=Public"))["a"]["verdict"] == cr.NEEDS            # no exit, and nothing is walked into a stair of another level
    got = floor({"a": "office", "hall": "corridor"}, [("a", "hall", PUB), ("hall", "of", EXIT)])
    got["rooms"].append(room("of", use="office", id="of", level="L0", group="B"))
    assert rows(got)["a"]["verdict"] == cr.NEEDS                                     # any other room of another level: not read, never an exit


def test_step_07_is_never_done_before_step_01():
    """A door with no room on a side isn't proof of the outside: a space with no room reads the same (round 1)."""
    rd = floor({"a": "office", "hall": "corridor"}, [("a", "hall", PUB), ("hall", OUT, EXIT)])
    assert stage1.check(rd)["steps"]["7"]["done"]
    assert stage1.check(rd)["connect"]["levels"][0]["exits"][0]["exit"]["to"] == "No room on its far side: an exit only if it leads outside"
    for areas in ([{"id": "e1", "level": "L1", "area_sf": 240.0, "at": [40.0, 5.0]}], None):
        worse = {**rd, "empty_areas": areas}
        got = stage1.check(worse)
        assert not got["steps"]["1"]["done"] and not got["steps"]["7"]["done"], areas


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
    rd = floor({"a": "office", "hall": "corridor", "west": "corridor", "east": "corridor", "dead": "corridor", "st": "stair"},
               [("a", "hall", PUB), ("west", OUT, EXIT), ("east", "st", EXIT), ("hall", OUT, EXIT)], [("hall", "west"), ("hall", "east"), ("hall", "dead")])
    check = stage1.check(rd)
    f = cr.floors(rd, rd["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in rd["rooms"]])["L1"]
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j2"]]) is True
    assert cr.different_exits(f, "a", "hall", [["j2"], ["d4"]]) is True            # a way straight out by an exit door of the space, and a stair
    assert cr.different_exits(f, "a", "hall", [["j1"], ["d4"]]) is None            # two doors straight to the outside: the architect's tick (round 2)
    two = floor({"a": "office", "hall": "corridor", "w": "corridor", "e": "corridor", "st": "stair"},
                [("a", "hall", PUB), ("hall", "w", PUB), ("hall", "e", PUB), ("w", "st", EXIT), ("e", "st", EXIT)])
    tf = cr.floors(two, two["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in two["rooms"]])["L1"]
    assert cr.different_exits(tf, "a", "hall", [["d2"], ["d3"]]) is False          # two doors into one stair are one exit (round 2)
    assert rows(two)["a"]["reason"].endswith("only. Step 09 checks how many exits are needed.")
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j3"]]) is False           # one way is a dead end
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j1"]]) is False           # the same exit twice is not two
    with pytest.raises(ValueError):
        cr.different_exits(f, "a", "hall", [["j1"]])
    for bad in ([["nope"], ["j2"]], [["d2"], ["j2"]], [[], ["j2"]]):                   # not doors of the space the point is in
        with pytest.raises(ValueError):
            cr.different_exits(f, "a", "hall", bad)
    # two ways that meet again and share their last door are not two ways apart: the tick is never made (round 1)
    pinch = floor({"a": "office", "hall": "corridor", "x": "corridor", "y": "corridor", "m": "corridor", "n": "corridor"},
                  [("a", "hall", PUB), ("hall", "x", PUB), ("hall", "y", PUB), ("x", "m", PUB), ("y", "m", PUB), ("m", "n", PUB), ("n", OUT, EXIT), ("n", OUT, EXIT)])
    pf = cr.floors(pinch, pinch["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in pinch["rooms"]])["L1"]
    assert cr.different_exits(pf, "a", "hall", [["d2"], ["d3"]]) is None
    rd["connect"]["doors"][2]["connect"] = "access=Public; on=d3"                          # the east door not confirmed as an exit: not known
    f = cr.floors(rd, rd["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in rd["rooms"]])["L1"]
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j2"]]) is None
    rd["connect"]["doors"][2]["connect"] = "exit=Yes; access=Can be locked; to=st; at=3.00/0.00; on=d3"
    f = cr.floors(rd, rd["levels"], [stage1.R(r, tables.by_label().get((r.get("use") or "").casefold()), None, {}) for r in rd["rooms"]])["L1"]
    assert cr.different_exits(f, "a", "hall", [["j1"], ["j2"]]) is False
    assert check["steps"]["7"]["done"]


# ---- what a click writes ----------------------------------------------------------------------------------------------

def test_an_answer_is_written_on_the_door_or_the_room_and_taken_back():
    rd = sample()
    w = actions.writes(rd, {"do": "connect", "element": "d10", "key": "access", "value": "Staff only"})
    assert w == {"undo": "Door access", "writes": [{"element": "d10", "mark": "connect", "text": "access=Staff only; on=d10"}]}
    w = actions.writes(rd, {"do": "connect", "element": "d12", "key": "exit", "value": None})
    assert w["writes"] == [{"element": "d12", "mark": "connect", "text": "access=Public; on=d12"}]
    w = actions.writes(rd, {"do": "connect", "element": "d12", "key": "exit", "value": "No", "to": "outside"})
    assert w["writes"] == [{"element": "d12", "mark": "connect", "text": "exit=No; access=Public; to=outside; at=12.00/0.00; on=d12"}]
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "connect", "element": "d12", "key": "exit", "value": "Yes"})      # what it leads to goes with the answer
    w = actions.writes(rd, {"do": "connect", "element": "lounge", "key": "pass_through", "value": "Yes", "for": ["cloak"]})
    assert w == {"undo": "Way out through room", "writes": [{"element": "lounge", "mark": "connect", "text": "lockable=No; pass_through=Yes; from=cloak; on=lounge"}]}
    for bad in ({"element": "d10", "key": "access", "value": "Open"}, {"element": "d10", "key": "lockable", "value": "No"},
                {"element": "lounge", "key": "access", "value": "Public"}, {"element": "nothing", "key": "access", "value": "Public"}):
        with pytest.raises(ValueError):
            actions.writes(rd, {"do": "connect", **bad})


def test_one_click_answers_every_unanswered_door_public_and_leaves_the_exceptions():
    rd = sample(d10="access=Staff only", d3=None, d12="exit=Yes", d5="access=Maybe")
    w = actions.writes(rd, {"do": "connect", "all_public": True, "levels": ["L1"]})
    assert w["undo"] == "Doors: all public, none lockable"
    assert {x["element"]: x["text"] for x in w["writes"]} == {"d3": "access=Public; on=d3", "d12": "exit=Yes; access=Public; to=outside; at=12.00/0.00; on=d12"}
    # a door whose access is written in a way that can't be read is asked by itself, never written over (round 1)
    for odd in ("access=Maybe", "access=can be locked", "access=Can be locked; access=Public", "Access = locked"):
        got = actions.writes(sample(d5=odd, d3=None), {"do": "connect", "all_public": True, "levels": ["L1"]})
        assert [x["element"] for x in got["writes"]] == ["d3"], odd
        assert "d5" in stage1.check(sample(d5=odd))["connect"]["levels"][0]["unanswered"]
    with pytest.raises(ValueError):
        actions.writes(rd, {"do": "connect", "all_public": True, "levels": ["L2"]})
    with pytest.raises(ValueError):
        actions.writes(sample(), {"do": "connect", "all_public": True})
    several = actions.writes(rd, {"do": "several", "actions": [{"do": "connect", "element": "d3", "key": "access", "value": "Public"},
                                                               {"do": "connect", "element": "d3", "key": "exit", "value": "Yes", "to": "outside"}]})
    assert several["writes"] == [{"element": "d3", "mark": "connect", "text": "exit=Yes; access=Public; to=outside; at=3.00/0.00; on=d3"}]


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
                           "dwelling_unit", "guest_room", "stair", "elevator", "shaft", "mechanical", "common_room", "lobby", "factory", None,
                           "custodial_care", "medical_care", "detention", "home_office"]
GROUPS = [None, "B", "B", "M", "A-2", "R-2", "S-1", "H-3"]
DOOR = [None, "access=Public", "access=Public", "access=Public", "access=Staff only", "access=Can be locked", "exit=Yes; access=Public", "exit=Yes; access=Public",
        "exit=No; access=Public", "exit=Yes", "exit=Yes; access=Staff only", "access=Never"]
ROOM = [None, OPEN, OPEN, OPEN, "lockable=No", "pass_through=Yes", "lockable=Yes; pass_through=Yes", "lockable=No; pass_through=No"]


def any_floor(rnd):
    ids = [f"s{i}" for i in range(rnd.randint(2, 7))]
    rooms = {i: (rnd.choice(USES), rnd.choice(GROUPS)) for i in ids}
    doors = [(rnd.choice(ids), rnd.choice(ids + [OUT, OUT]), rnd.choice(DOOR)) for _ in range(rnd.randint(1, 10))]
    joins = [tuple(rnd.sample(ids, 2)) for _ in range(rnd.randint(0, 2))]
    said = {i: rnd.choice(ROOM) for i in ids}
    for i in ids:                               # a "Yes" for some rooms only, or for none named
        if said[i] and "pass_through=Yes" in said[i] and rnd.random() < 0.8:
            said[i] += "; from=" + ",".join(r for r in ids if r != i and rnd.random() < 0.8)
    for a, b in joins:
        a, b = sorted((a, b))
        said[a] = "; ".join(x for x in (said[a], rnd.choice([f"open:{b}=Yes"] * 4 + [f"open:{b}=No", None])) if x)
    for i in ids:
        if rooms[i][0] == "corridor":
            said[i] = "; ".join(x for x in (said[i], rnd.choice(["shared=Yes"] * 5 + ["shared=No", None])) if x) or None
        if said[i] and "from=" in said[i] and rnd.random() < 0.3:
            said[i] += "; not_from=" + ",".join(r for r in ids if r != i and rnd.random() < 0.3)
    return floor(rooms, doors, joins, said, plain=True)


def connected(rd):
    """Each room's exits by ways that count."""
    return {k: set(i["reaches"]) for k, i in rows(rd).items()}


def retrace(rd):
    """Step 07's check alone, for other answers on the same floor: the rooms as stage1 gives them to it (their uses and
    groups don't turn on Step 07's answers), kept from one whole check."""
    seen, real = {}, cr.check
    def spy(read, levels, rooms):
        seen.update(levels=levels, rooms=rooms)
        return real(read, levels, rooms)
    cr.check = spy
    try:
        stage1.check(rd)
    finally:
        cr.check = real
    return lambda read: {i["room"]: set(i["reaches"]) for i in real(read, seen["levels"], seen["rooms"])["items"]}


def held(rd):
    """The code's conditions written again here, on their own: the exits each room reaches walking only through doors its
    people can pass and spaces a way out may cross."""
    # the uses written out here by hand, not read from the rules file they check
    barred = {"elevator", "shaft", "commercial_kitchen", "storage", "closet", "mechanical"}
    home = {"dwelling_unit", "dwelling_sleeping", "dwelling_living", "home_office", "guest_room"}
    part = {"dwelling_sleeping", "dwelling_living", "home_office", "toilet", "closet", "storage", "corridor", "stair", "lobby"}
    sleeps = {"dwelling_sleeping", "guest_room", "toilet", "custodial_care", "medical_care", "detention"}
    staff = {"commercial_kitchen", "storage", "mechanical"}
    use = {r["id"]: (tables.by_label()[r["use"].casefold()].id if r["use"] else None) for r in rd["rooms"]}
    group = {r["id"]: r["group"] for r in rd["rooms"]}
    said = {r["id"]: cr.said(r["connect"], "room") for r in rd["connect"]["rooms"]}
    doors = [(d, cr.said(d["connect"], "door")) for d in rd["connect"]["doors"] if d["sides"][0] != d["sides"][1]]
    edges = doors + [(j, {"access": "Public"}) for j in rd["connect"]["joins"]
                     if said[min(j["sides"])].get("open:" + max(j["sides"])) == "Yes"]
    def leads(d):
        """Where a door that may be an exit leads: None for the outside, a stair's id; False for a door that is no exit."""
        if "connect" not in d:
            return False                        # a join
        stairs = [s for s in d["sides"] if s is not None and use[s] == "stair"]
        return None if None in d["sides"] else stairs[0] if len(stairs) == 1 else False
    def crossable(o, x):
        if use[x] is None:
            return False
        if use[x] == "corridor" and said[x].get("shared") != "No":
            return said[x].get("shared") == "Yes"
        if o in said[x].get("not_from", ()):
            return False
        if use[x] in barred or use[x] in sleeps and use[o] in home | part | {"custodial_care", "medical_care", "detention"}:
            return False
        if use[x] in ("dwelling_unit", "guest_room") and use[o] not in part or {None, "H-3"} & ({group[o]} if use[x] == "corridor" else {group[o], group[x]}):
            return False
        if use[x] in ("dwelling_sleeping", "dwelling_living", "home_office") and use[o] not in home | part:
            return False
        if use[x] == "stair" and any(a.get("exit") != "No" for d, a in doors if leads(d) == x):
            return False
        return said[x].get("lockable") == "No" and said[x].get("pass_through") == "Yes" and o in said[x].get("from", ())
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
                if not (a.get("access") == "Public" or a.get("access") == "Staff only" and use[o] in staff):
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
        leads = {e["id"]: e["exit"]["leads"] for e in stage1.check(rd)["connect"]["levels"][0]["exits"]}
        for d in best["connect"]["doors"]:
            d["connect"] = cr.write_said({"exit": "Yes", "access": "Public", "to": leads.get(d["id"]), **cr.said(d["connect"], "door"), "on": d["id"]}, "door")
        for r in best["connect"]["rooms"]:
            now = {"lockable": "No", "pass_through": "Yes", "shared": "Yes", **cr.said(r["connect"], "room"), "on": r["id"]}
            now["from"] = [x["id"] for x in best["connect"]["rooms"] if x["id"] not in now.get("not_from", ())] if now["pass_through"] == "Yes" else ()
            now.update({"open:" + max(j["sides"]): "Yes" for j in best["connect"]["joins"] if min(j["sides"]) == r["id"] and "open:" + max(j["sides"]) not in now})
            r["connect"] = cr.write_said(now, "room")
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
        again = retrace(rd)                     # the same check of Step 07, without working steps 01 to 06 out again for each change
        assert again(rd) == before
        for what, n, text in changes:
            worse = {**rd, "connect": copy.deepcopy(rd["connect"])}
            worse["connect"][what][n]["connect"] = text
            after = again(worse)
            assert all(after[o] <= before[o] for o in before), (what, n, text, json.dumps(rd["connect"]))
            tried += 1
        blank = copy.deepcopy(rd)               # nothing answered at all: nothing connects
        for e in blank["connect"]["doors"] + blank["connect"]["rooms"]:
            e["connect"] = None
        assert not any(again(blank).values())
    assert tried > 2000


# ---- review round 2 ---------------------------------------------------------------------------------------------------

def test_an_answer_is_kept_only_for_the_element_it_was_given_for_and_an_exit_only_for_where_it_led():
    """Revit copies a mark to every copy of a door or a room; and a door can come to lead somewhere else."""
    def rd(door, room="lockable=No; pass_through=Yes; from=a; on=x"):
        return floor({"a": "office", "x": "office"}, [("a", "x", PUB), ("x", OUT, door)], said={"x": room}, plain=True)
    assert rows(rd("exit=Yes; access=Public; to=outside; on=d2"))["a"]["verdict"] == cr.CONNECTS
    for door in ("exit=Yes; access=Public; to=outside; on=d9", "exit=Yes; access=Public; to=outside; on=", "exit=Yes; access=Public; to=st; on=d2",
                 "exit=Yes; access=Public; to=; on=d2", "exit=Yes; access=Public; to=outside; on=d2; on=d2"):
        assert rows(rd(door))["a"]["verdict"] == cr.NEEDS, door
    got = stage1.check(rd("exit=Yes; access=Public; to=outside; on=d9"))["connect"]["levels"][0]
    assert got["unanswered"] == ["d2"] and got["exits"][0]["exit"]["value"] is None            # a copy is asked afresh
    for room in ("lockable=No; pass_through=Yes; from=a; on=zz", "lockable=No; pass_through=Yes; from=a; on="):
        assert rows(rd("exit=Yes; access=Public; to=outside; on=d2", room))["a"]["verdict"] == cr.CROSSES, room
    # a stair door confirmed as an exit, whose far side later reads as no room: asked again
    st = floor({"a": "office", "hall": "corridor", "st": "stair"}, [("a", "hall", PUB), ("hall", "st", EXIT)])
    assert rows(st)["a"]["verdict"] == cr.CONNECTS
    st["connect"]["doors"][1]["sides"] = ["hall", None]
    assert rows(st)["a"]["verdict"] == cr.NEEDS and not stage1.check(st)["steps"]["7"]["done"]


def test_a_corridor_is_crossed_freely_only_once_it_is_said_to_be_shared():
    """1016.2.1: a hall inside one dwelling or one tenant's space is no way out for the neighbours."""
    def rd(hall2, **more):
        return floor({"bed1": ("dwelling_sleeping", "R-2"), "hall1": "corridor", "hall2": "corridor", "live2": ("dwelling_living", "R-2")},
                     [("bed1", "hall1", PUB), ("hall1", "hall2", PUB), ("live2", "hall2", PUB), ("hall2", OUT, EXIT)],
                     said={"hall1": "shared=Yes", "hall2": hall2}, plain=True, **more)
    got = rows(rd(None))
    assert got["bed1"]["verdict"] == got["live2"]["verdict"] == cr.NEEDS and got["bed1"]["asks"][0]["key"] == "connect:corridor"
    assert got["bed1"]["code"]["section"] == "1016.2.1"
    assert rows(rd("shared=Yes"))["bed1"]["verdict"] == cr.CONNECTS
    got = rows(rd("shared=No"))                                         # unit 2's own hall: asked room by room, like any room
    assert got["bed1"]["verdict"] == got["live2"]["verdict"] == cr.CROSSES and got["bed1"]["crossed"][-1]["asked"]
    got = rows(rd("shared=No; lockable=No; pass_through=Yes; from=live2; not_from=bed1"))
    assert (got["live2"]["verdict"], got["bed1"]["verdict"]) == (cr.CONNECTS, cr.NO_ROUTE)
    lv = stage1.check(rd(None))["connect"]["levels"][0]
    assert [(c["id"], c["value"]) for c in lv["corridors"]] == [("hall1", "Yes"), ("hall2", None)]
    w = actions.writes(rd(None), {"do": "connect", "element": "hall2", "key": "shared", "value": "Yes"})
    assert w == {"undo": "Shared corridor", "writes": [{"element": "hall2", "mark": "connect", "text": "shared=Yes; on=hall2"}]}


def test_a_locker_or_cloak_room_and_library_stacks_are_a_persons_call():
    for x in ("locker", "library_stack"):
        for o in ("office", "dwelling_unit"):
            got = through(o, x)
            assert got["verdict"] == cr.NEEDS and got["code"]["quote"] == cr.quote("1016.2 item 6"), (o, x)
            assert "Gordium's reading, not the code's words" in got["reason"], (o, x)
    assert "Gordium's reading" not in through("office", "mechanical")["reason"]


def test_a_read_that_isnt_in_its_format_stops_the_page_and_never_crashes():
    base = floor({"a": "office", "hall": "corridor"}, [("a", "hall", PUB), ("hall", OUT, EXIT)])
    for bad in ({"rooms": "x", "doors": 5, "joins": {}}, {"rooms": [], "doors": [], "joins": None}, {"rooms": [], "doors": []}, "x", 7, [],
                {"rooms": [3, None], "doors": ["x", {"id": 4}, {"id": "d", "level": "L1", "sides": 7}], "joins": [[]]}):
        got = stage1.check({**base, "connect": bad})
        assert not got["steps"]["7"]["done"] and all(i["filter"] != "pass" for i in got["connect"]["items"]), bad
        for action in ({"do": "connect", "all_public": True}, {"do": "connect", "element": "a", "key": "lockable", "value": "No"}):
            try:
                actions.writes({**base, "connect": bad}, action)
            except ValueError:
                pass                            # refused in words, never a crash
    assert stage1.check({**base, "connect": {"rooms": "x", "doors": 5, "joins": {}}})["connect"]["read"] is False
    cut = {**base, "connect": {**base["connect"], "wall_openings": [{"id": "w1", "level": "L1"}, {"id": "w2", "level": "L9"}, 4]}}
    assert stage1.check(cut)["connect"]["levels"][0]["wall_openings"] == 1 and stage1.check(base)["connect"]["levels"][0]["wall_openings"] is None


def test_a_row_names_a_few_rooms_and_lists_each_door_once():
    n = 8
    rooms = {f"r{i}{j}": "office" for i in range(n) for j in range(n)}
    doors = [(f"r{i}{j}", f"r{i + a}{j + b}", PUB) for i in range(n) for j in range(n) for a, b in ((1, 0), (0, 1)) if i + a < n and j + b < n]
    rd = floor(rooms, doors + [("r00", OUT, EXIT)])
    answer = stage1.check(rd)["connect"]
    row = next(i for i in answer["items"] if i["room"] == "r77")
    assert " more" in row["reason"] and row["reason"].count("(") <= 4 and "say of each whether" in row["reason"]
    assert all(isinstance(d, str) for i in answer["items"] for d in i["doors"]) and len(answer["levels"][0]["marks"]) == len(doors) + 1
    assert len(json.dumps(answer)) < 400_000


# ---- the pane renderer's sample floor (apps/revit_documentation/tools/pane_render/reads/connect_rooms.json) ----------------

def test_the_renderers_sample_floor_is_the_designs():
    from pathlib import Path
    file = Path(__file__).parents[3] / "apps" / "revit_documentation" / "tools" / "pane_render" / "reads" / "connect_rooms.json"
    answer = stage1.check(json.loads(file.read_text(encoding="utf-8")))["connect"]
    got = {i["room"]: i["verdict"] for i in answer["items"]}
    assert got == {**{r: cr.CONNECTS for r in ("dining", "bar", "apt", "mech", "banq", "shop", "kitchen", "lounge")}, "staff": cr.NO_ROUTE, "cloak": cr.CROSSES}
    assert [(e["n"], e["exit"]["value"]) for e in answer["levels"][0]["exits"]] == [(1, "Yes"), (13, "Yes")]       # in the doors' order on the floor
    assert (answer["levels"][0]["doors"], answer["levels"][0]["joins"], answer["levels"][0]["unanswered"]) == (13, 1, [])


# ---- a door into an enclosed space with no Room (the Revit run of all seven steps, D2) -------------------------------------

def _rac_third_floor(told: bool):
    """Autodesk's sample rac_advanced, third floor, as the add-in read it: Men (307) and Women (308) open into a 44 sf
    vestibule with no Room placed, both doors answered "an exit" in Step 07 and ticked in Step 06."""
    import pathlib
    rd = json.loads((pathlib.Path(__file__).parent / "reads" / "rac_advanced_third_floor.json").read_text(encoding="utf-8"))
    toilets = {r["id"] for r in rd["rooms"] if r["number"] in ("307", "308")}
    doors = [d for d in rd["connect"]["doors"] if set(d["sides"]) & toilets]
    assert len(doors) == 2 and all(None in d["sides"] for d in doors)
    for d in rd["connect"]["doors"]:                # each answer with the door's place, so nothing but the space beyond holds it
        if d["connect"] and "exit=" in d["connect"] and "at=" not in d["connect"]:
            d["connect"] = d["connect"].replace("; on=", f"; at={cr.place(d['at'])}; on=")
    if told:                                        # as the add-in now reads it: each area with the doors that open into it
        for a in rd["empty_areas"]:
            a["doors"] = [d["id"] for d in doors] if round(a["area_sf"]) == 44 else []
    return rd, toilets, [d["id"] for d in doors]


def test_a_door_into_an_enclosed_space_with_no_room_is_never_outside_nor_an_exit_and_holds_both_steps():
    for told in (True, False):
        rd, toilets, doors = _rac_third_floor(told)
        got = stage1.check(rd)
        offered = {e["id"] for lv in got["connect"]["levels"] for e in lv["exits"] if e["exit"]["leads"] == cr.OUTSIDE}
        assert not offered & set(doors)
        assert bool(offered) == told                # the floor's other doors with no room beyond: offered once the read tells them apart
        for i in (i for i in got["connect"]["items"] if i["room"] in toilets):
            assert i["verdict"] == cr.NEEDS and i["filter"] == "needs_input", i["name"]
            assert ("opens into an enclosed space with no Room: place a Room there" in i["reason"]) == told and "outside" not in i["reason"]
            assert "place a Room there" in i["reason"]
        cards = [c for c in got["exits"]["rooms"] if c["room"] in toilets]
        assert len(cards) == 2
        for c in cards:                             # Step 06, with its tick on that very door: no pass
            assert c["k"] in ("confirm", "input") and c["filter"] != "pass" and "place a Room" in c["why"], c["name"]
        assert not got["steps"]["6"]["done"] and not got["steps"]["7"]["done"]


def test_with_the_enclosed_spaces_unread_no_door_with_no_room_beyond_is_taken_for_the_outside():
    rd = floor({"a": "office"}, [("a", None, EXIT)])
    assert rows(rd)["a"]["verdict"] == cr.CONNECTS
    area = {"id": "s", "level": "L1", "area_sf": 44.0, "at": [5.0, 5.0]}
    for areas in (None, [area], [{**area, "doors": "d1"}], [{**area, "doors": [1]}]):
        got = stage1.check({**rd, "empty_areas": areas})["connect"]
        assert got["items"][0]["verdict"] == cr.NEEDS and not got["levels"][0]["exits"], areas
    assert cr._no_room({"empty_areas": "none"})[:2] == (set(), True) and cr._no_room({})[:2] == (set(), True) and cr._no_room({"empty_areas": [7]})[1] is True
    assert rows({**rd, "empty_areas": [{**area, "doors": []}, {**area, "id": "t", "level": "L2"}]})["a"]["verdict"] == cr.CONNECTS
    got = stage1.check({**rd, "empty_areas": [{**area, "doors": ["d1"]}]})["connect"]
    assert got["items"][0]["verdict"] == cr.NEEDS and "Door 1 on its way can't be followed: it opens into an enclosed space with no Room: place a Room there." in got["items"][0]["reason"]


def test_a_door_onto_a_space_step_01_was_told_is_not_a_room_is_asked_as_an_exit_and_never_told_to_get_a_room():
    """A courtyard or walled patio (stack review round 5, finding 2): Step 01 accepted it, so Step 07 doesn't ask for a Room."""
    rd = floor({"a": "office"}, [("a", None, EXIT)])
    area = {"id": "s", "level": "L1", "area_sf": 400.0, "at": [5.0, 5.0], "doors": ["d1"]}
    lv = {l["id"]: l["name"] for l in rd["levels"]}["L1"]
    def with_(areas, said=f"{lv}@5.00,5.00,400.0"):
        return {**rd, "empty_areas": areas, "building": {**(rd.get("building") or {}), "not_rooms": said}}
    court = with_([area])
    assert stage1.spaces_left(court) == []
    got = stage1.check(court)["connect"]
    assert got["items"][0]["verdict"] == cr.CONNECTS and "place a Room" not in json.dumps(got)
    assert got["levels"][0]["exits"][0]["exit"]["to"].startswith('Opens into an enclosed space marked "Not a room" in Step 01: an exit only if')
    unanswered = stage1.check(floor({"a": "office"}, [("a", None, PUB)]) | {"empty_areas": [area], "building": court["building"]})["connect"]
    assert unanswered["items"][0]["verdict"] == cr.NEEDS and unanswered["levels"][0]["exits"][0]["exit"]["value"] is None       # asked, never taken
    # not said, said of another space, or a space that grew since: held as before
    for other in (with_([area], None), with_([area], f"{lv}@50.00,5.00,400.0"), with_([{**area, "area_sf": 600.0}]),
                  with_([area, {**area, "id": "t", "at": [40.0, 5.0]}])):               # it also opens into a space still waiting
        held = stage1.check(other)["connect"]
        assert held["items"][0]["verdict"] == cr.NEEDS and "place a Room there" in held["items"][0]["reason"] and not held["levels"][0]["exits"]
    # a said space with no doors told doesn't hold the floor's other doors
    assert rows(with_([{k: v for k, v in area.items() if k != "doors"}]))["a"]["verdict"] == cr.CONNECTS
