"""A space's own exit separation (BCNYS 1007.1.1, GOD-136): `space_exit_remoteness_ratio`, the distance between the
two farthest-apart exit access doorways of a room (nearest edges of their clear openings, each through its whole
wall) over the room's longest diagonal. Hand figures in each test."""

import copy
import math
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).parent))
from routes_layouts import description, door, rect, room  # noqa: E402

from model_measurement.routes import SPACE_RATIO, SPACE_ROUTED, SPACE_ROUTED_MORE, UNTRACED_WITHHELD, measure  # noqa
from model_measurement.routes.stops import STOPS, Stop  # noqa: E402

FT = 12.0


def shop(xs=(3, 27), passage=False):
    """A room r 0-30 by 0-20 ft, its doors (36 in clear, in a 6-in wall) centred at each x of `xs` on its south wall,
    onto a corridor -20 to 40 by -6.5 to -0.5 with an exit at each end; `passage`: r also opens into a room beside
    it (30.5-40 by 0-20) without a door."""
    rooms = [room("r", rect(0, 0, 30, 20), use="day_care"), room("c", rect(-20, -6.5, 40, -0.5), pass_through=True)]
    doors = [door(f"d{i}", (x, -0.25), (1, 0), ("r", "c")) for i, x in enumerate(xs)]
    doors += [door("w", (-20.25, -3.5), (0, 1), ("c", "outside"), exit_id="A"),
              door("e", (40.25, -3.5), (0, 1), ("c", "outside"), exit_id="B")]
    passages = []
    if passage:
        rooms.append(room("k", rect(30, 0, 40, 20), use="day_care"))
        passages.append((("r", "k"), [(30, 0), (30, 20)]))
    return description(rooms, doors, passages)


def space(desc, rid="r") -> dict:
    return next(p for p in measure(desc)["parts"]["space"] if p["id"] == rid)


DIAGONAL = math.hypot(31, 21) * FT            # 449.33 in: the room grown by its 6-in walls, (-0.5, -0.5) to (30.5, 20.5)


def test_two_doors_at_either_end_of_the_wall_are_21_ft_apart_over_a_36_ft_diagonal():
    """Openings 1.5-4.5 and 25.5-28.5 ft along the wall: 21 ft (252 in) between their nearest edges; the diagonal to
    the room grown all round by the thickest wall read on its story (6-in walls: 31 x 21 ft) 449.33 in; 252 / 449.33 = 0.561, more than 1/2."""
    p = space(shop())
    assert p["measures"]["space_exit_count"] == 2
    assert p["measures"][SPACE_RATIO] == pytest.approx(21 * FT / DIAGONAL)
    assert p["measures"][SPACE_RATIO] == pytest.approx(0.5608, abs=1e-4)
    assert p["more"][SPACE_RATIO] == {"doors": ["d0", "d1"], "apart": pytest.approx(21.0),
                                      "diagonal": pytest.approx(DIAGONAL / FT)}


def test_two_doors_side_by_side_are_4_ft_apart():
    """Openings 1.5-4.5 and 8.5-11.5 ft: 4 ft (48 in); 48 / 449.33 = 0.107, under 1/3: never read as placed apart."""
    p = space(shop(xs=(3, 10)))
    assert p["measures"][SPACE_RATIO] == pytest.approx(4 * FT / DIAGONAL)
    assert p["measures"][SPACE_RATIO] < 1 / 3


def test_three_doors_the_two_farthest_apart_count():
    """Doors at 3, 10 and 27 ft: the farthest pair, d0 and d2, 21 ft apart (1007.1.1.1: the two farthest apart)."""
    p = space(shop(xs=(3, 10, 27)))
    assert p["measures"]["space_exit_count"] == 3
    assert p["measures"][SPACE_RATIO] == pytest.approx(21 * FT / DIAGONAL)
    assert p["more"][SPACE_RATIO]["doors"] == ["d0", "d2"]


