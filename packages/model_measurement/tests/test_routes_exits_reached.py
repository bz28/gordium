"""Whether a sleeping room's occupants have access to two or more separate and distinct exits, from its routes
(model_measurement/routes `_exits_reached`, the space part's `more["exits_reached"]`), which BCNYS 1031.2 item 1 reads
("Group R-2 occupancies located in stories with only one exit or access to only one exit as permitted by Tables
1006.3.4(1) and 1006.3.4(2)", p.339): 1006.3 (p.295) "All spaces located on a story ... shall have access to the
required number of separate and distinct exits"; 202 COMMON PATH OF EGRESS TRAVEL (p.17) "to that point where the
occupants have separate and distinct access to two exits or exit access doorways".

A corridor with an exit at each end and bedrooms off it: every bedroom reaches both (two). A wall across the
corridor, or a bedroom whose way out reaches one exit only, or one with a passage out, or a door of its own that is
an exit: not two. A wrong "two" sets aside the escape opening 1031.2 asks, so every doubt is "not two"."""

import copy
import itertools
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).parent))
from routes_layouts import description, door, rect, room  # noqa: E402

from model_measurement.routes import EXITS_REACHED, measure  # noqa: E402
from model_measurement.routes.stops import Stop  # noqa: E402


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


def discharged(d, stairs):
    """The stairs `stairs` (room ids) drawn on a story below too (L0), each with its own exterior exit door at the
    level of exit discharge there: the upper story's stairs traced to their doors out (routes _discharging)."""
    d["levels"] = d["levels"] + [{"id": "L0", "name": "Level 0", "elevation": -10}]
    for r in [r for r in d["rooms"] if r["id"] in stairs]:
        d["rooms"].append({**r, "id": r["id"] + "_0", "name": r["id"] + "_0", "level": "L0"})
        x0, y0 = min(p[0] for p in r["floor"]), min(p[1] for p in r["floor"])
        y1 = max(p[1] for p in r["floor"])
        d["doors"].append(door(r["id"] + "_out", (x0 - 0.25, (y0 + y1) / 2), (0, 1), (r["id"] + "_0", "outside"),
                               exit_id=r["id"] + "_0", width=2.0, level="L0"))
        x1 = max(p[0] for p in r["floor"])                 # its run between the two levels, in its room on both
        d.setdefault("stairs", []).append({"id": r["id"] + "_run", "name": r["id"] + " run", "nosings": [
            [[x0 + 1, y0 + 1, -10 + 0.6 * k], [x1 - 1, y0 + 1, -10 + 0.6 * k]] for k in range(1, 16)]})
    d["all_levels"] = [dict(lv) for lv in d["levels"]]   # every level of the model, as Revit sends it
    return d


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
    assert got["b0"]["two"] is False, got["b0"]
    # its own common path needs review (its half of the corridor reaches one exit along it, so whether it is one dead
    # end isn't known: common_path.py, decision 5 amended 2026-11-29), so whether every point reaches a door out isn't
    # known either: still one exit, never two
    assert "whose dead ends aren't worked out" in got["b0"]["why"], got["b0"]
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
        assert got["b0"]["two"] is False and "no door out of its own (marked an exterior exit door" in got["b0"]["why"]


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
    for b, got in reached(discharged(d, ("S1", "S2"))).items():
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
    for got in (g for g in reached(discharged(d, ("S1", "S2", "X"))).values() if g is not None):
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
    _, far, separate = _apart(s, exits, links, {"e0": ["x", "y"]})
    _, both, separate_both = _apart(s, exits, links, {"e0": ["x", "y"], "e1": ["x", "x2"]})
    assert far > 0.75 and both < 0.1, (far, both)
    assert separate == 2 and separate_both == 2       # the fewest separate exits any door reaches (EBCNYS 804.5.1.1)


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
    true = reached(discharged(upper_story_bedroom(rect(-0.5, -0.5, 60.5, 28.5)), ("S1", "S2")))["b"]
    assert true["two"] is True and true["remoteness_ratio"] < 0.5, true
    got = reached(discharged(upper_story_bedroom(rect(0, 0, 60, 28)), ("S1", "S2")))["b"]
    assert got["two"] is False and "isn't at least 3.5 in outside its inner one" in got["why"], got


def test_a_stair_on_a_story_with_no_door_to_outside_counts_only_traced_to_its_door_out():
    """A false-pass risk on main (the coordinator, after 804.5.1.1's review): on a story with no door to outside, every
    stair counted as an exit, so a building with no door out at all, or a stair that stops on this story, gave its
    bedrooms two exits and set aside 1031.2's escape opening. Two stairs at the corridor's ends: drawn on the story
    below with their own exterior exit doors, they count (two); with one stair missing below, one exit; with none, no
    exit (BCNYS 1006.3.3: the required exits "maintained until arrival at the exit discharge or a public way")."""
    def upper():
        d = corridor(exits=())
        d["story_outlines"] = [outline(-9.5, -7, 45, 18.5)]
        d["rooms"] += [room("SW", rect(-9, -6.5, -0.5, -0.5), use="other", lockable=True),
                       room("SE", rect(36, -6.5, 44.5, -0.5), use="other", lockable=True)]
        d["doors"] += [door("dW", (-0.25, -3.5), (0, 1), ("c", "SW"), exit_id="SW", kind="exit_enclosure", width=2.5),
                       door("dE", (35.75, -3.5), (0, 1), ("c", "SE"), exit_id="SE", kind="exit_enclosure", width=2.5)]
        return d
    both = reached(discharged(upper(), ("SW", "SE")))
    assert both["b0"]["two"] is True and both["b0"]["doors"] == {"e0": ["SE", "SW"]}, both["b0"]
    one = reached(discharged(upper(), ("SW",)))
    assert one["b0"]["two"] is False and "not traced" in one["b0"]["why"], one["b0"]
    none = reached(upper())
    assert none["b0"]["two"] is False and "reaches no exit" in none["b0"]["why"], none["b0"]


def _upper_two_stairs():
    d = corridor(exits=())
    d["story_outlines"] = [outline(-9.5, -7, 45, 18.5)]
    d["rooms"] += [room("SW", rect(-9, -6.5, -0.5, -0.5), use="other", lockable=True),
                   room("SE", rect(36, -6.5, 44.5, -0.5), use="other", lockable=True)]
    d["doors"] += [door("dW", (-0.25, -3.5), (0, 1), ("c", "SW"), exit_id="SW", kind="exit_enclosure", width=2.5),
                   door("dE", (35.75, -3.5), (0, 1), ("c", "SE"), exit_id="SE", kind="exit_enclosure", width=2.5)]
    return d


def _below(d, rooms, doors):
    d["levels"] = d["levels"] + [{"id": "L0", "name": "L0", "elevation": -10}]
    for rid, shape, use in rooms:
        r = room(rid, shape, use=use, lockable=True)
        r["level"] = "L0"
        d["rooms"].append(r)
    d["doors"] += [door(did, c, along, sides, width=2.0, level="L0", **k) for did, c, along, sides, k in doors]
    d["all_levels"] = [dict(lv) for lv in d["levels"]]
    return d


def test_two_stairs_merging_before_discharge_or_landing_in_lobbies_are_never_two_exits():
    """A skeptic on the stair trace (each the same on main, where every stair counted): both stairs landing in one exit
    passageway with one door out are one exit (BCNYS 1006.3.3: the exits "maintained until arrival at the exit
    discharge"); lobbies (or corridors) shaped like the stairs, with doors out, are never the stairs' rooms (they may
    discharge through them, 1028.1); and a stair is never traced across a level with nothing drawn on it."""
    merged = _below(_upper_two_stairs(), [("P", rect(-9, -6.5, 44.5, -0.5), "other"),
                                          ("h0", rect(-9, 0, 44.5, 6), "corridor")],
                    [("hp", (10, -0.25), (1, 0), ("h0", "P"), {"exit_id": "P", "kind": "exit_passageway"}),
                     ("pout", (-9.25, -3.5), (0, 1), ("P", "outside"), {"exit_id": "P"})])
    merged["stairs"] = [{"id": f"run{k}", "name": "run", "nosings": [[[x, -6, -10 + 0.6 * n], [x + 6, -6, -10 + 0.6 * n]]
                                                                for n in range(1, 16)]} for k, x in ((0, -8), (1, 37))]
    got = reached(merged)["b0"]                              # (their runs into the passageway, round 4)
    assert got["two"] is False and "same door out" in got["why"], got
    for use in ("lobby", "corridor"):
        lobbies = _below(_upper_two_stairs(), [("LW", rect(-9, -6.5, -0.5, -0.5), use),
                                               ("LE", rect(36, -6.5, 44.5, -0.5), use)],
                         [("lwo", (-9.25, -3.5), (0, 1), ("LW", "outside"), {"exit_id": "LW"}),
                          ("leo", (44.75, -3.5), (0, 1), ("LE", "outside"), {"exit_id": "LE"})])
        assert reached(lobbies)["b0"]["two"] is False, use
    import copy
    skipped = discharged(_upper_two_stairs(), ("SW", "SE"))
    skipped["levels"][-1]["elevation"] = -20
    skipped["all_levels"] = copy.deepcopy(skipped["levels"]) + [{"id": "Lmid", "name": "Lmid", "elevation": -10}]
    assert reached(skipped)["b0"]["two"] is False
    assert reached(discharged(_upper_two_stairs(), ("SW", "SE")))["b0"]["two"] is True     # drawn: traced


