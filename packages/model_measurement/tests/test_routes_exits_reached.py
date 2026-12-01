"""Whether a sleeping room's occupants have access to two or more separate and distinct exits, from its routes
(model_measurement/routes `_exits_reached`, the space part's `more["exits_reached"]`), which BCNYS 1031.2 item 1 reads
("Group R-2 occupancies located in stories with only one exit or access to only one exit as permitted by Tables
1006.3.4(1) and 1006.3.4(2)", p.339): 1006.3 (p.295) "All spaces located on a story ... shall have access to the
required number of separate and distinct exits"; 202 COMMON PATH OF EGRESS TRAVEL (p.17) "to that point where the
occupants have separate and distinct access to two exits or exit access doorways".

A corridor with an exit at each end and bedrooms off it: every bedroom reaches both (two). A wall across the
corridor, or a bedroom whose way out reaches one exit only, or one with a passage out, or a door of its own that is
an exit: not two. A wrong "two" sets aside the escape opening 1031.2 asks, so every doubt is "not two"."""

import itertools
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).parent))
from routes_layouts import description, door, rect, room  # noqa: E402

from model_measurement.routes import EXITS_REACHED, measure  # noqa: E402


def corridor(split=False, exits=("x", "y"), bedroom_exit=False, served=False, passage=False, within=False):
    """A corridor 0-35.5 by -6.5 to -0.5 ft, exits at its west (x) and east (y) ends (each a door to outside at
    discharge), three bedrooms off it (b0-b2, 12 ft apart); `split`: a wall at x 17.75 cuts it in two (c and c2);
    `served`: b1 opens only into a living room routes may cross (marked pass-through), which opens into the corridor."""
    rooms = []
    if split:
        rooms += [room("c", rect(0, -6.5, 17.5, -0.5), use="corridor", pass_through=True),
                  room("c2", rect(18, -6.5, 35.5, -0.5), use="corridor", pass_through=True)]
    else:
        rooms.append(room("c", rect(0, -6.5, 35.5, -0.5), use="corridor", pass_through=True))
    east = "c2" if split else "c"
    doors = []
    if "x" in exits:
        doors.append(door("dx", (-0.25, -3.5), (0, 1), ("c", "outside"), exit_id="x"))
    if "y" in exits:
        doors.append(door("dy", (35.75, -3.5), (0, 1), (east, "outside"), exit_id="y"))
    passages = []
    for i in range(3):
        x0 = 12 * i
        side = "c2" if split and i == 2 else "c"
        if served and i == 1:
            rooms.append(room("b1", rect(x0, 8.5, x0 + 11.5, 18), use="other", lockable=True, sleeping=True))
            rooms.append(room("l1", rect(x0, 0, x0 + 11.5, 8), use="other", lockable=False, pass_through=True))
            doors += [door("e1", (x0 + 3, -0.25), (1, 0), ("l1", side)), door("i1", (x0 + 6, 8.25), (1, 0), ("b1", "l1"))]
            continue
        rooms.append(room(f"b{i}", rect(x0, 0, x0 + 11.5, 10), use="other", lockable=True, sleeping=True))
        if passage and i == 0:
            passages.append((("b0", "c"), [(0, -0.5), (11.5, -0.5)]))
            rooms[-1]["floor"] = [list(p) for p in rect(0, -0.5, 11.5, 10)]
        else:
            doors.append(door(f"e{i}", (x0 + 3, -0.25), (1, 0), (f"b{i}", side)))
    if bedroom_exit:
        doors.append(door("bx", (12.25 + 11.5, 5), (0, 1), ("b1", "outside"), exit_id="z"))
    desc = description(rooms, doors, passages)
    desc["story_outlines"] = [outline(-0.5, -7, 36, 18.5)]   # the diagonal 1007.1.1's distance is measured on
    if within is not None:                               # the building states whether a corridor is within a unit
        desc["building"] = {"corridors_within_dwelling_units": within}
    return desc


def outline(x0, y0, x1, y1) -> dict:
    """The story's outer and inner outlines, one rectangle (ft)."""
    return {"level": "L1", "outer": [list(p) for p in rect(x0, y0, x1, y1)],
            "inner": [list(p) for p in rect(x0 + 0.5, y0 + 0.5, x1 - 0.5, y1 - 0.5)]}


def reached(desc) -> dict:
    out = measure(desc)
    return {p["id"]: p["more"].get(EXITS_REACHED) for p in out["parts"]["space"]}


def test_bedrooms_off_a_corridor_with_an_exit_at_each_end_reach_two():
    got = reached(corridor())
    for b in ("b0", "b1", "b2"):
        assert got[b]["two"] is True and got[b]["doors"] == {f"e{b[1]}": ["x", "y"]}, got[b]


def test_a_wall_across_the_corridor_leaves_each_bedroom_one_exit():
    """Two exits on the story, but each half of the corridor reaches one: access to only one exit, never two."""
    got = reached(corridor(split=True))
    for b in ("b0", "b1", "b2"):
        assert got[b]["two"] is False and "reaches one exit" in got[b]["why"], got[b]


def test_one_exit_on_the_story_is_never_two():
    got = reached(corridor(exits=("x",)))
    assert all(got[b]["two"] is False for b in ("b0", "b1", "b2")), got


@pytest.mark.parametrize("how", ["passage", "bedroom_exit"])
def test_a_passage_out_or_a_door_of_its_own_that_is_an_exit_is_not_worked_out(how):
    got = reached(corridor(**{how: True}))
    b = "b0" if how == "passage" else "b1"
    assert got[b]["two"] is False and got[b]["why"], got[b]


