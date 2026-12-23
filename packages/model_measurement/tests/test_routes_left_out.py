"""A story's rooms read are traced without the parts of it left out (floor.without_left_out; routes._without_left_out):
a room not read, a room whose floor has no slab under it somewhere, an enclosed space with no room, a door not read.
Before, any one of them stopped every route on the story (Europa, 2026-12-02: 7 enclosed areas with no Room and the
rooms whose floors weren't read left no route traced on its first floor).

What is traced is shown (each room's travel, the exits reached, the greatest over the rooms traced), never a verdict
and never a bound either way: a way through a part left out may be shorter, and a door left out takes its jambs'
12-in clearance with it (review round 1: a route then ran closer to the jamb than the building allows, 52.7 ft where
the room's own common path is 53.8). Every figure of the story and of its rooms stays not measured. Each test fails
if the change is undone."""

import sys
from pathlib import Path

from model_measurement.routes import LEFT_OUT, SOLID, measure
from model_measurement.routes.floor import read, without_left_out
from model_measurement.routes.stops import STOPS
from rule_format.parts import rows

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402


def _layout(y_unconfirmed=False, cut_off=False, extra_rooms=(), extra_doors=()):
    """Office a (0-10 by 0-10), a hall y beside it (10.5-20.5 by 0-10) with an exit door out its south wall, and a
    corridor c along the north of both (0-40 by 10.5-14) with an exit at its far end. From a, the near way out is through
    y; the far one along c. With `cut_off`, a store b (21-31 by 0-10) whose only door is into y."""
    y = room("y", rect(10.5, 0, 20.5, 10), use="corridor",
             unconfirmed=[rect(10.5, 0, 20.5, 10)] if y_unconfirmed else ())
    rooms = [room("a", rect(0, 0, 10, 10), use="other", lockable=False), y,
             room("c", rect(0, 10.5, 40, 14), use="corridor")]
    doors = [door("ay", (10.25, 5), (0, 1), ("a", "y")), door("ye", (15, -0.25), (1, 0), ("y", "outside"), exit_id="ye"),
             door("ac", (5, 10.25), (1, 0), ("a", "c")), door("ce", (40.25, 12), (0, 1), ("c", "outside"), exit_id="ce")]
    if cut_off:
        rooms.append(room("b", rect(21, 0, 31, 10), use="other", lockable=False))
        doors.append(door("yb", (20.75, 5), (0, 1), ("y", "b")))
    return description(rooms + list(extra_rooms), doors + list(extra_doors))


def _parts(desc):
    got = measure(desc)["parts"]
    return got["story"][0], {p["id"]: p for p in got["space"]}


def _rule(limit, kind="space", measure_name="space_common_path"):
    return {"id": "synthetic.common_path", "kind": "rule", "topic": "egress", "title": "SYNTHETIC common path",
            "for_each": kind, "when_none": "not_applicable", "check": f"{measure_name} <= {limit}"}


def _outcome(rule, part, kind="space"):
    [row] = [r for r in rows(rule, {kind: [part]}, {}, {}) if r.get("id") == part["id"]]
    return row["outcome"]


def test_a_room_left_out_never_stops_the_rest_and_nothing_traced_is_a_verdict():
    # all read: a has two ways out (through y, and along c), its common path measured
    story, spaces = _parts(_layout())
    assert "space_common_path" in spaces["a"]["bounds"] and LEFT_OUT not in story["more"]    # (at most: GOD-152)

    # y's floor has no slab under it: y is left out, never walked, so a's one way out is along c to the far exit; the
    # rooms read are traced and shown, every figure still not measured, and no bound is sent
    story, spaces = _parts(_layout(y_unconfirmed=True))
    traced = story["more"][LEFT_OUT]
    assert set(traced["left_out"]) == {"y"} and traced["exits"] == ["ce"]
    assert set(traced["rooms"]) == {"a", "c"} and traced["rooms"]["a"]["exit_reached"] == "ce"
    assert traced["rooms"]["a"]["travel"] > 40                     # along c to its far end
    a = spaces["a"]
    assert "space_common_path" not in a["measures"] and "bounds" not in a
    for limit in (10, 30, 75, 1000):                               # never a pass, never a fail
        assert _outcome(_rule(limit), a) == "needs_review"


