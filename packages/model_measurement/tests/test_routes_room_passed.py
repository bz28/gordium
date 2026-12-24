"""Whose egress passes through each room (GOD-130; 2025 BCNYS 1004.2, "the cumulative occupant load shall be the
total of occupant loads of all spaces that egress through it"): serves.room_passed, worked on the story's rooms and
doors as the doors' loads are. `may`: every other room with a walk out through the room that never enters a room
twice (serves._Graph.through); `must`: those of `may` with no way out once the room is taken away. Every set worked by
hand from the layout, and checked against brute force on random layouts. Feet in the layouts."""

import sys
from pathlib import Path

from model_measurement.routes import measure
from model_measurement.routes.serves import Serves, room_passed
from model_measurement.routes.stops import STOPS, Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room, story  # noqa: E402


def _is_exit(st, rid):
    return any(d.exit_kind == "exit_enclosure" and d.exit_id == rid for d in st.doors.values())


def apartment(second_door=False):
    """A corridor C (0-40 x 0-6) with its exit to outside at (20, -0.25); a living room L (0-20 x 6.5-20) off it by
    door lc at (10, 6.25); off the living room a bedroom B (0-10 x 20.5-30, door bl at (5, 20.25)) and a closet K
    (10.5-20 x 20.5-30, door kl at (15, 20.25)); a second apartment's room M (20.5-40 x 6.5-20, door mc at (30,
    6.25)). `second_door`: the bedroom has its own exit door to outside, bo at (-0.25, 25)."""
    rooms = [room("C", rect(0, 0, 40, 6)), room("L", rect(0, 6.5, 20, 20), use="other", pass_through=True),
             room("B", rect(0, 20.5, 10, 30), use="other"), room("K", rect(10.5, 20.5, 20, 30), use="closet"),
             room("M", rect(20.5, 6.5, 40, 20), use="other")]
    doors = [door("x", (20, -0.25), (1, 0), ("C", "outside"), exit_id="A"),
             door("lc", (10, 6.25), (1, 0), ("L", "C")), door("bl", (5, 20.25), (1, 0), ("B", "L")),
             door("kl", (15, 20.25), (1, 0), ("K", "L")), door("mc", (30, 6.25), (1, 0), ("M", "C"))]
    if second_door:
        doors.append(door("bo", (-0.25, 25), (0, 1), ("B", "outside"), exit_id="B2"))
    return description(rooms, doors)


def _passed(desc):
    st = story(desc)
    from model_measurement.routes.paths import StoryRoutes
    StoryRoutes(st, 12.0)
    return room_passed(st, {}, set(), False, _is_exit)


def test_the_bedroom_and_closet_leave_through_the_living_room_and_must():
    got = _passed(apartment())
    # by hand: B and K open only into L, L into C, C out: both may and must pass L; M and C never enter L with a way
    # out beyond it (L's far side, B and K, holds no exit)
    assert got["L"] == Serves(may=["B", "K"], must=["B", "K"], other_levels=[], outside=[], placed=[])
    # the corridor: everyone but itself may and must (its exit door is the only way out)
    assert got["C"].may == ["B", "K", "L", "M"] and got["C"].must == ["B", "K", "L", "M"]
    assert got["B"].may == [] and got["K"].may == [] and got["M"].may == []


def test_a_room_with_its_own_way_out_may_but_need_not_pass():
    """The bedroom with its own door out: it may still leave through the living room (the most) but needn't (the
    least): in `may`, not `must`. The closet still must. And now the corridor's people (C, M) may walk through the
    living room and out the bedroom's door: in the most too, as a door's `may` counts every walk that may cross."""
    got = _passed(apartment(second_door=True))
    assert got["L"].may == ["B", "C", "K", "M"] and got["L"].must == ["K"]


def test_a_stair_that_may_stand_anywhere_brings_other_stories_into_every_room():
    st = story(apartment())
    got = room_passed(st, {}, None, True, _is_exit)
    assert got["L"].other_levels == ["B", "K", "L"]          # any room may hold a stair: other stories may come


