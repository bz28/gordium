"""The work area of work on an existing building on the route parts (model_measurement/routes/work_area.py; part c3 of
docs/decisions/2026-11-29_ny_existing_building_code.md): each room's, corridor's, door's and story's measure as the
architect marks the rooms, a room not marked never known, and each space's story figures copied as its own."""

import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))

import make_ny_build_data as build  # noqa: E402

from model_measurement.routes import measure, work_area  # noqa: E402


def _parts(mark):
    desc = build.interior_of()
    desc["rooms"] = [{**r, **({"in_work_area": mark(r)} if mark(r) is not None else {})} for r in desc["rooms"]]
    return measure(desc, ground={"flat": 0.0})["parts"]     # the eval's stated ground: its stairs' doors out derived


def test_each_part_reads_the_rooms_marks_and_a_room_not_marked_is_never_known():
    parts = _parts(lambda r: True if r["id"].startswith("L1") else None)
    for p in parts["space"]:
        if p["id"].startswith("L1"):
            assert p["measures"]["space_in_work_area"] is True, p["id"]
        else:
            assert "space_in_work_area" not in p["measures"] and "Gordium: Work area" in \
                p["not_measured"]["space_in_work_area"], p["id"]
    story = {s["id"]: s for s in parts["story"]}
    assert story["L1"]["measures"]["story_has_work_area"] is True
    assert "story_has_work_area" not in story["L2"]["measures"]          # no room on it marked: not known
    for d in parts["means_of_egress_door"]:
        if d["within"] == "L1":
            assert d["measures"]["moe_door_in_work_area"] is True, d["id"]


def test_marked_not_in_it_everywhere_is_no_and_a_space_carries_its_storys_figures():
    parts = _parts(lambda r: False)
    assert all(s["measures"]["story_has_work_area"] is False for s in parts["story"])
    assert all(d["measures"]["moe_door_in_work_area"] is False for d in parts["means_of_egress_door"])
    assert all(c["measures"]["corridor_in_work_area"] is False for c in parts["corridor"])
    story = {s["id"]: s for s in parts["story"]}
    for p in parts["space"]:
        own = story[p["within"]]["measures"]
        assert p["measures"]["space_story_travel_distance"] == own["egress_travel_distance"], p["id"]
        assert p["measures"]["space_story_exit_count"] == own["story_exit_count"], p["id"]


def test_a_door_to_outside_reads_its_one_room():
    parts = {"space": [], "corridor": [], "story": [],
             "means_of_egress_door": [{"id": "d", "name": "Front", "measures": {}, "not_measured": {}}]}
    desc = {"rooms": [{"id": "a", "in_work_area": False}], "doors": [{"id": "d", "sides": ["a", None]}]}
    work_area.annotate(parts, desc)
    assert parts["means_of_egress_door"][0]["measures"]["moe_door_in_work_area"] is False


def test_a_story_figures_standing_comes_with_it_and_odd_sides_never_crash():
    """Review round 1 of part c3: a story figure resting on Gordium's reading (a closet served through its room) was
    copied as a plain number, so 804.6.1.1 passed on it; its `confirm` (and any architect_stated, rests_on) now
    comes along under the space's name. A door whose `sides` isn't a list of room ids crashed the measuring."""
    story = {"id": "L1", "name": "Level 1", "measures": {"egress_travel_distance": 21.3, "story_exit_count": 2},
             "not_measured": {}, "confirm": {"egress_travel_distance": "Gordium's reading: the closet leaves through"}}
    space = {"id": "k", "name": "Kitchen", "within": "L1", "measures": {}, "not_measured": {}}
    doors = [{"id": d, "name": d, "measures": {}, "not_measured": {}} for d in ("n", "l")]
    parts = {"story": [story], "space": [space], "corridor": [], "means_of_egress_door": doors}
    desc = {"rooms": [{"id": "k", "level": "L1", "in_work_area": True}],
            "doors": [{"id": "n", "sides": 5}, {"id": "l", "sides": [["k"], None]}]}
    work_area.annotate(parts, desc)
    assert space["confirm"] == {"space_story_travel_distance": "Gordium's reading: the closet leaves through"}
    assert "space_story_exit_count" not in space["confirm"]
    assert all("moe_door_in_work_area" in d["not_measured"] for d in doors)