def test_round_2_stairs_merging_above_two_doors_out_and_rooms_under_a_stair_that_arent_its_own():
    """Skeptic round 2 on the stair trace (each the same on main, where every stair counted). Both stairs landing in one
    exit enclosure M, which has its own door out and a second room with a door out below it, are one exit however many
    doors out M reaches (BCNYS 1006.3.3). And under the east stair on the discharge story, a closet, a kitchen, a
    bedroom or a room with no use given, each with an exterior exit door, isn't the stair's room: only the west stair
    is traced, one exit."""
    d = _below(_upper_two_stairs(), [("P", rect(-9, -6.5, 44.5, -0.5), "other"),
                                     ("h0", rect(-9, 0, 44.5, 6), "corridor")],
               [("hp", (10, -0.25), (1, 0), ("h0", "P"), {"exit_id": "P", "kind": "exit_passageway"}),
                ("pout", (-9.25, -3.5), (0, 1), ("P", "outside"), {"exit_id": "P"})])
    d["levels"] = d["levels"] + [{"id": "Lb", "name": "Lb", "elevation": -20}]
    pb = room("Pb", rect(-9, -6.5, 44.5, -0.5), use="other", lockable=True)
    pb["level"] = "Lb"
    d["rooms"].append(pb)
    d["doors"].append(door("pbo", (-9.25, -3.5), (0, 1), ("Pb", "outside"), width=2.0, level="Lb", exit_id="Pb"))
    got = reached(d)["b0"]
    assert got["two"] is False, got
    for use, more in (("closet", {}), ("kitchen", {}), ("other", {"sleeping": True}), (None, {})):
        under = discharged(_upper_two_stairs(), ("SW",))
        r = room("UE", rect(36, -6.5, 44.5, -0.5), use=use, lockable=True)
        r.update(more)
        r["level"] = "L0"
        under["rooms"].append(r)
        under["doors"].append(door("ueo", (44.75, -3.5), (0, 1), ("UE", "outside"), width=2.0, level="L0",
                                   exit_id="UE"))
        assert reached(under)["b0"]["two"] is False, (use, more)


def _r0(rid, shape, use="other", level="L0"):
    r = room(rid, shape, use=use, lockable=True)
    r["level"] = level
    return r


def _d0(did, c, along, sides, level="L0", **k):
    return door(did, c, along, sides, width=2.0, level=level, **k)


def test_round_3_a_third_stair_beside_two_merging_and_the_traces_edges():
    """Skeptic round 3 on the stair trace (each the same on main, where every stair counted).

    - SW and SE merge into one enclosure M below (one door out), a third stair C has its own: SW and SE are one exit,
      so the ratio is C's to the merged pair's nearest door (0.064), not SW's to SE's (0.553, read as apart).
    - An elevation too big for a number crashed the model; one left out of `all_levels` was skipped; with no
      `all_levels`, a level drawn with nothing on it can't be told from none: nothing is traced.
    - A stair over its own enclosure with no door out isn't traced through a plain room beside that enclosure; an exit
      passageway (level) isn't traced as a stair; a stair isn't traced up to a plain room with a door out."""
    import copy
    d = _upper_two_stairs()
    d["story_outlines"] = [outline(-9.5, -15.5, 45, 18.5)]
    d["rooms"].append(room("C", rect(2, -15, 10, -7), use="other", lockable=True))
    d["doors"].append(door("dC", (5, -6.75), (1, 0), ("c", "C"), exit_id="C", kind="exit_enclosure", width=2.5))
    d = _below(d, [("C_0", rect(2, -15, 10, -7), "other"), ("h0", rect(-9, 0, 44.5, 6), "corridor"),
                   ("M", rect(-9, -6.5, 44.5, -0.5), "other")],
               [("cout", (10.25, -11), (0, 1), ("C_0", "outside"), {"exit_id": "C_0"}),
                ("hm", (10, -0.25), (1, 0), ("h0", "M"), {"exit_id": "M", "kind": "exit_enclosure"}),
                ("mout", (-9.25, -3.5), (0, 1), ("M", "outside"), {"exit_id": "M"})])
    got = reached(d)["b0"]
    assert got["two"] is False or got["remoteness_ratio"] < 0.1, got
    huge = discharged(_upper_two_stairs(), ("SW", "SE"))
    huge["all_levels"] += [{"id": "Lx", "name": "Lx", "elevation": 10 ** 400}]
    assert reached(huge)["b0"]["two"] is False
    gap = discharged(_upper_two_stairs(), ("SW", "SE"))
    gap["levels"][-1]["elevation"] = -20
    gap["levels"] = gap["levels"] + [{"id": "Lm", "name": "Lm", "elevation": -10}]
    gap["rooms"].append(_r0("junk", rect(10, 0, 20, 6), level="Lm"))
    gap["all_levels"] = [lv for lv in copy.deepcopy(gap["levels"]) if lv["id"] != "Lm"]
    assert reached(gap)["b0"]["two"] is False
    bare = discharged(_upper_two_stairs(), ("SW", "SE"))
    bare.pop("all_levels")
    assert reached(bare)["b0"]["two"] is False
    wide = _upper_two_stairs()
    for r in wide["rooms"]:
        if r["id"] == "SW":
            r["floor"] = [list(p) for p in rect(-9, -12.5, -0.5, -0.5)]
    wide["story_outlines"] = [outline(-9.5, -13, 45, 18.5)]
    wide = discharged(wide, ("SE",))
    wide["rooms"] += [_r0("SW_0", rect(-9, -6.5, -0.5, -0.5)), _r0("h1", rect(0, -6.5, 30, -0.5), use="corridor"),
                      _r0("U", rect(-9, -12.5, -0.5, -6.5))]
    wide["doors"] += [_d0("w0", (-0.25, -3.5), (0, 1), ("h1", "SW_0"), exit_id="SW_0", kind="exit_enclosure"),
                      _d0("uo", (-9.25, -9.5), (0, 1), ("U", "outside"), exit_id="U")]
    assert reached(wide)["b0"]["two"] is False
    level = _upper_two_stairs()
    for r in level["rooms"]:
        if r["id"] == "SE":
            r["floor"] = [list(p) for p in rect(36, -6.5, 60, -0.5)]
    for x in level["doors"]:
        if x["id"] == "dE":
            x["exit_kind"] = "exit_passageway"
    level["story_outlines"] = [outline(-9.5, -7, 60.5, 18.5)]
    level = discharged(level, ("SW",))
    level["rooms"] += [_r0("P0", rect(36, -6.5, 60, -0.5)), _r0("h1", rect(0, -6.5, 35.5, -0.5), use="corridor")]
    level["doors"] += [_d0("hp", (35.75, -3.5), (0, 1), ("h1", "P0"), exit_id="P0", kind="exit_passageway"),
                       _d0("po", (60.25, -3.5), (0, 1), ("P0", "outside"), exit_id="P0")]
    assert reached(level)["b0"]["two"] is False
    up = discharged(_upper_two_stairs(), ("SW",))
    up["levels"] = up["levels"] + [{"id": "L2", "name": "L2", "elevation": 10}]
    up["all_levels"] = [dict(lv) for lv in up["levels"]]
    up["rooms"].append(_r0("R2", rect(36, -6.5, 44.5, -0.5), level="L2"))
    up["doors"].append(_d0("r2o", (44.75, -3.5), (0, 1), ("R2", "outside"), level="L2", exit_id="R2"))
    assert reached(up)["b0"]["two"] is False