def test_a_bedroom_through_a_living_room_reaches_two_through_it():
    """A bedroom opening only into a living room routes may cross, which opens into the corridor (a unit's bedroom):
    its routes run on through the living room to both exits; the living room, crossed by routes, isn't worked out
    (not a sleeping room either)."""
    out = measure(corridor(served=True))
    b1 = next(p for p in out["parts"]["space"] if p["id"] == "b1")
    got = b1["more"][EXITS_REACHED]
    assert got["two"] is True and got["doors"] == {"i1": ["x", "y"]}, got
    l1 = next(p for p in out["parts"]["space"] if p["id"] == "l1")
    assert EXITS_REACHED not in l1["more"]


def test_the_walk_two_only_where_every_way_out_reaches_two_distinct_exits():
    """Every mix of the story's exits (none, west, east, both), a wall across the corridor or not, and the middle
    bedroom served through a living room or not: a bedroom is two exactly where its half of the corridor holds both
    exits (an oracle from the layout, written apart from the routes)."""
    seen = set()
    for exits, split, served in itertools.product([(), ("x",), ("y",), ("x", "y")], (False, True), (False, True)):
        got = reached(corridor(split=split, exits=exits, served=served))
        for i in range(3):
            west = not split or i < 2                    # b0, b1 on the west half when split; b2 on the east
            east = not split or i == 2
            want = ("x" in exits and west) + ("y" in exits and east) >= 2
            g = got[f"b{i}"] or {"two": False}             # no exit on the story: its routes aren't measured
            assert g["two"] is want, (exits, split, served, i, g)
            seen.add(want)
    assert seen == {True, False}


def test_an_exit_reached_only_through_another_units_room_never_counts():
    """1016.2.1: no route through an adjacent dwelling unit. The corridor cut in two (b0's half reaches exit x only),
    and a neighbour's living room, which routes may cross (marked pass-through), opening into both halves: its routes
    reach exit y through it, but that room is another space's, so b0 still reaches one exit. Two units joined by a
    door (a lock-off), each with its own door to the corridor, aren't worked out (two ways out of one space)."""
    desc = corridor(split=True)
    desc["rooms"].append(room("nb", rect(12, -12, 24, -7), use="other", lockable=False, pass_through=True))
    desc["doors"] += [door("n1", (14, -6.75), (1, 0), ("nb", "c")), door("n2", (21, -6.75), (1, 0), ("nb", "c2"))]
    out = measure(desc)
    story = out["parts"]["story"][0]
    assert story["measures"]["egress_travel_distance"] > 0           # the routes walk through nb (they reach y)
    got = {p["id"]: p["more"].get(EXITS_REACHED) for p in out["parts"]["space"]}
    assert got["b0"]["two"] is False and got["b0"]["doors"] == {"e0": ["x"]}, got["b0"]
    # a lock-off: b0 and b1 joined by a door, each with its own door to the whole corridor
    desc = corridor()
    desc["doors"].append(door("j", (11.75, 5), (0, 1), ("b0", "b1")))
    got = reached(desc)
    assert got["b0"]["two"] is False and "2 ways out" in got["b0"]["why"], got["b0"]


# --- review round 1 (PR 3): each finding's pin ----------------------------------------------------------------------

@pytest.mark.parametrize("within", [None, True, False])
def test_a_corridor_is_shared_only_where_the_building_states_none_is_within_a_unit(within):
    """A neighbour's own hall marked a corridor, with its own exit door, off a public corridor with one exit: unless
    the building states no corridor is within a dwelling unit, that hall may be inside the neighbour's unit, so its
    exit never counts (1016.2.1); and with no such statement no corridor is crossed at all (not two)."""
    desc = corridor(exits=("x",), within=within)
    desc["rooms"].append(room("ah", rect(12, -12, 34, -7), use="corridor", pass_through=True))
    desc["doors"] += [door("aentry", (14, -6.75), (1, 0), ("ah", "c")),     # its back door far enough from x to be a
                      door("aback", (32, -12.25), (1, 0), ("ah", "outside"), exit_id="z")]   # second exit (1007.1.1)
    desc["story_outlines"] = [outline(-0.5, -12.5, 36, 18.5)]
    got = reached(desc)
    for b in ("b0", "b1", "b2"):
        if within is False:                              # stated: the hall is shared, its exit door one of two
            assert got[b]["two"] is True and got[b]["doors"] == {f"e{b[1]}": ["x", "z"]}, got[b]
        else:
            assert got[b]["two"] is False and "states none is within a dwelling unit" in got[b]["why"], got[b]
    assert reached(corridor(within=None))["b0"]["two"] is False         # the plain corridor: not stated, not two