def test_a_door_not_known_names_its_unmarked_rooms_never_itself():
    """Review round 2 of part c3: a door's 'not marked' reason pointed the architect at the door, which can't hold the
    mark (Gordium: Work area is a room's): it names the rooms either side not marked."""
    parts = {"space": [], "corridor": [], "story": [],
             "means_of_egress_door": [{"id": "d", "name": "Door 1", "measures": {}, "not_measured": {}}]}
    desc = {"rooms": [{"id": "a", "name": "Office"}, {"id": "b", "name": "Hall", "in_work_area": False}],
            "doors": [{"id": "d", "sides": ["a", "b"]}]}
    work_area.annotate(parts, desc)
    why = parts["means_of_egress_door"][0]["not_measured"]["moe_door_in_work_area"]
    assert "Office isn't marked" in why and "on each room" in why and "Hall" not in why
    assert parts["means_of_egress_door"][0]["more"]["moe_door_in_work_area"] == {work_area.UNMARKED: ["a"]}
    desc["rooms"][1].pop("in_work_area")                      # both unmarked: plural (review round 3 of part c3)
    parts["means_of_egress_door"][0]["not_measured"].clear()
    work_area.annotate(parts, desc)
    assert "Office and Hall aren't marked" in parts["means_of_egress_door"][0]["not_measured"]["moe_door_in_work_area"]


def test_a_corridor_carries_its_storys_occupant_load_readings_standing_and_asks():
    """EBCNYS 804.8 (exception 1 read through the Building Code's 1006.3.4): each corridor carries its story's
    occupant load and rooms-exit-outside reading as its own, once the occupant loads are worked out: a value, or the two
    readings a rule must comply under both of; the standing and the rooms it waits on with it; the story's reason where
    it isn't measured, never a guess."""
    parts = {"story": [{"id": "L1", "measures": {"story_rooms_exit_directly_outside": False},
                        "not_measured": {"story_occupant_load": "given as two readings"},
                        "readings": {"story_occupant_load": [{"value": 60, "named": {"q": "a"}},
                                                             {"value": 90, "named": {"q": "b"}}]},
                        "confirm": {"story_rooms_exit_directly_outside": "a reading"},
                        "more": {"story_occupant_load": {"room_ids_without_function": ["r1"]}}},
                       {"id": "L2", "measures": {"story_occupant_load": 30}, "not_measured": {
                           "story_rooms_exit_directly_outside": "a door to outside isn't marked"}}],
             "corridor": [{"id": "C1", "within": "L1", "measures": {}, "not_measured": {}},
                          {"id": "C2 (dead end 2)", "within": "L2", "measures": {}, "not_measured": {}},
                          {"id": "C3", "within": "nowhere", "name": "Hall", "measures": {}, "not_measured": {}}]}
    work_area.corridor_story_figures(parts)
    c1, c2, c3 = parts["corridor"]
    assert "corridor_story_occupant_load" not in c1["measures"]
    assert [r["value"] for r in c1["readings"]["corridor_story_occupant_load"]] == [60, 90]
    assert c1["not_measured"]["corridor_story_occupant_load"] == "given as two readings"
    assert c1["more"]["corridor_story_occupant_load"] == {"room_ids_without_function": ["r1"]}
    assert c1["measures"]["corridor_story_rooms_exit_directly_outside"] is False
    assert c1["confirm"]["corridor_story_rooms_exit_directly_outside"] == "a reading"
    assert c2["measures"]["corridor_story_occupant_load"] == 30
    assert c2["not_measured"]["corridor_story_rooms_exit_directly_outside"] == "a door to outside isn't marked"
    assert "corridor_story_occupant_load" not in c3["measures"] and "its story isn't read" in \
        c3["not_measured"]["corridor_story_occupant_load"]
    parts["story"][1]["measures"]["story_occupant_load"] = 40          # run again: the story's figure as it is now
    for key in ("confirm", "more", "readings"):                       # and L1's standing, asks and readings gone
        parts["story"][0].pop(key)
    parts["story"][0]["measures"]["story_occupant_load"] = 70
    work_area.corridor_story_figures(parts)
    assert c2["measures"]["corridor_story_occupant_load"] == 40
    assert c1["measures"]["corridor_story_occupant_load"] == 70
    assert "corridor_story_occupant_load" not in (c1.get("readings") or {})
    assert "corridor_story_occupant_load" not in (c1.get("more") or {})
    assert "corridor_story_rooms_exit_directly_outside" not in (c1.get("confirm") or {})