def test_round_4_a_room_under_a_stair_needs_its_run_and_joined_doors_out_are_one():
    """Skeptic round 4 on the stair trace (each the same on main, where every stair counted). SE stops on this story:

    - a unit's living room under it with its front door (an exterior exit door at discharge) was read as its room;
    - so was an exit passageway serving the story below alone, running under it.

    A room under a stair that isn't an exit enclosure is its room only where a stair run the model gives (its nosings)
    stands in both, between the two levels. Two stairs whose rooms below are joined (a door, a passage, a wall apart)
    are one exit, as the story below reads them. An entry of `all_levels` not read stops the trace (a number for an
    id: two levels looked next to each other; a list: a crash)."""
    living = discharged(_upper_two_stairs(), ("SW",))
    living["rooms"].append(_r0("LR", rect(36, -6.5, 44.5, -0.5)))                  # the stair's size
    living["doors"].append(_d0("lro", (44.75, -3.5), (0, 1), ("LR", "outside"), exit_id="LR"))
    assert reached(living)["b0"]["two"] is False
    ran = copy.deepcopy(living)                                   # the stair's own run in it: its room after all
    ran["stairs"].append({"id": "se_run", "name": "SE run", "nosings": [[[37, -5.5, -10 + 0.6 * k], [43, -5.5,
                                                                         -10 + 0.6 * k]] for k in range(1, 16)]})
    assert reached(ran)["b0"]["two"] is True
    under = discharged(_upper_two_stairs(), ("SW",))
    under["rooms"] += [_r0("XP", rect(30, -6.5, 50, -0.5)), _r0("h1", rect(0, -6.5, 29.5, -0.5), use="corridor")]
    under["doors"] += [_d0("hx", (29.75, -3.5), (0, 1), ("h1", "XP"), exit_id="XP", kind="exit_passageway"),
                       _d0("xo", (50.25, -3.5), (0, 1), ("XP", "outside"), exit_id="XP")]
    assert reached(under)["b0"]["two"] is False
    from model_measurement.routes.floor import read
    assert not read(under).stories["L0"].stops                     # (round 5: the door sat in no wall, a pin of nothing)
    joined = _upper_two_stairs()                             # each stair its own enclosure below with its own door
    joined["levels"] = joined["levels"] + [{"id": "L0", "name": "L0", "elevation": -10}]   # out, joined by an exit
    joined["all_levels"] = [dict(x) for x in joined["levels"]]                           # passageway P0
    joined["rooms"] += [_r0("SW_0", rect(-9, -6.5, -0.5, 6)), _r0("SE_0", rect(36, -6.5, 44.5, 6)),
                        _r0("h0", rect(0, 0, 35.5, 6), use="corridor"), _r0("P0", rect(0, -6.5, 35.5, -0.5))]
    joined["doors"] += [_d0("hw", (-0.25, 3), (0, 1), ("h0", "SW_0"), exit_id="SW_0", kind="exit_enclosure"),
                        _d0("he", (35.75, 3), (0, 1), ("h0", "SE_0"), exit_id="SE_0", kind="exit_enclosure"),
                        _d0("wo", (-9.25, 0), (0, 1), ("SW_0", "outside"), exit_id="SW_0"),
                        _d0("eo", (44.75, 0), (0, 1), ("SE_0", "outside"), exit_id="SE_0"),
                        _d0("wp", (-0.25, -3.5), (0, 1), ("SW_0", "P0"), exit_id="P0", kind="exit_passageway"),
                        _d0("pe", (35.75, -3.5), (0, 1), ("P0", "SE_0"), exit_id="P0", kind="exit_passageway")]
    for r in joined["rooms"]:
        if r["id"] == "h0":
            r["pass_through"] = True
    assert reached(joined)["b0"]["two"] is False
    for bad in (7, ["L0"]):
        broken = discharged(_upper_two_stairs(), ("SW", "SE"))
        broken["all_levels"] = broken["all_levels"] + [{"id": bad, "name": "x", "elevation": -5}]
        assert reached(broken)["b0"]["two"] is False, bad


def test_round_5_a_flight_reaching_the_stair_and_stairs_joined_on_any_story():
    """Skeptic round 5 on the stair trace (each the same on main, but for the crash). Under SE, which stops on this
    story, a room the stair's size with its door out and a single step, a grade change's few steps, or a passageway
    with steps was SE's room: the proof is now a flight arriving at the upper level inside SE and standing in the room
    below. Stair rooms below drawn as plain rooms, joined by an exit passageway, and stairs joined on a story between,
    are one exit. A `stairs` or `nosings` not a list crashed."""
    def living(steps):
        d = discharged(_upper_two_stairs(), ("SW",))
        d["rooms"].append(_r0("LR", rect(36, -6.5, 44.5, -0.5)))
        d["doors"].append(_d0("lro", (44.75, -3.5), (0, 1), ("LR", "outside"), exit_id="LR"))
        d["stairs"].append({"id": "x", "name": "steps", "nosings": [[[38, -6 + 0.3 * k, z], [42, -6 + 0.3 * k, z]]
                                                                   for k, z in enumerate(steps)]})
        return d
    for steps in ([-9.4], [-9.4, -8.8, -8.2]):
        assert reached(living(steps))["b0"]["two"] is False, steps
    assert reached(living([-10 + 0.6 * k for k in range(1, 17)]))["b0"]["two"] is True     # a flight to L1 in SE
    for bad in (5, True):
        d = discharged(_upper_two_stairs(), ("SW", "SE"))
        d["stairs"] = bad
        assert reached(d)["b0"]["two"] is False
        d = discharged(_upper_two_stairs(), ("SW", "SE"))
        d["stairs"][0]["nosings"] = bad
        reached(d)
    plain = discharged(_upper_two_stairs(), ("SW", "SE"))
    plain["rooms"].append(_r0("P0", rect(0, -6.5, 35.5, -0.5)))
    for dr in plain["doors"]:
        if dr["id"] == "SE_out":
            dr.update(_d0("SE_out", (44.75, -3.5), (0, 1), ("SE_0", "outside"), exit_id="SE_0"))
    plain["doors"] += [_d0("wp", (-0.25, -3.5), (0, 1), ("SW_0", "P0"), exit_id="P0", kind="exit_passageway"),
                       _d0("pe", (35.75, -3.5), (0, 1), ("P0", "SE_0"), exit_id="P0", kind="exit_passageway")]
    assert reached(plain)["b0"]["two"] is False
    mid = _upper_two_stairs()                                    # bedrooms on L2; on L1 the stairs joined by P1
    for x in mid["rooms"] + mid["doors"] + mid["story_outlines"]:
        x["level"] = "L2"
    mid["levels"] = [{"id": "L2", "name": "L2", "elevation": 10}, {"id": "L1", "name": "L1", "elevation": 0},
                     {"id": "L0", "name": "L0", "elevation": -10}]
    mid["all_levels"] = [dict(x) for x in mid["levels"]]
    west, east = rect(-9, -6.5, -0.5, -0.5), rect(36, -6.5, 44.5, -0.5)
    mid["rooms"] += [_r0("SW_1", west, level="L1"), _r0("SE_1", east, level="L1"),
                     _r0("P1", rect(0, -6.5, 35.5, -0.5), level="L1"),
                     _r0("h1", rect(-9, 0, 44.5, 6), use="corridor", level="L1"), _r0("SW_0", west), _r0("SE_0", east)]
    mid["doors"] += [_d0("hw1", (-5, -0.25), (1, 0), ("h1", "SW_1"), level="L1", exit_id="SW_1", kind="exit_enclosure"),
                     _d0("he1", (40, -0.25), (1, 0), ("h1", "SE_1"), level="L1", exit_id="SE_1", kind="exit_enclosure"),
                     _d0("w1", (-0.25, -3.5), (0, 1), ("SW_1", "P1"), level="L1", exit_id="P1", kind="exit_passageway"),
                     _d0("ee1", (35.75, -3.5), (0, 1), ("P1", "SE_1"), level="L1", exit_id="P1", kind="exit_passageway"),
                     _d0("wo", (-9.25, -3.5), (0, 1), ("SW_0", "outside"), exit_id="SW_0"),
                     _d0("eo", (44.75, -3.5), (0, 1), ("SE_0", "outside"), exit_id="SE_0")]
    mid["stairs"] = [{"id": f"s{k}{lo}", "name": "s", "nosings": [[[x0, -6 + 0.3 * n, lo + 0.6 * n],
                                                                   [x1, -6 + 0.3 * n, lo + 0.6 * n]] for n in range(1, 16)]}
                     for k, (x0, x1) in enumerate(((-8, -1.5), (37, 43.5))) for lo in (-10, 0)]
    assert reached(mid)["b0"]["two"] is False


