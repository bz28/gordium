"""The change of occupancy, end to end (docs/decisions/2026-12-01_change_of_occupancy.md): an existing two-story
one-family house made two-family (test_data/interior_houses/10_existing_two_family_conversion), checked through
egress.check as every host calls it. As drawn (stated existing, a change of occupancy, two dwelling units): nothing
fails; the existing stair's 8 1/2 in risers (over R318.7.5.1's 8 1/4 in, within BO107.2.2's limits) and Bedroom 2's
small existing escape window (under R319.2.1's 5.7 sq ft) need review, never pass (BO107.2.2, BO107.2.1); every room's
ceiling passes BO107.2.3's 6 ft 8 in, Bedroom 3's 82 in among them. Then the variants: a flat 78 in bedroom ceiling
(fails), 10 in treads (outside BO107.2.2: the riser fail stands, saying why), the change of occupancy not stated (asked on
BO107.2.3's row alone), stated No or unreadable, the work not stated or stated new, one dwelling unit (BO107.2's
exception), a bedroom without its window, rooms in an addition, a replaced window, and BO107.2.2's limits one by one."""

import copy
import sys
from pathlib import Path

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).parent))
import egress_house  # noqa: E402

from design_checker import egress, existing_work, present  # noqa: E402
from model_measurement.interior import work_area  # noqa: E402
from rule_format.rulebook import REPO  # noqa: E402

HOUSE = REPO / "test_data/interior_houses/10_existing_two_family_conversion/house.yaml"
CEILING = existing_work.COO_CEILING
RISER = "general.r318_7_5_1_stair_riser_height_max"
TREAD = "general.r318_7_5_2_stair_tread_depth_min"
HANDRAIL = "general.r318_7_8_stair_handrail_one_side"
AREA = "general.r319_2_1_escape_opening_min_net_clear_area"
ESCAPE = "general.r319_1_sleeping_room_escape_opening_operable"
ADDITION_CEILING = "general.bo106_1_addition_room_ceiling_height"
ROOMS = ("stairhall", "living", "kitchen1", "bed1", "uphall", "bed2", "kitchen2", "bed3")
FOUND = egress.laws(REPO / "regulations/jurisdictions/new_york/ithaca_city")


def _house(rooms=None, openings=None, building=None):
    """House 10 with a room's or opening's keys changed (a value None takes the key away) and its building block's keys
    changed the same way (None: left as drawn)."""
    house = yaml.safe_load(HOUSE.read_text(encoding="utf-8"))
    for key, changes in (("rooms", rooms or {}), ("openings", openings or {})):
        for pid, change in changes.items():
            p = next(x for x in house[key] if x["id"] == pid)
            p.update({k: v for k, v in change.items() if v is not None})
            for k in [k for k, v in change.items() if v is None]:
                p.pop(k, None)
    for k, v in (building or {}).items():
        if v is None:
            house["building"].pop(k, None)
        else:
            house["building"][k] = v
    return house


def _deep_treads(house):
    """The stair's treads 10 in deep (8 1/2 in risers): riser times tread 85 sq in, over BO107.2.2's 80."""
    st = house["stairs"][0]
    st["nosings"] = [[[20 + 10 * k, a[1], a[2]], [20 + 10 * k, b[1], b[2]]] for k, (a, b) in enumerate(st["nosings"])]
    st["handrails"][0]["inner_edge"] = [[20, 63.5], [130, 63.5]]
    st["overhead"] = [[[10, 56, 198], [150, 56, 198], [150, 100, 198], [10, 100, 198]]]
    return house


def _check(house, units=2, use="two_family"):
    v = {k: x for k, x in egress_house.HOUSE.items() if k != "existing_building_work"}
    v.update(use=use, stories_above_grade_plane=2, dwelling_units=units)
    return egress.check(copy.deepcopy(FOUND), copy.deepcopy(house), v, egress_house.ALLOWED)


def _rows(got, rule):
    return {r.get("id"): r for r in got["rows"] if r.get("rule") == rule}


def _items(got, rule):
    return {(i.get("part") or {}).get("id"): i for i in got["items"] if i.get("rule") == rule}


def _line(got, item_id):
    return next(i for i in got["items"] if i["id"].endswith(item_id))["reason"]