def test_a_corridor_carries_its_storys_units_and_place():
    """BCNYS 1020.5 through 1006.3.4 (GOD-156, review round 2 of #609): the four story figures the dead-end rules read
    for Tables 1006.3.4(1) and (2) (the dwelling units, and whether the story is the first above or below grade plane,
    the second above it, or the fourth or higher) reach each corridor under the names the rules use, with their
    standing; the story's reason where it isn't measured, said in plain words. A story fact renamed would otherwise
    leave every corridor's figure unknown, and every long dead end a needs review."""
    from rule_format.rulebook import REPO, load
    rules = load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general"
                 / "chapter_10.yaml")["rules"]
    read = " ".join(w["when"] for r in rules if r["id"].startswith("general.bc_1020_5_dead_end")
                    for w in r.get("review_when") or [])
    story = {"story_dwelling_units": 8, "story_first_above_or_below_grade": False,
             "story_second_above_grade_plane": True, "story_fourth_or_higher_above_grade_plane": False}
    want = {"corridor_story_dwelling_units": 8, "corridor_story_first_above_or_below_grade": False,
            "corridor_story_second_above_grade_plane": True, "corridor_story_fourth_or_higher": False}
    assert {k: v[0] for k, v in work_area.TO_CORRIDOR.items() if k in want} == {
        "corridor_story_dwelling_units": "story_dwelling_units",
        "corridor_story_first_above_or_below_grade": "story_first_above_or_below_grade",
        "corridor_story_second_above_grade_plane": "story_second_above_grade_plane",
        "corridor_story_fourth_or_higher": "story_fourth_or_higher_above_grade_plane"}
    assert all(name in read for name in want)                  # the names the rules read
    parts = {"story": [{"id": "L2", "measures": dict(story), "not_measured": {},
                        "rests_on": {"story_dwelling_units": "Gordium's grouping"}},
                       {"id": "L3", "measures": {}, "not_measured": {"story_dwelling_units": "a unit isn't marked"}}],
             "corridor": [{"id": "C1", "within": "L2", "measures": {}, "not_measured": {}},
                          {"id": "C2", "within": "L3", "name": "Hall", "measures": {}, "not_measured": {}}]}
    work_area.corridor_story_figures(parts)
    c1, c2 = parts["corridor"]
    assert {k: c1["measures"][k] for k in want} == want
    assert c1["rests_on"]["corridor_story_dwelling_units"] == "Gordium's grouping"
    assert c2["not_measured"]["corridor_story_dwelling_units"] == "a unit isn't marked"
    assert c2["not_measured"]["corridor_story_first_above_or_below_grade"] == (
        "the place (first story above or below grade plane) of the story of Hall isn't measured (it isn't worked out)")
    parts["story"][1]["not_measured"] = {}
    work_area.corridor_story_figures(parts)
    assert c2["not_measured"]["corridor_story_dwelling_units"] == (
        "the count of dwelling units of the story of Hall isn't measured (it isn't worked out)")


_SPLIT = {}


def _corridors_only(desc):
    """measure(desc) without the story's common path of travel (its farthest-point search ran over a minute a layout,
    CI's slow-test guard): these tests read the corridors' dead ends and work-area marks only."""
    import pytest
    from model_measurement import routes
    from model_measurement.routes.stops import Stop

    def skipped(*a, **k):
        raise Stop("not_measured_yet")
    with pytest.MonkeyPatch.context() as mp:
        mp.setattr(routes, "story_figure", skipped)
        return measure(desc)