def test_round_6_a_stair_beyond_the_wall_is_no_proof():
    """Skeptic round 6 on the stair trace (the same on main): SE stops on this story; under it, X (its footprint, or
    wider) with its own door out; a neighbour's stair Y on the far side of SE's wall, its nosings' ends 4.5 in from SE.
    They lay within the 6 in tolerance, and one nosing could prove both the flight's top and its standing in both rooms.
    Now one run's nosings, by their middles, strictly inside: Y is no proof."""
    def y_stair():
        return {"id": "Y", "name": "unit stair", "nosings": [
            [[37 + 0.55 * k, -6.875, -10 + 0.625 * k], [37 + 0.55 * k, -10.5, -10 + 0.625 * k]] for k in range(1, 16)]}
    for x_room, more in ((rect(36, -6.5, 44.5, -0.5), [_r0("N", rect(36, -11, 44.5, -6.875))]),
                         (rect(36, -11, 44.5, -0.5), [])):
        d = discharged(_upper_two_stairs(), ("SW",))
        d["story_outlines"] = [outline(-9.5, -15.5, 45, 18.5)]
        d["rooms"] += [_r0("X", x_room)] + more
        d["doors"].append(_d0("xo", (44.75, -3.5), (0, 1), ("X", "outside"), exit_id="X"))
        d["stairs"].append(y_stair())
        assert reached(d)["b0"]["two"] is False


def test_round_7_a_stair_rising_from_elsewhere_over_the_room_under_it_is_no_proof():
    """Skeptic round 7 on the stair trace (the same on main): SE stops on this story; its real stair rises north from a
    hall N0 (no door out) and its top flight passes over LR (SE's footprint below, its own door out; LR's outline runs
    under the flight, a soffit above the 4 ft line). The flight arrived in SE and stood in both rooms, so LR read as
    SE's room. Now the stair's foot (within 24 in of the lower level) must stand in both too: it stands in N0."""
    d = discharged(_upper_two_stairs(), ("SW",))
    d["story_outlines"] = [outline(-9.5, -25.5, 45, 18.5)]
    d["rooms"] += [_r0("LR", rect(36, -6.5, 44.5, -0.5)), _r0("N0", rect(36, -22, 44.5, -7))]
    d["doors"].append(_d0("lro", (44.75, -3.5), (0, 1), ("LR", "outside"), exit_id="LR"))
    d["stairs"].append({"id": "T", "name": "SE's stair", "nosings": [
        [[37, -16 + 0.9167 * k, -10 + 0.625 * k], [43.5, -16 + 0.9167 * k, -10 + 0.625 * k]] for k in range(1, 17)]})
    assert reached(d)["b0"]["two"] is False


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
    (sp,) = measure(into)["parts"]["story"]          # merge train 3: with no level order (all_levels) the stair,
    assert "story_exit_count" not in sp["measures"]   # whose door out is P's, isn't traced (#355): withheld
    assert "aren't traced" in sp["not_measured"]["story_exit_count"]
    into["all_levels"] = [dict(lv) for lv in into["levels"]]   # every level, as Revit sends it: S traced through P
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


def test_a_stair_not_traced_to_its_door_out_is_no_exit_for_the_exit_count_or_a_dead_end():
    """#345's merge review (a false pass on main): on a story with no door to outside, a stair not traced to an exterior
    exit door at discharge still counted as an exit twice: the story's exit count (2 for the two-exit rules) and the
    dead ends (the corridor's dead end closed at its door, 0 ft where about 35.5 is real). Neither now: the exit count
    isn't measured, and the dead end isn't closed there."""
    both = measure(discharged(_upper_two_stairs(), ("SW", "SE")))
    (l1,) = [s for s in both["parts"]["story"] if s["id"] == "L1"]
    assert l1["measures"]["story_exit_count"] == 2                      # both traced: as before
    one = measure(discharged(_upper_two_stairs(), ("SW",)))
    (l1,) = [s for s in one["parts"]["story"] if s["id"] == "L1"]
    assert "story_exit_count" not in l1["measures"] and "aren't traced" in l1["not_measured"]["story_exit_count"]
    (c,) = [p for p in one["parts"]["corridor"] if p["id"] == "c"]
    assert c["measures"].get("corridor_dead_end_length") != 0.0 and "corridor_dead_end_length" in c["not_measured"]


def test_an_untraced_stair_withholds_the_storys_routed_figures_even_beside_a_door_to_outside():
    """A skeptic on the untraced-stair fix (each the same on main): with SW untraced, the travel distance and common
    path routed to it (130 ft read where 271 is real, Table 1017.2 passed); and a balcony door to outside (not an exit)
    switched the rule off, every stair counted again. Every figure that routes to an exit is withheld on a story with
    a stair not traced to its door out, whatever other doors it has."""
    one = measure(discharged(_upper_two_stairs(), ("SW",)))
    (l1,) = [s for s in one["parts"]["story"] if s["id"] == "L1"]
    for m in ("egress_travel_distance", "exit_remoteness_ratio", "story_exit_count"):
        assert m not in l1["measures"] and "aren't traced" in l1["not_measured"][m], m
    balcony = _upper_two_stairs()
    balcony["doors"].append(door("bal", (-0.25, 5), (0, 1), ("b0", "outside")))
    (story,) = [s for s in measure(balcony)["parts"]["story"] if s["id"] == "L1"]
    assert "story_exit_count" not in story["measures"] and "aren't traced" in story["not_measured"]["story_exit_count"]


