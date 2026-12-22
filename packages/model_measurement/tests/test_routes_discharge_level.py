"""A stair discharging through the level of exit discharge (BCNYS 2025 1028.2 exceptions 1 and 2, p.352;
model_measurement/routes/discharge_level.py): credited as an exit on the stories above only where each condition is
known to hold, from the model or a stated fact; otherwise the stories it serves need review, saying what is missing."""
import copy
import sys
from pathlib import Path

import pytest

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
        u0 = _on_l0(room("U0", rect(0, 0, 35.5, 8), use="other", lockable=True))   # (#374 round 4: the level's own
        u0["unit"] = "0A"                                # rooms marked by their units, so the lobby V is read as
        d["rooms"].append(u0)                            # shared)
        d["doors"].append(_d("hu", (20, -0.25), (1, 0), ("h0", "U0")))
        d["story_outlines"].append({**outline(-9.5, -7, 45, 8.5), "level": "L0"})
    else:
        d["rooms"].append(_on_l0(room("L", rect(0, 0, 44.5, 10), use="lobby", pass_through=True)))
        d["doors"] += [_d("hl", (20, -0.25), (1, 0), ("h0", "L")),
                       _d("se", (40, -0.25), (1, 0), ("L", "SE_0"), exit_id="SE_0", kind="exit_enclosure")]
        u0 = _on_l0(room("U0", rect(-9, 0, -0.5, 10), use="other", lockable=True))   # (#374 round 4: the level's own
        u0["unit"] = "0A"                                # rooms marked by their units, so the unmarked lobby L is
        d["rooms"].append(u0)                            # read as shared)
        d["doors"].append(_d("lu", (-0.25, 5), (0, 1), ("L", "U0")))
        if lobby_door is None:                          # the door out in a room beyond the lobby, out of sight
            d["rooms"].append(_on_l0(room("L2", rect(0, 10.5, 10, 20), use="lobby", pass_through=True)))
            d["doors"] += [_d("l2", (5, 10.25), (1, 0), ("L", "L2")),
                           _d("lo", (-0.25, 15), (0, 1), ("L2", "outside"), exit_id="LO")]
            d["story_outlines"].append({**outline(-9.5, -7, 45, 20.5), "level": "L0"})
        else:
            d["doors"].append(_d("lo", lobby_door, (0, 1), ("L", "outside"), exit_id="LO"))
            d["story_outlines"].append({**outline(-9.5, -7, 45, 10.5), "level": "L0"})
    d["ramps"] = []                                    # the model's ramps read: none (1.4 reads them too)
    d["building"] = {**(d.get("building") or {}), "corridors_within_dwelling_units": False}   # (#374 round 3: no
    for r in d["rooms"]:                               # hall inside a unit; the rooms marked by their units)
        if r["id"] in ("b0", "b1", "b2"):
            r["unit"] = "1" + r["id"][1]
    runs = [(-8, 6), (37, se_width)]
    d["stairs"] = [{"id": f"run{k}", "name": "run", "nosings": [[[x, -6, -10 + 0.6 * n], [x + w, -6, -10 + 0.6 * n]]
                                                              for n in range(1, 16)]} for k, (x, w) in enumerate(runs)]
    if access_foot is not None:                         # an exit access stair rising from the lobby
        x, y = access_foot
        d["stairs"].append({"id": "open", "name": "open stair",
                            "nosings": [[[x - 2, y + 0.9 * n, -10 + 0.6 * n], [x + 2, y + 0.9 * n, -10 + 0.6 * n]]
                                        for n in range(1, 6)]})
    return d


@pytest.fixture(autouse=True)
def credit_on(monkeypatch):
    """The credit switched on for every test of its checks here (it is off: discharge_level.CREDIT; fix/1028-credit-on's
    four rounds each found a false pass). test_switched_off_no_stair_is_credited turns it back off."""
    from model_measurement.routes import discharge_level
    monkeypatch.setattr(discharge_level, "CREDIT", True)


@pytest.fixture
def exception_2(monkeypatch):
    """1028.2 exception 2 switched on for a test of its checks (it is off: discharge_level.EXCEPTION_2)."""
    from model_measurement.routes import discharge_level
    monkeypatch.setattr(discharge_level, "EXCEPTION_2", True)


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


def test_a_vestibule_within_10_by_30_ft_with_its_fire_partition_stated_is_exception_2(exception_2):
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


def _l0_outline(d, y1):
    for o in d["story_outlines"]:
        if o["level"] == "L0":
            o.update(outline(-9.5, -7, 45, y1), level="L0")


def test_skeptic_a_no_path_through_a_unit_and_1_4_anywhere_on_the_level_by_nearest_points():
    """1028 round 1, skeptic A: a lobby whose only door out is through a unit's living room (crossable, but no free
    path: 1016.2.1) was credited; an open stair landing in a locked room off the lobby, 12 ft from the stair's door,
    was missed (1.4 looked only at the common rooms); and 1.4 was measured centre to middle (14.4 ft read, the tread's
    end 11.2 ft from the door's jamb) against the level's own diagonal, not the building's."""
    d = building()
    d["doors"] = [x for x in d["doors"] if x["id"] != "lo"]
    d["rooms"].append(_on_l0(room("U", rect(0, 10.5, 10, 20), use="other", pass_through=True)))
    d["doors"] += [_d("lu", (5, 10.25), (1, 0), ("L", "U")), _d("uo", (-0.25, 15), (0, 1), ("U", "outside"), exit_id="UO")]
    _l0_outline(d, 20.5)
    assert "story_exit_count" not in _l1(d)["measures"]
    d = building(access_foot=(40, 11.1))
    d["rooms"].append(_on_l0(room("R", rect(30, 10.5, 44.5, 20), use="other", lockable=True)))
    d["rooms"][-1]["unit"] = "0B"                        # (a unit's room, marked: the lobby read as shared)
    _l0_outline(d, 20.5)
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"] and "(1.4)" in l1["not_measured"]["story_exit_count"]
    l1 = _l1(building(access_foot=(26, 2.1)))
    assert "story_exit_count" not in l1["measures"] and "(1.4)" in l1["not_measured"]["story_exit_count"]