def test_every_room_is_measured_as_worked_by_hand():
    """Each room as BO107.2.3 reads it (model_measurement/interior/work_area.py occupancy_rooms): every ceiling a flat
    96 in but Bedroom 3's 82 in, the three bedrooms sleeping rooms."""
    parts = {p["id"]: p for p in work_area.occupancy_rooms(_house())}
    assert set(parts) == {f"{r} (change of occupancy)" for r in ROOMS}
    for rid in ROOMS:
        m = parts[f"{rid} (change of occupancy)"]["measures"]
        assert m["occupancy_room_ceiling_height"] == (82.0 if rid == "bed3" else 96.0), rid
        assert m["occupancy_room_ceiling_flat"] is True, rid
        assert m["occupancy_room_sleeping"] is rid.startswith("bed"), rid


def test_as_drawn_nothing_fails_and_nothing_passes_beyond_what_is_measured():
    """Variant 1: stated existing, a change of occupancy, two units. The existing stair's risers need review, naming
    BO107.2.2 and that the flight is within its limits; Bedroom 2's small escape window needs review, naming BO107.2.1;
    every room passes BO107.2.3; the house's line names what a person checks (R302.3, R101.2 item 2, BO107.2.6)."""
    got = _check(_house())
    assert not [r for r in got["rows"] if r["outcome"] == "fail"], [(r["rule"], r["id"]) for r in got["rows"]
                                                                   if r["outcome"] == "fail"]
    riser = _rows(got, RISER)["ms"]
    assert riser["outcome"] == "needs_review" and "BO107.2.2" in riser["line"]
    assert existing_work.COO_STAIR_MET in riser["line"]
    assert _items(got, RISER)["ms"]["causes"][0]["kind"] == "confirm"
    assert got["results"][RISER] == "needs_review"
    area = _rows(got, AREA)
    assert area["w2"]["outcome"] == "needs_review" and existing_work.COO_ESCAPE in area["w2"]["line"]
    assert (area["w1"]["outcome"], area["w3"]["outcome"]) == ("pass", "pass")
    ceiling = _rows(got, CEILING)
    assert {k: r["outcome"] for k, r in ceiling.items()} == {f"{r} (change of occupancy)": "pass" for r in ROOMS}
    assert got["results"][CEILING] == "pass"
    line = _line(got, existing_work.HOUSE_GOVERNS_ID)
    assert existing_work.HOUSE_COO_WHY.format(exempt="") in line and existing_work.HOUSE_COO_EXEMPT not in line
    assert "R302.3" in line and "BO107.2.6" in line


def test_a_flat_bedroom_ceiling_under_six_foot_eight_fails():
    """Variant 2: Bedroom 3's flat ceiling at 78 in: under BO107.2.3's 6 ft 8 in, no exception reaches a flat ceiling
    over a sleeping room."""
    got = _check(_house(rooms={"bed3": {"ceiling_height": 78}}))
    row = _rows(got, CEILING)["bed3 (change of occupancy)"]
    assert row["outcome"] == "fail" and got["results"][CEILING] == "fail"
    assert _items(got, CEILING)["bed3 (change of occupancy)"]["status"] == present.FAILS


@pytest.mark.parametrize("change,outcome", [({"ceiling_height": 78, "sleeping": False}, "needs_review"),
                                            ({"ceiling_height": 79.9}, "fail"), ({"ceiling_height": 80}, "pass")],
                         ids=["not a bedroom", "just under", "exactly 6 ft 8 in"])
def test_the_ceiling_limit_at_its_edges(change, outcome):
    got = _check(_house(rooms={"bed3": change}))
    assert _rows(got, CEILING)["bed3 (change of occupancy)"]["outcome"] == outcome


def test_a_stair_outside_bo107_2_2_keeps_its_fail_saying_why():
    """Variant 3: 10 in treads under 8 1/2 in risers: riser times tread 85 sq in, over BO107.2.2's 80. The existing stair
    can't remain under BO107.2.2, so R318.7.5.1's fail stands, saying why."""
    got = _check(_deep_treads(_house()))
    riser = _rows(got, RISER)["ms"]
    assert riser["outcome"] == "fail" and got["results"][RISER] == "fail"
    assert "BO107.2.2's limits" in riser["line"] and "over 80 sq in" in riser["line"]
    item = _items(got, RISER)["ms"]
    assert item["status"] == present.FAILS and "BO107.2.2's limits" in item["reason"]