def test_one_door_is_0_as_parts_yaml_says():
    p = space(shop(xs=(15,)))
    assert p["measures"]["space_exit_count"] == 1 and p["measures"][SPACE_RATIO] == 0.0
    assert SPACE_RATIO not in p["more"]


def test_a_room_open_to_another_without_a_door_is_never_given_a_ratio():
    """An open plan drawn as two rooms (r and k, a passage between): the space runs on beyond r, its diagonal longer,
    so r's own ratio could read its doors as farther apart than the space's are (a false pass)."""
    p = space(shop(passage=True))
    assert SPACE_RATIO not in p["measures"]
    assert p["not_measured"][SPACE_RATIO] == Stop("space_ratio_open", name="r").reason


def test_the_ratio_is_withheld_wherever_the_exit_count_is():
    """It rests on the same doors as the exit count (the routes' exit access): every list that withholds or confirms
    the count holds it too (a story left partly out, an untraced stair, a room served through another)."""
    assert SPACE_RATIO in SPACE_ROUTED and SPACE_RATIO in SPACE_ROUTED_MORE and SPACE_RATIO in UNTRACED_WITHHELD


def test_no_exit_on_the_story_leaves_it_not_measured_with_the_counts_reason():
    desc = shop()
    desc["doors"] = [d for d in desc["doors"] if d["id"] not in ("w", "e")]
    p = space(desc)
    assert SPACE_RATIO not in p["measures"] and "space_exit_count" not in p["measures"]
    assert p["not_measured"][SPACE_RATIO] == p["not_measured"]["space_exit_count"]


def lobby():
    """A lobby b 0-16 by 0-4 ft (doors centred at x 2 and 14 onto the corridor), two rooms a1 (0-8) and a2 (8.5-16)
    by 4.5-40 ft each with one door into the lobby and no other way out (round 1 of the review)."""
    rooms = [room("b", rect(0, 0, 16, 4), use="day_care", pass_through=True),
             room("a1", rect(0, 4.5, 8, 40), use="day_care"), room("a2", rect(8.5, 4.5, 16, 40), use="day_care"),
             room("c", rect(-20, -6.5, 40, -0.5), pass_through=True)]
    doors = [door("d0", (2, -0.25), (1, 0), ("b", "c")), door("d1", (14, -0.25), (1, 0), ("b", "c")),
             door("x1", (4, 4.25), (1, 0), ("a1", "b")), door("x2", (12, 4.25), (1, 0), ("a2", "b")),
             door("w", (-20.25, -3.5), (0, 1), ("c", "outside"), exit_id="A"),
             door("e", (40.25, -3.5), (0, 1), ("c", "outside"), exit_id="B")]
    return description(rooms, doors)


def test_a_room_others_pass_through_reads_its_doors_against_the_area_they_serve_too():
    """Openings 0.5-3.5 and 12.5-15.5 ft: 9 ft apart. The lobby alone, grown by its 6-in walls (17 x 5 ft): 9 / 17.72
    = 0.508 (over 1/2); with a1 and a2, whose only way out is through it (1007.1.1: "the area to be served"), -0.5 to
    16.5 by -0.5 to 40.5 ft: 9 / 44.38 = 0.203. Two readings, so a rule passes only on the larger area: never the
    lobby's own 0.508 alone."""
    p = space(lobby(), "b")
    assert SPACE_RATIO not in p["measures"]
    got = {tuple(r["named"].items())[0][1]: r["value"] for r in p["readings"][SPACE_RATIO]}
    assert got["room_alone"] == pytest.approx(9 / math.hypot(17, 5))
    assert got["with_rooms_passing_through"] == pytest.approx(9 / math.hypot(17, 41))
    assert p["more"][SPACE_RATIO]["rooms_through"] == ["a1", "a2"]
    assert p["not_measured"][SPACE_RATIO] == Stop("space_ratio_readings", name="b", rooms="a1, a2").reason