@pytest.mark.parametrize("how", ["no_door_out", "door_out_unmarked", "door_out_marked"])
def test_a_stair_entered_on_the_level_it_discharges_is_no_second_exit_unless_its_own_door_out_is_marked(how):
    """A stair enclosure off a corridor whose only exit door to outside is the front door: on that level the stair
    may discharge back through the corridor (1028.1), so its door is no second exit there, nor where its own door out
    isn't marked an exterior exit door; marked, it is one (`_egress_sides`' own test)."""
    desc = corridor(exits=("x",))
    desc["rooms"].append(room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True))
    desc["story_outlines"] = [outline(-0.5, -7, 45, 18.5)]   # the stair inside the story's outline
    desc["doors"].append(door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"))
    if how != "no_door_out":
        desc["doors"].append(door("So", (44.25, -3.5), (0, 1), ("S", "outside"),
                                  **({"exit_id": "S"} if how == "door_out_marked" else {})))
    got = reached(desc)
    if how == "door_out_marked":
        assert got["b0"]["two"] is True and got["b0"]["doors"] == {"e0": ["S", "x"]}, got["b0"]
    else:
        assert got["b0"]["two"] is False and "no door out of its own marked an exterior exit door" in got["b0"]["why"]


def test_an_exit_not_counted_says_its_own_reason():
    """Review round 2 (PR 3): every exit left out was said to be a stair on its discharge level; a horizontal exit
    says it is one."""
    desc = corridor(split=True)
    desc["doors"].append(door("hx", (17.75, -3.5), (0, 1), ("c", "c2"), exit_id="H", kind="horizontal_exit"))
    got = reached(desc)["b0"]
    assert got["two"] is False and "H: a horizontal exit, not counted here" in got["why"], got
    assert "a stair or passageway" not in got["why"]


# --- merge review of #240: two exits count only where they are separate and distinct (BCNYS 1007.1.1) ---------------

def side_by_side():
    """The corridor with its two exterior exit doors 3 ft apart on its west wall (x and x2, both at discharge)."""
    d = corridor(exits=("x",))
    d["doors"][0]["plan"].update(clear_width=2.5, centre=[-0.25, -5.0])
    d["doors"].append(door("dx2", (-0.25, -2.0), (0, 1), ("c", "outside"), exit_id="x2", width=2.5))
    return d


def test_each_room_says_how_far_apart_the_exits_it_reaches_are():
    """BCNYS 1007.1.1 (p.318) places two exits "a distance apart equal to not less than one-half of the length of the
    maximum overall diagonal dimension of the building or area to be served" (one-third sprinklered, exception 2):
    the routes give each room's own figure, its exits' distance (straight.py: nearest edges) over the story's outer
    diagonal, and the law's rule decides (design_checker/escape_openings.py). The corridor's end exits: about 35 ft of
    a 44.5 ft diagonal. Two doors 3 ft apart (a false pass before the merge review, as two exits): under a tenth."""
    for got in (g for g in reached(corridor()).values() if g is not None):
        assert got["two"] is True and 0.75 < got["remoteness_ratio"] < 0.85, got
    for got in (g for g in reached(side_by_side()).values() if g is not None):
        assert got["two"] is True and got["remoteness_ratio"] < 0.1, got


def test_no_story_outline_leaves_the_exits_not_shown_apart():
    """The diagonal not measured: 1007.1.1's distance isn't known, so never two (a wrong two sets aside 1031.2's
    escape opening)."""
    d = corridor()
    d["story_outlines"] = []
    for got in (g for g in reached(d).values() if g is not None):
        assert got["two"] is False and "diagonal isn't measured" in got["why"], got


@pytest.mark.parametrize("join", ["passage", "door", "adjoining"])
def test_two_exit_stair_rooms_joined_to_each_other_are_one_exit(join):
    """BCNYS 1007.1.1 (p.318): "Interlocking or scissor stairways shall be counted as one exit stairway": two exit
    enclosures that open into each other (a passage or a door between them), or that adjoin with only a wall between
    (the usual drawing of a scissor stair), are one exit, so the bedrooms reaching only them don't reach two (an upper
    story: no door to outside)."""
    d = corridor(exits=())
    d["story_outlines"] = [outline(-0.5, -7, 44.5, 18.5)]
    d["rooms"] += [room("S1", rect(36, -6.5, 44, -3.6), use="other", lockable=True),
                   room("S2", rect(36, -3.4, 44, -0.5), use="other", lockable=True)]
    d["doors"] += [door("d1", (35.75, -5), (0, 1), ("c", "S1"), exit_id="S1", kind="exit_enclosure", width=2.5),
                   door("d2", (35.75, -2), (0, 1), ("c", "S2"), exit_id="S2", kind="exit_enclosure", width=2.5)]
    if join == "passage":
        d["passages"].append({"rooms": ["S1", "S2"], "line": [[36, -3.5], [44, -3.5]]})
        d["rooms"][-2]["floor"] = [list(p) for p in rect(36, -6.5, 44, -3.5)]
        d["rooms"][-1]["floor"] = [list(p) for p in rect(36, -3.5, 44, -0.5)]
    elif join == "door":
        d["doors"].append(door("d12", (40, -3.5), (1, 0), ("S1", "S2"), thickness=0.2))
    # adjoining: a wall between them and no way through, a scissor stair drawn as two rooms
    for b, got in reached(d).items():
        if got is None:
            continue
        assert got["two"] is False and "one exit" in got["why"], (b, got)


def test_a_scissor_stair_and_a_third_exit_are_measured_from_the_stairs_nearest_door():
    """Fix review (a false pass): two adjoining stair rooms S1|S2 are one exit (1007.1.1), so with a third exit X the
    pair is X and that one stair, measured from its door nearest X (S1's, 3 ft), never from S2's far door: about a
    twentieth of the diagonal, not the half 1007.1.1 asks."""
    d = corridor(exits=())                                   # an upper story, no door to outside
    d["rooms"] += [room("S1", rect(0, -15, 17.5, -7), use="other", lockable=True),
                   room("S2", rect(17.7, -15, 35.5, -7), use="other", lockable=True),
                   room("X", rect(-9, -4, -0.5, 5), use="other", lockable=True)]
    d["doors"] += [door("d1", (2, -6.75), (1, 0), ("c", "S1"), exit_id="S1", kind="exit_enclosure", width=2.5),
                   door("d2", (33, -6.75), (1, 0), ("c", "S2"), exit_id="S2", kind="exit_enclosure", width=2.5),
                   door("dX", (-0.25, -2), (0, 1), ("c", "X"), exit_id="X", kind="exit_enclosure", width=2.5)]
    d["story_outlines"] = [outline(-9.5, -15.5, 36, 18.5)]
    for got in (g for g in reached(d).values() if g is not None):
        assert got["two"] is True and got["remoteness_ratio"] < 0.1, got


def test_an_outline_that_doesnt_hold_the_story_never_shows_exits_apart():
    """Fix review: an outer outline smaller than the story (a wing, a slip) would shrink the diagonal and make close
    exits look apart: not two."""
    d = side_by_side()
    d["story_outlines"] = [outline(0, -7, 10, 0)]
    for got in (g for g in reached(d).values() if g is not None):
        assert got["two"] is False and "doesn't hold all of it" in got["why"], got


def test_the_rooms_figure_is_its_worst_doors():
    """Every way out of the room must reach two exits placed apart: with one door reaching the corridor's far exits
    and another reaching only a close pair, the room's ratio is the close pair's."""
    from model_measurement.routes import _apart, _is_exit
    from routes_layouts import story
    d = side_by_side()
    d["doors"].append(door("dy", (35.75, -3.5), (0, 1), ("c", "outside"), exit_id="y"))
    s = story(d)
    exits = {r for r in s.rooms if _is_exit(s, r)}
    links = [tuple(x.sides) for x in s.doors.values()]
    _, far = _apart(s, exits, links, {"e0": ["x", "y"]})
    _, both = _apart(s, exits, links, {"e0": ["x", "y"], "e1": ["x", "x2"]})
    assert far > 0.75 and both < 0.1, (far, both)


def test_an_outline_a_few_inches_short_of_the_walls_never_shows_exits_apart():
    """Confirming review: with the east exit moved onto the south wall the exits are 0.484 of the true diagonal apart
    (under 1007.1.1's half); an outer outline drawn about 5 in short of the rooms (11 in inside the walls' outer faces,
    so the exit doors' openings stick out) would make it 0.515. The outline must hold every room and exit door to
    within half an inch, so it is refused: not two."""
    d = corridor()
    next(x for x in d["doors"] if x["id"] == "dy")["plan"].update(centre=[23.0, -6.75], along=[1, 0])
    assert all(g["remoteness_ratio"] < 0.5 for g in reached(d).values() if g is not None)
    d["story_outlines"] = [outline(0.45, -6.05, 35.05, 17.55)]
    for got in (g for g in reached(d).values() if g is not None):
        assert got["two"] is False and "doesn't hold all of it" in got["why"], got


def upper_story_bedroom(outer):
    """main's upper story (test_routes_straight_areas.upper_story: a corridor 0 to 60 by 0 to 20 ft, exit stairs S1 0 to
    10 and S2 36.5 to 46.5 north of it, inner outline 0 to 60 by 0 to 28) with a bedroom b (50 to 60) off the corridor,
    the building stating no corridor is within a dwelling unit; `outer` is the story's outer outline."""
    rooms = [room("c", rect(0, 0, 60, 20), use="corridor", pass_through=True),
             room("S1", rect(0, 20.5, 10, 28), use="other", lockable=True),
             room("S2", rect(36.5, 20.5, 46.5, 28), use="other", lockable=True),
             room("b", rect(50, 20.5, 60, 28), use="other", lockable=True, sleeping=True)]
    doors = [door("a", (5, 20.25), (1, 0), ("c", "S1"), exit_id="S1", kind="exit_enclosure"),
             door("bb", (41.5, 20.25), (1, 0), ("c", "S2"), exit_id="S2", kind="exit_enclosure"),
             door("e", (55, 20.25), (1, 0), ("b", "c"))]
    d = description(rooms, doors)
    d["story_outlines"] = [{"level": "L1", "outer": [list(p) for p in outer], "inner": [list(p) for p in rect(0, 0, 60, 28)]}]
    d["building"] = {"corridors_within_dwelling_units": False}
    return d


def test_an_outline_at_the_walls_inside_faces_never_shows_the_rooms_exits_apart():
    """Merge of #240 with #281 (merge review): the room's ratio is held to the same outlines as the story's
    (straight.held). Its two stairs are 0.496 of the true diagonal apart (under 1007.1.1's half); an outer outline drawn
    at the walls' inside faces holds every room and stair door but is a wall short at each end, which made it 0.506 and
    the room "two" (so 1031.2 item 1 asked no escape opening of it, a false pass): now not two, with the story's reason."""
    true = reached(upper_story_bedroom(rect(-0.5, -0.5, 60.5, 28.5)))["b"]
    assert true["two"] is True and true["remoteness_ratio"] < 0.5, true
    got = reached(upper_story_bedroom(rect(0, 0, 60, 28)))["b"]
    assert got["two"] is False and "isn't at least 3.5 in outside its inner one" in got["why"], got


def test_a_stairs_door_out_marked_with_its_own_id_is_the_same_exit_as_its_enclosure():
    """A skeptic on the untraced-stair fix (a false pass on main): the Revit reader gives a marked door out its own exit
    id, so the four-unit eval's Level 1, its two stairs' doors out marked, counted 4 exits (enclosure and door out each)
    for the three- and four-exit rules. A stair's door straight outside is its discharge, the same exit: 2."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    d = build.interior_of()
    for x in d["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x["exit_kind"], x["exit_id"] = "exterior_at_discharge", x["id"]   # as Revit sends it: the door's own
    stories = {s["id"]: s for s in measure(d)["parts"]["story"]}
    assert stories["L1"]["measures"]["story_exit_count"] == 2

    swapped = build.interior_of()                       # marked as the other stair's: the drawing and mark disagree
    for x in swapped["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x["exit_kind"], x["exit_id"] = "exterior_at_discharge", "L1SE" if x["id"] == "L1WO" else "L1SW"
    stories = {s["id"]: s for s in measure(swapped)["parts"]["story"]}
    assert "story_exit_count" not in stories["L1"]["measures"]
    assert "another exit's" in stories["L1"]["not_measured"]["story_exit_count"]


def test_a_vestibules_door_out_and_a_stair_into_a_passageway_are_no_extra_exits():
    """Skeptics on #352 (each a false pass on main, for the three- and four-exit rules and remoteness): a stair going
    outside through a vestibule (a room opening only into the stair) counted the vestibule's door out as an extra exit;
    a stair opening into an exit passageway with its own door out counted as two. Each is one exit."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    d = build.interior_of()                               # the four-unit: west stair's door out through a vestibule
    for x in d["doors"]:
        if x["id"] == "L1WO":
            x.update(sides=["L1V", "outside"], exit_kind="exterior_at_discharge", exit_id="L1WO")
            x["plan"]["centre"] = [-4.25, 15]
        if x["id"] == "L1EO":
            x["exit_kind"], x["exit_id"] = "exterior_at_discharge", "L1EO"
    sw = next(r for r in d["rooms"] if r["id"] == "L1SW")
    xs = [p[0] for p in sw["floor"]]; ys = [p[1] for p in sw["floor"]]
    d["rooms"].append({**sw, "id": "L1V", "name": "Vestibule", "use": "lobby", "lockable": False, "floor": [[min(xs) - 4, min(ys)], [min(xs) - 0.5, min(ys)],
                                                                          [min(xs) - 0.5, max(ys)], [min(xs) - 4, max(ys)]]})
    d["doors"].append({**next(x for x in d["doors"] if x["id"] == "L1EO"), "id": "L1VS", "name": "vestibule door",
                       "sides": ["L1V", "L1SW"], "plan": {**next(x for x in d["doors"] if x["id"] == "L1EO")["plan"],
                                                          "centre": [min(xs) - 0.25, 15]}})
    d["doors"][-1].pop("exit_kind", None), d["doors"][-1].pop("exit_id", None)
    from model_measurement.routes.floor import read
    story = read(d).stories["L1"]
    assert not story.stops, story.stops
    assert {x.exit_id for x in story.doors.values() if x.exit_kind} == {"L1SW", "L1SE"}
    into = corridor(exits=("x",))                        # a stair S off the corridor opening into a passageway P
    into["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                      room("P", rect(44.5, -6.5, 60, -0.5), use="other", lockable=True)]
    into["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                      door("dP", (44.25, -3.5), (0, 1), ("S", "P"), exit_id="P", kind="exit_passageway"),
                      door("Po", (60.25, -3.5), (0, 1), ("P", "outside"), exit_id="Pout")]
    into["story_outlines"] = [outline(-0.5, -7, 61, 18.5)]
    story = read(into).stories["L1"]
    assert not story.stops, story.stops
    assert len({story.exit_alias.get(x.exit_id, x.exit_id) for x in story.doors.values() if x.exit_kind}) == 2   # x,
    (sp,) = measure(into)["parts"]["story"]                                     # and the two joined: and the
    assert sp["measures"]["story_exit_count"] == 2 and "common_path_of_travel" not in sp["measures"]   # common path
    (c,) = [x for x in measure(into)["parts"]["corridor"] if x["id"] == "c"]          # and the dead ends withheld
    assert "corridor_dead_end_length" not in c["measures"] and "S" in c["not_measured"]["corridor_dead_end_length"]
    # withheld (a skeptic: its pairs of exits read the joined rooms as two)
    mark = corridor(exits=("x",))                        # marked as another door's (the front door's, x)
    mark["rooms"].append(room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True))
    mark["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                      door("So", (44.25, -3.5), (0, 1), ("S", "outside"), exit_id="x")]
    mark["story_outlines"] = [outline(-0.5, -7, 45, 18.5)]
    (story,) = measure(mark)["parts"]["story"]
    assert "story_exit_count" not in story["measures"] and "another exit's" in story["not_measured"]["story_exit_count"]


def test_round_2_two_vestibules_two_doors_out_and_a_vestibule_into_a_passageway_are_no_extra_exits():
    """Overcounts round 2 (a skeptic; each a false pass on main): a stair out through two vestibules in a row, a
    vestibule with two doors out, and a stair through a vestibule into an exit passageway each counted 3 or 4 exits.
    Each is one exit with the stair: with the front door x, two on the story."""
    from model_measurement.routes.floor import read

    def stair_and(rooms, doors, wide=61):
        d = corridor(exits=("x",))
        d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True)] + [
            room(i, rect(x0, -6.5, x0 + 7.5, -0.5), use="other" if i == "P" else "closet" if i == "K" else "lobby",
                 lockable=i in ("P", "K")) for i, x0 in rooms]
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure")] + doors
        d["story_outlines"] = [outline(-0.5, -7, wide, 18.5)]
        story = read(d).stories["L1"]
        assert not story.stops, story.stops
        return len({story.exit_alias.get(x.exit_id, x.exit_id) for x in story.doors.values() if x.exit_kind})
    assert stair_and([("V1", 44.5), ("V2", 52.5)],
                     [door("s1", (44.25, -3.5), (0, 1), ("S", "V1")), door("v12", (52.25, -3.5), (0, 1), ("V1", "V2")),
                      door("vo", (60.25, -3.5), (0, 1), ("V2", "outside"), exit_id="vo")]) == 2
    assert stair_and([("V", 44.5)],
                     [door("s1", (44.25, -3.5), (0, 1), ("S", "V")),
                      door("o1", (52.25, -2), (0, 1), ("V", "outside"), exit_id="o1"),
                      door("o2", (52.25, -5), (0, 1), ("V", "outside"), exit_id="o2")]) == 2
    assert stair_and([("V", 44.5), ("P", 52.5)],
                     [door("s1", (44.25, -3.5), (0, 1), ("S", "V")),
                      door("vp", (52.25, -3.5), (0, 1), ("V", "P"), exit_id="P", kind="exit_passageway"),
                      door("po", (60.25, -3.5), (0, 1), ("P", "outside"), exit_id="po")]) == 2
    # round 3 (a skeptic): three in a row, a closet off the vestibule, the stair with its own door out beside one
    assert stair_and([("V1", 44.5), ("V2", 52.5), ("V3", 60.5)],
                     [door("s1", (44.25, -3.5), (0, 1), ("S", "V1")), door("v12", (52.25, -3.5), (0, 1), ("V1", "V2")),
                      door("v23", (60.25, -3.5), (0, 1), ("V2", "V3")),
                      door("vo", (68.25, -3.5), (0, 1), ("V3", "outside"), exit_id="vo")], wide=69) == 2
    assert stair_and([("V", 44.5), ("K", 52.5)],
                     [door("s1", (44.25, -3.5), (0, 1), ("S", "V")), door("vk", (52.25, -3.5), (0, 1), ("V", "K")),
                      door("vo", (48, -6.75), (1, 0), ("V", "outside"), exit_id="vo")]) == 2
    assert stair_and([("V", 44.5)],
                     [door("so", (40, -6.75), (1, 0), ("S", "outside"), exit_id="so",
                           kind="exterior_at_discharge"),
                      door("s1", (44.25, -3.5), (0, 1), ("S", "V")),
                      door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]) == 2