def test_a_stair_under_thirty_inches_wide_keeps_its_fails():
    """Review round 1: the stair walled 26 in apart (its left side moved in): BO107.2.2's 30 in width is surely broken,
    measured from the drawing (its clear width between the walls), so the existing stair can't remain under BO107.2.2
    and its width and riser fails stand, saying why (stair_width alone, which no measuring gives, left it unknown)."""
    house = _house()
    st = house["stairs"][0]
    st["sides"]["left"] = [[0, 86], [144, 86]]
    st["nosings"] = [[[a[0], 60, a[2]], [b[0], 86, b[2]]] for a, b in st["nosings"]]
    st["overhead"] = [[[10, 56, 198], [130, 56, 198], [130, 90, 198], [10, 90, 198]]]
    got = _check(house)
    for rule in ("general.r318_7_1_stair_clear_width_above_handrail", RISER):
        row = _rows(got, rule)["ms"]
        assert row["outcome"] == "fail" and "BO107.2.2's limits" in row["line"] and "under 30 in" in row["line"], rule


def test_the_change_not_stated_is_asked_on_bo107_2_3_alone():
    """Variant 4: stated existing, Gordium: Change of occupancy left blank. BO107.2.3's row needs review and asks that
    fact (a question on Project Information); no other row asks it; the stair's and the window's fails stand (no
    relief before the change is stated)."""
    got = _check(_house(building={"change_of_occupancy": None}))
    row, = _rows(got, CEILING).values()
    assert row["outcome"] == "needs_review" and "isn't stated (Gordium: Change of occupancy)" in row["line"]
    item, = _items(got, CEILING).values()
    assert item["causes"][0]["kind"] == "mark" and item["causes"][0]["measure"] == "change_of_occupancy"
    asking = [i for i in got["items"] for c in i.get("causes") or [] if c.get("key") == "fact:change_of_occupancy"]
    assert len(asking) == 1
    assert _rows(got, RISER)["ms"]["outcome"] == "fail" and _rows(got, AREA)["w2"]["outcome"] == "fail"
    assert existing_work.HOUSE_COO_WHY.format(exempt="")[:60] not in _line(got, existing_work.HOUSE_GOVERNS_ID)


def test_the_change_stated_no_reads_no_room_and_relieves_nothing():
    got = _check(_house(building={"change_of_occupancy": False}))
    assert {r["outcome"] for r in _rows(got, CEILING).values()} == {"not_applicable"}
    assert _rows(got, RISER)["ms"]["outcome"] == "fail" and _rows(got, AREA)["w2"]["outcome"] == "fail"


def test_a_change_that_cant_be_read_is_asked_never_taken_as_no():
    got = _check(_house(building={"change_of_occupancy": "yes"}))
    row, = _rows(got, CEILING).values()
    assert row["outcome"] == "needs_review" and "can't be read (Gordium: Change of occupancy" in row["line"]
    assert _rows(got, RISER)["ms"]["outcome"] == "fail"


def test_the_work_not_stated_holds_every_pass_and_relieves_nothing():
    """Variant 5: Gordium: Project work left blank beside a stated change of occupancy: the question is asked;
    BO107.2.3's passes need review (a new house's 7 ft is stricter); the stair's and the window's fails stand."""
    got = _check(_house(building={"existing_building_work": None}))
    assert {r["outcome"] for r in _rows(got, CEILING).values()} == {"needs_review"}
    assert all("whether this is a new house" in r["line"] for r in _rows(got, CEILING).values())
    assert _rows(got, RISER)["ms"]["outcome"] == "fail" and _rows(got, AREA)["w2"]["outcome"] == "fail"
    assert any(i["id"].endswith(existing_work.HOUSE_QUESTION_ID) for i in got["items"])


def test_stated_new_beside_a_change_says_two_things_and_reads_neither():
    got = _check(_house(building={"existing_building_work": False}))
    question = _line(got, existing_work.HOUSE_QUESTION_ID)
    assert "a change of occupancy is given" in question
    assert _rows(got, RISER)["ms"]["outcome"] == "fail" and _rows(got, AREA)["w2"]["outcome"] == "fail"
    assert {r["outcome"] for r in _rows(got, CEILING).values()} == {"needs_review"}


@pytest.mark.parametrize("units", [1, None], ids=["one unit", "units not stated"])
def test_a_change_to_one_unit_may_be_bo107_2s_exception(units):
    """Variant 6: the dwelling units after the work not two or more: the change may be from a two-family dwelling to a
    one-family dwelling, which BO107.2's exception spares all of BO107, so a BO107.2.3 fail needs review."""
    got = _check(_house(rooms={"bed3": {"ceiling_height": 78}}), units=units, use="one_family_detached")
    row = _rows(got, CEILING)["bed3 (change of occupancy)"]
    assert row["outcome"] == "needs_review" and "BO107.2's exception" in row["line"]
    assert got["results"][CEILING] == "needs_review"
    assert existing_work.HOUSE_COO_EXEMPT in _line(got, existing_work.HOUSE_GOVERNS_ID)