def test_a_stairs_door_straight_outside_at_its_foot_is_its_door_out_unmarked():
    """The coordinator: as few marks as possible. A door from a stair's room straight outside, not marked, at the
    stair's foot (the lowest story its shaft is drawn on) is its exterior exit door at discharge, derived: the four-unit
    eval with its stairs' doors out unmarked traces both stairs, and each story keeps its 2 exits. Never at a story with
    the shaft below: a door from the stair's room outside on an upper story (a roof's or balcony's) proves nothing."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    from model_measurement.routes import _discharging
    from model_measurement.routes.floor import read
    d = build.interior_of()
    for x in d["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    traced = _discharging(read(d).stories, d, {"flat": 0})    # the eval's ground: flat at 0
    assert traced[("L2", "L2SW")] == {("L1", "L1SW")} and traced[("L2", "L2SE")] == {("L1", "L1SE")}
    assert [s["measures"].get("story_exit_count") for s in measure(d, ground={"flat": 0})["parts"]["story"]] == [2, 2]
    assert ("L1", "L1SW") not in _discharging(read(d).stories, d)   # no ground stated: nothing derived
    roof = discharged(_upper_two_stairs(), ("SW",))                # SE drawn below too, with no door out there,
    roof["rooms"].append(_r0("SE_0", rect(36, -6.5, 44.5, -0.5)))   # and a door straight outside from SE upstairs
    roof["doors"].append(door("seo", (44.75, -3.5), (0, 1), ("SE", "outside")))
    assert ("L1", "SE") not in _discharging(read(roof).stories, roof, {"flat": -10})
    # round 2 (a skeptic): far above the ground (a deck: the level 20 ft over it), spot grades (the lowest spot isn't
    # the ground at the door), a stair room sunk below the ground: none derived
    assert ("L1", "L1SW") not in _discharging(read(d).stories, d, {"flat": -20})
    assert ("L1", "L1SW") not in _discharging(read(d).stories, d, {"spots": [[0, 0, 0], [60, 30, -12]]})
    sunk = build.interior_of()
    for x in sunk["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    for r in sunk["rooms"]:
        if r["id"] == "L1SW":
            r["floor_elevation"] = -10
    assert ("L1", "L1SW") not in _discharging(read(sunk).stories, sunk, {"flat": 0})
def test_an_untraced_stair_named_by_another_id_or_standing_in_a_corridor_is_never_passed_on():
    """Skeptic B on the untraced-stair fix: a stair door whose exit_id isn't its room's (the decision doc allows the
    stair's own id) was never untraced, so it counted; and a dead end measured as if an untraced stair weren't there
    (the middle stair traced, SE not) gave a fail where it isn't known. The first is untraced; the second leaves the
    corridors' dead ends unmeasured."""
    other_id = discharged(_upper_two_stairs(), ("SW", "SE"))
    for x in other_id["doors"]:
        if x["id"] == "dE":
            x["exit_id"] = "StairEast"
    (l1,) = [s for s in measure(other_id)["parts"]["story"] if s["id"] == "L1"]
    assert "story_exit_count" not in l1["measures"]
    one = measure(discharged(_upper_two_stairs(), ("SW",)))
    (c,) = [p for p in one["parts"]["corridor"] if p["id"] == "c"]
    assert "aren't traced" in c["not_measured"]["corridor_dead_end_length"]


@pytest.mark.parametrize("balcony", [False, True])
def test_stairs_merging_below_are_one_exit_on_every_story(balcony):
    """Skeptic B on the derive PR: two stairs merging into one passageway with one door out below were one exit for the
    sleeping rooms' reach only on a story with no door outside: a bedroom's balcony door switched the check off, and
    the story's exit count read them two either way (on main too). One exit, every story."""
    m = _below(_upper_two_stairs(), [("P", rect(-9, -6.5, 44.5, -0.5), "other"), ("h0", rect(-9, 0, 44.5, 6), "corridor")],
               [("hp", (10, -0.25), (1, 0), ("h0", "P"), {"exit_id": "P", "kind": "exit_passageway"}),
                ("pout", (-9.25, -3.5), (0, 1), ("P", "outside"), {"exit_id": "P"})])
    m["stairs"] = [{"id": f"run{k}", "name": "run", "nosings": [[[x, -6, -10 + 0.6 * n], [x + 6, -6, -10 + 0.6 * n]]
                                                              for n in range(1, 16)]} for k, x in ((0, -8), (1, 37))]
    if balcony:
        m["doors"].append(door("bal", (30, 10.25), (1, 0), ("b2", "outside")))
    assert reached(m)["b0"]["two"] is False
    upper = [s for s in measure(m)["parts"]["story"] if s["id"] == "L1"][0]
    assert upper["measures"]["story_exit_count"] == 1
    m["doors"].append(door("F", (10, -6.75), (1, 0), ("c", "outside"), exit_id="F"))   # round 2: a door straight out
    m["story_outlines"] = [outline(-9.5, -7, 45, 18.5)]                               # too: the merged pair's ratio
    upper = [s for s in measure(m)["parts"]["story"] if s["id"] == "L1"][0]           # (0.59) is never its separation
    assert upper["measures"]["story_exit_count"] == 2 and "exit_remoteness_ratio" not in upper["measures"]


def test_stairs_joining_one_passageway_below_through_its_doors_are_one_exit_above():
    """The coordinator (BCNYS 1006.3.3, p.316: the required number of exits "shall be maintained until arrival at the
    exit discharge or a public way"): two stairs whose rooms below open by doors into one exit passageway P with one door
    out are one exit on every story above. Before, their rooms below (no door out of their own) were untraced, so the
    story above was withheld; now they discharge through P, one exit: the upper story counts 1, its rooms never two."""
    d = _upper_two_stairs()
    d["levels"] = d["levels"] + [{"id": "L0", "name": "L0", "elevation": -10}]
    d["all_levels"] = [dict(x) for x in d["levels"]]
    d["rooms"] += [_r0("SW_0", rect(-9, -6.5, -0.5, -0.5)), _r0("SE_0", rect(36, -6.5, 44.5, -0.5)),
                   _r0("P", rect(-9, -14, 44.5, -7)), _r0("h0", rect(0, -6.5, 35.5, -0.5), use="corridor")]
    d["doors"] += [_d0("hw", (-0.25, -3.5), (0, 1), ("h0", "SW_0"), exit_id="SW_0", kind="exit_enclosure"),
                   _d0("he", (35.75, -3.5), (0, 1), ("h0", "SE_0"), exit_id="SE_0", kind="exit_enclosure"),
                   _d0("wp", (-5, -6.75), (1, 0), ("SW_0", "P"), exit_id="P", kind="exit_passageway"),
                   _d0("ep", (40, -6.75), (1, 0), ("SE_0", "P"), exit_id="P", kind="exit_passageway"),
                   _d0("po", (-9.25, -10.5), (0, 1), ("P", "outside"), exit_id="P")]
    d["story_outlines"] = [outline(-9.5, -7, 45, 18.5)] + [{**outline(-9.5, -14.5, 45, 0), "level": "L0"}]
    assert reached(d)["b0"]["two"] is False
    (l1,) = [s for s in measure(d)["parts"]["story"] if s["id"] == "L1"]
    assert l1["measures"]["story_exit_count"] == 1


def test_round_3_a_derived_door_out_needs_its_rooms_floor_the_ground_a_step_below_and_to_lead_out():
    """Derive round 3 (a skeptic): rooms not a list crashed; a stair room with no floor height of its own was derived
    from its level's; a door 5 ft over the ground (a deck: steps the model doesn't show) was derived; a door onto
    "outside" inside the building's outline (an open undercroft) was derived. None derived now."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import copy
    import make_ny_build_data as build
    from model_measurement.routes import _discharging
    from model_measurement.routes.floor import read
    base = build.interior_of()
    for x in base["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    assert ("L1", "L1SW") in _discharging(read(base).stories, base, {"flat": 0})          # the control: derived
    bad = copy.deepcopy(base)
    bad["rooms"] = 5
    _discharging(read(base).stories, bad, {"flat": 0})                                    # no crash
    no_floor = copy.deepcopy(base)
    for r in no_floor["rooms"]:
        r.pop("floor_elevation", None)
    assert ("L1", "L1SW") not in _discharging(read(no_floor).stories, no_floor, {"flat": 0})
    assert ("L1", "L1SW") not in _discharging(read(base).stories, base, {"flat": -5})     # 5 ft over the ground
    under = copy.deepcopy(base)                                                           # the outline runs on past
    for o in under.get("story_outlines") or []:                                           # the west door
        o["outer"] = [[x - 20 if x <= 0 else x, y] for x, y in o["outer"]]
    assert ("L1", "L1SW") not in _discharging(read(under).stories, under, {"flat": 0})
    from shapely.geometry import box                                                     # round 4 (a skeptic): the
    notch = box(-20, -0.5, 60.5, 30.5).difference(box(-0.25, 11.75, 9.25, 18.25).union(box(4, 18, 5, 31)))
    for o in under.get("story_outlines") or []:                                           # outline leaving the stair
        o["outer"] = [list(p) for p in notch.exterior.coords[:-1]]                         # room out: its own side
    assert ("L1", "L1SW") not in _discharging(read(under).stories, under, {"flat": 0})     # was read as past it


def merged_stairs():
    """Two stairs from L1 merging into one exit passageway below (test_round_4_merged_stairs_withhold_the_common_path's
    layout): one exit, its doors read as two on L1."""
    m = _below(_upper_two_stairs(), [("P", rect(-9, -6.5, 44.5, -0.5), "other"), ("h0", rect(-9, 0, 44.5, 6), "corridor")],
               [("hp", (10, -0.25), (1, 0), ("h0", "P"), {"exit_id": "P", "kind": "exit_passageway"}),
                ("pout", (-9.25, -3.5), (0, 1), ("P", "outside"), {"exit_id": "P"})])
    m["stairs"] = [{"id": f"run{k}", "name": "run", "nosings": [[[x, -6, -10 + 0.6 * n], [x + 6, -6, -10 + 0.6 * n]]
                                                              for n in range(1, 16)]} for k, x in ((0, -8), (1, 37))]
    return m


def test_round_4_merged_stairs_withhold_the_common_path():
    """Derive round 4 (a skeptic): the common path's pairs of exits read stairs merging below as two, so it was measured
    to where the routes to their doors part (14.7 ft where, one exit, the whole travel is it). Withheld where any merge
    happens, the story's and each space's."""
    out = measure(merged_stairs())
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    assert "common_path_of_travel" not in l1["measures"]
    assert all("space_common_path" not in p["measures"] for p in out["parts"]["space"] if p["id"].startswith("b"))


def test_a_stairs_door_onto_a_porch_room_is_never_derived_as_its_door_out():
    """Merge train 2 (a skeptic on #357 meeting #340): a door from the stair's room onto a room whose function is
    porch is read as a door to the outside (outdoor.indoors), and #357 derived it as the stair's door out, tracing the
    stair, where #357 alone (the porch an indoor room) traced nothing. A door out is derived only from a door the model
    sends as leading outside: the four-unit eval with its doors out unmarked and the west one onto a porch keeps its
    exit count withheld, as on #357's own branch."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    d = build.interior_of()
    for x in d["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    w = next(x for x in d["doors"] if x["id"] == "L1WO")
    sw = next(r for r in d["rooms"] if r["id"] == "L1SW")
    cx, cy = w["plan"]["centre"]
    d["rooms"].append({**sw, "id": "PORCH", "name": "Porch", "function": "porch", "use": "other",
                       "floor": [[cx - 8, cy - 4], [cx - 0.25, cy - 4], [cx - 0.25, cy + 4], [cx - 8, cy + 4]]})
    w["sides"] = ["L1SW" if s == "L1SW" else "PORCH" for s in w["sides"]]
    stories = measure(d, ground={"flat": 0})["parts"]["story"]
    assert stories and all("story_exit_count" not in s["measures"] for s in stories), \
        [(s["id"], s["measures"].get("story_exit_count")) for s in stories]
    plain = build.interior_of()                                 # the same door straight outside: derived, 2 exits
    for x in plain["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    assert [s["measures"].get("story_exit_count") for s in measure(plain, ground={"flat": 0})["parts"]["story"]] == [2, 2]


def test_a_rooms_own_exit_count_is_withheld_beside_an_untraced_stair():
    """Merge train 2 (skeptic B on #355): a space's own exit count (space_exit_count) still counted a door reaching
    only an untraced stair, so EBCNYS 804.6.1.1 (a space passes on two) could pass where the stair may be no exit. On a
    story with a stair not traced to its door out, it is withheld with the other routed figures; both traced, it is
    given as before."""
    one = measure(discharged(_upper_two_stairs(), ("SW",)))          # SE drawn on no story below: untraced
    rooms = [p for p in one["parts"]["space"] if p.get("within") == "L1" and p["id"] in ("b0", "b1", "b2")]
    assert rooms
    for p in rooms:
        assert "space_exit_count" not in p["measures"], p["id"]
        assert "aren't traced" in p["not_measured"]["space_exit_count"], p["id"]
    both = measure(discharged(_upper_two_stairs(), ("SW", "SE")))
    b0 = next(p for p in both["parts"]["space"] if p["id"] == "b0")
    assert b0["measures"]["space_exit_count"] == 1          # its one door out of the room, given as before


def test_figures_resting_on_a_derived_door_out_say_so():
    """The coordinator (after merge train 2): a pass that rests on a stair's door out derived from the model, not
    marked, says so on its line, as 804.5.1.1's does (work_area.DERIVED_DOORS): the story's exit count, travel and
    common path and each room's common path, on the four-unit with its ground stated flat. Marked, nothing is said."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import copy
    import make_ny_build_data as build
    base = build.interior_of()
    for x in base["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    out = measure(base, ground={"flat": 0})
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    for m in ("story_exit_count", "egress_travel_distance", "common_path_of_travel"):
        assert "worked out from the model" in l1["rests_on"][m], m
    assert "story_exit_count" in l1["measures"] and "egress_travel_distance" in l1["measures"]
    # the sampled common path (two exits) stands on the derived door: not measured, the reading said (GOD-152)
    assert "worked out from the model" in l1["not_measured"]["common_path_of_travel"] and "bounds" not in l1
    assert "flat at 0 ft" in l1["rests_on"]["story_exit_count"]
    (l2,) = [s for s in out["parts"]["story"] if s["id"] == "L2"]       # (a skeptic: the stair rooms holding the
    said = l2["rests_on"]["story_exit_count"]                           # doors, never the upper story's own)
    # (merge train 4: the derived doors' line, beside #370's plan-alone line naming Level 2's own stair rooms)
    derived_line = next(x for x in said.split("Gordium's reading, to confirm: ") if "taken to discharge" in x)
    assert "Stair West L1" in derived_line and "L2" not in derived_line.split("taken to discharge")[0], said
    marked = copy.deepcopy(base)
    for x in marked["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            room = next(s for s in x["sides"] if s != "outside")
            x.update(exit_kind="exterior_at_discharge", exit_id=room)
    (l1,) = [s for s in measure(marked, ground={"flat": 0})["parts"]["story"] if s["id"] == "L1"]
    assert "worked out from the model" not in str(l1.get("rests_on") or {})


def test_a_derived_door_outs_swing_is_read_outward_saying_so():
    """The coordinator (after merge train 2): a stair's door out derived from the model is its discharge, so its
    egress side is outside (1010.1.2.1: a door swinging out swings with egress), said as a reading to confirm; no
    ground stated, nothing derived: not known."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    d = build.interior_of()
    for x in d["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
            x["swings_into"] = "outside"
    doors = {p["id"]: p for p in measure(d, ground={"flat": 0})["parts"]["means_of_egress_door"]}
    for i in ("L1WO", "L1EO"):
        assert doors[i]["measures"]["moe_door_swings_with_egress"] is True, doors[i]["not_measured"]
        assert "worked out from the model" in doors[i]["rests_on"]["moe_door_swings_with_egress"]
    doors = {p["id"]: p for p in measure(d)["parts"]["means_of_egress_door"]}
    assert "moe_door_swings_with_egress" not in doors["L1WO"]["measures"]


def test_two_stair_rooms_stacked_in_plan_are_one_shaft_only_with_a_flight_drawn_between_them():
    """A skeptic on #351's guard (on main since #355): two stair rooms on next stories, overlapping in plan, were traced
    as one shaft with no flight between them (a stair rising only from the lower story, one running only down from
    it). Where the model gives flights, one must stand in both now; where it gives none, the trace is by plan alone and
    said so (`unproven`)."""
    import copy
    from model_measurement.routes import _discharging
    from model_measurement.routes.floor import read
    base = discharged(_upper_two_stairs(), ("SW", "SE"))
    h = room("h0", rect(-9, 0, 44.5, 6), use="corridor")
    h["level"] = "L0"
    base["rooms"].append(h)
    base["doors"] += [door("dW0", (-5, -0.25), (1, 0), ("h0", "SW_0"), exit_id="SW_0", kind="exit_enclosure",
                           width=2.5, level="L0"),
                      door("dE0", (40, -0.25), (1, 0), ("h0", "SE_0"), exit_id="SE_0", kind="exit_enclosure",
                           width=2.5, level="L0")]
    t = _discharging(read(base).stories, base)
    assert ("L1", "SW") in t and ("L1", "SW") not in t.unproven
    down = copy.deepcopy(base)
    for st in down["stairs"]:
        for n in st["nosings"]:
            for q in n:
                q[2] -= 10
    t = _discharging(read(down).stories, down)
    assert ("L1", "SW") not in t and ("L1", "SE") not in t
    none = copy.deepcopy(base)
    none.pop("stairs")
    t = _discharging(read(none).stories, none)
    assert ("L1", "SW") in t and ("L1", "SW") in t.unproven
    # round 2 (a skeptic): a stair whose flights aren't read, beside one whose are, is by plan alone, never refused
    part = copy.deepcopy(base)
    part["stairs"] = [s for s in part["stairs"] if not s["id"].startswith("SW")]
    t = _discharging(read(part).stories, part)
    assert ("L1", "SW") in t and ("L1", "SW") in t.unproven and ("L1", "SE") not in t.unproven
    # the top of one flight and the foot of another never make one: A rises from outside SW_0 into SW, B is two steps
    # inside SW_0 going nowhere
    split = copy.deepcopy(part)
    split["stairs"] += [
        {"id": "A", "name": "A", "nosings": [[[-7, 5 - 0.5 * k, -10 + 0.6 * k], [-3, 5 - 0.5 * k, -10 + 0.6 * k]]
                                             for k in range(1, 17)]},
        {"id": "B", "name": "B", "nosings": [[[-7, -5 + 0.9 * k, -10 + 0.6 * k], [-3, -5 + 0.9 * k, -10 + 0.6 * k]]
                                             for k in range(1, 3)]}]
    t = _discharging(read(split).stories, split)
    assert ("L1", "SW") not in t
    (l1,) = [s for s in measure(none)["parts"]["story"] if s["id"] == "L1"]   # by plan alone, said
    assert "no flight of theirs drawn between them" in l1["rests_on"]["story_exit_count"]
    (c,) = [p for p in measure(none)["parts"]["corridor"] if p["id"] == "c"]   # round 3: the dead ends say it too
    assert all("no flight of theirs" in c["rests_on"][m] for m in ("corridor_dead_end_length",) if m in c["measures"])
    assert "corridor_dead_end_length" in c["measures"]
    from model_measurement.routes import work_area                       # and 804.5.1.1's figure (on a story with a
    work = copy.deepcopy(none)                                           # door outside: a front door)
    work["doors"].append(door("fx", (17, -6.75), (1, 0), ("c", "outside"), exit_id="FX"))
    work["story_outlines"] = [outline(-9.5, -7, 45, 18.5)]
    for r in work["rooms"]:
        r[work_area.WORK] = True
    (l1,) = [s for s in measure(work)["parts"]["story"] if s["id"] == "L1"]
    assert work_area.STORY_EXITS in l1["measures"], l1["not_measured"].get(work_area.STORY_EXITS)
    assert "no flight of theirs" in l1["rests_on"][work_area.STORY_EXITS]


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
    d["all_levels"] = [dict(lv) for lv in d["levels"]]   # merge train 3: the stairs traced through P (#355), so the
    (c2,) = [p for p in measure(d)["parts"]["corridor"] if p["id"] == "c2"]   # joined exits' own reason holds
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
        discharged(d, ("S",))                    # merge train 3: S traced to its door out below (#355), so the story
        (sp,) = [s for s in measure(d)["parts"]["story"] if s["id"] == "L1"]   # counts its exits at all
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
        discharged(d, ("S",))                    # merge train 3: S traced to its door out below (#355)
        (sp,) = [s for s in measure(d)["parts"]["story"] if s["id"] == "L1"]
        assert sp["measures"].get("story_exit_count") == want, (pt, sp["not_measured"].get("story_exit_count"))
    d = corridor(exits=("x",))
    d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                   room("V", rect(44.5, -6.5, 52, -0.5), use="other", lockable=True)]
    d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                   door("sv", (44.25, -3.5), (0, 1), ("S", "V"), exit_id="S", kind="exit_enclosure"),
                   door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]
    d["story_outlines"] = [outline(-0.5, -7, 53, 18.5)]
    discharged(d, ("S",))                        # merge train 3: S traced to its door out below (#355)
    (sp,) = [s for s in measure(d)["parts"]["story"] if s["id"] == "L1"]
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


def test_stairs_merging_below_withhold_the_dead_ends_and_their_two_readings():
    """Merge train 3 (skeptic B; on main since #357): stairs S1 and S2 traced to one passageway P below with one door
    out are one exit, and the common path was withheld for it, but the corridors' dead ends still read them as two:
    corridor c's 0 ft (closed between the two stair doors) and c2's 19.5 and 3.5 ft (a pass under 20 for Group B,
    1020.5). They are withheld with their readings, as #360 withholds them for exit rooms joined on their story."""
    rooms = [room("c", rect(0, 0, 60, 8)), room("c2", rect(26, 8.5, 34, 23.5)),
             room("X", rect(34.5, 8.5, 50, 23.5), use="other", lockable=True),
             room("S1", rect(-10, 0, -0.5, 8), use="other", lockable=True),
             room("S2", rect(60.5, 0, 70, 8), use="other", lockable=True)]
    doors = [door("cc", (30, 8.25), (1, 0), ("c", "c2")), door("x1", (34.25, 20), (0, 1), ("c2", "X"), swings_into="X"),
             door("x2", (42, 23.75), (1, 0), ("X", "outside"), exit_id="XO"),
             door("e1", (-0.25, 4), (0, 1), ("c", "S1"), exit_id="S1", kind="exit_enclosure"),
             door("e2", (60.25, 4), (0, 1), ("c", "S2"), exit_id="S2", kind="exit_enclosure")]
    d = description(rooms, doors)
    d["story_outlines"] = [outline(-10.5, -8.5, 70.5, 24.5)]
    d["levels"] = d["levels"] + [{"id": "L0", "name": "L0", "elevation": -10}]     # P below both stairs, one door out
    below = [room("P", rect(-10, 0, 70, 8), use="other", lockable=True), room("h0", rect(-10, 8.5, 70, 14), use="corridor")]
    for r in below:
        r["level"] = "L0"
    d["rooms"] += below
    d["doors"] += [door("hp", (30, 8.25), (1, 0), ("h0", "P"), exit_id="P", kind="exit_passageway", level="L0"),
                   door("po", (-10.25, 4), (0, 1), ("P", "outside"), exit_id="P", level="L0")]
    d["stairs"] = [{"id": f"run{k}", "name": "run", "nosings": [[[x, 1, -10 + 0.6 * n], [x + 6, 1, -10 + 0.6 * n]]
                                                               for n in range(1, 16)]} for k, x in ((0, -9), (1, 62))]
    d["all_levels"] = [dict(lv) for lv in d["levels"]]
    out = measure(d)
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    assert l1["measures"]["story_exit_count"] == 1                               # the two stairs: one exit
    for c in [p for p in out["parts"]["corridor"] if p["id"] in ("c", "c2")]:
        for m in ("corridor_dead_end_length", "corridor_dead_end_least_width"):
            assert m not in c["measures"] and m not in (c.get("readings") or {}), (c["id"], m)
            assert "one door out below" in c["not_measured"][m], (c["id"], m)


def test_an_untraced_stair_withholds_each_spaces_exit_access_and_the_rooms_its_routes_pass():
    """Train 2's review: beside a stair not traced to its door out, a space's exit access doors and the rooms its
    routes pass before an exit (1016.2: a locked room, a kitchen, another sleeping room) were counted to the stair, the
    way on beyond it not read (0 rooms passed where the real way out may cross one, a pass). Withheld with the story's:
    every one measured with both stairs traced is withheld with one."""
    from model_measurement.routes import intervening

    def offices(traced):
        d = discharged(_upper_two_stairs(), traced)
        for r in d["rooms"]:
            if r["id"].startswith("b"):
                r.update(function="business", sleeping=False)
        return measure(d)
    both, one = offices(("SW", "SE")), offices(("SW",))
    measured = {(p["id"], m) for p in both["parts"]["space"] if p["id"].startswith("b")
                for m in ("space_exit_count", *intervening.MEASURES) if m in p["measures"]}
    assert {m for _, m in measured} >= {"space_exit_count", intervening.LOCKED}, measured
    spaces = {p["id"]: p for p in one["parts"]["space"]}
    for rid, m in measured:
        assert m not in spaces[rid]["measures"] and "aren't traced" in spaces[rid]["not_measured"][m], (rid, m)


def test_a_door_into_an_untraced_stair_swings_no_known_way():
    """The skeptic on the untraced withholding: a door into a stair not traced to its door out was read as egress into
    the stair (the story has no door to outside), so 1010.1.2.1's swing passed; the stair may bring people down to
    this story and out through the door. Its egress side isn't known; a traced stair's door still swings into it."""
    def sides(traced):
        d = discharged(_upper_two_stairs(), traced)
        for x in d["doors"]:
            if x["id"] in ("dE", "dW"):
                x.update(operation="side_hinged", swings_into=x["exit_id"])
        doors = {p["id"]: p for p in measure(d)["parts"]["means_of_egress_door"]}
        return doors["dE"], doors["dW"]
    e, w = sides(("SW",))
    assert "moe_door_swings_with_egress" not in e["measures"]
    assert w["measures"]["moe_door_swings_with_egress"] is True
    e, _ = sides(("SW", "SE"))
    assert e["measures"]["moe_door_swings_with_egress"] is True


def test_a_stair_joined_to_a_passageway_through_a_closet_vestibule_is_one_exit_with_it_in_the_count():
    """Merge train 3 (the cold review's F1): the story's count joins the exit rooms #360 reads as one (exit_alias)
    beside those #357 traces to one door out. Stair S (traced below) opens into passageway P (its own door out) only
    through a closet-use vestibule V, no door between S and P, so only #360's alias joins them: one exit, with the front
    door x, 2. Without the alias in _distinct_exits, 3 (a false pass for the three-exit rules)."""
    d = corridor(exits=("x",))
    d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                   room("V", rect(44.5, -6.5, 52, -0.5), use="closet"),
                   room("P", rect(52.5, -6.5, 60, -0.5), use="other", lockable=True),
                   room("c3", rect(0, -14, 60, -7), use="corridor", pass_through=True)]
    d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                   door("cc", (10, -6.75), (1, 0), ("c", "c3")),
                   door("cP", (56, -6.75), (1, 0), ("c3", "P"), exit_id="P", kind="exit_passageway"),
                   door("s1", (44.25, -3.5), (0, 1), ("V", "S"), exit_id="S", kind="exit_enclosure"),
                   door("vp", (52.25, -3.5), (0, 1), ("V", "P"), exit_id="P", kind="exit_passageway"),
                   door("po", (60.25, -3.5), (0, 1), ("P", "outside"), exit_id="po")]
    d["story_outlines"] = [outline(-0.5, -14.5, 61, 18.5)]
    discharged(d, ("S",))
    (sp,) = [s for s in measure(d)["parts"]["story"] if s["id"] == "L1"]
    assert sp["measures"]["story_exit_count"] == 2, sp["not_measured"].get("story_exit_count")


def test_two_stairs_joined_through_a_vestibule_with_a_door_out_are_one_exit_for_the_rooms_too():
    """Merge train 3 (skeptic A): stairs S1 and S2, each traced to its own door out below, both open into lobby V,
    which has a door out: #360 joins them (one exit discharging through V), and only its alias does (their doors out
    below differ). The story counts 2 with the front door x (3 without the alias: the three-exit rules), and each
    bedroom reaches 2 separate exits at a ratio of 0.23 (`_apart` without the alias read 3 at 0.54: over the half
    EBCNYS 804.5.1.1 asks)."""
    d = corridor(exits=("x",))
    d["rooms"] += [room("S1", rect(36, -6.5, 44, -0.5), use="other", lockable=True),
                   room("S2", rect(10, -14, 18, -7), use="other", lockable=True),
                   room("V", rect(18.5, -14, 44, -7), use="lobby", lockable=False)]
    d["doors"] += [door("d1", (35.75, -3.5), (0, 1), ("c", "S1"), exit_id="S1", kind="exit_enclosure"),
                   door("d2", (14, -6.75), (1, 0), ("c", "S2"), exit_id="S2", kind="exit_enclosure"),
                   door("v2", (18.25, -10), (0, 1), ("S2", "V")), door("v1", (40, -6.75), (1, 0), ("V", "S1")),
                   door("vo", (30, -14.25), (1, 0), ("V", "outside"), exit_id="vo")]
    d["story_outlines"] = [outline(-0.5, -14.5, 44.5, 18.5)]
    out = measure(discharged(d, ("S1", "S2")))
    (sp,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    assert sp["measures"]["story_exit_count"] == 2, sp["not_measured"].get("story_exit_count")
    rooms = [p["more"][EXITS_REACHED] for p in out["parts"]["space"] if p["more"].get(EXITS_REACHED)]
    assert len(rooms) == 3
    for r in rooms:
        assert r["two"] and r["separate"] == 2 and r["remoteness_ratio"] < 0.5, r


def test_a_room_whose_function_is_vestibule_is_behind_its_stair():
    """The coordinator (after #360): Gordium: Function Vestibule marks a room only a way out behind an exit stair, as
    a lobby so placed is: its door out is the stair's, never a second exit; its use other and no function, it is an
    area of its own (#363)."""
    from model_measurement.routes.floor import read

    def story(function):
        d = corridor(exits=("x",))
        v = room("V", rect(44.5, -6.5, 52, -0.5), use=None if function else "other", lockable=True)
        if function:
            v["function"] = function
        d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True), v]
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"),
                       door("sv", (44.25, -3.5), (0, 1), ("S", "V"), exit_id="S", kind="exit_enclosure"),
                       door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]
        d["story_outlines"] = [outline(-0.5, -7, 53, 18.5)]
        return read(d).stories["L1"]
    st = story("Vestibule")
    assert st.doors["vo"].exit_id == "S" and not any("V" in a for a, _ in st.exit_areas)
    st = story(None)
    assert st.doors["vo"].exit_id == "vo" and any("V" in a for a, _ in st.exit_areas)