def test_the_space_part_carries_this_storys_passers_alone():
    desc = apartment()
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    m = measure(desc)
    living = next(p for p in m["parts"]["space"] if p["id"] == "L")
    assert living["more"]["passed_by"] == {"may": ["B", "K"], "must": ["B", "K"], "outside": []}
    desc = apartment()                                     # no stairs list: a stair may stand anywhere, and another
    desc["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})     # level is listed
    living = next(p for p in measure(desc)["parts"]["space"] if p["id"] == "L")
    # another story's occupants are never added to a room's own load (1004.2.3): this story's passers alone
    assert living["more"]["passed_by"] == {"may": ["B", "K"], "must": ["B", "K"], "outside": []}


def test_the_rooms_own_door_outside_counts_for_1004_7():
    """Review round 1, finding 1 (confirmed by two skeptics): a door from the living room straight outside that isn't
    an exit (a patio door) may bring an outdoor area's occupants into the room itself: `outside` names it, as a door's
    does, so the sum waits on the building's occupied outdoor areas."""
    desc = apartment()
    desc["doors"].append(door("pd", (-0.25, 12), (0, 1), ("L", "outside")))
    assert _passed(desc)["L"].outside == ["L"]


def test_rooms_with_no_way_out_say_their_own_reason_never_a_doors():
    """Review round 1, finding 3: two rooms joined only to each other (a door between them, none out) beside a room
    with its exit: each of the two says it has no way out, in its own words, never "the door d joins rooms ..."."""
    desc = description([room("a", rect(0, 0, 10, 10), use="other"), room("b", rect(10.5, 0, 20, 10), use="other"),
                        room("c", rect(0, 20, 20, 30), use="other")],
                       [door("d", (10.25, 5), (0, 1), ("a", "b")),
                        door("x", (10, 30.25), (1, 0), ("c", "outside"), exit_id="A")])
    st = story(desc)
    got = room_passed(st, {}, set(), False, _is_exit)
    assert got["a"].reason == STOPS["passed_no_way_out"].format(name="a")
    assert got["b"].reason == STOPS["passed_no_way_out"].format(name="b")
    assert got["c"].may == []


def test_a_long_chain_of_rooms_is_quick():
    """Review round 1, finding 2: one walk back from the exits per room, never one per room passing: a chain of 300
    rooms, an exit at each end, in a few seconds at most (was about 5 s at 300 and cubic)."""
    import time
    n = 300
    rooms = [room(f"r{i}", rect(i * 10.5, 0, i * 10.5 + 10, 10), use="other") for i in range(n)]
    doors = [door(f"d{i}", (i * 10.5 + 10.25, 5), (0, 1), (f"r{i}", f"r{i + 1}")) for i in range(n - 1)]
    doors += [door("xa", (-0.25, 5), (0, 1), ("r0", "outside"), exit_id="A"),
              door("xb", ((n - 1) * 10.5 + 10.25, 5), (0, 1), (f"r{n - 1}", "outside"), exit_id="B")]
    st = story(description(rooms, doors))
    t = time.perf_counter()
    got = room_passed(st, {}, set(), False, _is_exit)
    assert time.perf_counter() - t < 4.0
    # by hand: r5's must is empty (every room has a way out at either end), its may every room but itself
    assert got["r5"].must == [] and len(got["r5"].may) == n - 1


def test_two_doors_onto_one_corridor_are_no_way_through():
    """Review round 1 of #598, finding 2: room M with two doors onto corridor C and nothing else. A walk from C into M
    can only go back into C, so nobody's egress passes through M: its load stays its own (one door gave the same)."""
    rooms = [room("C", rect(0, 0, 40, 6)), room("M", rect(0, 6.5, 40, 20), use="other")]
    doors = [door("x", (20, -0.25), (1, 0), ("C", "outside"), exit_id="A"),
             door("m1", (10, 6.25), (1, 0), ("M", "C")), door("m2", (30, 6.25), (1, 0), ("M", "C"))]
    got = _passed(description(rooms, doors))
    assert got["M"].may == [] and got["M"].must == []


def test_a_lobby_joining_two_corridors_lists_both_sides_even_where_they_meet_elsewhere():
    """Review round 1 of #598, finding 2's guard: lobby L joins corridor C1 (exit below) and C2 (exit above); room R
    joins them too, so they meet without L. A walk from either corridor may still cut through L to the other's exit:
    both sides (and R, reaching them without L) are in L's `may`, never dropped because another way exists."""
    rooms = [room("C1", rect(0, 0, 40, 6)), room("C2", rect(0, 20.5, 40, 26.5)),
             room("L", rect(0, 6.5, 20, 20), use="other"), room("R", rect(20.5, 6.5, 40, 20), use="other")]
    doors = [door("x1", (20, -0.25), (1, 0), ("C1", "outside"), exit_id="A"),
             door("x2", (20, 26.75), (1, 0), ("C2", "outside"), exit_id="B"),
             door("l1", (10, 6.25), (1, 0), ("L", "C1")), door("l2", (10, 20.25), (1, 0), ("L", "C2")),
             door("r1", (30, 6.25), (1, 0), ("R", "C1")), door("r2", (30, 20.25), (1, 0), ("R", "C2"))]
    got = _passed(description(rooms, doors))
    assert got["L"].may == ["C1", "C2", "R"] and got["L"].must == []


def test_rooms_joined_to_each_other_off_one_corridor_pass_only_each_other():
    """Review round 2 of #598, finding 1: kitchen K and dining room D each open onto corridor C and onto each other; M
    another room off C. A walk out never enters a room twice, so the only walk through K is D's (D, K, C, out): C's
    and M's walks into K could only come back to C. K's `may` is D alone (was C, D and M: the load 40 for 27)."""
    rooms = [room("C", rect(0, 0, 60, 6)), room("K", rect(0, 6.5, 20, 20), use="other"),
             room("D", rect(20.5, 6.5, 40, 20), use="other"), room("M", rect(40.5, 6.5, 60, 20), use="other")]
    doors = [door("x", (30, -0.25), (1, 0), ("C", "outside"), exit_id="A"),
             door("kc", (10, 6.25), (1, 0), ("K", "C")), door("dc", (30, 6.25), (1, 0), ("D", "C")),
             door("kd", (20.25, 13), (0, 1), ("K", "D")), door("mc", (50, 6.25), (1, 0), ("M", "C"))]
    got = _passed(description(rooms, doors))
    assert got["K"].may == ["D"] and got["D"].may == ["K"] and got["M"].may == []
    assert got["K"].must == [] and got["C"].may == ["D", "K", "M"] and got["C"].must == ["D", "K", "M"]


def _simple_walks_through(nbr, end):
    """By brute force: {x: every s with a walk s ... x ... end never entering a room twice}."""
    got = {x: set() for x in nbr if x != end}

    def walk(path):
        u = path[-1]
        for v in nbr[u]:
            if v == end:
                for x in path[1:]:
                    got[x].add(path[0])
            elif v not in path:
                walk(path + [v])
    for s in got:
        walk([s])
    return got


def test_who_passes_is_every_simple_walk_out_on_random_layouts():
    """The tree of blocks against brute force: 300 random small layouts (up to 8 rooms, any doors between them, some
    rooms with a way out), each room's `may` exactly the rooms with a walk out through it that never enters a room
    twice. Beyond the example: cycles, rooms cutting the graph, several ways out, rooms joined many ways."""
    import random
    from model_measurement.routes.serves import OUT, _Graph
    rnd = random.Random(1004_2)
    for _ in range(300):
        n = rnd.randint(2, 8)
        names = [f"r{i}" for i in range(n)]
        pairs = [(a, b) for i, a in enumerate(names) for b in names[i + 1:] if rnd.random() < 0.35]
        pairs += [(a, OUT) for a in names if rnd.random() < 0.25]
        g = object.__new__(_Graph)
        g.rooms, g.sinks, g.discharging = {r: None for r in names}, set(), set()
        g.adj = {r: [] for r in names + [OUT]}
        for i, (a, b) in enumerate(pairs):
            g.adj[a].append((i, b))
            g.adj[b].append((i, a))
        nbr = {r: {y for _, y in g.adj[r]} for r in names}
        nbr[OUT] = set()
        want = _simple_walks_through(nbr, OUT)
        got = g.through()
        for x in names:
            assert got.get(x, set()) == want[x] - {x}, (pairs, x)