def test_round_3_joined_exits_withhold_a_dead_ends_two_readings():
    """Overcounts round 3 (a skeptic): with the exit rooms joined, a dead end given as two readings (open question 7:
    a door into a room with another way out) kept both (19.5 and 3.5 ft, a pass under 20 for Group B): its readings
    are withheld with its value. Stairs S1 and S2 joined by passageway P; a 15 ft branch c2 off the corridor; a room X
    off c2 with its own door out."""
    rooms = [room("c", rect(0, 0, 60, 8)), room("c2", rect(26, 8.5, 34, 23.5)),
             room("X", rect(34.5, 8.5, 50, 23.5), use="other", lockable=True),
             room("S1", rect(-10, 0, -0.5, 8), use="other", lockable=True),
             room("S2", rect(60.5, 0, 70, 8), use="other", lockable=True),
             room("P", rect(-10, -8, 70, -0.5), use="other", lockable=True)]
    doors = [door("cc", (30, 8.25), (1, 0), ("c", "c2")), door("x1", (34.25, 20), (0, 1), ("c2", "X"), swings_into="X"),
             door("x2", (42, 23.75), (1, 0), ("X", "outside"), exit_id="XO"),
             door("e1", (-0.25, 4), (0, 1), ("c", "S1"), exit_id="S1", kind="exit_enclosure"),
             door("e2", (60.25, 4), (0, 1), ("c", "S2"), exit_id="S2", kind="exit_enclosure"),
             door("po", (30, -8.25), (1, 0), ("P", "outside"), exit_id="P"),
             door("p1", (-5, -0.25), (1, 0), ("S1", "P"), exit_id="P", kind="exit_passageway"),
             door("p2", (65, -0.25), (1, 0), ("S2", "P"), exit_id="P", kind="exit_passageway")]
    d = description(rooms, doors)
    d["story_outlines"] = [outline(-10.5, -8.5, 70.5, 24.5)]
    (c2,) = [p for p in measure(d)["parts"]["corridor"] if p["id"] == "c2"]
    assert "corridor_dead_end_length" not in c2["measures"]
    assert "corridor_dead_end_length" not in (c2.get("readings") or {})
    assert "joined" in c2["not_measured"]["corridor_dead_end_length"]