def test_a_textbook_vestibules_stair_door_enters_the_stair_by_the_vestibule_mark():
    """#374 (the coordinator): a vestibule with only the stair's door and its own door out can't be told from its
    stair by Revit's reader (every door of each is marked or to outside), so the stair door comes with no exit_id;
    where one of its two rooms is marked Gordium: Function Vestibule (use none or lobby), the door enters the other.
    Never where neither or both are so marked."""
    from model_measurement.routes.floor import read

    def story(v_marks):
        d = corridor(exits=("x",))
        v = room("V", rect(44.5, -6.5, 52, -0.5), use=None, lockable=False)
        v.update(v_marks)
        d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True), v]
        sv = door("sv", (44.25, -3.5), (0, 1), ("S", "V"), exit_id="S", kind="exit_enclosure")
        del sv["exit_id"]
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"), sv,
                       door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")]
        d["story_outlines"] = [outline(-0.5, -7, 53, 18.5)]
        return read(d)
    fl = story({"function": "Vestibule"})
    st = fl.stories["L1"]
    assert not st.stops and st.doors["sv"].exit_id == "S", st.stops
    for marks in ({}, {"function": "vestibule", "use": "kitchen"}, {"function": "vestibule", "sleeping": True}):
        st = story(marks).stories["L1"]
        assert "sv" not in st.doors and st.stops, marks
    # round 2 (skeptic B, the coordinator): only the textbook vestibule, its door out marked: never where its door
    # out is unmarked (one the routes may derive), nor where it or the stair has another door, nor an opening
    def variant(change):
        d = corridor(exits=("x",))
        v = room("V", rect(44.5, -6.5, 52, -0.5), use=None, lockable=False)
        v["function"] = "vestibule"
        d["rooms"] += [room("S", rect(36, -6.5, 44, -0.5), use="other", lockable=True), v]
        sv = door("sv", (44.25, -3.5), (0, 1), ("S", "V"), exit_id="S", kind="exit_enclosure")
        del sv["exit_id"]
        vo = door("vo", (52.25, -3.5), (0, 1), ("V", "outside"), exit_id="vo")
        d["doors"] += [door("dS", (35.75, -3.5), (0, 1), ("c", "S"), exit_id="S", kind="exit_enclosure"), sv, vo]
        if change == "unmarked door out":
            vo.pop("exit_kind"), vo.pop("exit_id")
        elif change == "a door from the corridor":
            d["rooms"].append(room("c2", rect(44.5, 0, 52, 6), use="corridor"))
            d["doors"].append(door("vc", (48, -0.25), (1, 0), ("V", "c2")))
        elif change == "an opening":
            d["rooms"].append(room("c2", rect(44.5, 0, 52, 6), use="corridor"))
            d["passages"] = d.get("passages", []) + [{"rooms": ["V", "c2"], "line": [[44.5, -0.25], [52, -0.25]]}]
        d["story_outlines"] = [outline(-0.5, -7, 53, 18.5)]
        return read(d).stories["L1"]
    for change in ("unmarked door out", "a door from the corridor", "an opening"):
        st = variant(change)
        assert "sv" not in st.doors or st.doors["sv"].exit_id is None, change