def test_two_doors_into_one_exit_are_never_measured_apart():
    """Both of the room's doors open straight outside into one exit (A): one exit, not two placed apart (as the
    story's ratio, straight._exits); 0, never 21 ft over the diagonal."""
    desc = description([room("r", rect(0, 0, 30, 20), use="day_care")],
                       [door("d0", (3, -0.25), (1, 0), ("r", "outside"), exit_id="A"),
                        door("d1", (27, -0.25), (1, 0), ("r", "outside"), exit_id="A")])
    p = space(desc)
    assert p["measures"]["space_exit_count"] == 2
    assert p["measures"][SPACE_RATIO] == 0.0 and p["more"][SPACE_RATIO]["one_exit"] is True
    desc["doors"][1]["exit_id"] = "B"                    # two exits: 21 ft apart
    assert space(desc)["measures"][SPACE_RATIO] == pytest.approx(21 * FT / DIAGONAL)


def test_a_room_open_to_one_behind_it_brings_that_room_into_the_area_served_too():
    """Round 2 of the review: a1 (0-8 by 4.5-20 ft) opens into the lobby by a door and, without a door, into a1k
    (0-8 by 20-40 ft), whose only way out is through a1 and the lobby: the area served runs to y 40 (a1k), so the
    reading with the rooms through is 9 / hypot(17, 41) = 0.203, never a1's 0.35."""
    desc = lobby()
    desc["rooms"] = [r for r in desc["rooms"] if r["id"] != "a2"]
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "x2"]
    for r in desc["rooms"]:
        if r["id"] == "a1":
            r["floor"] = [list(p) for p in rect(0, 4.5, 8, 20)]
    desc["rooms"].append(room("a1k", rect(0, 20, 8, 40), use="day_care"))
    desc["passages"] = [{"rooms": ["a1", "a1k"], "line": [[0, 20], [8, 20]]}]
    p = space(desc, "b")
    got = {tuple(r["named"].items())[0][1]: r["value"] for r in p["readings"][SPACE_RATIO]}
    assert p["more"][SPACE_RATIO]["rooms_through"] == ["a1", "a1k"]
    assert got["with_rooms_passing_through"] == pytest.approx(9 / math.hypot(17, 41))


def test_a_room_not_read_behind_the_room_stops_the_area_served():
    """Round 2: a room reached through the room's other doors that isn't read (a story read in part) is never left
    out of the area its doorways serve."""
    from types import SimpleNamespace
    from model_measurement.routes import _served_rooms
    d = SimpleNamespace(id="i", face={"b": 1, "x": -1}, sides=("b", "x"), exit_kind=None)
    story = SimpleNamespace(doors={"i": d}, passages=[], rooms={"b": SimpleNamespace(name="b"), "x": None})
    with pytest.raises(Stop) as e:
        _served_rooms(story, SimpleNamespace(id="b", name="b"), set(), {})
    assert e.value.key == "space_ratio_unread"


def test_a_ratio_given_as_two_readings_is_withheld_with_the_count_on_a_story_with_an_untraced_stair():
    """Round 3 of the review: a living room l1 (two doors onto the corridor, a bedroom behind it) on a story whose
    east stair isn't traced to its door out: its exit count is withheld, and its ratio's two readings with it, the
    same reason (a door of it may reach only the untraced stair), never the readings' own."""
    from test_routes_exits_reached import corridor, discharged, outline
    d = corridor(exits=(), served=True)
    d["story_outlines"] = [outline(-9.5, -7, 45, 18.5)]
    d["rooms"] += [room("SW", rect(-9, -6.5, -0.5, -0.5), use="other", lockable=True),
                   room("SE", rect(36, -6.5, 44.5, -0.5), use="other", lockable=True)]
    d["doors"] += [door("dW", (-0.25, -3.5), (0, 1), ("c", "SW"), exit_id="SW", kind="exit_enclosure", width=2.5),
                   door("dE", (35.75, -3.5), (0, 1), ("c", "SE"), exit_id="SE", kind="exit_enclosure", width=2.5),
                   door("e1b", (12 + 9, -0.25), (1, 0), ("l1", "c"))]
    traced = next(p for p in measure(discharged(copy.deepcopy(d), ("SW", "SE")))["parts"]["space"]
                  if p["id"] == "l1" and p.get("within") == "L1")
    assert SPACE_RATIO in traced["readings"]                 # both traced: the two readings
    p = next(p for p in measure(discharged(d, ("SW",)))["parts"]["space"] if p["id"] == "l1" and p.get("within") == "L1")
    assert "space_exit_count" not in p["measures"]
    assert SPACE_RATIO not in p["measures"] and SPACE_RATIO not in (p.get("readings") or {})
    assert p["not_measured"][SPACE_RATIO] == p["not_measured"]["space_exit_count"]