def test_round_4_a_vestibules_marked_door_into_the_stair_is_no_extra_exit():
    """Overcounts round 4 (a skeptic): the format marks every door into a stair, the vestibule's too (the Revit reader
    gives none an id otherwise), and a marked stair-to-vestibule door made the vestibule's door out a second exit (3,
    a remoteness ratio of 0.39 read as 0.66). Behind is read from the rooms (a way through or a closet), never from
    the marks: the same counts, marked or not."""
    from model_measurement.routes.floor import read

    def count(rooms, doors):
        d = corridor(exits=("x",))
        d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True)] + [
            room(i, rect(x0, -6.5, x0 + 7.5, -0.5), use="closet" if i == "K" else "lobby", lockable=i == "K")
            for i, x0 in rooms]
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure")] + doors
        d["story_outlines"] = [outline(-0.5, -7, 69, 18.5)]
        story = read(d).stories["L1"]
        assert not story.stops, story.stops
        return len({story.exit_alias.get(x.exit_id, x.exit_id) for x in story.doors.values() if x.exit_kind})
    s1 = door("s1", (44.25, -3.5), (0, 1), ("S", "V1"), exit_id="S", kind="exit_enclosure")
    assert count([("V1", 44.5), ("V2", 52.5)],
                 [s1, door("v12", (52.25, -3.5), (0, 1), ("V1", "V2")),
                  door("vo", (60.25, -3.5), (0, 1), ("V2", "outside"), exit_id="vo")]) == 2
    assert count([("V1", 44.5), ("K", 52.5)],
                 [s1, door("vk", (52.25, -3.5), (0, 1), ("V1", "K")),
                  door("vo", (48, -6.75), (1, 0), ("V1", "outside"), exit_id="vo")]) == 2
    assert count([("V1", 44.5)],
                 [s1, door("o1", (52.25, -2), (0, 1), ("V1", "outside"), exit_id="o1"),
                  door("o2", (52.25, -5), (0, 1), ("V1", "outside"), exit_id="o2")]) == 2


