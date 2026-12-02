"""A story's rooms read are traced without the parts of it left out (floor.without_left_out; routes._without_left_out):
a room not read, a room whose floor has no slab under it somewhere, an enclosed space with no room, a door not read.
Before, any one of them stopped every route on the story (Europa, 2026-12-02: 7 enclosed areas with no Room and the
rooms whose floors weren't read left no route traced on its first floor).

Taking parts away only takes ways away, so every route found is never shorter than the room's true one: a room's common
path among the rooms read is a ceiling on its own (`bounds`: a limit it meets passes, one it exceeds needs review, never
a fail). The story's own figures stay not measured: a room left out may hold the most remote point, so the greatest
over the rooms read is a figure beside the rooms left out, never a verdict. Each test fails if the change is undone."""

import sys
from pathlib import Path

from model_measurement.routes import LEFT_OUT, measure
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


def test_a_room_left_out_never_stops_the_rest_and_its_figure_is_a_ceiling_on_the_true_one():
    # all read: a has two ways out (through y, and along c), so its common path is short, about 2 ft
    story, spaces = _parts(_layout())
    true = spaces["a"]["measures"]["space_common_path"]
    assert 0 < true < 5 and "bounds" not in spaces["a"] and LEFT_OUT not in story["more"]
    assert _outcome(_rule(30), spaces["a"]) == "pass"

    # y's floor has no slab under it: y is left out, never walked, so a's one way out is along c to the far exit
    # (about 45 ft, every step of it common); it is a ceiling on a's true figure (never shorter), sent as `bounds`,
    # never as the measure
    story, spaces = _parts(_layout(y_unconfirmed=True))
    traced = story["more"][LEFT_OUT]
    assert set(traced["left_out"]) == {"y"} and traced["exits"] == ["ce"]
    assert set(traced["rooms"]) == {"a", "c"} and traced["rooms"]["a"]["exit_reached"] == "ce"
    a = spaces["a"]
    assert "space_common_path" not in a["measures"]
    ceiling = a["bounds"]["space_common_path"]["at_most"]
    assert ceiling == traced["rooms"]["a"]["common_path"] and ceiling > 40 and ceiling >= true
    # a limit the ceiling meets passes; one between the true figure and the ceiling needs review, never a fail
    assert _outcome(_rule(75), a) == "pass"
    assert _outcome(_rule(30), a) == "needs_review"
    assert _outcome(_rule(10), a) == "needs_review"          # under the true figure too: still never a fail here


def test_the_storys_figures_stay_not_measured_and_the_greatest_over_the_rooms_read_is_no_verdict():
    story, _ = _parts(_layout(y_unconfirmed=True))
    assert "egress_travel_distance" not in story["measures"] and "story_exit_count" not in story["measures"]
    assert "common_path_of_travel" not in story["measures"]
    figure = story["more"]["egress_travel_distance"]
    assert figure["figure"] > 40 and figure["room"] == "a" and "not a verdict" in figure["label"]
    assert figure["room_ids_not_measured"]["y"]["stop"] == "room_left_out"
    assert figure["room_ids_not_measured"]["y"]["why"].startswith(STOPS["room_left_out"].split("{")[0].strip() or "y")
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


def test_an_enclosed_space_with_no_room_and_a_door_not_read_are_left_out_too():
    desc = _layout()
    desc["unknown_spaces"] = [{"id": "u", "name": "An enclosed area with no Room", "level": "L1"}]
    desc["doors"].append({"id": "dx", "name": "a door not read", "level": "L1", "sides": ["a", "c"]})  # no plan
    story, spaces = _parts(desc)
    traced = story["more"][LEFT_OUT]
    assert set(traced["left_out"]) == {"u", "dx"} and set(traced["rooms"]) == {"a", "y", "c"}
    # nothing between a and its near exit is left out here: the ceiling is a's own figure, still never the measure
    assert abs(spaces["a"]["bounds"]["space_common_path"]["at_most"] - _parts(_layout())[1]["a"]["measures"]
               ["space_common_path"]) < 1e-9
    assert "space_common_path" not in spaces["a"]["measures"]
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
    assert "bounds" not in spaces["a"] and "rooms" not in story["more"][LEFT_OUT]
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


def test_an_exit_room_read_gives_no_ceilings():
    # a stair (an exit enclosure) off the corridor: its discharge needs the whole story, so no room gets a ceiling
    stair = room("s", rect(30, 14.5, 40, 24), use="other", lockable=False)
    desc = _layout(y_unconfirmed=True, extra_rooms=[stair],
                   extra_doors=[door("cs", (35, 14.25), (1, 0), ("c", "s"), exit_id="s", kind="exit_enclosure")])
    story, spaces = _parts(desc)
    assert "no_ceilings" in story["more"][LEFT_OUT]
    assert "bounds" not in spaces["a"]