def test_skeptic_a_a_vestibules_depth_is_from_the_wall_of_its_door_out_and_it_opens_only_onto_common_rooms(exception_2):
    """2.2's depth "from the exterior of the building": a vestibule 12 ft deep from the wall of its door out was read
    by its corners' nearest faces (7 ft); and 2.4: a lobby also opening into a unit is no vestibule used only for
    egress."""
    facts = {"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True}
    d = building(vestibule=True)
    for r in d["rooms"]:
        if r["id"] == "V":
            r["floor"] = [list(p) for p in rect(32.5, 0, 44.5, 8)]
    assert "story_exit_count" not in _l1(d, facts=facts)["measures"]
    d = building(vestibule=True)
    d["rooms"].append(_on_l0(room("U", rect(27, 0, 35.5, 8), use="other", pass_through=True)))
    d["doors"].append(_d("vu", (35.75, 4), (0, 1), ("U", "V")))
    assert "story_exit_count" not in _l1(d, facts=facts)["measures"]


def test_skeptic_a_a_stair_whose_foot_opens_into_the_credited_one_counts_in_the_half():
    """Stair X has no door of its own at L0: its foot opens only into SE's room, so it egresses through the level with
    SE; 2 of 3 stairs (8 of 14 ft) is over 1028.2's half, never credited."""
    d = building()
    d["rooms"].append(room("X", rect(24, -15, 35.5, -7), use="other", lockable=True))
    d["doors"].append(door("dX", (30, -6.75), (1, 0), ("c", "X"), exit_id="X", kind="exit_enclosure", width=2.5))
    d["rooms"].append(_on_l0(room("X_0", rect(24, -15, 44.5, -7), use="other", lockable=True)))
    d["doors"] += [_d("xs", (40, -6.75), (1, 0), ("X_0", "SE_0"), exit_id="SE_0", kind="exit_enclosure"),
                   _d("sx", (42.5, -6.75), (1, 0), ("SE_0", "X_0"), exit_id="X_0", kind="exit_enclosure")]
    d["stairs"].append({"id": "runX", "name": "run", "nosings": [[[25, -12, -10 + 0.6 * n], [29, -12, -10 + 0.6 * n]]
                                                               for n in range(1, 16)]})
    for o in d["story_outlines"]:
        o["outer"] = [list(p) for p in rect(o["outer"][0][0], -15.5, o["outer"][1][0], o["outer"][2][1])]
        o["inner"] = [list(p) for p in rect(o["inner"][0][0], -15, o["inner"][1][0], o["inner"][2][1])]
    assert "story_exit_count" not in _l1(d)["measures"]


def test_skeptic_a_the_rooms_common_paths_and_the_dead_ends_stand_on_the_reading_too():
    out = measure(building(), ground=GROUND, facts=FACTS)
    spaces = [p for p in out["parts"]["space"] if p["id"].startswith("b") and "figure" in (p["more"].get(
        "space_common_path") or {})]
    assert spaces and all("1028.2" in p["rests_on"]["space_common_path"] for p in spaces)
    # the rules read no figure there (sampled, and standing on 1028.2: GOD-152), the reading said in the reason
    assert all("1028.2" in p["not_measured"]["space_common_path"] and "bounds" not in p for p in spaces)


def test_skeptic_b_the_sight_line_starts_past_the_doors_not_in_their_walls():
    """1028 round 1, skeptic B: from the door's centre, inside its wall, a line at a slant clipped the corridor's wall
    (the twelve-unit's 72.5 ft corridor read as not seeing its end doors): it starts just past the stair's door, in
    the room it opens into, and ends just inside the door out."""
    d = building()
    for r in d["rooms"]:
        if r["id"] == "L":
            r["floor"], r["use"] = [list(p) for p in rect(0, 0, 44.5, 6)], "corridor"
    for x in d["doors"]:
        if x["id"] == "lo":
            x["plan"]["centre"] = [-0.25, 3]
    d["rooms"] = [r for r in d["rooms"] if r["id"] != "U0"]   # (its door out where the unit U0 stands; L a corridor
    d["doors"] = [x for x in d["doors"] if x["id"] != "lu"]   # here, crossed with no unit marks needed)
    l1 = _l1(d)
    assert l1["measures"].get("story_exit_count") == 2, l1["not_measured"].get("story_exit_count")


def test_skeptic_b_the_half_is_of_each_storys_exits_a_scissor_pair_one():
    """1028.2's half is of the stairs serving each story, counted as exits (a scissor pair, one root, is one): two of a
    story's three exits through the level is over, whatever the ground level's four stair rooms say."""
    from types import SimpleNamespace
    from model_measurement.routes import _over_half
    stories = {"L0": SimpleNamespace(name="L0", rooms={}), "L2": SimpleNamespace(name="L2", rooms={})}
    out = {("L2", "A"): {("L0", "A")}, ("L2", "A2"): {("L0", "A")}, ("L2", "C"): {("L0", "C")},
           ("L2", "D"): {("L0", "D")}}
    assert "2 of the 3 exits of L2" in _over_half(stories, ["L0", "L2"], "L0", out, {("L0", "C"), ("L0", "D")}, {})
    out[("L2", "B")] = {("L0", "B")}
    assert "2 of the" not in _over_half(stories, ["L0", "L2"], "L0", out, {("L0", "C"), ("L0", "D")}, {})


def test_round_2_the_half_by_the_credited_stairs_own_width_and_1_4_to_the_whole_last_tread():
    """1028 round 2, skeptic B: a narrow stair Z with its own door out, a wall apart from SE, became SE's root, and the
    half per story measured SE's way by Z's 3 ft (SE's real 7.5 ft is over half: credited); and 1.4 measured to the
    lowest nosing, where the last tread's back edge, 0.9 ft nearer the door, is under the distance."""
    d = building(se_width=7.5)
    for st in d["stairs"]:
        if st["id"] == "run0":
            st["nosings"] = [[[-8, -6, -10 + 0.6 * n], [-1.5, -6, -10 + 0.6 * n]] for n in range(1, 16)]
    d["rooms"].append(_on_l0(room("Z_0", rect(27, -12, 35.5, -7), use="other", lockable=True)))
    d["doors"] += [_d("hz", (31, -6.75), (1, 0), ("h0", "Z_0"), exit_id="Z_0", kind="exit_enclosure"),
                   _d("zo", (31, -12.25), (1, 0), ("Z_0", "outside"), exit_id="Z_0")]
    d["stairs"].append({"id": "runZ", "name": "run", "nosings": [[[28, -11, -10 + 0.6 * n], [31, -11, -10 + 0.6 * n]]
                                                               for n in range(1, 16)]})
    for o in d["story_outlines"]:
        if o["level"] == "L0":
            o.update(outline(-9.5, -12.5, 45, o["outer"][2][1]), level="L0")
    assert "story_exit_count" not in _l1(d)["measures"]
    d = building()
    d["stairs"].append({"id": "open", "name": "open stair",
                        "nosings": [[[23.8 + 0.9 * (n - 1), 3, -10 + 0.6 * n], [23.8 + 0.9 * (n - 1), 7, -10 + 0.6 * n]]
                                    for n in range(1, 6)]})
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"] and "(1.4)" in l1["not_measured"]["story_exit_count"]


def test_round_2_the_work_areas_story_exits_through_a_credited_stair_say_the_reading():
    """1028 round 2, skeptic B: EBCNYS 804.5.1.1's figure counted the credited stair without its reading."""
    from model_measurement.routes import work_area
    d = building()
    d["doors"].append(door("dx", (20, -6.75), (1, 0), ("c", "outside"), exit_id="x"))
    for r in d["rooms"]:
        if r["level"] == "L1":
            r[work_area.WORK] = True
    (l1,) = [s for s in measure(d, ground=GROUND, facts=FACTS)["parts"]["story"] if s["id"] == "L1"]
    assert l1["measures"][work_area.STORY_EXITS] == 3, l1["not_measured"].get(work_area.STORY_EXITS)
    assert "1028.2" in l1["rests_on"][work_area.STORY_EXITS]



def test_round_2_unread_flights_and_ramps_and_facts_asked_only_where_they_change_the_row():
    """1028 round 2, skeptic A: a flight sent without nosings (Revit's, where it can't read them) was taken as no stair
    under 1.4, and ramps were never read (credited both ways); and the facts were asked where the half alone keeps the
    stair in review (equal stairs): now the share first."""
    d = building(access_foot=(40, 3))
    for st in d["stairs"]:
        if st["id"] == "open":
            st.pop("nosings")
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"] and "(1.4)" in l1["not_measured"]["story_exit_count"]
    d = building()
    del d["ramps"]
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"] and "ramp" in l1["not_measured"]["story_exit_count"]
    d["has_none"] = [{"kind": "ramp", "source": "no Ramp elements in the model; ticked by the architect"}]
    assert _l1(d)["measures"]["story_exit_count"] == 2
    why = _l1(building(se_width=6), facts={})["not_measured"]["story_exit_count"]
    assert "handrail" in why and "Gordium: Discharge level separated from below" not in why


def test_round_3_a_ramp_claim_the_format_refuses_a_reversed_nosing_and_a_fact_stated_no():
    """1028 round 3, skeptic B: a "no ramps" claim the format refuses (contradicted by a ramp drawn) was taken; the
    last tread built from the next nosing's ends in the other order had no area and fell back to the nosing (credited
    under 1.4); and a fact stated no was hidden by the share's reason (assumed yes)."""
    d = building()
    del d["ramps"]
    d["ramps"] = [{"id": "r1", "name": "ramp"}]
    d["has_none"] = [{"kind": "ramp", "source": "ticked by the architect"}]
    assert "story_exit_count" not in _l1(d)["measures"]
    d = building()
    d["stairs"].append({"id": "open", "name": "open stair", "nosings": [
        ([[23.8 + 0.9 * (n - 1), 3, -10 + 0.6 * n], [23.8 + 0.9 * (n - 1), 7, -10 + 0.6 * n]] if n % 2 else
         [[23.8 + 0.9 * (n - 1), 7, -10 + 0.6 * n], [23.8 + 0.9 * (n - 1), 3, -10 + 0.6 * n]]) for n in range(1, 6)]})
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"] and "(1.4)" in l1["not_measured"]["story_exit_count"]
    why = _l1(building(se_width=6), facts={**FACTS, "discharge_level_separated_below": False})["not_measured"][
        "story_exit_count"]
    assert "stated not separated" in why


def test_round_3_a_chase_in_the_line_a_door_between_lobbies_and_a_narrower_flight_above():
    """1028 round 3, skeptic A: the sight line ran through a chase drawn in the lobby, and through a closed door
    between two lobbies (1.1's "readily visible"); and the half read each stair's flights over its lowest room only, a
    narrower flight above (outside it) never seen (SE credited at 57 percent of the width)."""
    import copy
    d = building()
    for r in d["rooms"]:
        if r["id"] == "L":
            r["holes"] = [[list(p) for p in rect(40.5, 0.5, 44, 4.5)]]
    assert "story_exit_count" not in _l1(d)["measures"]

def test_round_3_the_sight_line_never_through_a_door_between_lobbies():
    d = building(lobby_door=None)                       # a second lobby in line beyond a door, its door out
    d["rooms"] = [r for r in d["rooms"] if r["id"] != "L2"]
    d["doors"] = [x for x in d["doors"] if x["id"] not in ("l2", "lo")]
    d["rooms"].append(_on_l0(room("V2", rect(36, 10.5, 44.5, 20), use="lobby", pass_through=True)))
    d["doors"] += [_d("l2", (40, 10.25), (1, 0), ("L", "V2")), _d("lo2", (40, 20.25), (1, 0), ("V2", "outside"),
                                                                     exit_id="LO")]
    assert "story_exit_count" not in _l1(d)["measures"]


def test_round_3_a_narrower_flight_above_counts_in_the_half():
    import copy
    d = building()
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    d["all_levels"] = [dict(x) for x in d["levels"]]
    up = [copy.deepcopy(r) for r in d["rooms"] if r["level"] == "L1"]
    for r in up:
        r["id"] += "_2"; r["name"] += "_2"; r["level"] = "L2"; r["floor_elevation"] = 10
    ud = [copy.deepcopy(x) for x in d["doors"] if x["level"] == "L1"]
    for x in ud:
        x["id"] += "_2"; x["name"] += "_2"; x["level"] = "L2"
        x["sides"] = [s if s == "outside" else s + "_2" for s in x["sides"]]
        if x.get("exit_id"):
            x["exit_id"] += "_2"
    d["rooms"] += up
    d["doors"] += ud
    d["story_outlines"].append({**[o for o in d["story_outlines"] if o["level"] == "L1"][0], "level": "L2"})
    for r in d["rooms"]:
        if r["id"] == "SW_0":
            r["floor"] = [list(p) for p in rect(-9, -6.5, -0.5, -3.5)]
    for x in d["doors"]:
        if x["id"] in ("hw", "wo"):
            x["plan"]["centre"][1] = -5
    d["stairs"] += [{"id": "swup", "name": "SW upper", "nosings": [[[-8, -2, 0.6 * n], [-5, -2, 0.6 * n]]
                                                                  for n in range(1, 17)]},
                    {"id": "seup", "name": "SE upper", "nosings": [[[37, -6, 0.6 * n], [41, -6, 0.6 * n]]
                                                                  for n in range(1, 17)]}]
    out = measure(d, ground=GROUND, facts=FACTS)
    for s in out["parts"]["story"]:
        if s["id"] in ("L1", "L2"):
            assert "story_exit_count" not in s["measures"], (s["id"], s["measures"].get("story_exit_count"))


def test_round_4_the_sight_line_never_through_a_walls_end_beside_an_opening():
    """1028 round 4: an opening between two lobbies was widened 6 in, round-capped, into the wall beside it: a line
    crossing the wall's full thickness 3.6 in past its end read as seen. Now the opening as drawn."""
    from shapely.geometry import LineString  # noqa: F401
    def make(past):
        d = building()
        d["rooms"] = [r for r in d["rooms"] if r["id"] != "L"]
        L = [(0, 0), (44.5, 0), (44.5, 5), (39, 5), (39, 5.25), (30, 5.25), (30, 5), (0, 5)]
        L2 = [(0, 5.5), (30, 5.5), (30, 5.25), (39, 5.25), (39, 5.5), (44.5, 5.5), (44.5, 12), (0, 12)]
        d["rooms"] += [_on_l0(room("L", L, use="lobby", pass_through=True)),
                       _on_l0(room("L2", L2, use="lobby", pass_through=True))]
        p0 = (40, 1 / 12)
        k = (39 + past - p0[0]) / (5.25 - p0[1])
        xd = p0[0] + k * (12 - 1 / 12 - p0[1])
        d["doors"] = [x for x in d["doors"] if x["id"] != "lo"]
        d["doors"].append(_d("lo", (xd, 12.25), (1, 0), ("L2", "outside"), exit_id="LO"))
        d["story_outlines"] = [o for o in d["story_outlines"] if o.get("level") != "L0"] + \
            [{**outline(-9.5, -7, 45, 12.5), "level": "L0"}]
        d["passages"] = list(d.get("passages") or []) + [{"rooms": ["L", "L2"], "line": [[30, 5.25], [39, 5.25]]}]
        for x in d["doors"]:
            if x["id"] == "lu":                          # (the unit U0's door, on the narrower L)
                x["plan"]["centre"] = [-0.25, 2.5]
        return d
    assert "story_exit_count" not in _l1(make(0.30))["measures"]
    assert _l1(make(-0.5))["measures"].get("story_exit_count") == 2       # through the opening itself: seen


def test_a_room_marked_function_vestibule_is_exception_2s_vestibule_within_its_limits():
    """The vestibule trace's round 3 (both skeptics): a stair whose only door out is its vestibule's discharges only
    under 1028.2 exception 2 (or as an exit passageway, 1023.3), never on the vestibule's being behind the stair alone,
    so Gordium: Function Vestibule (#371) is read here, where 2.1 to 2.4 and the half are checked: on a room of no use,
    credited within 10 by 30 ft with the facts stated; over 2.2's size, or on a room of another use, never."""
    facts = {"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True}

    def l1(use, rect_=None):
        d = building(vestibule=True)
        for r in d["rooms"]:
            if r["id"] == "V":
                r["function"] = "vestibule"
                if use is None:
                    r.pop("use", None)
                else:
                    r["use"] = use
                if rect_ is not None:
                    r["floor"] = rect_["floor"]
        return _l1(d, facts=facts)
    got = l1(None)
    assert got["measures"]["story_exit_count"] == 2, got["not_measured"].get("story_exit_count")
    assert "1028.2 exception 2" in got["rests_on"]["story_exit_count"]
    for use in ("other", "kitchen", "closet"):
        got = l1(use)
        assert "story_exit_count" not in got["measures"], use
    big = l1(None, rect_=room("x", rect(36, 0, 44.5, 31)))       # 31 ft long: over 2.2
    assert "over 2.2" in big["not_measured"]["story_exit_count"]
    for marks in ({"sleeping": True, "pass_through": False}, {"lockable": True}, {"unit": "1A"},   # skeptic B: a
                  {"pass_through": False, "lockable": False}):   # (round 3: no route crosses it, stated)
        d = building(vestibule=True)                                    # vestibule someone occupies, never credited
        for r in d["rooms"]:
            if r["id"] == "V":
                r.pop("use", None)
                r.update({"function": "Vestibule", **marks})
        got = _l1(d, facts=facts)
        assert "story_exit_count" not in got["measures"], marks


def test_a_count_on_a_credited_stair_and_a_derived_door_out_says_both_readings():
    """Merge train 4 (#367 with #368): SW's door out unmarked, so derived from the model at the stated ground, and SE
    credited through the lobby. L1's count rests on both readings and says both: the credit's line was written first
    and the derived door's, said only where none was, was lost (a pass resting on a derived door out not saying so)."""
    d = building()
    for x in d["doors"]:
        if x["id"] == "wo":
            x.pop("exit_kind", None), x.pop("exit_id", None)
    l1 = _l1(d)
    assert l1["measures"]["story_exit_count"] == 2, l1["not_measured"].get("story_exit_count")
    said = l1["rests_on"]["story_exit_count"]
    assert "1028.2 exception 1" in said and "worked out from the model" in said, said
    for m in ("egress_travel_distance", "common_path_of_travel"):
        if m in l1["measures"]:
            assert "1028.2 exception 1" in l1["rests_on"][m] and "worked out from the model" in l1["rests_on"][m], m


def test_a_story_with_no_door_out_through_a_credited_stair_counts_its_exits_saying_the_reading():
    """Merge train 4 (#372 with #368): on a work-area story with no door outside, EBCNYS 804.5.1.1's figure counts a
    stair traced by its flights to one credited through the level of exit discharge (#372 drops #351's guard where
    each exit is traced by a flight), saying the 1028.2 reading; once the credit is withdrawn (over 1028.2's half of
    the width), the guard holds again."""
    from model_measurement.routes import work_area
    for se_width, credited in ((4, True), (7.5, False)):
        d = building(se_width=se_width)
        for r in d["rooms"]:
            if r["level"] == "L1":
                r[work_area.WORK] = True
        (l1,) = [s for s in measure(d, ground=GROUND, facts=FACTS)["parts"]["story"] if s["id"] == "L1"]
        if credited:
            assert l1["measures"][work_area.STORY_EXITS] == 2, l1["not_measured"].get(work_area.STORY_EXITS)
            assert "1028.2 exception 1" in l1["rests_on"][work_area.STORY_EXITS]
        else:
            assert work_area.STORY_EXITS not in l1["measures"]
            why = l1["not_measured"][work_area.STORY_EXITS]
            assert "SE: a stair or passageway on a story with no door to outside, not traced" in why, why


def test_a_vestibule_someone_occupies_is_never_used_only_for_egress(exception_2):
    """Skeptics (on the vestibule function): a lobby the architect also states is a sleeping room, one that locks, a
    unit's, or one stating an occupied function (business, assembly) is someone's room, never 2.4's vestibule "used
    only for means of egress": not credited, whatever the facts."""
    for marks in ({"sleeping": True, "pass_through": False}, {"lockable": True, "pass_through": False},
                  {"pass_through": False, "lockable": False},
                  {"unit": "1A"}, {"function": "business"}, {"function": "assembly_unconcentrated"}):
        d = building(vestibule=True)
        for r in d["rooms"]:
            if r["id"] == "V":
                r.update(marks)
        l1 = _l1(d, facts={"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True})
        assert "story_exit_count" not in l1["measures"], marks
        assert "used only for egress" in l1["not_measured"]["story_exit_count"], marks


def test_a_room_reaching_a_stair_by_plan_alone_and_one_credited_through_the_level_says_both_readings():
    """Merge train 4 (#368 with #370, skeptic A): `_separate` gives a room's count the readings it rests on under one
    key; #368's 1028.2 reading and #370's plan-alone line are joined, never one in place of the other. Stair NW (in
    b0's place, entered from corridor c) runs down to NW_0 by plan alone (no flight in its column) and on into SW_0;
    SE is credited through the lobby; a door outside on L1. The rooms' counts and 804.5.1.1's figure say both."""
    from model_measurement.routes import work_area
    d = building()
    d["rooms"] = [r for r in d["rooms"] if r["id"] != "U0"]   # (#374 round 4: the marked unit U0 stands where NW_0
    d["doors"] = [x for x in d["doors"] if x["id"] != "lu"]   # goes; L, read here as a corridor, needs no unit marks)
    for r in d["rooms"]:
        if r["id"] == "L":
            r["floor"] = [list(p) for p in rect(12, 0, 44.5, 10)]
            r["use"] = "corridor"
    for x in d["doors"]:
        if x["id"] == "e0":
            x.update(sides=["NW", "c"], exit_kind="exit_enclosure", exit_id="NW")
    d["rooms"] = [r for r in d["rooms"] if r["id"] != "b0"] + [room("NW", rect(0, 0, 11.5, 10), use="other",
                                                                    lockable=True)]
    d["rooms"].append(_on_l0(room("NW_0", rect(-9, 0, 11.5, 10), use="other", lockable=True)))
    d["doors"].append(_d("sn", (-5, -0.25), (1, 0), ("SW_0", "NW_0"), exit_id="NW_0", kind="exit_enclosure"))
    d["doors"].append(door("dx", (20, -6.75), (1, 0), ("c", "outside"), exit_id="x"))
    for r in d["rooms"]:
        if r["level"] == "L1":
            r[work_area.WORK] = True
    out = measure(d, ground=GROUND, facts=FACTS)
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    assert work_area.STORY_EXITS in l1["measures"], l1["not_measured"].get(work_area.STORY_EXITS)
    said = l1["rests_on"][work_area.STORY_EXITS]
    assert "1028.2 exception 1" in said and "no flight of theirs drawn between them" in said, said
    (b1,) = [p for p in out["parts"]["space"] if p["id"] == "b1"]
    got = b1["more"][work_area.SEPARATE]
    readings = " ".join(got.get("readings") or [])
    assert "1028.2 exception 1" in readings and "no flight of theirs" in readings, got


def test_nothing_is_credited_on_a_level_of_exit_discharge_whose_routes_arent_measured(exception_2):
    """A confirming skeptic: a door onto a room that can't be read (or an enclosed space with no room drawn) is
    dropped from the level, so a vestibule opening into a unit's living room looked used only for egress. A level
    whose routes aren't measured credits no stair."""
    facts = {"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True}
    for broken in ("unread", "unknown"):
        d = building(vestibule=True)
        x = room("X", rect(45, 0, 55, 8), use="other")
        x["level"], x["unit"] = "L0", "1A"
        if broken == "unread":
            del x["obstructions"]
        d["rooms"].append(x)
        d["doors"].append(_d("vx", (44.75, 6), (0, 1), ("V", "X")))
        if broken == "unknown":
            d["rooms"].remove(x)
            d["unknown_spaces"] = [{"id": "X", "name": "Enclosed area", "level": "L0"}]
        l1 = _l1(d, facts=facts)
        assert "story_exit_count" not in l1["measures"], broken


def test_a_door_of_the_level_filed_on_another_story_credits_nothing(exception_2):
    """Round 3's confirming skeptic: a door between the vestibule and a unit's room on L0 that gives its level as L1
    is refused there ("a room on another story"), its problem on L1's story and the door dropped from L0, so the
    vestibule looked used only for egress and L2 counted 2 exits on exception 2. Another story's routes not measured
    now credit nothing."""
    import copy
    d = building(vestibule=True)
    x = _on_l0(room("X", rect(36, 8.5, 44.5, 14), use="other", lockable=True, pass_through=False))
    x["unit"] = "1A"
    d["rooms"].append(x)
    d["story_outlines"] = [o for o in d["story_outlines"] if o.get("level") != "L0"] + [
        {**outline(-9.5, -7, 45, 14.5), "level": "L0"}]
    lv1 = next(lv for lv in d["levels"] if lv["id"] == "L1")
    d["levels"] = [{**lv1, "id": "L2", "name": "L2", "elevation": lv1["elevation"] + 10}] + d["levels"]
    d["all_levels"] = [dict(lv) for lv in d["levels"]]
    ids = {r["id"] for r in d["rooms"] if r.get("level") == "L1"}
    for r in [r for r in d["rooms"] if r.get("level") == "L1"]:
        n = copy.deepcopy(r)
        n["id"], n["level"] = n["id"] + "_2", "L2"
        if isinstance(n.get("floor_elevation"), (int, float)):
            n["floor_elevation"] += 10
        d["rooms"].append(n)
    for dr in [dr for dr in d["doors"] if dr.get("level") == "L1"]:
        n = copy.deepcopy(dr)
        n["id"], n["level"] = n["id"] + "_2", "L2"
        n["sides"] = [s + "_2" if s in ids else s for s in n["sides"]]
        for k in ("exit_id", "swings_into"):
            if n.get(k) in ids:
                n[k] += "_2"
        d["doors"].append(n)
    for p in list(d.get("passages") or []):
        if all(s in ids for s in p["rooms"]):
            d["passages"].append({**p, "rooms": [s + "_2" for s in p["rooms"]]})
    so = next(o for o in d["story_outlines"] if o.get("level") == "L1")
    d["story_outlines"].append({**so, "level": "L2"})
    vx = _d("vx", (40, 8.25), (1, 0), ("V", "X"))
    vx["level"] = "L1"                                   # filed on the story above
    d["doors"].append(vx)
    facts = {"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True}
    (l2,) = [s for s in measure(d, ground=GROUND, facts=facts)["parts"]["story"] if s["id"] == "L2"]
    assert "story_exit_count" not in l2["measures"], l2.get("rests_on")


def test_a_room_the_vestibule_opens_into_marked_an_exit_is_still_read_as_a_room(exception_2):
    """Round 4's confirming skeptic: a unit's room X off the vestibule whose own door out names X as its exit, or whose
    door from the vestibule is marked an exit passageway into X, was left out of the vestibule's neighbours as an
    exit room, so the vestibule looked used only for egress. Only stair enclosures are left out now."""
    facts = {"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True}
    for shape in ("its door out", "a passageway door"):
        d = building(vestibule=True)
        x = _on_l0(room("X", rect(36, 8.5, 44.5, 14), use="other", lockable=True))
        x["unit"] = "1A"
        d["rooms"].append(x)
        d["story_outlines"] = [o for o in d["story_outlines"] if o.get("level") != "L0"] + [
            {**outline(-9.5, -7, 45, 14.5), "level": "L0"}]
        if shape == "its door out":
            d["doors"] += [_d("vx", (40, 8.25), (1, 0), ("V", "X")),
                           _d("xo", (44.75, 11), (0, 1), ("X", "outside"), exit_id="X")]
        else:
            d["doors"] += [_d("vx", (40, 8.25), (1, 0), ("V", "X"), exit_id="X", kind="exit_passageway"),
                           _d("xo", (44.75, 11), (0, 1), ("X", "outside"), exit_id="XO")]
        l1 = _l1(d, facts=facts)
        assert "story_exit_count" not in l1["measures"], (shape, l1.get("rests_on"))


def test_exception_2_is_on_behind_the_credit():
    """This PR turns 1028.2 exception 2 on (#368 shipped it off: the coordinator, 2026-12-01): a vestibule within its
    limits, both facts stated, credits its stair."""
    from model_measurement.routes import discharge_level
    assert discharge_level.EXCEPTION_2 is True
    l1 = _l1(building(vestibule=True),
             facts={"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True})
    assert l1["measures"]["story_exit_count"] == 2


def test_exception_1_with_treads_that_cant_be_read_is_never_credited():
    """A confirming skeptic (exception 1 alone): an exit access stair ending by the stair's door whose treads can't be
    read (no height, text, three points, or only its lowest ones) was dropped, so 1.4 passed; and a narrower flight in
    the other stair's room that can't be read was skipped, so the share read that stair wider (now caught as 1.4's
    "can't be read" first; _widths refuses it too). Either is not known."""
    def access(fn):
        d = building(access_foot=(40, 3))
        for st in d["stairs"]:
            if st["id"] == "open":
                st["nosings"] = fn(st["nosings"])
        return d
    for fn in (lambda ns: [[p[:2] for p in n] for n in ns], lambda ns: [["a", "b"] for n in ns],
               lambda ns: [[p[:2] for p in n] if i < 3 else n for i, n in enumerate(ns)],
               lambda ns: [n + [n[0]] for n in ns]):
        l1 = _l1(access(fn))
        assert "story_exit_count" not in l1["measures"]
        assert "can't be read" in l1["not_measured"]["story_exit_count"]
    for bad in ([["-8 ft", -2, 0], ["-4 ft", -2, 0]], [[float("nan"), -2, 0], [-4, -2, 0]]):
        d = building(se_width=5)
        d["stairs"].append({"id": "sw_narrow", "name": "SW narrow flight",
                            "nosings": [[[p[0], p[1], -10 + 0.6 * n] for p in bad] for n in range(1, 16)]})
        assert "story_exit_count" not in _l1(d)["measures"], bad


def test_a_stair_whose_foot_opens_only_into_the_credited_one_is_no_exit_on_its_level():
    """A confirming skeptic: stair X's foot opens from the level's corridor and, by a door, into the credited stair's
    room only; traced through it, X counted as an exit on the level itself, where it too leads only back in."""
    from model_measurement.routes import _discharging, _sent_outside, outdoor
    from model_measurement.routes.floor import read
    d = building(se_width=2)
    d["rooms"].append(room("X", rect(24, -15, 35.5, -7), use="other", lockable=True))
    d["doors"].append(door("dX", (30, -6.75), (1, 0), ("c", "X"), exit_id="X", kind="exit_enclosure", width=2.5))
    d["rooms"].append(_on_l0(room("X_0", rect(24, -15, 44.5, -7), use="other", lockable=True)))
    d["doors"] += [_d("hx", (26, -6.75), (1, 0), ("h0", "X_0"), exit_id="X_0", kind="exit_enclosure"),
                   _d("xs", (40, -6.75), (1, 0), ("X_0", "SE_0"), exit_id="SE_0", kind="exit_enclosure")]
    d["stairs"].append({"id": "runX", "name": "run", "nosings": [[[25, -12, -10 + 0.6 * n], [27, -12, -10 + 0.6 * n]]
                                                               for n in range(1, 16)]})
    d["rooms"].append(_on_l0(room("SW2_0", rect(0, -15, 10, -7), use="other", lockable=True)))
    d["doors"] += [_d("h2", (5, -6.75), (1, 0), ("h0", "SW2_0"), exit_id="SW2_0", kind="exit_enclosure"),
                   _d("o2", (5, -15.25), (1, 0), ("SW2_0", "outside"), exit_id="SW2_0")]
    d["stairs"].append({"id": "run2", "name": "run", "nosings": [[[1, -12, -10 + 0.6 * n], [7, -12, -10 + 0.6 * n]]
                                                               for n in range(1, 16)]})
    for o in d["story_outlines"]:
        o["outer"] = [list(p) for p in rect(o["outer"][0][0], -15.5, o["outer"][1][0], o["outer"][2][1])]
        o["inner"] = [list(p) for p in rect(o["inner"][0][0], -15, o["inner"][1][0], o["inner"][2][1])]
    desc, _ = outdoor.indoors(d)
    got = _discharging(read(desc).stories, desc, GROUND, _sent_outside(d), FACTS)
    # fix/1028-credit-on round 1 (F4): X_0's own door into h0 sees no door out, and X_0 and SE_0 are one enclosure
    # joined at the foot, so SE_0 is no longer credited either (it was: that was F4's false pass)
    assert ("L0", "SE_0") not in got.through and "joined at its foot to X_0" in got.whys["SE_0"]
    assert ("L0", "X_0") not in got and ("L0", "SE_0") not in got


def test_the_credit_ships_off():
    """fix/1028-credit-on: each of its four review rounds found a false pass, so 1028.2 exceptions 1 and 2 ship off
    (the coordinator's rule), every fix in; the tests here run with it on (the autouse fixture)."""
    import re
    from model_measurement.routes import discharge_level
    shipped = Path(discharge_level.__file__).read_text(encoding="utf-8")
    assert re.search(r"^CREDIT = False\b", shipped, re.M) and discharge_level.EXCEPTION_2 is True
    assert _l1(building(), facts=FACTS)["measures"]["story_exit_count"] == 2      # (on here, by the fixture)


def test_switched_off_no_stair_is_credited(monkeypatch):
    """The switch (discharge_level.CREDIT) still turns the credit off, both exceptions: a stair through a lobby with
    every condition met, or through a vestibule, is never credited; the stories it serves need review, the reason
    saying the credit isn't checked yet, and no fact is asked of it."""
    from model_measurement.routes import discharge_level
    monkeypatch.setattr(discharge_level, "CREDIT", False)
    for d, facts in ((building(), FACTS),
                     (building(vestibule=True), {**FACTS, "discharge_vestibule_fire_partition": True})):
        l1 = _l1(d, facts=facts)
        assert "story_exit_count" not in l1["measures"]
        why = l1["not_measured"]["story_exit_count"]
        assert "isn't checked by Gordium yet" in why and "Gordium: Discharge" not in why
        assert not l1.get("rests_on")


# --- #374 round 1 (exception 2 on) ------------------------------------------------------------------------------

def _l0_outer(d, pts):
    d["story_outlines"] = [o for o in d["story_outlines"] if o.get("level") != "L0"]
    d["story_outlines"].append({"level": "L0", "outer": [list(p) for p in pts], "inner": [list(p) for p in pts]})


VESTIBULE_FACTS = {"discharge_level_separated_below": True, "discharge_vestibule_fire_partition": True}   # no
# sprinklers: exception 1 out of reach, so only exception 2 may credit


def test_round_1_a_vestibules_depth_is_from_its_stretch_of_the_outline(exception_2):
    """Skeptic A: V 8.5 by 28 ft along its door's wall, past a re-entrant corner where the building turns east into a
    wing, read 8.8 ft deep from the endless line through the door's wall; its far corner is 21.5 ft from that wall."""
    d = building(vestibule=True)
    for r in d["rooms"]:
        if r["id"] == "V":
            r["floor"] = [list(p) for p in rect(36, 0, 44.5, 28)]
    _l0_outer(d, [(-9.5, -7), (45, -7), (45, 8.5), (80, 8.5), (80, 45), (-9.5, 45)])
    l1 = _l1(d, facts=VESTIBULE_FACTS)
    assert "story_exit_count" not in l1["measures"], l1.get("rests_on")


def test_round_1_a_room_off_the_vestibule_marked_a_stair_is_read_as_a_room(exception_2):
    """Skeptic A: a unit's room X off V whose door from V is marked an exit stair enclosure into X (X not a stair read
    at the level) left V's neighbours, so V looked used only for egress."""
    for drop_floor in (True, False):
        d = building(vestibule=True)
        x = _on_l0(room("X", rect(36, 8.5, 44.5, 14), use="other", lockable=True, pass_through=False))
        x["unit"] = "1A"
        if drop_floor:
            x.pop("floor_elevation")
        d["rooms"].append(x)
        _l0_outer(d, [(-9.5, -7), (45, -7), (45, 14.5), (-9.5, 14.5)])
        d["doors"].append(_d("vx", (40, 8.25), (1, 0), ("V", "X"), exit_id="X", kind="exit_enclosure"))
        l1 = _l1(d, facts=VESTIBULE_FACTS)
        assert "story_exit_count" not in l1["measures"], (drop_floor, l1.get("rests_on"))


def test_round_1_a_vestibule_open_to_the_level_without_a_door_is_no_vestibule(exception_2):
    """Skeptic B: V joined to a 36 by 8 ft lobby by an opening (a room separation line, no wall) read 8.5 ft long and
    was credited: the open space is 44.5 ft long, and an opening is no fire partition."""
    d = building(vestibule=True)
    d["rooms"].append(_on_l0(room("L", rect(0, 0, 36, 8), use="lobby", pass_through=True)))
    d["passages"] = d.get("passages", []) + [{"rooms": ["L", "V"], "line": [[36, 0], [36, 8]]}]
    d["doors"].append(_d("hl", (20, -0.25), (1, 0), ("h0", "L")))
    l1 = _l1(d, facts=VESTIBULE_FACTS)
    assert "story_exit_count" not in l1["measures"]
    assert "without a door" in l1["not_measured"]["story_exit_count"] or "1028.2 exception 2" not in str(
        l1.get("rests_on"))


def test_round_1_a_joined_stair_with_a_door_outside_not_its_own_way_out_is_no_exit_on_the_level():
    """#368's second confirming round: the drop kept a stair joined at its foot to the credited one wherever any
    door of its opened outside, though that door (unmarked, not derived: the outline runs past it) is no way out of
    its own; only a stair discharging by its own door out is kept."""
    from model_measurement.routes import _discharging, _sent_outside, outdoor
    from model_measurement.routes.floor import read
    d = building(se_width=2)
    d["rooms"].append(room("X", rect(24, -15, 35.5, -7), use="other", lockable=True))
    d["doors"].append(door("dX", (30, -6.75), (1, 0), ("c", "X"), exit_id="X", kind="exit_enclosure", width=2.5))
    d["rooms"].append(_on_l0(room("X_0", rect(24, -15, 44.5, -7), use="other", lockable=True)))
    d["doors"] += [_d("xs", (40, -6.75), (1, 0), ("X_0", "SE_0"), exit_id="X_0", kind="exit_enclosure"),
                   _d("xo", (30, -15.25), (1, 0), ("X_0", "outside"))]   # (fix/1028-credit-on round 1: no door of
                                                       # X_0's own onto the level, which must qualify too: F4)
    d["stairs"].append({"id": "runX", "name": "run", "nosings": [[[25, -12, -10 + 0.6 * n], [27, -12, -10 + 0.6 * n]]
                                                               for n in range(1, 16)]})
    d["rooms"].append(_on_l0(room("SW2_0", rect(0, -15, 10, -7), use="other", lockable=True)))
    d["doors"] += [_d("h2", (5, -6.75), (1, 0), ("h0", "SW2_0"), exit_id="SW2_0", kind="exit_enclosure"),
                   _d("o2", (5, -15.25), (1, 0), ("SW2_0", "outside"), exit_id="SW2_0")]
    d["stairs"].append({"id": "run2", "name": "run", "nosings": [[[1, -12, -10 + 0.6 * n], [7, -12, -10 + 0.6 * n]]
                                                               for n in range(1, 16)]})
    for o in d["story_outlines"]:
        o["outer"] = [list(p) for p in rect(o["outer"][0][0], -15.5, o["outer"][1][0], o["outer"][2][1])]
        o["inner"] = [list(p) for p in rect(o["inner"][0][0], -15, o["inner"][1][0], o["inner"][2][1])]
        if o["level"] == "L0":                           # the outline past the door: no way out derived by it
            o.update(outline(-9.5, -16.5, 45, 10.5), level="L0")
    desc, _ = outdoor.indoors(d)
    got = _discharging(read(desc).stories, desc, GROUND, _sent_outside(d), FACTS)
    # (fix/1028-credit-on round 2, R2-6: X and SE, two stairways traced to SE_0's one discharge, aren't credited: their
    # capacity together isn't added up; X_0 is no exit on the level either way)
    assert ("L0", "SE_0") not in got.through and "2 stair rooms of" in got.whys["SE_0"]
    assert ("L0", "X_0") not in got


# --- #374 round 2 ------------------------------------------------------------------------------------------------

def test_round_2_exception_1_never_crosses_a_units_lobby():
    """Skeptic A: the lobby the stair's door sees the door out across, marked Gordium: Unit, was crossed as the
    level's common way (1016.2.1: never through a dwelling unit), though exception 2 refused the same room."""
    d = building()
    for r in d["rooms"]:
        if r["id"] == "L":
            r["unit"] = "1A"
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"], l1.get("rests_on")


def test_round_2_a_vestibules_length_is_its_run_along_its_wall_too(exception_2):
    """Skeptic B: an angled vestibule 30.5 ft along its exterior wall read 29.9 ft long (its least rectangle's
    longest side), under 2.2's 30 ft."""
    d = building(vestibule=True)
    for r in d["rooms"]:
        if r["id"] == "V":
            r["floor"] = [list(q) for q in [(38.5, 0), (41.5, 0), (44.5, 11.7), (44.5, 14.9), (39.9, 30.5),
                                             (39.5, 30.5), (35.1, 13.4), (35.1, 12.9)]]
    for x in d["doors"]:
        if x["id"] == "vo":
            x["plan"]["centre"] = [44.75, 13.3]
    _l0_outer(d, [(-9.5, -7), (45, -7), (45, 31), (-9.5, 31)])
    l1 = _l1(d, facts=VESTIBULE_FACTS)
    assert "story_exit_count" not in l1["measures"], l1.get("rests_on")


# --- #374 round 3 ------------------------------------------------------------------------------------------------

def test_round_3_exception_1_crosses_a_hall_only_where_it_cant_be_inside_a_unit():
    """Skeptic A: exception 1 crossed a corridor where the building states corridors within dwelling units exist,
    and a lobby (a unit's foyer, maybe) with nothing stated, where the 1031.2 reach crosses neither. A corridor is
    crossed only where none is stated within a unit; a lobby only where, too, the rooms are marked by their units."""
    for change in ("halls within units", "fact not stated", "no unit marks"):
        d = building()
        if change == "halls within units":
            d["building"]["corridors_within_dwelling_units"] = True
        elif change == "fact not stated":
            del d["building"]["corridors_within_dwelling_units"]
        else:
            for r in d["rooms"]:
                r.pop("unit", None)
        l1 = _l1(d)
        assert "story_exit_count" not in l1["measures"], (change, l1.get("rests_on"))
        assert "inside a dwelling unit" in l1["not_measured"]["story_exit_count"], change
    assert _l1(building())["measures"]["story_exit_count"] == 2            # both stated: credited


def test_round_3_a_passages_list_that_isnt_one_never_crashes_the_textbook_reading():
    """Skeptic B: the textbook vestibule's door reading iterated a passages value that isn't a list (or a passage
    whose rooms hold a dict) and crashed; the door stays unread instead."""
    from model_measurement.routes.floor import _into_beside_vestibule, read
    d = building(vestibule=True)
    for r in d["rooms"]:
        if r["id"] == "V":
            r["function"] = "vestibule"
            r.pop("use", None)
    st = read(d).stories["L0"]
    se = next(x for x in d["doors"] if x["id"] == "se")
    assert _into_beside_vestibule(st, ["V", "SE_0"], se, d["doors"], []) == "SE_0"     # the textbook layout itself
    for passages in (5, [{"rooms": [{"a": 1}, "V"]}], [{"rooms": [["x"], "V"]}]):
        assert _into_beside_vestibule(st, ["V", "SE_0"], se, d["doors"], passages) is None, passages


# --- #374 round 4 ------------------------------------------------------------------------------------------------

def test_round_4_a_lobby_is_shared_only_by_the_levels_own_unit_marks_that_settle():
    """Skeptic A: lobby L, a ground-floor unit's foyer (the unit's front door out, opening into its living room U, the
    common corridor's door into L removed), was crossed as shared on the strength of unit marks on another story, or
    of marks this story's count refuses (U lived in, left unmarked). Crossed only where this level's own rooms are
    marked and those marks settle; where they do, the row says the reading."""
    def foyer(marks):
        d = building()
        d["doors"] = [x for x in d["doors"] if x["id"] not in ("hl", "lu")]
        d["rooms"] = [r for r in d["rooms"] if r["id"] != "U0"]
        u = _on_l0(room("U", rect(0, 10.5, 10, 20), use="other", lockable=True))
        u["function"] = "residential"
        d["rooms"].append(u)
        d["doors"].append(_d("lu", (5, 10.25), (1, 0), ("L", "U")))
        _l0_outline(d, 20.5)
        for rid, unit in marks.items():
            if rid == "B0":
                d["rooms"].append(_on_l0(room("B0", rect(-9, 0, -0.5, 10), use="other", lockable=True)))
                d["doors"].append(_d("lb", (-0.25, 5), (0, 1), ("L", "B0")))
            next(r for r in d["rooms"] if r["id"] == rid)["unit"] = unit
        return _l1(d)
    for marks in ({}, {"B0": "0B"}):                       # this level unmarked; marked but U left out
        l1 = foyer(marks)
        assert "story_exit_count" not in l1["measures"], (marks, l1.get("rests_on"))
    l1 = _l1(building())                                   # the level's own marks settle: L read as shared, said
    assert l1["measures"]["story_exit_count"] == 2
    assert "an unmarked lobby (L) is counted as shared" in l1["rests_on"]["story_exit_count"]


def test_round_4_exception_2_never_takes_a_lobby_that_may_be_a_units_foyer(exception_2):
    """Skeptic B: V (a lobby, no vestibule mark) opening into a hall uh off which a sleeping room opens, nothing on the
    level marked by its unit and halls within dwelling units stated or not stated, was credited as 2.4's vestibule:
    a unit's foyer, maybe. A lobby or corridor is taken only as exception 1's halls are."""
    for within in (True, None):
        d = building(vestibule=True)
        d["rooms"] = [r for r in d["rooms"] if r["id"] != "U0"]
        d["doors"] = [x for x in d["doors"] if x["id"] != "hu"]
        d["rooms"] += [_on_l0(room("uh", rect(36, 8.5, 44.5, 12), use="corridor", pass_through=True)),
                       _on_l0(room("ub", rect(36, 12.5, 44.5, 20), use="other", lockable=True, sleeping=True))]
        d["doors"] += [_d("vu", (40, 8.25), (1, 0), ("V", "uh")), _d("ub1", (40, 12.25), (1, 0), ("uh", "ub"))]
        _l0_outer(d, [(-9.5, -7), (45, -7), (45, 20.5), (-9.5, 20.5)])
        if within is None:
            del d["building"]["corridors_within_dwelling_units"]
        else:
            d["building"]["corridors_within_dwelling_units"] = within
        l1 = _l1(d, facts=VESTIBULE_FACTS)
        assert "story_exit_count" not in l1["measures"], (within, l1.get("rests_on"))


# --- fix/1028-credit-on round 1 (the credit switched on) ---------------------------------------------------------

def test_credit_on_round_1_a_vestibule_with_something_drawn_across_its_floor_is_no_vestibule():
    """F1 (exception 2): fixed casework or a chase drawn wall to wall across the vestibule, between the stair's door
    and the door out, was credited (2.2 and 2.4 read only its outline): every story above passed on it."""
    assert _l1(building(vestibule=True), facts=VESTIBULE_FACTS)["measures"]["story_exit_count"] == 2
    for kind in ("casework", "hole"):
        d = building(vestibule=True)
        for r in d["rooms"]:
            if r["id"] == "V":
                band = [list(p) for p in rect(42, 0.4, 43, 8)]
                if kind == "hole":
                    r["holes"] = [band]
                else:
                    r["obstructions"] = [{"outline": band, "kind": "casework", "fixed": True}]
        l1 = _l1(d, facts=VESTIBULE_FACTS)
        assert "story_exit_count" not in l1["measures"], (kind, l1.get("rests_on"))


def test_credit_on_round_1_exception_2_says_an_unmarked_lobby_is_read_as_shared():
    """F2 (exception 2): a lobby with no unit mark is taken as egress only on the level's unit marks, as exception 1
    takes it, and its rows now say that reading as exception 1's do (LOBBY_SHARED)."""
    from model_measurement.routes import discharge_level
    l1 = _l1(building(vestibule=True), facts=VESTIBULE_FACTS)
    said = l1["rests_on"]["story_exit_count"]
    assert "exception 2" in said and discharge_level.LOBBY_SHARED.format(names="V") in said


def test_credit_on_round_1_every_door_of_the_stair_onto_the_level_must_see_a_door_out():
    """F3 (exception 1): the stair's second door, into corridor h0, sees no exterior exit door (1.1's "readily visible
    ... from the point of termination of the enclosure": each door is one); the first door's view credited it."""
    d = building()
    d["doors"].append(_d("sh", (35.75, -3.5), (0, 1), ("h0", "SE_0"), exit_id="SE_0", kind="exit_enclosure"))
    l1 = _l1(d)
    assert "story_exit_count" not in l1["measures"]
    assert "SE_0's door or opening into h0" in l1["not_measured"]["story_exit_count"]


def _joined_y(open_stair):
    """Stair Y joined at its foot to SE_0 by a door, its own door yh into corridor h0, where no door out is seen."""
    d = building(se_width=3)
    d["stairs"][0]["nosings"] = [[[-8.75, -6, -10 + 0.6 * n], [-0.75, -6, -10 + 0.6 * n]] for n in range(1, 16)]
    for lv, el, sfx in (("L0", -10, "_0"), ("L1", 0, "1")):
        r = room("Y" + sfx, rect(1.5, -20, 44.5, -7), use="other", lockable=True)
        r["level"], r["floor_elevation"] = lv, el
        d["rooms"].append(r)
    d["doors"] += [door("dY1", (3, -6.75), (1, 0), ("c", "Y1"), exit_id="Y1", kind="exit_enclosure", width=2.5),
                   _d("ySE", (40, -6.75), (1, 0), ("Y_0", "SE_0"), exit_id="SE_0", kind="exit_enclosure"),
                   _d("yh", (3, -6.75), (1, 0), ("h0", "Y_0"), exit_id="Y_0", kind="exit_enclosure")]
    d["stairs"].append({"id": "runY", "name": "Y run", "nosings": [[[2 + 0.9 * n, -19, -10 + 0.6 * n],
                                                                    [2 + 0.9 * n, -16, -10 + 0.6 * n]] for n in range(1, 17)]})
    d["rooms"] += [_on_l0(room("B_0", rect(-60, -6.5, -40, 10), use="other", lockable=True)),
                   _on_l0(room("Lw", rect(-39.5, -6.5, -9.5, 10), use="lobby", pass_through=True))]
    d["doors"] += [_d("bL", (-39.75, 5), (0, 1), ("Lw", "B_0"), exit_id="B_0", kind="exit_enclosure"),
                   _d("bo", (-60.25, 5), (0, 1), ("B_0", "outside"), exit_id="B_0"),
                   _d("lwu", (-9.25, 5), (0, 1), ("Lw", "U0"))]
    d["stairs"].append({"id": "runB", "name": "B run", "nosings": [[[-59, 0 + 0.9 * n, -10 + 0.6 * n],
                                                                    [-51, 0 + 0.9 * n, -10 + 0.6 * n]] for n in range(1, 4)]})
    if open_stair:
        d["stairs"].append({"id": "open", "name": "open stair", "nosings": [[[5 + 0.9 * n, -5.5, -10 + 0.6 * n],
                                                                            [5 + 0.9 * n, -1.5, -10 + 0.6 * n]]
                                                                           for n in range(1, 6)]})
    for o in d["story_outlines"]:
        o.update(outline(-60.5, -20.5, 45, 10.5) if o["level"] == "L0" else outline(-9.5, -20.5, 45, 18.5),
                 level=o["level"])
    return d


def test_credit_on_round_1_a_stair_joined_at_the_foot_with_a_door_of_its_own_onto_the_level_must_qualify_too():
    """F4: Y, joined at its foot to the credited SE_0, has its own door onto the level that sees no door out (1.1) and
    an open stair landing by it (1.4); its own credit failed, but it was traced through SE_0 and L1 counted 2. The two
    are one enclosure (1006.3), ending on the level at both doors: each must qualify, or neither is credited."""
    for open_stair in (False, True):
        l1 = _l1(_joined_y(open_stair))
        assert "story_exit_count" not in l1["measures"], (open_stair, l1.get("rests_on"))
        assert "is joined at its foot to Y_0" in l1["not_measured"]["story_exit_count"]


def test_credit_on_round_1_a_stair_on_the_level_traced_from_above_only_to_the_credited_one_is_no_exit_there():
    """F5: W_0 on the level of exit discharge has no door out; its room above, W1 (a scissor drawn as one room), is
    over SE_0 too, with a flight from each, so W_0 was traced to SE_0's credited discharge and counted an exit for the
    level's own rooms (a bedroom's two exits, 804.5.1.1's figure 2), though its way out leads only back into the
    level. Control: W1 over W_0 alone, never traced."""
    from model_measurement.routes import EXITS_REACHED, _discharging, _sent_outside, outdoor, work_area
    from model_measurement.routes.floor import read

    def make(over_se):
        d = building(se_width=3)
        d["stairs"][0]["nosings"] = [[[-8.75, -6, -10 + 0.6 * n], [-0.75, -6, -10 + 0.6 * n]] for n in range(1, 16)]
        d["rooms"] = [r for r in d["rooms"] if r["id"] != "U0"]
        d["doors"] = [x for x in d["doors"] if x["id"] not in ("lu", "hl")]
        for r in d["rooms"]:
            if r["id"] == "SE_0":
                r["floor"] = [list(p) for p in rect(36, -20, 44.5, -0.5)]
            if r["id"] == "L":
                r["use"] = "corridor"
        d["rooms"] += [_on_l0(room("W_0", rect(25, -20, 35.5, -8), use="other", lockable=True)),
                       room("W1", rect(25, -20, 44.5 if over_se else 35.5, -8), use="other", lockable=True)]
        d["doors"] += [door("cw1", (30, -7.25), (1, 0), ("c", "W1"), exit_id="W1", kind="exit_enclosure", width=2.5,
                            thickness=1.5),
                       door("hw0", (34, -7.25), (1, 0), ("h0", "W_0"), exit_id="W_0", kind="exit_enclosure",
                            width=2.5, thickness=1.5, level="L0")]
        if over_se:
            d["stairs"].append({"id": "F1", "name": "F1", "nosings": [[[38.5, -19.5 + 0.7 * (n - 1), -10 + 0.6 * n],
                                                                       [41.5, -19.5 + 0.7 * (n - 1), -10 + 0.6 * n]]
                                                                      for n in range(1, 17)]})
        d["stairs"].append({"id": "F2", "name": "F2", "nosings": [[[26 + 0.6 * (n - 1), -19, -10 + 0.6 * n],
                                                                   [26 + 0.6 * (n - 1), -16, -10 + 0.6 * n]]
                                                                  for n in range(1, 17)]})
        bed = _on_l0(room("bed0", rect(5, -20, 20, -8), use="other", lockable=True, sleeping=True))
        bed["unit"] = "0C"
        d["rooms"].append(bed)
        d["doors"].append(door("bd", (10, -7.25), (1, 0), ("bed0", "h0"), width=2.5, thickness=1.5, level="L0"))
        for o in d["story_outlines"]:
            o.update(outline(-9.5, -20.5, 45, 10.5) if o["level"] == "L0" else outline(-9.5, -20.5, 45, 18.5),
                     level=o["level"])
        return d

    for over_se in (True, False):
        d = make(over_se)
        desc, _ = outdoor.indoors(d)
        got = _discharging(read(desc).stories, desc, GROUND, _sent_outside(d), FACTS)
        assert ("L0", "W_0") not in got, over_se
        if over_se:
            # (round 2, R2-1: W_0 is a foot of W1's enclosure too, its door seeing no door out: SE_0 isn't credited)
            assert "one stair enclosure with W_0" in got.whys["SE_0"]
        out = measure(d, ground=GROUND, facts=FACTS)
        (bed,) = [p for p in out["parts"]["space"] if p["id"] == "bed0"]
        assert (bed["more"].get(EXITS_REACHED) or {}).get("two") is not True, over_se
        (l0,) = [s for s in out["parts"]["story"] if s["id"] == "L0"]
        assert work_area.STORY_EXITS not in l0["measures"], over_se


# --- fix/1028-credit-on round 2 ----------------------------------------------------------------------------------

def _scissor_above(flight_to_w0=True, q_gap=None):
    """W1 on L1, one room (a scissor drawn as one) over the credited SE_0 and over W_0, whose own door into corridor h0
    sees no door out; a flight rises from each foot into W1 (F2 only where `flight_to_w0`). L1's own SE room is gone,
    so W1 is L1's second exit. With `q_gap`: Q_0, a stair with its own door out, that far (ft) west of W_0, no door
    between them."""
    d = building(se_width=3)
    d["stairs"][0]["nosings"] = [[[-8.75, -6, -10 + 0.6 * n], [-0.75, -6, -10 + 0.6 * n]] for n in range(1, 16)]
    d["stairs"] = [s for s in d["stairs"] if s["id"] != "run1"]
    d["rooms"] = [r for r in d["rooms"] if r["id"] not in ("U0", "SE")]
    d["doors"] = [x for x in d["doors"] if x["id"] not in ("lu", "hl", "dE")]
    for r in d["rooms"]:
        if r["id"] == "SE_0":
            r["floor"] = [list(p) for p in rect(36, -20, 44.5, -0.5)]
        if r["id"] == "L":
            r["use"] = "corridor"
    wx = 24 if q_gap is not None else 25
    d["rooms"] += [_on_l0(room("W_0", rect(wx, -20, 35.5, -8), use="other", lockable=True)),
                   room("W1", rect(wx + (1 if q_gap is not None else 0), -20, 44.5, -8), use="other", lockable=True)]
    d["doors"] += [door("cw1", (30, -7.25), (1, 0), ("c", "W1"), exit_id="W1", kind="exit_enclosure", width=2.5,
                        thickness=1.5),
                   door("hw0", (33, -7.25), (1, 0), ("h0", "W_0"), exit_id="W_0", kind="exit_enclosure",
                        width=2.5, thickness=1.5, level="L0")]
    d["stairs"].append({"id": "F1", "name": "F1", "nosings": [[[38.5, -19.5 + 0.7 * (n - 1), -10 + 0.6 * n],
                                                               [41.5, -19.5 + 0.7 * (n - 1), -10 + 0.6 * n]]
                                                              for n in range(1, 17)]})
    if flight_to_w0:
        d["stairs"].append({"id": "F2", "name": "F2", "nosings": [[[wx + 2 + 0.4 * (n - 1), -19, -10 + 0.6 * n],
                                                                   [wx + 2 + 0.4 * (n - 1), -16, -10 + 0.6 * n]]
                                                                  for n in range(1, 17)]})
    if q_gap is not None:
        qx = wx - q_gap
        d["rooms"].append(_on_l0(room("Q_0", rect(qx - 11, -20, qx, -8), use="other", lockable=True)))
        d["doors"] += [_d("qin", (qx - 5, -20.25), (1, 0), ("Q_0", "outside"), exit_id="Q_0", kind="exit_enclosure"),
                       _d("qout", (qx - 8, -20.25), (1, 0), ("Q_0", "outside"), exit_id="Q_0")]
        d["stairs"].append({"id": "runQ", "name": "Q run", "nosings": [[[qx - 9, -14, -10 + 0.6 * n],
                                                                        [qx - 3, -14, -10 + 0.6 * n]]
                                                                       for n in range(1, 16)]})
    for o in d["story_outlines"]:
        o.update(outline(-9.5, -20.5, 45, 10.5) if o["level"] == "L0" else outline(-9.5, -20.5, 45, 18.5),
                 level=o["level"])
    return d


def test_credit_on_round_2_a_stair_joined_above_with_a_foot_that_fails_is_never_credited():
    """R2-1: one room above over two stair feet is one enclosure, ending on the level at both feet's doors (1.1 from
    every point the enclosure ends, as F4 reads stairs joined at the foot): W_0's door sees no door out, so SE_0 isn't
    credited, and L1 isn't counted 2 on it. Control: no flight into W_0, W1 over SE_0 alone, credited."""
    l1 = _l1(_scissor_above())
    assert "story_exit_count" not in l1["measures"], l1.get("rests_on")
    assert "one stair enclosure with W_0" in l1["not_measured"]["story_exit_count"]
    assert _l1(_scissor_above(flight_to_w0=False))["measures"]["story_exit_count"] == 2


def test_credit_on_round_2_nothing_the_credit_seeded_survives_it():
    """R2-5: with Q_0 (its own door out) a wall from W_0, the ways the credited root gave W_0 and W1 pooled with Q_0's;
    taking the credited root away afterwards left Q_0's, so W1 stayed L1's second exit and W_0 an exit on its own
    level. The trace now runs again without the credit."""
    from model_measurement.routes import EXITS_REACHED, _discharging, _sent_outside, outdoor
    from model_measurement.routes.floor import read
    d = _scissor_above(q_gap=0.5)
    bed = _on_l0(room("bed0", rect(0, -20, 12, -8), use="other", lockable=True, sleeping=True))
    bed["unit"] = "0C"
    d["rooms"].append(bed)
    d["doors"].append(door("bd", (4, -7.25), (1, 0), ("bed0", "h0"), width=2.5, thickness=1.5, level="L0"))
    desc, _ = outdoor.indoors(d)
    got = _discharging(read(desc).stories, desc, GROUND, _sent_outside(d), FACTS)
    assert ("L1", "W1") not in got and ("L0", "W_0") not in got, {k: sorted(v) for k, v in got.items()}
    out = measure(d, ground=GROUND, facts=FACTS)
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    assert "story_exit_count" not in l1["measures"]
    (b,) = [p for p in out["parts"]["space"] if p["id"] == "bed0"]
    assert all("W_0" not in v for v in ((b["more"].get(EXITS_REACHED) or {}).get("doors") or {}).values())


def test_credit_on_round_2_two_stairways_into_one_credited_room_are_never_read_as_one_flights_width():
    """R2-6: two 4 ft stairs from L1 (SE and X1) land in one stair room SE_0 that discharges through the lobby: 8 ft
    through the level against SW's 6 ft direct (over half), read as SE_0's widest nosing (4 ft) and credited. Several
    stair rooms traced to one credited discharge, or flights side by side in one room, aren't credited."""
    def make(with_x):
        d = building(se_width=4)
        if with_x:
            for r in d["rooms"]:
                if r["id"] == "SE_0":
                    r["floor"] = [[25, -20], [44.5, -20], [44.5, -0.5], [36, -0.5], [36, -7], [25, -7]]
            d["rooms"].append(room("X1", rect(25, -20, 35.5, -7), use="other", lockable=True))
            d["doors"].append(door("cx", (30, -6.75), (1, 0), ("c", "X1"), exit_id="X1", kind="exit_enclosure",
                                   width=2.5))
            d["stairs"].append({"id": "runX", "name": "X run", "nosings": [[[26 + 0.55 * (n - 1), -19, -10 + 0.6 * n],
                                                                            [26 + 0.55 * (n - 1), -15, -10 + 0.6 * n]]
                                                                           for n in range(1, 17)]})
        for o in d["story_outlines"]:
            o.update(outline(-9.5, -20.5, 45, 10.5) if o["level"] == "L0" else outline(-9.5, -20.5, 45, 18.5),
                     level=o["level"])
        return d
    assert _l1(make(False))["measures"]["story_exit_count"] == 2
    l1 = _l1(make(True))
    assert "story_exit_count" not in l1["measures"], l1.get("rests_on")
    from model_measurement.routes import _side_by_side
    from shapely.geometry import Polygon
    room_ = Polygon(rect(0, 0, 10, 10))
    pair = [[(2, 5, z) for z in (1, 2, 3, 4)], [(8, 5, z) for z in (1.5, 2.5, 3.5)]]    # side by side
    u = [[(2, 5, z) for z in (1, 2, 3, 4)], [(8, 5, z) for z in (5, 6, 7, 8)]]           # a U stair's two runs
    assert _side_by_side(room_, pair) and not _side_by_side(room_, u)


def test_credit_on_round_2_a_stair_door_into_a_room_an_exit_door_names_is_checked_too():
    """R2-7: SE_0's second door opens into corridor R, which a horizontal exit's door names (exit_id R); _links left it
    out, so 1.1 never saw it. Marked or not, SE_0 isn't credited."""
    for hx in (False, True):
        d = building()
        d["rooms"].append(_on_l0(room("R", rect(25, -20, 44.5, -7), use="corridor", pass_through=True)))
        d["doors"].append(_d("sr", (40, -6.75), (1, 0), ("R", "SE_0"), exit_id="SE_0", kind="exit_enclosure"))
        d["doors"].append(_d("hr", (30, -6.75), (1, 0), ("h0", "R"),
                             **({"exit_id": "R", "kind": "horizontal_exit"} if hx else {})))
        for o in d["story_outlines"]:
            if o["level"] == "L0":
                o.update(outline(-9.5, -20.5, 45, 10.5), level="L0")
        assert "story_exit_count" not in _l1(d)["measures"], hx


def test_credit_on_round_2_a_slot_through_casework_is_no_free_path():
    """R2-8: fixed casework across the lobby, a 1/4 in slot left exactly along the sight line: seen, and credited. A
    path is kept half a 36 in clear width off anything drawn in the rooms' way."""
    d = building()
    p, q = (40, -0.25 + 0.25 + 1 / 12), (44.75 - 0.25 - 1 / 12, 5)
    x_at = lambda y: p[0] + (q[0] - p[0]) * (y - p[1]) / (q[1] - p[1])
    h = 0.25 / 12 / 2
    for r in d["rooms"]:
        if r["id"] == "L":
            r["obstructions"] = [
                {"outline": [[0.0, 2.0], [x_at(2.0) - h, 2.0], [x_at(3.0) - h, 3.0], [0.0, 3.0]], "kind": "casework",
                 "fixed": True},
                {"outline": [[x_at(2.0) + h, 2.0], [44.5, 2.0], [44.5, 3.0], [x_at(3.0) + h, 3.0]], "kind": "casework",
                 "fixed": True}]
    assert "story_exit_count" not in _l1(d)["measures"]
    d = building()                                     # (a skeptic: two plain counters wall to wall, an 18 in gap on
    for r in d["rooms"]:                               # the line between them, not tuned to it)
        if r["id"] == "L":
            r["obstructions"] = [{"outline": [list(q) for q in rect(0, 2, 41.5, 3)], "kind": "casework", "fixed": True},
                                 {"outline": [list(q) for q in rect(43, 2, 44.5, 3)], "kind": "casework", "fixed": True}]
    assert "story_exit_count" not in _l1(d)["measures"]


def test_credit_on_round_2_a_fact_is_named_only_where_stating_it_changes_the_row():
    """R2-2: the separation stated no, the vestibule's partition was still asked; no sprinklers, the separation was
    still asked; and the level of exit discharge's own rows asked them, though there the stair is no exit either way."""
    from model_measurement.routes import discharge_level as dl
    l1 = _l1(building(vestibule=True), facts={"discharge_level_separated_below": False})
    assert dl.UNSTATED[dl.PARTITION] not in l1["not_measured"]["story_exit_count"]
    l1 = _l1(building(), facts={"sprinklered_903_3_1_1": False})
    assert dl.UNSTATED[dl.SEPARATED] not in l1["not_measured"]["story_exit_count"]
    out = measure(building(), ground=GROUND, facts={"sprinklered_903_3_1_1": True})
    (l0,) = [s for s in out["parts"]["story"] if s["id"] == "L0"]
    (l1,) = [s for s in out["parts"]["story"] if s["id"] == "L1"]
    assert dl.UNSTATED[dl.SEPARATED] in l1["not_measured"]["story_exit_count"]      # above: asked, it changes L1
    said = l0["not_measured"]["story_exit_count"]
    assert dl.UNSTATED[dl.SEPARATED] not in said and "whether or not it discharges" in said


def test_credit_on_round_2_the_readings_say_each_thing_once_and_name_what_they_mean():
    """R2-3, R2-4, R2-9: "Gordium's reading, to confirm" once; a joined stair's failure once; two doors' reading
    plural throughout."""
    said = _l1(building(vestibule=True), facts=VESTIBULE_FACTS)["rests_on"]["story_exit_count"]
    assert said.count("Gordium's reading, to confirm") == 1 and "counted as shared" in said
    why = _l1(_joined_y(False))["not_measured"]["story_exit_count"]
    assert why.count("no exterior exit door is seen in a straight line from Y_0's door") == 1
    d = building()
    d["doors"].append(_d("se2", (43, -0.25), (1, 0), ("L", "SE_0"), exit_id="SE_0", kind="exit_enclosure"))
    said = _l1(d)["rests_on"]["story_exit_count"]
    assert "its doors each see" in said and "of its doors" in said


# --- fix/1028-credit-on round 3 ----------------------------------------------------------------------------------

def test_credit_on_round_3_a_room_joined_at_the_foot_opening_into_an_exit_named_room_is_checked_too():
    """R3-1: SE_0 is joined at its foot to P, an exit passageway with a few steps and no door out, whose other door
    opens into corridor R, which a horizontal exit's door names: neither `named` (the stair's own doors only) nor the
    joined check (_links leaves R out) saw it, and SE_0 was credited (a third stair Z with its own door out keeps the
    share within half). Control: R unmarked, refused as before."""
    def make(hx):
        d = building()
        d["rooms"] += [room("Z", rect(0, -15, 8, -7), use="other", lockable=True),
                       _on_l0(room("Z_0", rect(0, -15, 8, -7), use="other", lockable=True)),
                       _on_l0(room("R", rect(20, -14, 35.5, -7), use="corridor", pass_through=True)),
                       _on_l0(room("P", rect(36, -14, 44.5, -7), use="other", lockable=True))]
        d["doors"] += [door("dZ", (4, -6.75), (1, 0), ("c", "Z"), exit_id="Z", kind="exit_enclosure", width=2.5),
                       _d("zo", (-0.25, -11), (0, 1), ("Z_0", "outside"), exit_id="Z_0"),
                       _d("hz", (4, -6.75), (1, 0), ("h0", "Z_0"), exit_id="Z_0", kind="exit_enclosure"),
                       _d("ps", (40, -6.75), (1, 0), ("SE_0", "P")),
                       _d("rp", (35.75, -10.5), (0, 1), ("R", "P"), exit_id="P", kind="exit_passageway"),
                       _d("hr", (28, -6.75), (1, 0), ("h0", "R"),
                          **({"exit_id": "R", "kind": "horizontal_exit"} if hx else {}))]
        d["stairs"] += [{"id": "runZ", "name": "Z run", "nosings": [[[1, -14, -10 + 0.6 * n], [7, -14, -10 + 0.6 * n]]
                                                                    for n in range(1, 16)]},
                        {"id": "runP", "name": "P steps", "nosings": [[[38, -13 + 0.9 * n, -10 + 0.6 * n],
                                                                       [42, -13 + 0.9 * n, -10 + 0.6 * n]]
                                                                      for n in range(1, 4)]}]
        for o in d["story_outlines"]:
            o.update(outline(-9.5, -15.5, 45, 10.5 if o.get("level") == "L0" else 18.5), level=o["level"])
        return d
    for hx in (True, False):
        assert "story_exit_count" not in _l1(make(hx))["measures"], hx
    # (round 4, R4-4: the reason names P, whose door opens into R, never SE_0 as opening into it)
    why = _l1(make(True))["not_measured"]["story_exit_count"]
    assert "joined at its foot to P, which opens into R" in why and "SE_0 opens into R" not in why


def _lobby_with_neck(w, opening):
    """building() with the lobby's way from SE_0's door to its door out LO narrowed to w ft on the sight line: by an
    opening w wide into a second lobby L2 holding LO (`opening`), or by the lobby's own walls pinched to w."""
    d = building()
    d["rooms"] = [r for r in d["rooms"] if r["id"] != "L"]
    xc, p0 = 38.5, (40, 1 / 12)
    a, b = xc - w / 2, xc + w / 2
    k = (xc - p0[0]) / (5.25 - p0[1])
    top = 12 if opening else 10
    xd = p0[0] + k * (top - 1 / 12 - p0[1])
    if opening:
        d["rooms"] += [_on_l0(room("L", [(0, 0), (44.5, 0), (44.5, 5), (b, 5), (b, 5.25), (a, 5.25), (a, 5), (0, 5)],
                                   use="lobby", pass_through=True)),
                       _on_l0(room("L2", [(0, 5.5), (a, 5.5), (a, 5.25), (b, 5.25), (b, 5.5), (44.5, 5.5), (44.5, 12),
                                          (0, 12)], use="lobby", pass_through=True))]
        d["passages"] = list(d.get("passages") or []) + [{"rooms": ["L", "L2"], "line": [[a, 5.25], [b, 5.25]]}]
        d["story_outlines"] = [o for o in d["story_outlines"] if o.get("level") != "L0"] + \
            [{**outline(-9.5, -7, 45, 12.5), "level": "L0"}]
    else:
        d["rooms"].append(_on_l0(room("L", [(0, 0), (44.5, 0), (44.5, 5), (b, 5), (b, 5.5), (44.5, 5.5), (44.5, 10),
                                            (0, 10), (0, 5.5), (a, 5.5), (a, 5), (0, 5)], use="lobby",
                                      pass_through=True)))
    d["doors"] = [x for x in d["doors"] if x["id"] != "lo"]
    d["doors"].append(_d("lo", (xd, top + 0.25), (1, 0), ("L2" if opening else "L", "outside"), exit_id="LO"))
    for x in d["doors"]:
        if x["id"] == "lu":
            x["plan"]["centre"] = [-0.25, 2.5]
    return d


def test_credit_on_round_3_an_opening_or_a_neck_narrower_than_36_in_is_no_free_path():
    """R3-2: R2-8 kept the path off things drawn on the floor only; an opening between lobbies, or the lobby's own
    walls pinched, to 3 in or 12 in on the sight line was still a free path. The way must now be 36 in clear (each
    door's own width apart). Control: 9 ft, credited."""
    for opening in (True, False):
        assert _l1(_lobby_with_neck(9.0, opening))["measures"]["story_exit_count"] == 2, opening
        for w in (0.25, 1.0, 2.5):
            l1 = _l1(_lobby_with_neck(w, opening))
            assert "story_exit_count" not in l1["measures"], (opening, w)


def test_credit_on_round_3_a_vestibule_pinched_by_its_own_walls_is_no_vestibule():
    """R3-3: F1 refused casework or a chase on the vestibule's floor, never a wall of its own pinching it: a 3 or 12 in
    gap between the stair's door and its door out was credited."""
    assert _l1(building(vestibule=True), facts=VESTIBULE_FACTS)["measures"]["story_exit_count"] == 2
    for w in (0.25, 1.0, 2.5):
        d = building(vestibule=True)
        for r in d["rooms"]:
            if r["id"] == "V":
                g = 36 + w
                r["floor"] = [[36, 0], [44.5, 0], [44.5, 2], [g, 2], [g, 2.5], [44.5, 2.5], [44.5, 8], [36, 8]]
        assert "story_exit_count" not in _l1(d, facts=VESTIBULE_FACTS)["measures"], w


def test_credit_on_round_3_a_stairs_reasons_are_said_where_they_count():
    """R3-5, R3-7, R3-8: a joined stair's reason kept when its group's credit is withdrawn later; a candidate's
    reason said only on the stories its stack reaches; and a fact not asked where, once stated, the trace's later
    checks would withdraw the credit anyway."""
    from model_measurement.routes import _discharging, _sent_outside, outdoor
    from model_measurement.routes.floor import read
    from model_measurement.routes import discharge_level as dl
    # R3-8: the scissor above (R2-1) with the separation not stated: its own reason, never the fact
    l1 = _l1(_scissor_above(), facts={"sprinklered_903_3_1_1": True})
    why = l1["not_measured"]["story_exit_count"]
    assert dl.UNSTATED[dl.SEPARATED] not in why and "one stair enclosure with W_0" in why


def test_credit_on_round_3_a_candidates_reason_only_on_the_stories_its_stack_reaches():
    """R3-7: L2 holds SW2 and Z2 (a stair room over no stair below); SE stops at L1: SE_0's fact said on L1 only."""
    from model_measurement.routes import discharge_level as dl
    d = building()
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    d["all_levels"] = [dict(x) for x in d["levels"]]
    up = lambda r: dict(r, level="L2", floor_elevation=10)
    d["rooms"] += [up(room("c2", rect(0, -6.5, 35.5, -0.5), use="corridor", pass_through=True)),
                   dict(up(room("b02", rect(0, 0, 11.5, 10), use="other", lockable=True, sleeping=True)), unit="2A"),
                   up(room("SW2", rect(-9, -6.5, -0.5, -0.5), use="other", lockable=True)),
                   up(room("Z2", rect(24, 0, 35.5, 10), use="other", lockable=True))]
    d["doors"] += [door("e02", (5, -0.25), (1, 0), ("b02", "c2"), width=2.5, level="L2"),
                   door("dW2", (-0.25, -3.5), (0, 1), ("c2", "SW2"), exit_id="SW2", kind="exit_enclosure", width=2.5,
                        level="L2"),
                   door("dZ2", (30, -0.25), (1, 0), ("c2", "Z2"), exit_id="Z2", kind="exit_enclosure", width=2.5,
                        level="L2")]
    d["stairs"].append({"id": "w2", "name": "run", "nosings": [[[-8, -5, 0.6 * n], [-2, -5, 0.6 * n]]
                                                              for n in range(1, 16)]})
    d["story_outlines"].append({**outline(-9.5, -7, 45, 18.5), "level": "L2"})
    st = {s["id"]: s for s in measure(d, ground=GROUND, facts={"sprinklered_903_3_1_1": True})["parts"]["story"]}
    assert dl.UNSTATED[dl.SEPARATED] in st["L1"]["not_measured"]["story_exit_count"]
    assert dl.UNSTATED[dl.SEPARATED] not in st["L2"]["not_measured"]["story_exit_count"]


def test_credit_on_round_3_a_joined_stairs_reason_survives_its_groups_withdrawn_credit():
    """R3-5: P, a stair whose only door opens into SE_0 (its group credited, then withdrawn by the share): its own
    reason is kept, not dropped with the credit's first pass."""
    from model_measurement.routes import _discharging, _sent_outside, outdoor
    from model_measurement.routes.floor import read
    d = building()
    d["rooms"] += [_on_l0(room("P", rect(25, -20, 44.5, -7), use="other", lockable=True)),
                   _on_l0(room("Z_0", rect(-30, -20, -10, -7), use="other", lockable=True)),
                   _on_l0(room("h0x", rect(-30, -6.5, -10, -0.5), use="corridor", pass_through=True))]
    d["doors"] += [_d("ps", (40, -6.75), (1, 0), ("P", "SE_0"), exit_id="P", kind="exit_enclosure"),
                   _d("zi", (-20, -6.75), (1, 0), ("h0x", "Z_0"), exit_id="Z_0", kind="exit_enclosure"),
                   _d("zo", (-30.25, -14), (0, 1), ("Z_0", "outside"), exit_id="Z_0")]
    d["stairs"] += [{"id": "runZ", "name": "Z run", "nosings": [[[-28, -15, -10 + 0.6 * n], [-18, -15, -10 + 0.6 * n]]
                                                                for n in range(1, 4)]},
                    {"id": "runP", "name": "P run", "nosings": [[[27 + 0.9 * n, -19, -10 + 0.6 * n],
                                                                 [27 + 0.9 * n, -15, -10 + 0.6 * n]]
                                                                for n in range(1, 4)]}]
    for o in d["story_outlines"]:
        if o["level"] == "L0":
            o.update(outline(-30.5, -20.5, 45, 10.5), level="L0")
    desc, _ = outdoor.indoors(d)
    got = _discharging(read(desc).stories, desc, GROUND, _sent_outside(d), FACTS)
    assert "SE_0" in got.whys and "P" in got.whys, got.whys   # (the credit withdrawn: P's own reason with it)


def test_credit_on_round_3_a_walk_out_levels_stair_up_to_its_own_door_out_is_never_dropped():
    """R3-10: a walk-out basement B is the lowest level; SEb runs up to SE_0, which has its own door out. With the
    credit on it was credited through B, then dropped there as leading only back into B; it leads up to SE_0's door."""
    from model_measurement.routes import _discharging, _sent_outside, outdoor
    from model_measurement.routes.floor import read
    b = lambda r: dict(r, level="B", floor_elevation=-20)
    d = building()
    d["levels"].append({"id": "B", "name": "Basement", "elevation": -20})
    d["all_levels"] = [dict(x) for x in d["levels"]]
    d["rooms"] += [b(room("SWb", rect(-9, -6.5, -0.5, -0.5), use="other", lockable=True)),
                   b(room("SEb", rect(36, -6.5, 44.5, -0.5), use="other", lockable=True)),
                   b(room("hb", rect(0, -6.5, 35.5, -0.5), use="corridor", pass_through=True)),
                   b(room("Lb", rect(0, 0, 44.5, 10), use="corridor", pass_through=True))]
    bd = lambda *a, **k: door(*a, width=2.5, level="B", **k)
    d["doors"] += [bd("swo", (-9.25, -3.5), (0, 1), ("SWb", "outside"), exit_id="SWb", kind="exterior_at_discharge"),
                   bd("hsw", (-0.25, -3.5), (0, 1), ("hb", "SWb"), exit_id="SWb", kind="exit_enclosure"),
                   bd("hlb", (20, -0.25), (1, 0), ("hb", "Lb")),
                   bd("seb", (40, -0.25), (1, 0), ("Lb", "SEb"), exit_id="SEb", kind="exit_enclosure"),
                   bd("lbo", (44.75, 5), (0, 1), ("Lb", "outside"), exit_id="LBO", kind="exterior_at_discharge"),
                   _d("seo", (44.75, -3.5), (0, 1), ("SE_0", "outside"), exit_id="SE_0", kind="exterior_at_discharge")]
    for x, w in ((-8, 6), (37, 4)):
        d["stairs"].append({"id": f"b{x}", "name": "run", "nosings": [[[x, -5, -20 + 0.6 * n], [x + w, -5, -20 + 0.6 * n]]
                                                                     for n in range(1, 16)]})
    d["story_outlines"].append({**outline(-9.5, -7, 45, 10.5), "level": "B"})
    desc, _ = outdoor.indoors(d)
    got = _discharging(read(desc).stories, desc, GROUND, _sent_outside(d), FACTS)
    assert ("L0", "SE_0") in got.get(("B", "SEb"), set()) and not got.readings
    (bst,) = [s for s in measure(d, ground=GROUND, facts=FACTS)["parts"]["story"] if s["id"] == "B"]
    assert bst["measures"].get("story_exit_count") == 3, bst["not_measured"].get("story_exit_count")


# --- fix/1028-credit-on round 4 ----------------------------------------------------------------------------------

def test_credit_on_round_4_both_exceptions_together_are_never_credited():
    """R4-1: 1028.2's combined use is "within 50 percent of ... the required exits"; Gordium counted the half of the
    exits drawn, a reading never said (a skeptic: a remoteness passed on it). Four stairs serve L1 (two required):
    SE_0 through vestibule V (exception 2), Y_0 through lobby LY (exception 1): neither is credited now."""
    from model_measurement.routes import discharge_level as dl
    d = building(vestibule=True)
    d["rooms"] += [room("Z", rect(2, -15, 10, -7), use="other", lockable=True),
                   _on_l0(room("Z_0", rect(2, -15, 10, -7), use="other", lockable=True)),
                   room("Y", rect(20, -15, 28, -7), use="other", lockable=True),
                   _on_l0(room("Y_0", rect(20, -15, 28, -7), use="other", lockable=True)),
                   _on_l0(room("LY", rect(20, -30, 35.5, -15.5), use="lobby", pass_through=True))]
    d["doors"] += [door("dZ", (6, -6.75), (1, 0), ("c", "Z"), exit_id="Z", kind="exit_enclosure", width=2.5),
                   _d("hz", (6, -6.75), (1, 0), ("h0", "Z_0"), exit_id="Z_0", kind="exit_enclosure"),
                   _d("zo", (6, -15.25), (1, 0), ("Z_0", "outside"), exit_id="Z_0"),
                   door("dY", (24, -6.75), (1, 0), ("c", "Y"), exit_id="Y", kind="exit_enclosure", width=2.5),
                   _d("ly", (24, -15.25), (1, 0), ("LY", "Y_0"), exit_id="Y_0", kind="exit_enclosure"),
                   _d("lyo", (30, -30.25), (1, 0), ("LY", "outside"), exit_id="LYO")]
    d["stairs"] += [{"id": "runZ", "name": "Z run", "nosings": [[[3, -14, -10 + 0.6 * n], [9, -14, -10 + 0.6 * n]]
                                                                for n in range(1, 16)]},
                    {"id": "runY", "name": "Y run", "nosings": [[[22, -14, -10 + 0.6 * n], [26, -14, -10 + 0.6 * n]]
                                                                for n in range(1, 16)]}]
    for o in d["story_outlines"]:
        o.update(outline(-9.5, -30.5, 45, 8.5) if o["level"] == "L0" else outline(-9.5, -15.5, 45, 18.5),
                 level=o["level"])
    l1 = _l1(d, facts={**VESTIBULE_FACTS, "sprinklered_903_3_1_1": True})
    assert "story_exit_count" not in l1["measures"], l1.get("rests_on")
    assert "exceptions 1 and 2 together" in l1["not_measured"]["story_exit_count"]
    said = _l1(building(), facts=FACTS)["rests_on"]["story_exit_count"]       # one exception alone: credited
    assert "36 in clear" in said                                                   # (R4-5: the way said)


def test_credit_on_round_4_the_sprinkler_and_joined_room_reasons_say_what_holds():
    """R4-2, R4-3, R4-4: a stated 13R system 903.3.1.2 is known not to count is said so, never "its limits aren't all
    stated"; with its limits not stated, the separation is asked alongside them (the alone pass takes them as met);
    a joined room's door into an exit-named room is named as that room's."""
    from model_measurement.routes import discharge_level as dl
    l1 = _l1(building(), facts={"sprinklered_903_3_1_1": False, "sprinklered_903_3_1_2": False,
                                "nfpa_13r_stated": True, "discharge_level_separated_below": True})
    why = l1["not_measured"]["story_exit_count"]
    assert dl.LIMITS_13R not in why and "doesn't count as 903.3.1.2's" in why
    l1 = _l1(building(), facts={"sprinklered_903_3_1_1": False, "nfpa_13r_stated": True})
    why = l1["not_measured"]["story_exit_count"]
    assert dl.LIMITS_13R in why and dl.UNSTATED[dl.SEPARATED] in why
