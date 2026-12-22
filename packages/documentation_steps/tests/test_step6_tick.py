"""Step 07's word on Step 06's tick "each way leads to a different exit" (connect_rooms.tick, wired in stage1.check):
False takes the tick's pass away, True is shown and makes it, and anything Step 07 can't say leaves the architect's tick
as it is. Step 07 untouched never blocks Step 06."""
import json

import pytest
from documentation_steps import connect_rooms as cr, stage1
from exit_plans import door, geo, office, on_a_corridor, rect
from steps_model import room
from test_step6 import card, click, exits, people, stated  # noqa: F401 (people: the fixture that gives each room its drawn people)


def plan(w="exit=Yes; access=Public; to=outside", e="exit=Yes; access=Public; to=outside", stair=False, connect=True, tick=True, people=2):
    """The room on a corridor with a door out at each end (exit_plans.on_a_corridor), and Step 07's read of the same floor.
    `stair`: the east door opens into a stair, not onto nothing."""
    if stair:
        st = room("Stair", use="stair", area=80.0, group="none")
        rd, r, c = on_a_corridor(r=office(people=people), extra_rooms=[st], extra_geo=[geo(st, rect(40.5, 15.5, 50, 23.5))], ways=("w",))
        rd["floors"][0]["doors"][2] = door("e", (40.25, 19.5), c, st)
        e = e.replace("to=outside", f"to={st['id']}")
    else:
        rd, r, c = on_a_corridor()
    if connect:
        at = {d["id"]: cr.place(d["at"]) for d in rd["floors"][0]["doors"]}
        on = lambda text, id_: (f"{text}; at={at[id_]}; on={id_}" if "exit=" in text else f"{text}; on={id_}") if text else None
        rd["connect"] = {"rooms": [{"id": r["id"], "at": [10.0, 7.0], "connect": None}, {"id": c["id"], "at": [10.0, 19.5], "connect": f"shared=Yes; on={c['id']}"}],
                         "doors": [{"id": d["id"], "level": "L1", "at": d["at"], "sides": d["rooms"], "mark": None,
                                    "connect": on({"d": "access=Public", "w": w, "e": e}[d["id"]], d["id"])} for d in rd["floors"][0]["doors"]],
                         "joins": []}
    if tick:
        click(rd, room=r["id"], key="confirmed", value=True)
    return rd, r


def test_step_07_untouched_or_unread_never_blocks_step_06s_tick():
    for kw in (dict(connect=False), dict(w=None, e=None), dict(w="access=Public", e="access=Public")):
        rd, r = plan(**kw)
        got = card(rd, r)
        assert (got["k"], got["traced"]) == ("pass", None), kw
        rd, r = plan(tick=False, **kw)
        assert card(rd, r)["k"] == "confirm" and "tick that each way" in card(rd, r)["why"], kw
    rd, r = plan()
    rd["connect"] = {"rooms": 5, "doors": "x", "joins": None}          # a read that isn't in its format: the tick stays
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("pass", None)


def test_two_doors_straight_outside_stay_the_architects_tick():
    rd, r = plan()
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("pass", None)
    rd, r = plan(tick=False)
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("confirm", None)


def test_ways_that_dont_lead_to_two_exits_take_the_ticks_pass_away():
    for e in ("exit=Yes; access=Can be locked; to=outside", "exit=Yes; access=Staff only; to=outside"):
        rd, r = plan(e=e)
        got = card(rd, r)
        assert (got["k"], got["filter"], got["traced"]) == ("confirm", "needs_input", False), e
        assert "Step 07" in got["why"] and "don't lead to two different exits" in got["why"]
        assert not exits(rd)["done"] and stage1.check(rd)["steps"]["6"] == {"done": False}


def test_two_different_exits_traced_are_shown_and_the_limits_still_decide():
    rd, r = plan(stair=True, tick=False)
    got = card(rd, r)
    assert (got["k"], got["traced"]) == ("pass", True) and "Gordium traced both ways in Step 07" in got["note"]
    rd, r = plan(stair=True, tick=False, e="access=Public")            # the stair door not confirmed as an exit in Step 07: not known
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("confirm", None)
    rd, r = plan(stair=True, tick=False, people=60)                    # 60 people: over the table's 49, whatever the ways lead to
    assert card(rd, r)["k"] != "pass" and card(rd, r)["filter"] != "pass"