def test_a_door_left_out_takes_its_jambs_rings_with_it_so_nothing_traced_is_a_bound():
    # review round 1: a's door into y near its corner (2.5 ft along); y left out, the door goes, and its jambs' 12-in
    # rings with it: a's common path among the rooms read is shorter than a's own (52.7 ft against 53.8), so it is never
    # sent as the most a's can be (a limit of 53 ft would have passed a room whose common path is 53.8)
    def layout(unconfirmed):
        rooms = [room("a", rect(0, 0, 10, 10), use="other", lockable=False),
                 room("y", rect(10.5, 0, 20.5, 10), use="other", lockable=True,
                      unconfirmed=[rect(10.5, 0, 20.5, 10)] if unconfirmed else ()),
                 room("c", rect(0, 10.5, 40, 14), use="corridor")]
        return description(rooms, [door("ac", (1.5, 10.25), (1, 0), ("a", "c")), door("ay", (10.25, 2.5), (0, 1), ("a", "y")),
                                   door("ce", (40.25, 12), (0, 1), ("c", "outside"), exit_id="ce")])
    own = _parts(layout(False))[1]["a"]
    assert own["measures"]["space_common_path"] > 53 and _outcome(_rule(53), own) == "fail"
    # GOD-14: y is now taken as solid, its door kept closed with its jambs' rings (floor.solid), and y can be locked,
    # so no route crosses it: a's own figure, exactly (test_routes_solid.py), the fail as sound as the read one
    a = _parts(layout(True))[1]["a"]
    assert a["measures"]["space_common_path"] == own["measures"]["space_common_path"]
    assert _outcome(_rule(53), a) == "fail"
    # the deleting tracing (still shown where the solid reading is refused) is never stated as a bound (review round 2)
    assert "a pass is sound" not in without_left_out.__doc__ and "no bound" in without_left_out.__doc__


def test_the_storys_figures_stay_not_measured_and_the_greatest_over_the_rooms_read_is_no_verdict():
    story, _ = _parts(_layout(y_unconfirmed=True))
    assert "egress_travel_distance" not in story["measures"] and "story_exit_count" not in story["measures"]
    assert "common_path_of_travel" not in story["measures"]
    figure = story["more"]["egress_travel_distance"]
    assert figure["figure"] > 40 and figure["room"] == "a" and "not a verdict" in figure["label"]
    assert "no bound either way" in figure["label"]
    assert figure["room_ids_not_measured"]["y"]["stop"] == "room_left_out"
    assert figure["room_ids_not_measured"]["y"]["why"].startswith("y isn't traced")
    # a story rule never passes on it, however generous the limit (y may hold the most remote point)
    assert _outcome(_rule(1000, "story", "egress_travel_distance"), story, "story") == "needs_review"


def test_a_room_whose_only_way_out_runs_through_a_room_left_out_needs_review_never_no_route():
    story, spaces = _parts(_layout(y_unconfirmed=True, cut_off=True))
    b = story["more"][LEFT_OUT]["rooms"]["b"]
    assert b["travel"].startswith("no route out of b is found among the rooms read")
    assert "that isn't read (y)" in b["travel"]
    assert "bounds" not in spaces["b"] and "space_common_path" not in spaces["b"]["measures"]
    assert story["more"]["egress_travel_distance"]["room_ids_not_measured"]["b"]["stop"] == "way_through_left_out"
    assert _outcome(_rule(1000), spaces["b"]) == "needs_review"

    # review round 1: a storeroom s whose door into office a (which can be locked, so no route crosses it) leaves it no
    # route among the rooms read, its other door, into hall y, not read: its way out may be through that door, so it is
    # never "no route to any exit" (the panel's words for no_route_host_blocked), whatever key the route code stops with
    rooms = [room("a", rect(0, 0, 10, 10), use="other", lockable=True), room("y", rect(10.5, 0, 20.5, 10), use="corridor"),
             room("c", rect(0, 10.5, 40, 14), use="corridor"),
             room("s", rect(0, -10.5, 20.5, -0.5), use="accessory_storage", lockable=False)]
    doors = [door("yc", (15, 10.25), (1, 0), ("y", "c")), door("ac", (5, 10.25), (1, 0), ("a", "c")),
             door("ce", (40.25, 12), (0, 1), ("c", "outside"), exit_id="ce"), door("sa", (5, -0.25), (1, 0), ("s", "a")),
             {"id": "sy", "name": "sy", "level": "L1", "sides": ["s", "y"]}]                # not read: no plan
    story, _ = _parts(description(rooms, doors))
    s = story["more"]["egress_travel_distance"]["room_ids_not_measured"]["s"]
    assert s["stop"] == "way_through_left_out" and "that isn't read (sy)" in s["why"]