def _split_branch(x_marked, y_marked=True):
    """A corridor room y (a 60 ft run with an exit at each end, and a branch 40 ft up from it) and a room x holding the
    branch's last 10 ft, its closed end: one dead end of 54 ft, drawn across two rooms (review round 1 of 804.8). The
    routes measured once; each marking read over them (work_area.annotate)."""
    import copy
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    y = [(0, 0), (60, 0), (60, 8), (28, 8), (28, 48), (20, 48), (20, 8), (0, 8)]
    doors = [door("a", (-0.25, 4), (0, 1), ("y", "outside"), exit_id="A"),
             door("b", (60.25, 4), (0, 1), ("y", "outside"), exit_id="B")]

    def desc(xm, ym):
        marks = lambda v: {} if v is None else {"in_work_area": v}
        rooms = [room("y", y, **marks(ym)), room("x", rect(20, 48, 28, 58), **marks(xm))]
        return description(rooms, doors, passages=[(("y", "x"), [(20, 48), (28, 48)])])
    if "parts" not in _SPLIT:
        _SPLIT["parts"] = _corridors_only(desc(None, None))["parts"]
    parts = copy.deepcopy(_SPLIT["parts"])
    work_area.annotate(parts, desc(x_marked, y_marked))
    return {c["id"]: c for c in parts["corridor"]}


def test_a_dead_end_across_two_rooms_is_read_over_both():
    """Review round 1 of 804.8 (two skeptics): the dead end belongs to the room its closed end is in, so marking that
    room out of the work area and the other in made it not applicable, and the room in the work area passed with no
    dead end. Every corridor room it runs through is listed; it is in the work area only where all are marked in, out
    only where all are marked out, and across the line not known (a person checks)."""
    parts = _split_branch(False)
    x = parts["x"]
    assert x["measures"]["corridor_dead_end_length"] > 35 and x["more"]["dead_end"]["rooms"] == ["x", "y"]
    assert "corridor_in_work_area" not in x["measures"]
    assert "marked in it and out of it" in x["not_measured"]["corridor_in_work_area"]
    assert _split_branch(True)["x"]["measures"]["corridor_in_work_area"] is True
    assert _split_branch(False, False)["x"]["measures"]["corridor_in_work_area"] is False
    unmarked = _split_branch(None)["x"]
    assert "corridor_in_work_area" not in unmarked["measures"]
    assert unmarked["more"]["corridor_in_work_area"]["room_ids_unmarked"] == ["x"]
    assert "the rooms its dead end runs through" in unmarked["not_measured"]["corridor_in_work_area"]


# ---- EBCNYS 804.5.1.1: the separate exits every room of the work area reaches (story_rooms_exits_reached) ------

def _reach_story(marks, split=False):
    """The exits-reached layout (test_routes_exits_reached.corridor: a corridor with an exit at each end, bedrooms b0 to
    b2 off it), each room marked as `marks` gives ({room id: True, False or absent}); `split`: a wall across the
    corridor, so each bedroom reaches one exit only. The story part, measured and annotated."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor
    desc = corridor(split=split)
    for r in desc["rooms"]:
        if r["id"] in marks:
            r["in_work_area"] = marks[r["id"]]
    (story,) = measure(desc)["parts"]["story"]
    return story


ALL_IN = {"c": True, "c2": True, "b0": True, "b1": True, "b2": True}


def test_every_room_on_the_story_reaching_two_exits_gives_two():
    """By hand: each bedroom's one door opens onto the corridor, which runs to exit x at its west end and y at its east
    (35.5 ft apart, over half the story's 44.5 ft diagonal): two separate exits each, so the fewest any room on the story
    reaches is 2. One bedroom in, the others out: still every room's, 2."""
    assert _reach_story(ALL_IN)["measures"][work_area.STORY_EXITS] == 2
    one = _reach_story({"c": False, "b0": True, "b1": False, "b2": False})
    assert one["measures"][work_area.STORY_EXITS] == 2


def test_a_room_of_the_work_area_reaching_one_exit_is_never_counted_two():
    """A wall across the corridor: b0 and b1 reach x only, b2 y only. Their reach isn't two, so the story's figure isn't
    measured (it says which room and why), never 1 or 2 guessed."""
    story = _reach_story({**ALL_IN}, split=True)
    assert work_area.STORY_EXITS not in story["measures"]
    assert "reaches two separate exits isn't shown" in story["not_measured"][work_area.STORY_EXITS]


def test_a_room_outside_the_work_area_reaching_one_exit_holds_the_figure():
    """Review of 804.5.1.1 (a cold reviewer): rooms outside the work area were left out, though 804.5.1 asks of the
    story and 1006.3 of all its spaces. A wall across the corridor, only b2 (reaching y alone) marked out: no figure."""
    story = _reach_story({"c": True, "c2": True, "b0": True, "b1": True, "b2": False}, split=True)
    assert work_area.STORY_EXITS not in story["measures"]
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))   # round 4: one whose rooms in the work area
    from test_routes_exits_reached import corridor                      # reach two, those out of it (b1 and its
    desc = corridor(served=True)                                         # living room l1) not: no figure
    for r in desc["rooms"]:
        if r["id"] in ("c", "b0", "b2", "b1", "l1"):
            r["in_work_area"] = r["id"] not in ("b1", "l1")
    (story,) = measure(desc)["parts"]["story"]
    assert work_area.STORY_EXITS not in story["measures"]