def test_a_door_ticked_in_step_06_and_not_an_exit_in_step_07_is_needs_input_naming_the_door():
    rd, r = plan(e="exit=No; access=Public; to=outside")
    got = card(rd, r)
    assert (got["k"], got["filter"], got["traced"]) == ("confirm", "needs_input", None)
    assert got["why"].startswith("A door (Door 3 in Step 07) is ticked in this step as leading to an exit, but in Step 07 it is answered \"not an exit\"")


def test_the_word_is_never_true_on_what_it_cant_match():
    rd, r = plan(stair=True, tick=False)
    assert cr.tick(None, r["id"], "c", ["w", "e"]) == (None, None)
    for ways in (["w"], ["w", "w"], ["w", "nope"], ["stair:nope", "w"], [3, None]):
        assert cr.tick(cr.Floor({"id": "L1", "name": "L1"}), r["id"], "c", ways) == (None, None)


# ---- the word is for the very way Step 06 measured (the stacked review, finding 1) -------------------------------------

def suite(d="access=Public", xc="access=Public", x_said=True, tick=False):
    """The room on the corridor with a stair at the east end and a door out at the west, and a next-door office X the room
    also opens into, which has its own corridor door: a second way round, that Step 06 does not measure."""
    st, x, r = room("Stair", use="stair", area=80.0, group="none"), office("Next office"), office()
    rd, r, c = on_a_corridor(r=r, extra_rooms=[st, x], extra_geo=[geo(st, rect(40.5, 15.5, 50, 23.5)), geo(x, rect(20.5, 0, 38, 15))],
                             extra_doors=[door("rx", (20.25, 7), r, x), door("xc", (30, 15.25), x, None)], ways=("w",))
    doors = rd["floors"][0]["doors"]
    doors[2], doors[4] = door("e", (40.25, 19.5), c, st), door("xc", (30, 15.25), x, c)
    marks = {"d": d, "w": "exit=Yes; access=Public; to=outside", "e": f"exit=Yes; access=Public; to={st['id']}", "rx": "access=Public", "xc": xc}
    rd["connect"] = {"joins": [], "rooms": [
        {"id": r["id"], "at": [10.0, 7.0], "connect": None}, {"id": c["id"], "at": [10.0, 19.5], "connect": f"shared=Yes; on={c['id']}"},
        {"id": x["id"], "at": [30.0, 7.0], "connect": f"lockable=No; pass_through=Yes; from={r['id']}; on={x['id']}" if x_said else None}],
        "doors": [{"id": k["id"], "level": "L1", "at": k["at"], "sides": k["rooms"], "mark": None, "connect": marks[k["id"]] + (f"; at={cr.place(k['at'])}" if "exit=" in marks[k["id"]] else "") + f"; on={k['id']}"} for k in doors]}
    if tick:
        click(rd, room=r["id"], key="confirmed", value=True)
    return rd, r


def test_another_way_round_never_makes_the_tick_for_a_measured_door_that_can_be_locked():
    rd, r = suite()
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("pass", True)                  # the measured door counts: traced
    for tick in (False, True):                                                          # also when the architect ticked
        for d in ("access=Can be locked", "access=Staff only"):
            rd, r = suite(d=d, tick=tick)
            got = card(rd, r)
            assert (got["k"], got["filter"], got["traced"]) == ("confirm", "needs_input", False), (d, tick)
            assert got["why"].startswith("Step 06 measured the way out through a door or room that Step 07 rules out: Door ") and "See Step 07" in got["why"]
            assert ("can be locked" if "locked" in d else "is staff only") in got["why"]
            row = next(i for i in stage1.check(rd)["connect"]["items"] if i["room"] == r["id"])
            assert row["verdict"] == cr.CONNECTS                                        # Step 07 itself still connects it, the way round
    rd, r = suite(d="access=Sometimes")                                                 # the measured door not answered: the tick stays the architect's
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("confirm", None)


def traced_floor(rd):
    seen, real = {}, cr.check
    def spy(read, levels, rooms):
        seen.update(levels=levels, rooms=rooms)
        return real(read, levels, rooms)
    cr.check = spy
    try:
        stage1.check(rd)
    finally:
        cr.check = real
    return cr.floors(rd, seen["levels"], seen["rooms"])["L1"]


