"""A space's own exit separation (BCNYS 1007.1.1, GOD-136): `space_exit_remoteness_ratio`, the distance between the
two farthest-apart exit access doorways of a room (nearest edges of their clear openings, each through its whole
wall) over the room's longest diagonal. Hand figures in each test."""

import math
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).parent))
from routes_layouts import description, door, rect, room  # noqa: E402

from model_measurement.routes import SPACE_RATIO, SPACE_ROUTED, SPACE_ROUTED_MORE, UNTRACED_WITHHELD, measure  # noqa
from model_measurement.routes.stops import Stop  # noqa: E402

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


DIAGONAL = math.hypot(30, 20) * FT            # 432.67 in: the room's corners (0, 0) and (30, 20)


def test_two_doors_at_either_end_of_the_wall_are_21_ft_apart_over_a_36_ft_diagonal():
    """Openings 1.5-4.5 and 25.5-28.5 ft along the wall: 21 ft (252 in) between their nearest edges; 252 / 432.67 =
    0.582, more than 1/2."""
    p = space(shop())
    assert p["measures"]["space_exit_count"] == 2
    assert p["measures"][SPACE_RATIO] == pytest.approx(21 * FT / DIAGONAL)
    assert p["measures"][SPACE_RATIO] == pytest.approx(0.5824, abs=1e-4)
    assert p["more"][SPACE_RATIO] == {"doors": ["d0", "d1"], "apart_in": 252.0, "diagonal_in": round(DIAGONAL, 2)}


def test_two_doors_side_by_side_are_4_ft_apart():
    """Openings 1.5-4.5 and 8.5-11.5 ft: 4 ft (48 in); 48 / 432.67 = 0.111, under 1/3: never read as placed apart."""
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