def _no_window_upstairs(**extra):
    """Bedroom 3 without its window, every second-floor room marked out of the work area (the basement bedroom's lift
    would turn R319.1's fail for it to needs review)."""
    rooms = {"kitchen2": {"in_work_area": False}}
    house = _house(rooms=rooms, **extra)
    house["openings"] = [o for o in house["openings"] if o["room"] != "bed3"]
    return house


def test_a_bedroom_with_no_escape_opening_fails_in_a_house_made_two_family():
    """BO107.2.1 spares existing openings, never a sleeping room with none; in a change of occupancy that makes the
    house two units, BO101.1 and BO107.2 hold every sleeping room to R319.1, so the story-out-of-the-work-area lift
    (BO105.11) is off: the fail stands."""
    got = _check(_no_window_upstairs())
    row, = [r for r in got["rows"] if r.get("rule") == ESCAPE and (r.get("within") or {}).get("id") == "bed3"]
    assert row["outcome"] == "fail" and got["results"][ESCAPE] == "fail"


@pytest.mark.parametrize("building,units", [({"change_of_occupancy": False}, 2), ({}, 1)],
                         ids=["no change of occupancy", "one unit after the change"])
def test_the_escape_lift_stays_where_the_house_isnt_made_two_units(building, units):
    got = _check(_no_window_upstairs(building=building), units=units,
                 use="two_family" if units == 2 else "one_family_detached")
    row, = [r for r in got["rows"] if r.get("rule") == ESCAPE and (r.get("within") or {}).get("id") == "bed3"]
    assert row["outcome"] == "needs_review" and "BO105.11" in row["line"]


def test_a_room_in_an_addition_is_new_construction_never_relieved():
    """Bedroom 3 marked in an addition (every other room marked not): no occupancy room of BO107.2.3 (held to R313.1's
    7 ft by the addition's rule instead: 82 in fails), and its small escape window's fail stands (BO107.2.1 spares only
    existing openings)."""
    rooms = {r: {"in_addition": r == "bed3"} for r in ROOMS}
    house = _house(rooms=rooms, openings={"w3": {"frame": {"left": 0, "right": 24, "bottom": 126, "top": 160}}})
    assert "bed3 (change of occupancy)" not in {p["id"] for p in work_area.occupancy_rooms(house)}
    got = _check(house)
    assert "bed3 (change of occupancy)" not in _rows(got, CEILING)
    assert _rows(got, ADDITION_CEILING)["bed3 (addition)"]["outcome"] == "fail"
    area = _rows(got, AREA)
    assert area["w3"]["outcome"] == "fail" and area["w2"]["outcome"] == "needs_review"


def test_a_stair_built_in_an_addition_is_never_relieved():
    """The stair hall and the upstairs hall marked in an addition (the stair hall's work-area mark taken away: marked in
    both says two things at once): the flight is a new stair (BO106.1), held to R318.7, its riser fail standing."""
    rooms = {r: {"in_addition": r in ("stairhall", "uphall")} for r in ROOMS}
    rooms["stairhall"]["in_work_area"] = None
    house = _house(rooms=rooms)
    assert "ms" in work_area.stairs_in_addition(house)
    got = _check(house)
    assert _rows(got, RISER)["ms"]["outcome"] == "fail"


def test_a_replaced_window_in_a_change_of_occupancy_is_never_spared_by_r319_5():
    got = _check(_house(openings={"w2": {"replacement": True}}))
    row = _rows(got, AREA)["w2"]
    assert row["outcome"] == "needs_review" and existing_work.COO_REPLACEMENT in row["line"]
    assert existing_work.REPLACEMENT_R319_2 not in row["line"]


def test_a_handrail_missing_is_never_relieved():
    """BO107.2.2 names no handrail: an existing stair with none keeps R318.7.8's fail (the guard on the rows as a check
    gives them: the riser count isn't read from a drawing yet, so R318.7.8 can't fail on house 10 itself), while the
    same flight's riser fail needs review."""
    law = next(law for law in FOUND["laws"] if law.get("scope") == existing_work.HOUSE_SCOPE)
    rows = [{"rule": r, "id": "ms", "part": "stair", "outcome": "fail", "reason": "x", "line": "x"}
            for r in (HANDRAIL, RISER)]
    results = {HANDRAIL: "fail", RISER: "fail"}
    existing_work.apply(law, [], rows, results, _house()["building"],
                        lambda i, n, s, r: {"id": i, "name": n, "status": s, "reason": r, "detail": {}},
                        {"dwelling_units": 2}, _house(), parts={"stair": [{"id": "ms", "measures": MET}]})
    assert [r["outcome"] for r in rows] == ["fail", "needs_review"]
    assert results == {HANDRAIL: "fail", RISER: "needs_review"}