def test_a_room_beyond_one_of_its_exit_access_doorways_counts_in_the_area_served_too():
    """Round 4 of the review: the lobby's third doorway (x 8, north) opens into a hall q (0-16 by 4.5-40 ft) with an
    exit of its own: a way out of the lobby, but the hall's people may come back through the lobby to its other two
    doorways, so the hall counts in the area they serve: 9 ft (d0 to d1) over hypot(17, 41), never the lobby's own."""
    desc = lobby()
    desc["rooms"] = [r for r in desc["rooms"] if r["id"] not in ("a1", "a2")]
    desc["doors"] = [d for d in desc["doors"] if d["id"] not in ("x1", "x2")]
    desc["rooms"].append(room("q", rect(0, 4.5, 16, 40), use="day_care", pass_through=True))
    desc["doors"] += [door("dq", (8, 4.25), (1, 0), ("b", "q")),
                      door("qx", (16.25, 30), (0, 1), ("q", "outside"), exit_id="Q")]
    p = space(desc, "b")
    assert p["measures"]["space_exit_count"] == 3 and p["more"]["exit_access"] == ["d0", "d1", "dq"]
    got = {tuple(r["named"].items())[0][1]: r["value"] for r in p["readings"][SPACE_RATIO]}
    assert p["more"][SPACE_RATIO]["rooms_through"] == ["q"]
    assert got["with_rooms_passing_through"] == pytest.approx(9 / math.hypot(17, 41))


def test_a_room_off_the_hall_beyond_a_doorway_counts_too():
    """The second focused review after round 4: the hall q beyond the lobby's doorway counts, and so does a room q2
    whose only way out is through q: its people are where q's are, and may come back through the lobby too."""
    desc = lobby()
    desc["rooms"] = [r for r in desc["rooms"] if r["id"] not in ("a1", "a2")]
    desc["doors"] = [d for d in desc["doors"] if d["id"] not in ("x1", "x2")]
    desc["rooms"] += [room("q", rect(0, 4.5, 16, 40), use="day_care", pass_through=True),
                      room("q2", rect(0, 40.5, 16, 60), use="day_care")]
    desc["doors"] += [door("dq", (8, 4.25), (1, 0), ("b", "q")),
                      door("qx", (16.25, 30), (0, 1), ("q", "outside"), exit_id="Q"),
                      door("q2d", (8, 40.25), (1, 0), ("q2", "q"))]
    p = space(desc, "b")
    assert p["more"][SPACE_RATIO]["rooms_through"] == ["q", "q2"]


@pytest.mark.parametrize("unread", ["clear_width", "sides"])
def test_a_door_not_read_leaves_no_ratio_on_its_story(unread):
    """#633's review round 1: a doorway not read as a door (its width or its sides not given) never reaches the
    ratio: the story's routes stop on it, so the room's ratio is not measured, with the story's own reason, and no
    stop of the ratio's own is needed (the one it had could never run)."""
    desc = shop(xs=(3, 10, 27))
    d2 = next(d for d in desc["doors"] if d["id"] == "d2")
    if unread == "sides":
        d2.pop("sides")
    else:
        d2["plan"].pop("clear_width")
    p = space(desc)
    assert SPACE_RATIO not in p["measures"] and not (p.get("readings") or {}).get(SPACE_RATIO), p
    assert "the door d2 isn't read" in p["not_measured"][SPACE_RATIO], p["not_measured"][SPACE_RATIO]
    assert "space_ratio_doorway" not in STOPS