def test_round_4_an_unmarked_stair_door_out_and_a_vestibule_into_a_passageway_are_no_extra_exits():
    """Overcounts round 4 (skeptic B): a stair's unmarked door to outside (a way in, perhaps) was read as its own door
    out, so a second stair through the same vestibule stayed apart (3 exits where 2); and a vestibule with a door out
    and a door into an exit passageway with its own kept the stair and the passageway apart (4 where 2)."""
    from model_measurement.routes.floor import read

    def count(rooms, doors, low=-7):
        d = corridor(exits=("x",))
        d["rooms"] += rooms
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure")] + doors
        d["story_outlines"] = [outline(-0.5, low, 61, 18.5)]
        story = read(d).stories["L1"]
        assert not story.stops, story.stops
        return len({story.exit_alias.get(x.exit_id, x.exit_id) for x in story.doors.values() if x.exit_kind})
    S = room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True)
    V = room("V", rect(44.5, -6.5, 52, -0.5), use="lobby")
    assert count([S, V, room("P", rect(52.5, -6.5, 60, -0.5), use="corridor")],
                 [door("s1", (44.25, -3.5), (0, 1), ("S", "V")),
                  door("vo", (48, -6.75), (1, 0), ("V", "outside"), exit_id="vo"),
                  door("vp", (52.25, -3.5), (0, 1), ("V", "P"), exit_id="P", kind="exit_passageway"),
                  door("po", (60.25, -3.5), (0, 1), ("P", "outside"), exit_id="po")]) == 2
    assert count([S, V, room("S2", rect(52.5, -6.5, 60, -0.5), use="other", lockable=True),
                  room("c3", rect(0, -14, 60, -7), use="corridor", pass_through=True)],
                 [door("cc", (10, -6.75), (1, 0), ("c", "c3")),
                  door("e9", (56, -6.75), (1, 0), ("c3", "S2"), exit_id="S2", kind="exit_enclosure"),
                  door("s1", (44.25, -3.5), (0, 1), ("S", "V")), door("s2", (52.25, -3.5), (0, 1), ("V", "S2")),
                  door("vo", (48, -0.25), (1, 0), ("V", "outside"), exit_id="vo"),
                  door("so", (40, -0.25), (1, 0), ("S", "outside"))], low=-14.5) == 2