def test_exits_close_together_are_never_two_separate_exits():
    """Review of 804.5.1.1: two doors to outside about 3 ft apart at one end of the corridor (one in its south wall) passed as two separate exits;
    under half the story's diagonal apart (1007.1.1) they aren't shown separate: no figure."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor
    from routes_layouts import door
    desc = corridor(exits=("x",))
    desc["doors"].append(door("dz", (2.5, -6.75), (1, 0), ("c", "outside"), exit_id="z"))   # 2 ft from x
    for r in desc["rooms"]:
        r["in_work_area"] = True
    (story,) = measure(desc)["parts"]["story"]
    assert work_area.STORY_EXITS not in story["measures"]
    assert "diagonal" in story["not_measured"][work_area.STORY_EXITS]
    desc["doors"][-1] = door("dz", (19.0, -6.75), (1, 0), ("c", "outside"), exit_id="z")   # round 4: about 0.4 of the
    (story,) = measure(desc)["parts"]["story"]                          # diagonal apart, over a third: never two
    assert work_area.STORY_EXITS not in story["measures"]
    assert "(under half)" in story["not_measured"][work_area.STORY_EXITS]


def test_a_story_with_no_door_to_outside_is_never_shown_to_reach_two_exits():
    """Review of 804.5.1.1: on a story with no door to outside, a stair's door counts as an exit for the sleeping rooms'
    reach, but whether the stair reaches the exit discharge isn't shown on it (a building with no door out passed).
    The corridor's two exits made stair enclosures entered from it, with no door out: no figure."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor
    desc = corridor()
    for dd in desc["doors"]:
        if dd["id"] in ("dx", "dy"):
            dd["sides"] = [dd["sides"][0], "s" + dd["id"]]
            dd["exit_kind"] = "exit_enclosure"
            dd["exit_id"] = "s" + dd["id"]
    from routes_layouts import rect, room
    desc["rooms"] += [room("sdx", rect(-10, -6.5, -0.5, -0.5), use="other"),
                      room("sdy", rect(36, -6.5, 46, -0.5), use="other")]
    from test_routes_exits_reached import outline                       # round 4: the stairs inside the story's
    desc["story_outlines"] = [outline(-10.5, -7, 46.5, 18.5)]           # outline, so its diagonal is measured and
    for r in desc["rooms"]:                                             # only the door-out test holds the figure
        r["in_work_area"] = True
    (story,) = measure(desc)["parts"]["story"]
    assert work_area.STORY_EXITS not in story["measures"]
    # (merge train 2: since #345 and #355, a stair not traced to its door out is no exit at all, so the reach says
    # so before this test's own reason is reached; either way the figure is withheld)
    why = story["not_measured"][work_area.STORY_EXITS]
    assert "no door on the story leads outside" in why or "not traced" in why, why