def test_an_enclosed_space_with_no_room_drawn_is_never_left_out():
    house = _house()
    house["unknown_spaces"] = [{"id": "u1", "name": "Enclosed area on the second floor"}]
    part = {p["id"]: p for p in work_area.occupancy_rooms(house)}["u1 (change of occupancy)"]
    assert part["maybe"] and not part["measures"]


MET = {"stair_riser_height": 8.5, "stair_tread_depth": 9.0, "stair_riser_variation": 0.0, "stair_tread_variation": 0.0,
       "stair_headroom": 96.0, "stair_width": 36.0, "stair_clear_width": 36.0, "stair_clear_width_at_handrail": 32.5}


@pytest.mark.parametrize("change,state", [
    ({}, "met"),
    ({"stair_riser_height": 9.05, "stair_tread_depth": 8.5}, "broken"),            # a riser over 9 in
    ({"stair_riser_variation": 0.5}, "broken"),                                     # risers varying over 3/8 in
    ({"stair_tread_depth": 10.0}, "broken"),                                         # 8.5 x 10 = 85 > 80
    ({"stair_riser_height": 7.0, "stair_tread_depth": 9.5}, "broken"),               # 7 x 9.5 = 66.5 < 70
    ({"stair_riser_height": 8.0, "stair_tread_depth": 9.5, "stair_tread_variation": 0.75}, "unknown"),  # 8 x 10.25 = 82
    # the shortest riser may be 7.75 in: 7.75 x 9 = 69.75, under 70, though the tallest makes 8 x 9 = 72
    ({"stair_riser_height": 8.0, "stair_tread_depth": 9.0, "stair_riser_variation": 0.25}, "unknown"),
    ({"stair_headroom": 77.0}, "unknown"),                                           # 6 ft 4 in to 6 ft 6 in
    ({"stair_headroom": 75.0}, "broken"),
    ({"stair_width": 29.0}, "broken"),
    ({"stair_clear_width_at_handrail": 29.0}, "unknown"),
    ({"stair_width": None, "stair_clear_width": 29.0}, "broken"),                   # walls 29 in apart
    ({"stair_riser_variation": None}, "unknown"),
    ({"stair_headroom": None}, "unknown"),
], ids=["within", "riser", "riser variation", "product over", "product under", "product may be over", "product edge",
        "occasional headroom", "low headroom", "narrow", "narrow at the handrail", "walls narrow", "variation unknown",
        "headroom unknown"])
def test_bo107_2_2s_limits_each_the_cautious_way(change, state):
    m = {k: v for k, v in {**MET, **change}.items() if v is not None}
    got, why = existing_work.bo107_2_2(m)
    assert got == state, why
    assert bool(why) is (state != "met")


FALL = "general.r321_2_1_window_fall_protection"


def _low_window(**extra):
    """A low double-hung window added to Bedroom 3 (its sill 16 in above the floor, 138 in above the ground), stated
    with no fall protection, as house 9's Bedroom 3 has."""
    house = _house(**extra)
    house["openings"].append({"id": "w4", "name": "Bedroom 3 low window", "room": "bed3", "escape": False,
                              "operation": "double_hung", "frame": {"left": 0, "right": 30, "bottom": 118, "top": 178},
                              "sashes": [{"left": 0, "right": 30, "bottom": 148, "top": 178},
                                         {"left": 0, "right": 30, "bottom": 146, "top": 176}],
                              "ground_outside": -20, "fall_prevention": "none"})
    return house


def test_an_existing_low_window_fails_fall_protection_in_a_house_made_two_family():
    """In a change of occupancy that makes the house two units, BO101.1 holds every window to R321.2.1 and BO107
    relaxes nothing of it: the window fall protection lift (an existing window left in place) is off, the fail stands."""
    got = _check(_low_window())
    assert _rows(got, FALL)["w4 (window)"]["outcome"] == "fail"


@pytest.mark.parametrize("building,units", [({"change_of_occupancy": False}, 2), ({}, 1)],
                         ids=["no change of occupancy", "one unit after the change"])
def test_the_fall_protection_lift_stays_where_the_house_isnt_made_two_units(building, units):
    got = _check(_low_window(building=building), units=units,
                 use="two_family" if units == 2 else "one_family_detached")
    row = _rows(got, FALL)["w4 (window)"]
    assert row["outcome"] == "needs_review" and existing_work.WINDOW_FALL_LIFTED in row["line"]