def test_a_way_on_through_a_room_step_06_doesnt_walk_is_no_way_on():
    import test_step7 as t7
    def word(between, measured=None, **more):
        rd = t7.floor({"a": "office", "c1": "corridor", "c2": "corridor", "s1": "stair", "s2": "stair", "x": "office"},
                      [("a", "c1", t7.PUB), ("c1", "s1", t7.EXIT), ("c1", "c2", between), ("c2", "s2", t7.EXIT), ("x", "c1", t7.PUB), ("x", "c2", t7.PUB)],
                      said={"x": t7.OPEN}, **more)
        return cr.tick(traced_floor(rd), "a", "c1", ["stair:s1", "stair:s2"], (), measured or {"doors": ["d1"], "via": [], "via_doors": [], "walk": ["c1", "c2"]})[0]
    assert word(t7.PUB) is True
    assert word("access=Can be locked") is False                        # the corridor door locked: the way round through office x is not Step 06's
    assert word(None) is None
    assert word(t7.PUB, {"doors": [], "via": [], "via_doors": [], "walk": ["c1", "c2"]}) is None          # which door the line used isn't known
    assert word(t7.PUB, {"doors": ["d9"], "via": [], "via_doors": [], "walk": ["c1", "c2"]}) is None
    assert word(t7.PUB, {"doors": ["d5"], "via": [], "via_doors": [], "walk": ["c1", "c2"]}) is None      # a door that isn't the room's, nor into the point's space


def test_an_inner_room_measured_on_through_an_outer_room():
    import test_step7 as t7
    def word(outer, d2=t7.PUB, d1=t7.PUB):
        rd = t7.floor({"in": "office", "out": "office", "c": "corridor", "st": "stair"},
                      [("in", "out", d1), ("out", "c", d2), ("c", "st", t7.EXIT), ("c", None, t7.EXIT)], said={"out": outer})
        return cr.tick(traced_floor(rd), "in", "c", ["stair:st", "d4"], (), {"doors": ["d1"], "via": ["out"], "via_doors": ["d2"], "walk": ["c"]})
    assert word(t7.OPEN)[0] is True
    assert word(None) == (None, None) and word("lockable=No") == (None, None)                    # nobody has answered for the outer room
    got = word("lockable=Yes; pass_through=Yes")
    assert got[0] is False and "can be locked" in got[1] and got[1].startswith("Step 06 measured the way out through")
    assert word(t7.OPEN, d2="access=Can be locked")[0] is False and word(t7.OPEN, d1="access=Can be locked")[0] is False
    assert word(t7.OPEN, d2=None) == (None, None)
    # a room whose own door is its exit (no decision point): a lock on that door still takes the pass away
    rd = t7.floor({"a": "office"}, [("a", None, "exit=Yes; access=Can be locked")])
    assert cr.tick(traced_floor(rd), "a", None, None, (), {"doors": ["d1"], "via": [], "via_doors": [], "walk": []})[0] is False
    rd = t7.floor({"a": "office"}, [("a", None, t7.EXIT)])
    assert cr.tick(traced_floor(rd), "a", None, None, (), {"doors": ["d1"], "via": [], "via_doors": [], "walk": []}) == (None, None)


