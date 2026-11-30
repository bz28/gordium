"""A stair discharging through the level of exit discharge (BCNYS 2025 1028.2 exceptions 1 and 2, p.352;
model_measurement/routes/discharge_level.py): credited as an exit on the stories above only where each condition is
known to hold, from the model or a stated fact; otherwise the stories it serves need review, saying what is missing."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from routes_layouts import door, rect, room  # noqa: E402
from test_routes_exits_reached import _upper_two_stairs, outline  # noqa: E402

from model_measurement.routes import measure  # noqa: E402

FACTS = {"sprinklered_903_3_1_1": True, "discharge_level_separated_below": True}
GROUND = {"flat": -10}


def _on_l0(r):
    r["level"], r["floor_elevation"] = "L0", -10
    return r


def _d(did, c, along, sides, **k):
    return door(did, c, along, sides, width=2.5, level="L0", **k)


def building(se_width=4, lobby_door=(44.75, 5), access_foot=None, vestibule=False):
    """The two-stair upper story (corridor c, bedrooms b0-b2, stairs SW and SE) over L0 at the ground (-10 ft): SW's
    room there has its own door out; SE's opens into a lobby L (or a vestibule V) with an exterior exit door; the
    corridor h0 runs under c into SW and into L."""
    d = _upper_two_stairs()
    d["levels"] = d["levels"] + [{"id": "L0", "name": "L0", "elevation": -10}]
    d["all_levels"] = [dict(x) for x in d["levels"]]
    d["rooms"] += [_on_l0(room("SW_0", rect(-9, -6.5, -0.5, -0.5), use="other", lockable=True)),
                   _on_l0(room("SE_0", rect(36, -6.5, 44.5, -0.5), use="other", lockable=True)),
                   _on_l0(room("h0", rect(0, -6.5, 35.5, -0.5), use="corridor", pass_through=True))]
    d["doors"] += [_d("hw", (-0.25, -3.5), (0, 1), ("h0", "SW_0"), exit_id="SW_0", kind="exit_enclosure"),
                   _d("wo", (-9.25, -3.5), (0, 1), ("SW_0", "outside"), exit_id="SW_0")]
    if vestibule:
        d["rooms"].append(_on_l0(room("V", rect(36, 0, 44.5, 8), use="lobby", pass_through=True)))
        d["doors"] += [_d("se", (40, -0.25), (1, 0), ("V", "SE_0"), exit_id="SE_0", kind="exit_enclosure"),
                       _d("vo", (44.75, 4), (0, 1), ("V", "outside"), exit_id="VO")]
        d["story_outlines"].append({**outline(-9.5, -7, 45, 8.5), "level": "L0"})
    else:
        d["rooms"].append(_on_l0(room("L", rect(0, 0, 44.5, 10), use="lobby", pass_through=True)))
        d["doors"] += [_d("hl", (20, -0.25), (1, 0), ("h0", "L")),
                       _d("se", (40, -0.25), (1, 0), ("L", "SE_0"), exit_id="SE_0", kind="exit_enclosure")]
        if lobby_door is None:                          # the door out in a room beyond the lobby, out of sight
            d["rooms"].append(_on_l0(room("L2", rect(0, 10.5, 10, 20), use="lobby", pass_through=True)))
            d["doors"] += [_d("l2", (5, 10.25), (1, 0), ("L", "L2")),
                           _d("lo", (-0.25, 15), (0, 1), ("L2", "outside"), exit_id="LO")]
            d["story_outlines"].append({**outline(-9.5, -7, 45, 20.5), "level": "L0"})
        else:
            d["doors"].append(_d("lo", lobby_door, (0, 1), ("L", "outside"), exit_id="LO"))
            d["story_outlines"].append({**outline(-9.5, -7, 45, 10.5), "level": "L0"})
    runs = [(-8, 6), (37, se_width)]
    d["stairs"] = [{"id": f"run{k}", "name": "run", "nosings": [[[x, -6, -10 + 0.6 * n], [x + w, -6, -10 + 0.6 * n]]
                                                              for n in range(1, 16)]} for k, (x, w) in enumerate(runs)]
    if access_foot is not None:                         # an exit access stair rising from the lobby
        x, y = access_foot
        d["stairs"].append({"id": "open", "name": "open stair",
                            "nosings": [[[x - 2, y + 0.9 * n, -10 + 0.6 * n], [x + 2, y + 0.9 * n, -10 + 0.6 * n]]
                                        for n in range(1, 6)]})
    return d


def _l1(d, facts=FACTS):
    (l1,) = [s for s in measure(d, ground=GROUND, facts=facts)["parts"]["story"] if s["id"] == "L1"]
    return l1


def test_a_stair_through_a_lobby_it_sees_out_of_is_an_exit_above_with_its_reading():
    """Exception 1, every condition known: SE discharges through the lobby to its door LO, seen in a straight line;
    sprinklered (903.3.1.1) and the level separated from below as stated; SE's 4 ft run against SW's 6 ft (within 50
    percent even with SW 9 in narrower); no exit access stair. L1 counts both stairs, the count standing on the
    reading."""
    l1 = _l1(building())
    assert l1["measures"]["story_exit_count"] == 2, l1["not_measured"].get("story_exit_count")
    assert "1028.2 exception 1" in l1["rests_on"]["story_exit_count"]
    assert "readily visible" in l1["rests_on"]["story_exit_count"]


def test_the_facts_not_stated_ask_by_their_marks_and_nothing_is_credited():
    l1 = _l1(building(), facts={})
    assert "story_exit_count" not in l1["measures"]
    why = l1["not_measured"]["story_exit_count"]
    assert "Gordium: Discharge level separated from below" in why and "Gordium: Sprinkler system" in why
    l1 = _l1(building(), facts={**FACTS, "discharge_level_separated_below": False})
    assert "story_exit_count" not in l1["measures"] and "stated not separated" in l1["not_measured"]["story_exit_count"]


def test_equal_stairs_are_within_a_handrails_allowance_of_half_the_width_so_need_review():
    """The coordinator: a nosing overstates the clear width a little; near 50 percent it needs review, never a pass."""
    l1 = _l1(building(se_width=6))
    assert "story_exit_count" not in l1["measures"]
    assert "handrail" in l1["not_measured"]["story_exit_count"]


def test_a_door_out_not_seen_from_the_stairs_door_or_an_open_stair_near_it_is_no_credit():
    l1 = _l1(building(lobby_door=None))
    assert "story_exit_count" not in l1["measures"] and "straight line" in l1["not_measured"]["story_exit_count"]
    l1 = _l1(building(access_foot=(40, 3)))            # 1.4: within 30 ft (or a quarter of the diagonal)
    assert "story_exit_count" not in l1["measures"] and "(1.4)" in l1["not_measured"]["story_exit_count"]


def test_a_vestibule_within_10_by_30_ft_with_its_fire_partition_stated_is_exception_2():
    d = building(vestibule=True)
    l1 = _l1(d, facts={"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True})
    assert l1["measures"]["story_exit_count"] == 2, l1["not_measured"].get("story_exit_count")
    assert "1028.2 exception 2" in l1["rests_on"]["story_exit_count"]
    l1 = _l1(d, facts={"discharge_level_separated_below": True})
    assert "Gordium: Discharge vestibule fire partition" in l1["not_measured"]["story_exit_count"]


def test_on_its_own_level_the_credited_stair_is_no_exit():
    """It leads only back into the level: that story's figures aren't worked out with it."""
    (l0,) = [s for s in measure(building(), ground=GROUND, facts=FACTS)["parts"]["story"] if s["id"] == "L0"]
    assert "story_exit_count" not in l0["measures"]
    assert "discharges through this level" in l0["not_measured"]["story_exit_count"]


def test_more_than_half_the_stairs_through_the_level_is_no_credit():
    d = building()
    d["doors"] = [x for x in d["doors"] if x["id"] != "wo"]     # SW has no door out: 1 of 1 through the level
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"]


def test_the_reasons_name_the_stairs_as_the_architect_does():
    """The stairs not traced are named by their rooms' names, never the ids (in Revit, UniqueIds)."""
    d = building()
    for r in d["rooms"]:
        if r["id"] == "SE":
            r["name"] = "Stair East"
    why = _l1(d, facts={})["not_measured"]["story_exit_count"]
    assert "Stair East" in why and "SE " not in why and "SE," not in why