def test_a_story_with_no_door_to_outside_counts_its_rooms_two_exits_where_each_stair_is_traced():
    """Merge train 2 kept #351's guard (no door on the story leads outside) where both stairs trace; #351's follow-up
    (the coordinator) drops it where every exit a room reaches is traced to its door out: each bedroom reaches two
    traced stairs, so 804.5.1.1's figure is 2. One stair untraced: still not shown, saying so."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import _upper_two_stairs, discharged
    desc = discharged(_upper_two_stairs(), ("SW", "SE"))
    for r in desc["rooms"]:
        r["in_work_area"] = True
    got = measure(desc)["parts"]
    assert got["space"] and next(p for p in got["space"] if p["id"] == "b0")["more"]["exits_reached"]["two"] is True
    upper = next(p for p in got["story"] if p["id"] != "L0")
    assert upper["measures"][work_area.STORY_EXITS] == 2
    desc = discharged(_upper_two_stairs(), ("SW",))
    for r in desc["rooms"]:
        r["in_work_area"] = True
    upper = next(p for p in measure(desc)["parts"]["story"] if p["id"] != "L0")
    assert work_area.STORY_EXITS not in upper["measures"]
    desc = discharged(_upper_two_stairs(), ("SW", "SE"))      # traced by plan alone (no flights drawn): not shown
    desc.pop("stairs")
    for r in desc["rooms"]:
        r["in_work_area"] = True
    upper = next(p for p in measure(desc)["parts"]["story"] if p["id"] != "L0")
    assert work_area.STORY_EXITS not in upper["measures"]

def test_a_story_with_no_room_of_the_work_area_passes_on_its_work_area_alone():
    """Every room marked out: the story has no work area (804.5.1.1's rule passes it on story_has_work_area); its
    figure is still every room's, 2."""
    story = _reach_story({k: False for k in ALL_IN})
    assert story["measures"]["story_has_work_area"] is False
    assert story["measures"][work_area.STORY_EXITS] == 2


def test_a_branch_drawn_as_its_own_room_is_in_that_room_alone():
    """Review round 3 of 804.8: a T, the branch x (x 20 to 28, y 8 to 48) drawn as its own room off the corridor y (a
    60 ft run, 8 ft wide, an exit at each end). Its dead end runs from x's closed end down to point C on y's centre line,
    the last 4 ft across y's floor, so it read as in both rooms and, with x marked in the work area and y out, needed a
    person's check. The run past the mouth (y 8) is the corridor it joins: by hand, 40 ft in x alone; x in, y out, the
    dead end is in the work area; x out, y in, it isn't."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    doors = [door("a", (-0.25, 4), (0, 1), ("y", "outside"), exit_id="A"),
             door("b", (60.25, 4), (0, 1), ("y", "outside"), exit_id="B")]

    def corridors(xm, ym):
        rooms = [room("y", rect(0, 0, 60, 8), in_work_area=ym), room("x", rect(20, 8, 28, 48), in_work_area=xm)]
        desc = description(rooms, doors, passages=[(("y", "x"), [(20, 8), (28, 8)])])
        parts = _corridors_only(desc)["parts"]
        return {c["id"]: c for c in parts["corridor"]}
    x = corridors(True, False)["x"]
    assert x["more"]["dead_end"]["rooms"] == ["x"] and abs(x["measures"]["corridor_dead_end_length"] - 44) < 0.01
    assert x["measures"]["corridor_in_work_area"] is True
    assert corridors(False, True)["x"]["measures"]["corridor_in_work_area"] is False


def _door_branch(doors):
    """A 20 ft dead-end corridor d (x 30 to 50, y 10.5 to 50.5) beside m (x 0 to 80, y 0 to 10, an exit at each end),
    joined only by `doors` [(x, clear width)] in the 6 in wall: the corridor parts by id."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    ds = [door("a", (-0.25, 5), (0, 1), ("m", "outside"), exit_id="A"),
          door("b", (80.25, 5), (0, 1), ("m", "outside"), exit_id="B")]
    ds += [door(f"x{i}", (x, 10.25), (1, 0), ("m", "d"), width=w) for i, (x, w) in enumerate(doors)]
    parts = measure(description([room("m", rect(0, 0, 80, 10)), room("d", rect(30, 10.5, 50, 50.5))], ds))["parts"]
    return {c["id"]: c for c in parts["corridor"]}