def test_random_floors_the_word_is_true_only_by_conditions_written_again_here():
    """Never True when a measured door can be locked (or is anything but passable by the room's people), when the two ways
    end at one exit or both straight outside, or when an exit isn't confirmed."""
    import random
    import test_step7 as t7
    rnd, yes, no, tried = random.Random(5), 0, 0, 0
    staff = {"commercial_kitchen", "storage", "mechanical"}
    def friendly():
        """A floor where a tick can come true: mostly corridors and stairs, mostly doors that are answered."""
        ids = [f"s{i}" for i in range(rnd.randint(4, 7))]
        rooms = {i: rnd.choice(["corridor"] * 3 + ["office"] * 4 + ["stair", "stair", "dining"]) for i in ids}
        texts = [t7.EXIT] * 5 + [t7.PUB] * 4 + ["access=Can be locked", "exit=Yes; access=Can be locked", "access=Staff only", "exit=No; access=Public", None]
        doors = [(rnd.choice(ids), rnd.choice(ids + [None, None]), rnd.choice(texts)) for _ in range(rnd.randint(3, 11))]
        everyone = lambda i: t7.OPEN + "; from=" + ",".join(x for x in ids if x != i)
        said = {i: rnd.choice(["shared=Yes"] * 5 + ["shared=No", None, "shared=No; " + everyone(i)]) if rooms[i] == "corridor"
                else rnd.choice([everyone(i), everyone(i), None]) for i in ids}
        return t7.floor(rooms, doors, said=said, plain=True)
    for n in range(2400):
        rd = t7.any_floor(rnd) if n % 4 == 0 else friendly()
        f = traced_floor(rd)
        rows = t7.rows(rd)
        use = {s: sp.use.id if sp.use else None for s, sp in f.spaces.items()}         # each room's confirmed use (step 01's, not the tick's)
        doors = {d["id"]: (d, cr.said(d["connect"], "door")) for d in rd["connect"]["doors"]}
        kind = {i: ("outside" if None in d["sides"] else next((s for s in d["sides"] if use.get(s) == "stair"), None)) for i, (d, _) in doors.items() if d["sides"][0] != d["sides"][1]}
        ends = [i for i, k in kind.items() if k]
        walk = [s for s, u in use.items() if u == "corridor"]
        for o in f.spaces:
            for i, (d, a) in doors.items():
                if o not in d["sides"] or len(ends) < 2:
                    continue
                space = d["sides"][1] if d["sides"][0] == o else d["sides"][0]
                import itertools
                for e1, e2 in itertools.combinations(ends, 2):
                    ways = [f"stair:{kind[e]}" if kind[e] != "outside" else e for e in (e1, e2)]
                    got = cr.tick(f, o, space, ways, (), {"doors": [i], "via": [], "via_doors": [], "walk": walk})[0]
                    tried += 1
                    has_row = use[o] not in (None, "corridor", "stair", "elevator", "shaft")
                    if got is True:
                        yes += 1
                        # the rule: True only where Step 07's own row for the room says "Connects", by ways that count to both exits
                        row = rows[o]
                        reached = {w["exit"] for w in row["ways"] if w["state"] == "ok"}
                        assert has_row and row["verdict"] == cr.CONNECTS, json.dumps(rd["connect"])
                        assert all(reached & set([x for x, k in kind.items() if k == kind[e]] if kind[e] != "outside" else [e]) for e in (e1, e2)), json.dumps(rd["connect"])
                        # and the point's space is one the room's people may be in: a corridor said to be shared, or answered for this room
                        mark = cr.said(next(r["connect"] for r in rd["connect"]["rooms"] if r["id"] == space), "room")
                        assert mark.get("shared") == "Yes" or mark.get("shared") == "No" and mark.get("lockable") == "No" and o in mark.get("from", ()), json.dumps(rd["connect"])
                        passable = a.get("access") == "Public" or a.get("access") == "Staff only" and f.spaces[o].use.id in staff
                        assert passable and space in walk and kind[e1] != kind[e2], json.dumps(rd["connect"])
                        stair_doors = lambda e: [x for x, k in kind.items() if k == kind[e]] if kind[e] != "outside" else [e]
                        assert all(any(doors[x][1].get("exit") == "Yes" and doors[x][1].get("access") in ("Public", "Staff only") for x in stair_doors(e)) for e in (e1, e2)), \
                            json.dumps([[(d["id"], d["sides"], d["connect"]) for d in rd["connect"]["doors"]], use, o, i, ways])
                    elif has_row and a.get("access") == "Can be locked" and not next(x for x in f.doors if x.id == i).broken:
                        no += 1
                        assert got is False
    assert yes > 15 and no > 100 and tried > 3000, (yes, no, tried)


def test_step_06_is_done_only_when_step_05_is(monkeypatch):
    """It stands on Step 05's people: its own verdict is kept in `alone`, and the page says what it waits on."""
    rd, r = plan()
    real = stage1.occupant_count.check
    for settled in (True, False):
        monkeypatch.setattr(stage1.occupant_count, "check", lambda *a: {**real(*a), "rooms": [stated(x) for x in a[2]], "done": settled})
        monkeypatch.setattr(stage1, "_step", lambda items: {"done": True})          # steps 01 and 02 settled, so Step 05's own word decides
        got = stage1.check(rd)
        assert got["exits"]["alone"] and got["exits"]["done"] is settled and got["steps"]["6"] == {"done": settled}
        assert got["exits"].get("stands_on") == (None if settled else "Step 05 isn't settled yet: this step stands on it")


# ---- the second stacked review ----------------------------------------------------------------------------------------

