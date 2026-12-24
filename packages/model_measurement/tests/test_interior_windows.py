"""Windows for 2025 BCNYS 1015.8 (window openings): every opening whose operation isn't a door's, its sill above the
floor (the lowest its clear bottom could be) and above the grade or surface below outside (the highest, over the
lowest ground), whether a 4 in sphere passes, and what the architect states of its fall prevention. Each figure is
the cautious one for 1015.8, which asks the most of a low sill high above the ground (model_measurement/interior/
windows.py)."""

import pytest

from model_measurement.interior.windows import (COMPLETE_PART, FALL_PREVENTION, LEAST_HIGH, NOT_A_LIST, NOT_COMPLETE,
                                                 NOT_GIVEN, NOT_STATED, STAIR_IN_ROOM, STATED, measure_windows)


def desc(**kw):
    """One room on a floor at 120 in, a casement window 30 by 40 in whose frame's bottom is at 140 in (a 20 in sill),
    the ground outside at 0 (so 140 in above the grade), in inches."""
    w = {"id": "w", "name": "Window", "room": "r", "escape": False, "operation": "casement",
         "frame": {"left": 0, "right": 30, "bottom": 140, "top": 180},
         "hinged": {"side": "left", "open_angle": 90, "sash_width": 30, "sash_thickness": 2, "hinge_offset": 0},
         "ground_outside": 0}
    w.update(kw)
    return {"format": "gordium.interior/1", "units": "in",
            "rooms": [{"id": "r", "name": "Living", "sleeping": False, "floor": [[0, 0], [120, 0], [120, 120], [0, 120]],
                       "floor_elevation": 120, "ceiling_height": 96}],
            "openings": [w], "openings_complete": True, "ramps": [], "alternating_tread_devices": [], "ships_ladders": [],
            "stairs": [{"id": "far", "nosings": [[[500, 0, 7], [500, 36, 7]], [[510, 0, 14], [510, 36, 14]]]}]}   # a stair away from the room (an upper floor has one)


def one(d):
    got = measure_windows(d)
    assert len(got["parts"]) == 1, got
    return got["parts"][0]


def test_a_low_sill_high_above_the_ground_is_measured():
    p = one(desc())
    assert p["measures"]["window_operable"] is True and p["measures"]["window_marked_escape"] is False
    assert p["measures"]["window_sill_above_floor"] == 20.0
    assert p["measures"]["window_sill_above_grade"] == 140.0
    assert p["measures"]["window_sill_above_grade_least"] == 140.0
    assert p["measures"]["window_room_sleeping"] is False
    assert p["measures"]["window_admits_4_in_sphere"] is True          # 28 in clear by 40 in, seen straight on
    assert all(p["not_measured"][m] == NOT_STATED for m in STATED)
    assert p["more"]["room"] == "r"


def test_the_lowest_ground_and_an_area_well_floor_below_it_give_the_drop():
    p = one(desc(ground_outside=[10, -3, 4]))
    assert p["measures"]["window_sill_above_grade"] == 143.0
    assert p["measures"]["window_sill_above_grade_least"] == 130.0        # over the highest ground (review round 1)
    p = one(desc(ground_outside=0, area_well={"floor_elevation": -20, "width": 40, "projection": 38}))
    assert p["measures"]["window_sill_above_grade"] == 160.0


def test_the_sill_above_the_floor_is_the_lowest_bottom_and_above_the_grade_the_highest():
    """The drawn bottom (140) and the maker's (140.05) agree within 1/16 in: the floor's figure reads 140, the
    ground's 140.05 (each the cautious way: a lower sill and a higher drop bring 1015.8 in)."""
    d = desc(operation="double_hung", frame={"left": 0, "right": 30, "bottom": 140, "top": 200},
             sashes=[{"left": 0, "right": 30, "bottom": 170, "top": 200}],
             stated_clear={"width": 30, "height": 29.95, "bottom": 140.05, "source": "maker"})
    p = one(d)
    assert p["measures"]["window_sill_above_floor"] == 20.0
    assert p["measures"]["window_sill_above_grade"] == 140.05
    assert p["measures"]["window_sill_above_grade_least"] == 140.0


def test_doors_are_no_windows_and_an_undecided_operation_is_one():
    d = desc()
    d["openings"] += [dict(d["openings"][0], id="door", operation="side_hinged_door"),
                      dict(d["openings"][0], id="slider", operation="sliding_door"),
                      dict(d["openings"][0], id="pivot", operation="pivot",
                           stated_clear={"width": 20, "height": 30, "bottom": 140, "source": "maker"})]
    ids = [p["id"] for p in measure_windows(d)["parts"]]
    assert ids == ["w", "pivot"]