def test_an_enclosed_space_with_no_room_and_a_door_not_read_are_left_out_too():
    desc = _layout()
    desc["unknown_spaces"] = [{"id": "u", "name": "An enclosed area with no Room", "level": "L1"}]
    desc["doors"].append({"id": "dx", "name": "a door not read", "level": "L1", "sides": ["a", "c"]})  # no plan
    story, spaces = _parts(desc)
    traced = story["more"][LEFT_OUT]
    assert set(traced["left_out"]) == {"u", "dx"} and set(traced["rooms"]) == {"a", "y", "c"}
    assert "space_common_path" not in spaces["a"]["measures"] and "bounds" not in spaces["a"]
    # the space with no room is beside the greatest, never a door (no one starts in a door)
    assert set(story["more"]["egress_travel_distance"]["room_ids_not_measured"]) == {"u"}


def test_a_stop_of_the_whole_story_still_stops_every_route():
    # two rooms overlapping: the story's own stop, so nothing of it is traced, whatever is left out
    desc = _layout(y_unconfirmed=True, extra_rooms=[room("z", rect(1, 1, 3, 3), use="other", lockable=False)])
    assert without_left_out(read(desc).stories["L1"]) is None
    story, spaces = _parts(desc)
    assert LEFT_OUT not in story["more"] and "bounds" not in spaces["a"]


def test_exits_only_in_parts_left_out_are_never_none_marked():
    # the only exits open from y and c, both left out (their floors on no slab): the rooms read are traced and find
    # none, so nothing is traced, and why says so
    desc = _layout(y_unconfirmed=True)
    desc["rooms"][2]["floor_unconfirmed"] = [[list(p) for p in rect(0, 10.5, 40, 14)]]
    story, spaces = _parts(desc)
    assert STOPS["no_exit_read"] in story["more"][LEFT_OUT]["not_traced"]
    assert "rooms" not in story["more"][LEFT_OUT]
    # both exit doors not read (no plan): the story is never "no door marked as an exit" (both are marked)
    desc = _layout()
    for d in desc["doors"]:
        if d["id"] in ("ye", "ce"):
            del d["plan"]
    floor = read(desc).stories["L1"]
    assert STOPS["no_exit"] not in floor.stops and STOPS["no_exit_read"] in floor.stops
    assert STOPS["no_exit_read"] in floor.local_stops and {"ye", "ce"} <= set(floor.left_out)
    # with no exit marked at all, as before: the story's own stop, nothing traced
    desc = _layout()
    for d in desc["doors"]:
        d.pop("exit_kind", None), d.pop("exit_id", None)
    desc["doors"].append({"id": "dx", "name": "a door not read", "level": "L1", "sides": ["a", "c"]})
    floor = read(desc).stories["L1"]
    assert STOPS["no_exit"] in floor.stops and without_left_out(floor) is None


def test_enclosed_areas_said_together_are_each_left_out_and_the_rest_traced():
    # the merge with main's areas said together (one stop for a story's two or more enclosed areas with no Room): that
    # one stop is the areas' own, so the rooms read are still traced, each area left out on its own
    desc = _layout()
    desc["unknown_spaces"] = [{"id": "u1", "name": "An enclosed area with no Room (2 sq ft)", "level": "L1"},
                              {"id": "u2", "name": "An enclosed area with no Room (6 sq ft)", "level": "L1"}]
    floor = read(desc).stories["L1"]
    assert {"u1", "u2"} <= set(floor.left_out) and all(s in floor.local_stops for s in floor.stops)
    story, spaces = _parts(desc)
    # GOD-14: no door opens onto either, so the rooms read are measured with them taken as solid (floor.solid,
    # test_routes_solid.py): a ceiling on each room's common path (an area with no room may be crossed), the story's
    # own figures still not measured
    held = story["more"][SOLID]
    assert {"u1", "u2"} == set(held["left_out"]) and held["exact"] is False and LEFT_OUT not in story["more"]
    assert "space_common_path" in spaces["a"]["bounds"] and "space_common_path" not in spaces["a"]["measures"]
    assert "egress_travel_distance" not in story["measures"]