def test_a_dead_end_left_only_through_doors_is_flagged_through_a_door():
    """Review round 3 of 804.8 (a cold reviewer): d is left only through two doors at its end (5 ft and 3 ft), so its
    least width is the narrower door's 3 ft, but it walked no door and wasn't flagged: a fail on that width stood,
    though by the door that never narrows it (or ICC 68-23's division) 40 ft is under 2.5 x 20. Flagged now, so 804.8's
    review on a door holds; and the dead end is d's alone, its rooms up to the door."""
    d = _door_branch([(38, 5.0), (43, 3.0)])["d"]
    assert d["measures"]["corridor_dead_end_least_width"] == 3.0
    assert d["measures"]["corridor_dead_end_through_door"] is True and d["more"]["dead_end"]["rooms"] == ["d"]


def test_a_branch_joined_by_one_door_is_in_its_own_room_alone():
    """Review round 3 of 804.8: a branch reached through one 3 ft door walked on across the door onto m's floor, so it
    read as in both rooms, and with one marked in the work area and the other out, a person's check. Its mouth is the
    door: by hand the dead end is d's alone (and runs through the door: flagged)."""
    d = _door_branch([(40, 3.0)])["d"]
    assert d["more"]["dead_end"]["rooms"] == ["d"] and d["measures"]["corridor_dead_end_through_door"] is True


def test_a_door_the_dead_end_passes_is_flagged_though_it_isnt_its_narrowest_place():
    """Review round 4 of 804.8 (a cold reviewer): a dead-end corridor w (x 0 to 19.75, 6 ft) joined to e (an exit at its
    east end, one in its north wall at x 40) by a 4 ft door; casework in w leaves 2.5 ft, its least width. The door
    wasn't flagged (it isn't the least width), so a fail stood, though a door may divide the dead end's length, each
    part within the limits (ICC 68-23): every door between corridor rooms it passes is flagged now."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import description, door, rect, room
    w = room("w", rect(0, 0, 19.75, 6), obstructions=[rect(5, 0, 15, 3.5)])
    e = room("e", rect(20.25, 0, 120, 6))
    desc = description([w, e], [door("x", (20, 3), (0, 1), ("w", "e"), width=4.0),
                                door("a", (120.25, 3), (0, 1), ("e", "outside"), exit_id="A"),
                                door("b", (40, 6.25), (1, 0), ("e", "outside"), exit_id="B")])
    (part,) = [c for c in measure(desc)["parts"]["corridor"] if c["id"] == "w"]
    assert part["measures"]["corridor_dead_end_least_width"] == 2.5
    assert part["measures"]["corridor_dead_end_through_door"] is True


def test_a_dead_end_across_the_line_is_a_persons_check_whatever_its_rooms_not_marked_say():
    """Review round 4 of 804.8: rooms marked in the work area and out of it, and one not marked: the ask was to mark that
    room, though marked either way the dead end still runs across the line. A person's check now."""
    parts = _split_branch(False)
    x = parts["x"]
    x["more"]["dead_end"]["rooms"] = ["x", "y", "z"]
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from routes_layouts import rect, room
    desc_rooms = [room("y", [(0, 0), (60, 0), (60, 8), (0, 8)], in_work_area=True),
                  room("x", rect(20, 48, 28, 58), in_work_area=False), room("z", rect(0, 9, 5, 12))]
    import copy
    ps = {"corridor": [copy.deepcopy(x)], "space": [], "story": [], "means_of_egress_door": []}
    ps["corridor"][0]["measures"].pop("corridor_in_work_area", None)
    ps["corridor"][0]["not_measured"].pop("corridor_in_work_area", None)
    work_area.annotate(ps, {"rooms": desc_rooms})
    got = ps["corridor"][0]
    assert "marked in it and out of it" in got["not_measured"]["corridor_in_work_area"]
    assert got["more"]["corridor_in_work_area"].get(work_area.PERSON_CHECK_MARK) is True