def test_a_fixed_window_doesnt_open_and_no_sphere_passes():
    p = one(desc(operation="fixed", hinged=None))
    assert p["measures"]["window_operable"] is False
    assert p["measures"]["window_admits_4_in_sphere"] is False
    assert "window_sill_above_floor" in p["not_measured"]


def test_a_window_marked_fixed_whose_maker_says_it_opens_may_open():
    """Review round 1: a window marked fixed with a maker's clear opening that opens: which is right isn't known, so
    whether it opens isn't either (it read not operable: 1015.8 not applicable)."""
    p = one(desc(operation="fixed", hinged=None, stated_clear={"width": 20, "height": 30, "bottom": 140, "source": "m"}))
    assert "window_operable" not in p["measures"] and "marked fixed" in p["not_measured"]["window_operable"]


def test_the_rooms_sleeping_flag_is_the_windows():
    d = desc()
    d["rooms"][0]["sleeping"] = True
    assert one(d)["measures"]["window_room_sleeping"] is True
    del d["rooms"][0]["sleeping"]
    assert "window_room_sleeping" in one(d)["not_measured"]


def test_an_operation_not_read_leaves_operable_unmeasured_never_a_door():
    p = one(desc(operation="flap"))
    assert "window_operable" not in p["measures"] and "window_operable" in p["not_measured"]


@pytest.mark.parametrize("clear, operation, expect", [
    (3.5, "horizontal_slider", False),      # a slider's drawn opening is exact: under 4 in, no sphere
    (3.5, "casement", None),                # a hinged sash seen straight on: a sphere may pass at a slant
    (4.0, "horizontal_slider", True),
])
def test_a_sphere_passes_only_where_the_opening_is_4_in_both_ways(clear, operation, expect):
    if operation == "casement":
        d = desc(hinged={"side": "left", "open_angle": 90, "sash_width": 30, "sash_thickness": 30 - clear,
                         "hinge_offset": 0})
    else:
        d = desc(operation=operation, hinged=None, sashes=[{"left": clear, "right": 30, "bottom": 140, "top": 180}])
    p = one(d)
    if expect is None:
        assert "window_admits_4_in_sphere" not in p["measures"]
        assert "slant" in p["not_measured"]["window_admits_4_in_sphere"]
    else:
        assert p["measures"]["window_admits_4_in_sphere"] is expect


def test_a_frame_under_4_in_passes_no_sphere_whatever_opens():
    p = one(desc(frame={"left": 0, "right": 3.5, "bottom": 140, "top": 180},
                 hinged={"side": "left", "open_angle": 90, "sash_width": 3.5, "sash_thickness": 1, "hinge_offset": 0}))
    assert p["measures"]["window_admits_4_in_sphere"] is False


@pytest.mark.parametrize("stated", sorted(FALL_PREVENTION))
def test_the_stated_fall_prevention_sets_its_measure_and_no_other(stated):
    p = one(desc(fall_prevention=stated))
    assert {m: p["measures"][m] for m in STATED} == {m: m == FALL_PREVENTION[stated] for m in STATED}


def test_a_fall_prevention_gordium_doesnt_know_is_no_value():
    p = one(desc(fall_prevention="bars"))
    assert not set(STATED) & set(p["measures"]) and "'bars'" in p["not_measured"][STATED[0]]


def test_missing_figures_are_no_value_never_a_guess():
    p = one(desc(ground_outside=None, room="nowhere"))
    assert "window_sill_above_grade" not in p["measures"] and "window_sill_above_floor" not in p["measures"]
    d = desc()
    del d["rooms"]
    assert "window_sill_above_floor" in one(d)["not_measured"]
    p = one(desc(frame=None))
    assert not {"window_sill_above_floor", "window_sill_above_grade", "window_admits_4_in_sphere"} & set(p["measures"])


def test_openings_not_a_list_give_no_windows_with_the_reason():
    d = desc()
    d["openings"] = {"w": 1}
    assert measure_windows(d) == {"parts": None, "problems": [NOT_A_LIST]}
    del d["openings"]
    assert measure_windows(d) == {"parts": None, "problems": [NOT_GIVEN]}
    d = desc()
    d["openings"].append("x")
    got = measure_windows(d)
    assert len(got["parts"]) == 2 and got["problems"] == ["opening 2 isn't a mapping: no window of it is measured"]