def test_confirming_a_vestibule_beyond_a_passageway_the_stair_opens_into_is_no_extra_exit():
    """The overcounts confirming skeptic: the corridor opens into stair S, S into passageway P, P into a lobby V with
    a door out; only S bordered the corridor's rooms, only P V's, so V was never read as behind (3 exits where 2; a
    remoteness ratio of 0.66 read where 0.39 is real). The exit rooms already joined are one in that test."""
    from model_measurement.routes.floor import read
    d = corridor(exits=("x",))
    d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                   room("P", rect(44.5, -6.5, 52, -0.5), use="other", lockable=True),
                   room("V", rect(52.5, -6.5, 60, -0.5), use="lobby")]
    d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                   door("sp", (44.25, -3.5), (0, 1), ("S", "P"), exit_id="P", kind="exit_passageway"),
                   door("pv", (52.25, -3.5), (0, 1), ("P", "V"), exit_id="P", kind="exit_passageway"),
                   door("vo", (60.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]
    d["story_outlines"] = [outline(-0.5, -7, 61, 18.5)]
    story = read(d).stories["L1"]
    assert not story.stops, story.stops
    assert len({story.exit_alias.get(x.exit_id, x.exit_id) for x in story.doors.values() if x.exit_kind}) == 2


def test_each_area_of_the_story_counts_the_exits_it_reaches_and_areas_that_differ_need_review():
    """BCNYS 1006.3.3: "all spaces located on a story ... shall have access to the required number of separate and
    distinct exits". The coordinator, and its skeptic: a room with no use (or an office's) opening inside only into a
    stair the corridor reaches too, with a door out of its own, counted a third exit (on main): its door out is no exit
    of the corridor's. Each area (rooms joined through rooms a route may cross, never through an exit room) counts its
    own; where areas reach different exits, whether each space reaches enough is a person's check (1006.2.1 allows
    some spaces one exit), never the story's count. A lobby so placed is the stair's vestibule: 2, measured. A bedroom
    off the corridor with its own door out is an end of the corridor's area, its door none of the corridor's: 1, never
    2 (the skeptic's false pass, on main too)."""
    def story(rooms, doors, exits=("x",), wide=53, **k):
        d = corridor(exits=exits, **k)
        d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True)] + rooms
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure")] + doors
        d["story_outlines"] = [outline(-0.5, -7, wide, 18.5)]
        (sp,) = measure(d)["parts"]["story"]
        return sp
    behind = [door("sv", (44.25, -3.5), (0, 1), ("S", "V"), exit_id="S", kind="exit_enclosure"),
              door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]
    for use in (None, "other", "workroom"):
        sp = story([room("V", rect(44.5, -6.5, 52, -0.5), use=use, lockable=True)], behind)
        assert sp["measures"]["story_exit_count"] == 2, use      # each area 2 (the corridor x and S, V vo and S)
        assert "reach different exits" in sp["not_measured"]["exit_remoteness_ratio"], use
    sp = story([room("V", rect(44.5, -6.5, 52, -0.5), use="lobby")], behind)
    assert sp["measures"]["story_exit_count"] == 2 and "exit_remoteness_ratio" in sp["measures"]
    d = corridor(exits=("x",), bedroom_exit=True)
    (sp,) = measure(d)["parts"]["story"]
    assert sp["measures"]["story_exit_count"] == 1