def test_a_story_traced_by_plan_alone_to_derived_doors_out_says_both_readings():
    """Merge train 4 (#367 with #370): the four-unit draws no flights, so Level 2 is traced to Level 1 by plan alone,
    and Level 1's stair doors out are derived from the model at the stated ground. Level 2's figures rest on both and
    say both: the plan-alone line, said first, hid the derived doors' (each was said only where none was)."""
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    base = build.interior_of()
    for x in base["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    (l2,) = [s for s in measure(base, ground={"flat": 0})["parts"]["story"] if s["id"] == "L2"]
    assert "story_exit_count" in l2["measures"], l2["not_measured"].get("story_exit_count")
    said = l2["rests_on"]["story_exit_count"]
    assert "no flight of theirs drawn between them" in said and "worked out from the model" in said, said
    assert said.count("worked out from the model") == 1 and said.count("no flight of theirs") == 1, said


def test_an_upper_storys_count_names_the_stair_rooms_holding_the_derived_doors_out():
    """Merge train 4 (#372 with #367, skeptic A): on a work-area story with a door outside, a room's count through
    stairs whose doors out were derived on the story below names the stair rooms that hold those doors (Level 1's),
    never the story's own stair rooms."""
    import copy
    sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    from model_measurement.routes import work_area
    d = build.interior_of()
    for x in d["doors"]:
        if x["id"] in ("L1WO", "L1EO"):
            x.pop("exit_kind", None), x.pop("exit_id", None)
    src = next(x for x in d["doors"] if x["id"] == "L2DS")
    bal = copy.deepcopy(src)                                   # a door outside on Level 2 (so #351's guard is moot)
    bal.update(id="L2BAL", name="Stair West window door L2", sides=["L2SW", "outside"])
    bal["plan"] = dict(src["plan"], centre=[-0.25, 15], along=[0, 1])
    d["building"]["corridors_within_dwelling_units"] = False
    d["doors"].append(bal)
    for r in d["rooms"]:
        r[work_area.WORK] = True
    (l2,) = [s for s in measure(d, ground={"flat": 0})["parts"]["story"] if s["id"] == "L2"]
    said = (l2.get("rests_on") or {}).get(work_area.STORY_EXITS) or ""
    assert "Stair East L1 and Stair West L1 are taken to discharge" in said, (said, l2["not_measured"].get(
        work_area.STORY_EXITS))
    assert "Stair East L2 and Stair West L2 are taken to discharge" not in said, said


def test_merged_stairs_withhold_a_spaces_own_doorways_apart():
    """#633's round 3 (the coordinator, 2 skeptics): the same layout with c a lobby, its doorways onto the two stairs
    that merge below: the space's ratio read them as two exits (0.955 alone, 0.877 with the rooms through it) where they
    are one. Withheld, as the story's remoteness is, saying the merge: never a figure, and never 0 (a fail)."""
    from model_measurement.routes import SPACE_RATIO
    m = merged_stairs()
    next(r for r in m["rooms"] if r["id"] == "c")["use"] = "lobby"
    out = measure(m)
    c = next(p for p in out["parts"]["space"] if p["id"] == "c")
    assert SPACE_RATIO not in c["measures"] and SPACE_RATIO not in (c.get("readings") or {}), c
    assert SPACE_RATIO not in c["more"], c["more"]
    assert c["not_measured"][SPACE_RATIO] == Stop("exits_merge_below").reason
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    assert l1["not_measured"]["exit_remoteness_ratio"] == Stop("exits_merge_below").reason   # one rule for both