def test_a_model_not_saying_its_openings_are_every_window_gives_a_row_for_those_it_may_leave_out():
    """Review round 2 (P1): the Revit reader sends openings with a closed workset's or an unloaded link's windows left
    out, so the windows sent alone never settle the building: one more part, nothing measured."""
    d = desc()
    del d["openings_complete"]
    got = measure_windows(d)["parts"]
    assert [p["id"] for p in got] == ["w", COMPLETE_PART]
    assert not got[1]["measures"] and set(got[1]["not_measured"].values()) == {NOT_COMPLETE}


def test_a_stair_in_the_windows_room_leaves_its_sill_above_the_floor_unknown():
    """Review round 2: a window over a stair or landing stands over no room floor: its sill above the walking surface
    isn't known (it read the room's floor, so a landing window 5 ft up read not applicable)."""
    d = desc()
    d["stairs"] = [{"id": "s", "nosings": [[[10, 10, 127], [10, 40, 127]], [[20, 10, 134], [20, 40, 134]]]}]
    assert one(d)["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM
    del d["stairs"]
    assert one(d)["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM       # stairs not given: may be one


def test_item_2s_least_drop_is_given_only_under_75_ft():
    """Review round 2: a roof or balcony between can only lower the drop, so a least of 75 ft or more isn't known."""
    p = one(desc(ground_outside=-800))
    assert p["measures"]["window_sill_above_grade"] == 940.0
    assert p["not_measured"]["window_sill_above_grade_least"] == LEAST_HIGH


def test_a_fixed_window_with_no_frame_sent_stays_fixed():
    """Review round 2 (P3): only a maker's opening that opens contradicts "fixed"; no frame sent leaves it fixed."""
    p = one(desc(operation="fixed", hinged=None, frame=None))
    assert p["measures"]["window_operable"] is False


def test_no_openings_at_all_needs_no_statement_that_they_are_every_window():
    d = desc()
    d["openings"] = []
    del d["openings_complete"]
    assert measure_windows(d) == {"parts": [], "problems": []}


def test_no_stairs_beside_floors_at_different_heights_or_ramps_not_said_none_leave_the_sill_unknown():
    """Review round 3 (P2): a stair hall at 0 and a bedroom at 120 in with "no stairs": the interior measuring refuses
    the claim, so the windows can't take it either (the sill read from the room's floor, 1015.8 not applicable); and
    with the ramps not said to be none, a ramp may stand under the window."""
    d = desc()
    d["stairs"] = []
    d["rooms"].append({"id": "h", "name": "Hall", "sleeping": False, "floor": [[200, 0], [300, 0], [300, 100], [200, 100]],
                       "floor_elevation": 0, "ceiling_height": 96})
    assert one(d)["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM
    d = desc()
    del d["ramps"]
    assert one(d)["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM
    for other in ("alternating_tread_devices", "ships_ladders"):
        d = desc()
        del d[other]
        assert one(d)["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM, other


def _one_floor(**building):
    """A one-story description saying "no stairs": the room and the ground at 0, one level listed."""
    d = desc(ground_outside=0)
    d["rooms"][0]["floor_elevation"] = 0
    d["openings"][0]["frame"] = {"left": 0, "right": 30, "bottom": 20, "top": 60}
    d["stairs"] = []
    d["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}]
    if building:
        d["building"] = building
    return d


def test_no_stairs_is_taken_only_for_a_one_story_building_one_level_listed():
    """Review round 4 (P2): "no stairs" beside a stated count of two stories, or two levels listed, was taken for the
    windows though the routes and the stair rules refuse it (a window 78 in above its floor, 24 in above an undrawn
    landing, read not applicable)."""
    assert one(_one_floor())["measures"]["window_sill_above_floor"] == 20.0
    assert one(_one_floor(stories_above_grade_plane=1))["measures"]["window_sill_above_floor"] == 20.0
    assert one(_one_floor(stories_above_grade_plane=2))["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM
    d = _one_floor()
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 120})
    assert one(d)["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM
    d = _one_floor()
    del d["levels"]
    assert one(d)["not_measured"]["window_sill_above_floor"] == STAIR_IN_ROOM


# ---- GOD-99: a floor low enough above the surface outside settles 1015.8 for every window of its room -------------------

def _low(**kw):
    """desc() with the floor 6 in above the ground (Level 1 of the twelve-unit building) and no clear opening drawn or
    stated (a window type with no maker's stamp)."""
    d = desc(frame=None, hinged=None, ground_outside=[114, 114, 114.5], **kw)
    del d["openings"][0]["frame"], d["openings"][0]["hinged"]
    d["sleeping_lofts"] = []
    return d


def test_the_floor_above_the_lowest_ground_is_bounded_with_the_finish_margin():
    from model_measurement.interior.windows import FLOOR_FINISH_MOST, LOW_FLOOR
    p = one(_low())
    assert FLOOR_FINISH_MOST == 6.0
    assert p["more"][LOW_FLOOR] == 120 + 6 - 114                  # floor 120, the lowest ground 114
    assert "window_sill_above_floor" not in p["measures"]              # no clear opening: no sill, but the bound stands
    assert p["measures"]["window_floor_proved_within_36"] is True and p["measures"]["window_floor_proved_within_48"] is True
    p = one(_low(area_well={"floor_elevation": 90, "width": 40, "projection": 38}))
    assert p["more"][LOW_FLOOR] == 120 + 6 - 90                   # an area well's floor below: from there


def test_the_floor_bound_is_never_taken_on_a_guess():
    from model_measurement.interior.windows import FLOOR_SLOPES, FLOOR_UNCONFIRMED, LOW_FLOOR, WELL_STATED
    d = _low()
    del d["rooms"][0]["floor_elevation"]
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == FLOOR_UNCONFIRMED
    d = _low()
    d["rooms"][0]["floor_slope"] = 0.02
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == FLOOR_SLOPES
    d = _low(stated_well={"depth": 3})
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == WELL_STATED
    d = _low(area_well={"width": 40})                                    # a well with no floor given
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == WELL_STATED
    d = _low()
    del d["openings"][0]["ground_outside"]
    assert LOW_FLOOR not in one(d)["more"]
    d = _low()
    d["stairs"] = [{"id": "in", "nosings": [[[10, 10, 127], [10, 46, 127]], [[20, 10, 134], [20, 46, 134]]]}]
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == STAIR_IN_ROOM            # a landing may stand under the window
    d = _low()
    del d["ramps"]                                                        # a ramp may stand anywhere
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == STAIR_IN_ROOM


def _rule_rows(d, group="R-2"):
    from pathlib import Path

    from rule_format.parts import rows
    from rule_format.rulebook import load
    root = Path(__file__).resolve().parents[3]
    rule = next(r for r in load(root / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/"
                                       "drafted/general.yaml")["rules"] if r["id"] == "general.bc_1015_8_window_openings")
    parts = [p for p in measure_windows(d)["parts"]]
    return [r["outcome"] for r in rows(rule, {"window": parts}, {"occupancy_group": group},
                                       {"occupancy_group": [group]})]


def test_1015_8_doesnt_apply_on_a_low_floor_and_still_asks_an_upper_one():
    assert _rule_rows(_low()) == ["not_applicable"]
    d = _low()
    d["openings"][0]["ground_outside"] = 120 - 31                    # 31 in down: 31 + 6 = 37, over 36
    assert _rule_rows(d) == ["needs_review"]
    d["openings"][0]["ground_outside"] = 120 - 30                    # 30 + 6 = 36: still not over 72 in any case
    assert _rule_rows(d) == ["not_applicable"]
    d = _low()
    d["rooms"][0]["floor_elevation"] = 240                           # an upper floor: 132 in above the ground
    assert _rule_rows(d) == ["needs_review"]


def test_r321_2_1_doesnt_apply_on_a_floor_48_in_or_less_above_the_ground():
    """The house law's R321.2.1 (sill under 24 in above the floor and over 72 in above the ground) reads the same bound:
    a floor at most 48 in up settles it for any window of the room; one higher still needs its sill."""
    from pathlib import Path

    from rule_format.parts import rows
    from rule_format.rulebook import load
    root = Path(__file__).resolve().parents[3]
    rule = next(r for r in load(root / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/"
                                       "drafted/general.yaml")["rules"] if r["id"] == "general.r321_2_1_window_fall_protection")

    def outcome(d):
        return [r["outcome"] for r in rows(rule, {"window": measure_windows(d)["parts"]}, {}, {})]
    d = _low()
    d["openings"][0]["ground_outside"] = 120 - 42                    # 42 + 6 = 48: never both
    assert outcome(d) == ["not_applicable"]
    d["openings"][0]["ground_outside"] = 120 - 43                    # 49: the sill could be 23 in up and 72 in over
    assert outcome(d) == ["needs_review"]


def test_the_floor_bound_is_never_taken_where_a_floor_may_stand_within_the_room():
    """A loft's or mezzanine's floor within the room would be the surface below a high window (review round 1 of
    GOD-99: a window with no sill read was lifted under a loft)."""
    from model_measurement.interior.windows import LOFT_MAY_STAND, LOW_FLOOR
    d = _low()
    del d["sleeping_lofts"]                                              # not said to be none
    assert one(d)["more"][LOW_FLOOR + "_not_known"].startswith(LOFT_MAY_STAND.split("{")[0])
    d = _low()
    d["sleeping_lofts"] = [{"id": "L"}]
    assert one(d)["more"][LOW_FLOOR + "_not_known"].startswith(LOFT_MAY_STAND.split("{")[0])
    d = _low()
    d["rooms"][0]["high_top_reading"] = "a generic model box with a flat top 8 ft up"
    assert one(d)["more"][LOW_FLOOR + "_not_known"].startswith(LOFT_MAY_STAND.split("{")[0])
    d = _low()
    loft = dict(d["rooms"][0], id="loft", name="Loft", floor_elevation=180, sleeping=False)
    d["rooms"].append(loft)                                              # drawn within the room's height
    assert one(d)["more"][LOW_FLOOR + "_not_known"].startswith(LOFT_MAY_STAND.split("{")[0])


def test_a_floor_below_the_ground_outside_is_at_most_0_in_above_it():
    from model_measurement.interior.windows import LOW_FLOOR
    d = _low()
    d["openings"][0]["ground_outside"] = 140                            # uphill of a walk-out: 120 + 6 - 140 < 0
    assert one(d)["more"][LOW_FLOOR] == 0
    assert _rule_rows(d) == ["not_applicable"]


def test_a_floor_partly_unconfirmed_or_any_high_top_given_gives_no_bound():
    """Review round 2 of GOD-99: a description may send floor_elevation beside floor_unconfirmed (only Revit leaves
    the elevation out then), and a high top given as any value counts."""
    from model_measurement.interior.windows import FLOOR_UNCONFIRMED, LOFT_MAY_STAND, LOW_FLOOR
    d = _low()
    d["rooms"][0]["floor_unconfirmed"] = [[[0, 0], [10, 0], [10, 10]]]
    p = one(d)
    assert p["more"][LOW_FLOOR + "_not_known"] == FLOOR_UNCONFIRMED
    assert p["measures"]["window_floor_proved_within_36"] is False
    d = _low()
    d["rooms"][0]["high_top_reading"] = ""
    assert one(d)["more"][LOW_FLOOR + "_not_known"].startswith(LOFT_MAY_STAND.split("{")[0])


def test_a_room_with_no_floor_read_or_a_space_with_no_room_gives_no_bound():
    """Review round 3 of GOD-99: a loft drawn as a room whose floor wasn't read (Revit sends no floor then), an
    enclosed space with no room drawn, or a room not on the plan: any may be a floor within the window's room."""
    from model_measurement.interior.windows import LOFT_MAY_STAND, LOW_FLOOR
    for change in (lambda d: d["rooms"].append({"id": "loft", "name": "Loft", "sleeping": False}),
                   lambda d: d["rooms"].append(dict(d["rooms"][0], id="x", name="X", floor_not_read="a link over it")),
                   lambda d: d.update(unknown_spaces=[{"id": "u", "outline": [[0, 0], [5, 0], [5, 5]]}]),
                   lambda d: d["rooms"].append(dict(d["rooms"][0], id="y", name="Y", on_plan=False))):
        d = _low()
        change(d)
        p = one(d)
        assert p["more"][LOW_FLOOR + "_not_known"].startswith(LOFT_MAY_STAND.split("{")[0])
        assert p["measures"]["window_floor_proved_within_36"] is False



def test_the_loft_reason_says_which_and_a_garbled_spaces_list_refuses_the_bound():
    """Review round 4 of GOD-99: the reason names what was found; `unknown_spaces` given as anything but a list of
    none refuses the bound, as has_none refuses its claim."""
    from model_measurement.interior.windows import HIGH_TOP, LOFT_MAY_STAND, LOW_FLOOR
    d = _low()
    d["unknown_spaces"] = [{"id": "u"}]
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == LOFT_MAY_STAND.format(why="an enclosed space has no room drawn in it")
    d = _low()
    d["rooms"][0]["high_top_reading"] = "a box"
    assert one(d)["more"][LOW_FLOOR + "_not_known"] == LOFT_MAY_STAND.format(why=HIGH_TOP)
    for garbled in ({}, "", 0, False):
        d = _low()
        d["unknown_spaces"] = garbled
        assert one(d)["measures"]["window_floor_proved_within_36"] is False, garbled