def test_areas_round_3_end_rooms_in_a_chain_a_lobby_not_stated_crossable_and_areas_of_equal_counts():
    """The skeptic, round 3: an en-suite bath behind a bedroom (or a bedroom in a unit drawn as one lockable room)
    became an area of its own with no exit, sending ordinary floors to review: a chain of end rooms is the end of the
    area it opens toward. A lobby holding the front door, between the corridor and the stair, its pass-through not
    stated, read 1 (a fail on missing data): not known. Areas reaching the same number of exits by different ones
    count it. A room with no door at all is an area reaching nothing (it was never seen: 2 measured)."""
    d = corridor()
    d["rooms"].append(room("ba", rect(0, 10.5, 11.5, 18), use="other", lockable=True))
    d["doors"].append(door("bb", (5, 10.25), (1, 0), ("b0", "ba")))
    (sp,) = measure(d)["parts"]["story"]
    assert sp["measures"]["story_exit_count"] == 2
    for pt, want in ((True, 2), (None, None)):
        d = corridor(exits=())
        d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                       room("L", rect(28, -14, 44, -7), use="lobby", lockable=False, pass_through=pt)]
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                       door("cL", (32, -6.75), (1, 0), ("c", "L")),
                       door("sL", (40, -6.75), (1, 0), ("S", "L"), exit_id="S", kind="exit_enclosure"),
                       door("Lo", (44.25, -10), (0, 1), ("L", "outside"), exit_id="Lo")]
        d["story_outlines"] = [outline(-0.5, -14.5, 53, 18.5)]
        (sp,) = measure(d)["parts"]["story"]
        assert sp["measures"].get("story_exit_count") == want, (pt, sp["not_measured"].get("story_exit_count"))
    d = corridor(exits=("x",))
    d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                   room("V", rect(44.5, -6.5, 52, -0.5), use="other", lockable=True)]
    d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                   door("sv", (44.25, -3.5), (0, 1), ("S", "V"), exit_id="S", kind="exit_enclosure"),
                   door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]
    d["story_outlines"] = [outline(-0.5, -7, 53, 18.5)]
    (sp,) = measure(d)["parts"]["story"]
    assert sp["measures"]["story_exit_count"] == 2 and "exit_remoteness_ratio" not in sp["measures"]
    d = corridor()
    d["rooms"].append(room("O", rect(40, 0, 50, 10), use="other", lockable=True))
    d["story_outlines"] = [outline(-0.5, -7, 51, 18.5)]
    (sp,) = measure(d)["parts"]["story"]
    assert "story_exit_count" not in sp["measures"]


def test_areas_round_4_a_lobby_joining_two_halves_its_crossing_not_stated_is_not_known():
    """The skeptic, round 4: a lobby with no pass-through mark between a corridor's two halves (each with a front
    door) read 1 (each half 1): whether it joins them isn't stated, so the count isn't known; stated crossable, 2."""
    for pt, want in ((None, None), (True, 2)):
        rooms = [room("c1", rect(0, 0, 20, 6), use="corridor", pass_through=True),
                 room("L", rect(20.5, 0, 30, 6), use="lobby", lockable=False, pass_through=pt),
                 room("c2", rect(30.5, 0, 50, 6), use="corridor", pass_through=True),
                 room("b", rect(0, 6.5, 10, 16), use="other", lockable=True, sleeping=True),
                 room("b2", rect(40, 6.5, 50, 16), use="other", lockable=True, sleeping=True)]
        doors = [door("x", (-0.25, 3), (0, 1), ("c1", "outside"), exit_id="x"),
                 door("y", (50.25, 3), (0, 1), ("c2", "outside"), exit_id="y"),
                 door("d1", (20.25, 3), (0, 1), ("c1", "L")), door("d2", (30.25, 3), (0, 1), ("L", "c2")),
                 door("eb", (5, 6.25), (1, 0), ("b", "c1")), door("eb2", (45, 6.25), (1, 0), ("b2", "c2"))]
        d = description(rooms, doors)
        d["story_outlines"] = [outline(-0.5, -0.5, 50.5, 16.5)]
        (sp,) = measure(d)["parts"]["story"]
        assert sp["measures"].get("story_exit_count") == want, (pt, sp["not_measured"].get("story_exit_count"))