def test_the_corridor_the_choice_is_in_is_judged_as_step_07s_own_row_judges_it():
    """A corridor not said to be shared, or said not to be, is no way out yet: never a tick made (stack round 2, finding 1)."""
    def with_corridor(text, tick=False):
        rd, r = plan(stair=True, tick=tick)
        c = rd["connect"]["rooms"][1]
        c["connect"] = f"{text}; on={c['id']}" if text else None
        return rd, r, c["id"]
    rd, r, _ = with_corridor("shared=Yes")
    assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("pass", True)
    for text in (None, "shared=No", "shared=Sometimes", "shared=No; lockable=No", "shared=Yes; shared=No"):
        rd, r, _ = with_corridor(text)
        got = card(rd, r)
        assert (got["k"], got["traced"]) == ("confirm", None), text
        row = next(i for i in stage1.check(rd)["connect"]["items"] if i["room"] == r["id"])
        assert row["verdict"] != cr.CONNECTS, text
        rd, r, _ = with_corridor(text, tick=True)                         # the architect's own tick stays the architect's
        assert (card(rd, r)["k"], card(rd, r)["traced"]) == ("pass", None), text
    rd, r, c = with_corridor(None)
    rd["connect"]["rooms"][1]["connect"] = f"shared=No; lockable=No; pass_through=Yes; from={r['id']}; on={c}"      # this room's own hall, answered for it
    assert card(rd, r)["traced"] is True
    rd["connect"]["rooms"][1]["connect"] = f"shared=No; lockable=Yes; pass_through=Yes; from={r['id']}; on={c}"     # a hall that can be locked
    got = card(rd, r)
    assert (got["k"], got["traced"]) == ("confirm", False) and "can be locked" in got["why"]


def test_a_rooms_own_outside_door_ticked_in_step_06_and_not_an_exit_in_step_07_names_the_door():
    import test_step7 as t7
    rd = t7.floor({"shop": "retail"}, [("shop", None, "exit=No; access=Public")])
    f = traced_floor(rd)
    measured = {"doors": ["d1"], "via": [], "via_doors": [], "walk": []}
    word, said = cr.tick(f, "shop", None, None, {"d1": (1.0, 0.0)}, measured)
    assert word is None and said.startswith("A door (Door 1 in Step 07) is ticked in this step as leading to an exit, but in Step 07 it is answered \"not an exit\"")
    assert cr.tick(f, "shop", None, None, {}, measured) == (None, None)                  # not ticked in Step 06: nothing disagrees
    assert cr.tick(traced_floor(t7.floor({"shop": "retail"}, [("shop", None, t7.EXIT)])), "shop", None, None, {"d1": (1.0, 0.0)}, measured) == (None, None)


def test_an_exit_answer_holds_only_while_the_door_stands_where_it_was_answered():
    """The same 1 ft as Step 06's tick: a door moved to another wall with no room beyond is asked again."""
    import test_step7 as t7
    def rd(text):
        return t7.floor({"a": "office"}, [("a", None, text)])
    assert t7.rows(rd("exit=Yes; access=Public; to=outside; at=1.00/0.00"))["a"]["verdict"] == cr.CONNECTS
    assert t7.rows(rd("exit=Yes; access=Public; to=outside; at=1.60/0.80"))["a"]["verdict"] == cr.CONNECTS       # exactly 1 ft: still there
    for text in ("exit=Yes; access=Public; to=outside; at=9.00/0.00", "exit=Yes; access=Public; to=outside; at=1.00/1.05",
                 "exit=Yes; access=Public; to=outside; at=", "exit=Yes; access=Public; to=outside; at=here", "exit=Yes; access=Public; to=outside; at=1/0; at=1/0",
                 "exit=Yes; access=Public; to=outside; at=nan/0"):
        got = stage1.check(rd(text))["connect"]
        assert got["items"][0]["verdict"] == cr.NEEDS and got["levels"][0]["exits"][0]["exit"]["value"] is None, text
    moved = rd("exit=Yes; access=Public")
    moved["connect"]["doors"][0]["at"] = [40.0, 12.0]                    # the door itself moves
    assert t7.rows(moved)["a"]["verdict"] == cr.NEEDS
    from documentation_steps import actions
    w = actions.writes(moved, {"do": "connect", "element": "d1", "key": "exit", "value": "Yes", "to": "outside"})
    assert w["writes"][0]["text"] == "exit=Yes; access=Public; to=outside; at=40.00/12.00; on=d1"



def test_the_door_step_07_disagrees_on_is_named_as_step_06_names_it():
    """Step 06 names a door by its Mark ("Door 12"); Step 07 numbers its doors. The words give both."""
    import test_step7 as t7
    rd = t7.floor({"shop": "retail"}, [("shop", None, "exit=No; access=Public")])
    for lv in [rd["connect"]] if "doors" in rd["connect"] else rd["connect"]["levels"]:
        for d in lv["doors"]:
            d["mark"] = "12"
    measured = {"doors": ["d1"], "via": [], "via_doors": [], "walk": []}
    _, said = cr.tick(traced_floor(rd), "shop", None, None, {"d1": (1.0, 0.0)}, measured)
    assert said.startswith("Door 12 (Door 1 in Step 07) is ticked in this step")

