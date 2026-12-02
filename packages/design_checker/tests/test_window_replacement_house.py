"""Window replacement, end to end (docs/decisions/2026-12-01_window_replacement.md): an existing two-story house whose
upstairs bedroom windows are replaced (test_data/interior_houses/9_existing_window_replacement), checked through
egress.check as every host calls it. As drawn (stated existing, not a bed and breakfast): the replaced escape window
that falls short of R319.2.1 needs review, never fails and never passes (R319.5, BO105.2.2, BO105.2.3); the escape
windows' sills pass, kept by the bed and breakfast fact (BO108.4 reaches only a bed and breakfast dwelling); the
replaced window with a window opening control device passes R321.2.1; the existing low window with none needs review
(Appendix BO asks fall protection only of a replaced or newly built window). Then the variants: the fact not stated
(asked on the sill rows alone), stated Yes, not read; a replacement mark taken away or added; a sill over 44 in; the work
not stated or stated new."""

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

HOUSE = REPO / "test_data/interior_houses/9_existing_window_replacement/house.yaml"
AREA = "general.r319_2_1_escape_opening_min_net_clear_area"
HEIGHT = "general.r319_2_2_escape_opening_min_net_clear_height"
SILL = "general.r319_2_3_escape_opening_max_sill_height"
FALL = "general.r321_2_1_window_fall_protection"
ESCAPE = "general.r319_1_sleeping_room_escape_opening_operable"
FOUND = egress.laws(REPO / "regulations/jurisdictions/new_york/ithaca_city")


def _house(openings=None, building=None, rooms=None):
    """House 9 with an opening's or room's keys changed (a value None takes the key away) and its building block
    replaced (None: left as drawn)."""
    house = yaml.safe_load(HOUSE.read_text(encoding="utf-8"))
    for key, changes in (("openings", openings or {}), ("rooms", rooms or {})):
        for pid, change in changes.items():
            p = next(x for x in house[key] if x["id"] == pid)
            p.update({k: v for k, v in change.items() if v is not None})
            for k in [k for k, v in change.items() if v is None]:
                p.pop(k, None)
    if building is not None:
        house["building"] = building
    return house


def _new_house(openings=None):
    """House 9 as a new house: stated new, no window marked a replacement and no room marked in or out of the work area
    (marks only work on an existing house has)."""
    changes = {"w1": {"replacement": None}, "w2": {"replacement": None}, "w3": {"replacement": None},
               "w4": {"replacement": None}}
    for k, v in (openings or {}).items():
        changes[k] = {**changes[k], **v, "replacement": None}
    return _house(openings=changes, building={"existing_building_work": False},
                  rooms={r: {"in_work_area": None} for r in ("hall", "living", "uphall", "bed1", "bed2", "bed3")})


def _check(house, values=None):
    v = {k: x for k, x in egress_house.HOUSE.items() if k != "existing_building_work"}
    v.update(stories_above_grade_plane=2, dwelling_units=1, **(values or {}))
    return egress.check(copy.deepcopy(FOUND), copy.deepcopy(house), v, egress_house.ALLOWED)


def _rows(got, rule):
    return {r["id"]: r for r in got["rows"] if r.get("rule") == rule}


def _items(got, rule):
    return {(i.get("part") or {}).get("id"): i for i in got["items"] if i.get("rule") == rule}


def test_the_windows_are_measured_as_worked_by_hand():
    """Every window as R321.2.1 reads it (model_measurement/interior/windows.py, through the house law's own reading):
    the sills above their floors (no stair stands in a bedroom, and the house says it has no ramps, alternating tread
    devices or ship's ladders), above the ground outside, and what is stated of fall protection."""
    got = egress._house_windows(_house(), 2)
    parts = {p["id"]: p for p in got["parts"]}
    assert set(parts) == {"w1 (window)", "w2 (window)", "w3 (window)", "w4 (window)"}   # openings_complete: true
    want = {"w1": (24.0, 148.0), "w2": (18.0, 142.0), "w3": (24.0, 148.0), "w4": (16.0, 140.0)}
    for wid, (floor, grade) in want.items():
        m = parts[f"{wid} (window)"]["measures"]
        assert (m["window_sill_above_floor"], m["window_sill_above_grade"]) == (floor, grade), wid
        assert m["window_operable"] is True and m["window_admits_4_in_sphere"] is True, wid
        assert parts[f"{wid} (window)"]["more"]["described_id"] == wid
    assert parts["w2 (window)"]["measures"]["window_opening_control_device_f2090"] is True
    assert parts["w4 (window)"]["measures"]["window_opening_control_device_f2090"] is False
    assert parts["w4 (window)"]["measures"]["window_fall_prevention_device_f2090"] is False
    assert "window_opening_control_device_f2090" in parts["w1 (window)"]["not_measured"]      # not stated
    assert work_area.replacement_openings(_house()) == {"w1", "w2"}


def test_a_has_none_reading_claim_or_a_list_given_is_never_taken_for_no_ramps():
    """Only a trusted claim stands for an empty list: one marked a reading to confirm, or a list the description gives,
    leaves the stair reading as it was (a ramp may stand in a room: the sill above the floor not known)."""
    house = _house()
    house["has_none"] = [c if c["kind"] != "ramp" else {**c, "reading": True} for c in house["has_none"]]
    parts = {p["id"]: p for p in egress._house_windows(house, 2)["parts"]}
    assert "window_sill_above_floor" in parts["w4 (window)"]["not_measured"]


def test_as_drawn_nothing_fails_and_nothing_passes_beyond_what_is_measured():
    """Variant 1: stated existing, not a bed and breakfast. Bedroom 1's replacement casement (5.3125 sq ft, under
    R319.2.1's 5.7) needs review, saying R319.5, BO105.2.3 and BO105.2.2 may spare it; its other R319.2 limits pass. The
    sills pass, kept by the statement. R321.2.1: w2's device passes it, w1 and w3 (24 in above their floors) are not
    reached, and the existing low window w4 (stated no fall protection) needs review, not a fail."""
    got = _check(_house())
    assert not [r for r in got["rows"] if r["outcome"] == "fail"], [(r["rule"], r["id"]) for r in got["rows"]
                                                                   if r["outcome"] == "fail"]
    area = _rows(got, AREA)
    assert area["w1"]["outcome"] == "needs_review" and existing_work.REPLACEMENT_R319_2 in area["w1"]["line"]
    assert (area["w2"]["outcome"], area["w3"]["outcome"]) == ("pass", "pass")
    assert got["results"][AREA] == "needs_review"
    item = _items(got, AREA)["w1"]
    assert item["status"] == present.REVIEW and item["causes"][0]["kind"] == "confirm"
    assert {r["outcome"] for r in _rows(got, HEIGHT).values()} == {"pass"}
    sill = _rows(got, SILL)
    assert {k: r["outcome"] for k, r in sill.items()} == {"w1": "pass", "w2": "pass", "w3": "pass"}
    assert all(existing_work.BB_KEPT in r["line"] for r in sill.values())
    assert got["results"][SILL] == "pass"
    assert all(existing_work.BB_KEPT in i["reason"] and i["status"] == present.COMPLIES
               for i in _items(got, SILL).values())
    fall = _rows(got, FALL)
    assert {k: r["outcome"] for k, r in fall.items()} == {"w1 (window)": "not_applicable", "w2 (window)": "pass",
                                                          "w3 (window)": "not_applicable",
                                                          "w4 (window)": "needs_review"}
    assert existing_work.WINDOW_FALL_LIFTED in fall["w4 (window)"]["line"]
    assert got["results"][FALL] == "needs_review"
    line, = [i for i in got["items"] if i["id"] == existing_work.HOUSE_GOVERNS_ID]
    assert existing_work.HOUSE_REPLACEMENT_WHY in line["reason"]
    # the reliefs are no rows Appendix BO makes stricter: the governs line doesn't list them among those it turned
    assert "minimum net clear area" not in line["reason"] and "Window fall protection" not in line["reason"]


def test_the_bed_and_breakfast_fact_not_stated_is_asked_on_the_sill_rows_alone():
    """Variant 2: stated existing, the bed and breakfast fact left blank. The sills' passes need review, each asking
    that one fact (stated not one, the pass stands); no other row asks it."""
    got = _check(_house(building={"existing_building_work": True}))
    sill = _rows(got, SILL)
    assert {r["outcome"] for r in sill.values()} == {"needs_review"}
    assert all("whether it is a bed and breakfast dwelling isn't stated" in r["line"] for r in sill.values())
    asks = [i for i in got["items"] for c in i.get("causes") or [] if c.get("key") == "fact:bed_and_breakfast"]
    assert {(i["rule"], i["part"]["id"]) for i in asks} == {(SILL, "w1"), (SILL, "w2"), (SILL, "w3")}
    cause, = asks[0]["causes"]
    assert (cause["kind"], cause["field"], cause["measure"]) == ("mark", "building.bed_and_breakfast",
                                                                 "bed_and_breakfast")
    assert {r["outcome"] for r in _rows(got, HEIGHT).values()} == {"pass"}       # BO108.4 doesn't reach these


def test_stated_a_bed_and_breakfast_the_sills_need_a_persons_check():
    """Variant 3: stated one. BO108.4 asks one of three things the model doesn't show: every sill row needs review, a
    person's check against Appendix BO, never the fact asked again."""
    got = _check(_house(building={"existing_building_work": True, "bed_and_breakfast": True}))
    for r in _rows(got, SILL).values():
        assert r["outcome"] == "needs_review" and "stated a bed and breakfast dwelling" in r["line"]
    assert {i["causes"][0]["kind"] for i in _items(got, SILL).values()} == {"confirm"}


@pytest.mark.parametrize("block, values", [
    ({"existing_building_work": True, "bed_and_breakfast": "no"}, {}),                    # not Yes or No
    ({"existing_building_work": True, "bed_and_breakfast": False}, {"bed_and_breakfast": True}),   # two ways
    ({"existing_building_work": True, "bed_and_breakfast": 0}, {}),                       # a number, never No
])
def test_a_bed_and_breakfast_fact_that_cant_be_read_is_never_taken_as_no(block, values):
    got = _check(_house(building=block), values)
    for r in _rows(got, SILL).values():
        assert r["outcome"] == "needs_review" and "can't be read" in r["line"], r["line"]
    assert existing_work.bed_and_breakfast(block, values) == (None, True)


def test_without_its_replacement_mark_the_small_window_fails():
    """Variant 4: Bedroom 1's window not marked a replacement (No, or left blank): held to R319.2.1 as a new window."""
    for mark in (False, None):
        got = _check(_house(openings={"w1": {"replacement": mark}}))
        assert _rows(got, AREA)["w1"]["outcome"] == "fail"
        assert got["results"][AREA] == "fail"


def test_a_replaced_window_with_a_high_sill_needs_review_never_passes():
    """Variant 5: Bedroom 1's replacement set higher, its clear opening's bottom 46 in above the floor (over R319.2.3's
    44 in): the sill's fail needs review (R319.5 may exempt it), never a pass; without the mark it fails."""
    high = {"frame": {"left": 0, "right": 24, "bottom": 150, "top": 184}}
    got = _check(_house(openings={"w1": high}))
    r = _rows(got, SILL)["w1"]
    assert r["outcome"] == "needs_review" and existing_work.REPLACEMENT_R319_2 in r["line"]
    assert existing_work.BB_KEPT not in r["line"]
    assert got["results"][SILL] == "needs_review"
    got = _check(_house(openings={"w1": {**high, "replacement": False}}))
    assert _rows(got, SILL)["w1"]["outcome"] == "fail" and got["results"][SILL] == "fail"


def test_a_replaced_window_keeps_its_fall_protection_fail():
    """Variant 6: the low window w4 marked a replacement: BO102.6.3 holds it to R321.2.1, so its fail stands; in a room
    marked in an addition (new construction), likewise."""
    got = _check(_house(openings={"w4": {"replacement": True}}))
    assert _rows(got, FALL)["w4 (window)"]["outcome"] == "fail" and got["results"][FALL] == "fail"
    got = _check(_house(rooms={"bed3": {"in_addition": True, "in_work_area": None}}))
    assert _rows(got, FALL)["w4 (window)"]["outcome"] == "fail"


def test_the_work_not_stated_fails_stand_and_the_sills_stand_on_the_fact():
    """Variant 7: the project work not stated. Fails stand (the reliefs are for a house stated existing: never kinder
    before the work is stated); the sills still pass, since the bed and breakfast fact frees them whatever the work."""
    got = _check(_house(building={"bed_and_breakfast": False}))
    assert _rows(got, AREA)["w1"]["outcome"] == "fail"
    assert _rows(got, FALL)["w4 (window)"]["outcome"] == "fail"
    assert {r["outcome"] for r in _rows(got, SILL).values()} == {"pass"}
    question, = [i for i in got["items"] if i["id"] == existing_work.HOUSE_QUESTION_ID]
    assert "Escape opening bottom" not in question["reason"]          # kept by the fact, not turned


def test_stated_new_beside_a_replacement_window_is_read_as_neither():
    """Variant 8: stated a new house, but a window is marked a replacement, which only work on an existing house has:
    neither is read, the question is asked naming the mark, and no relief is taken."""
    got = _check(_house(building={"existing_building_work": False, "bed_and_breakfast": False}))
    question, = [i for i in got["items"] if i["id"] == existing_work.HOUSE_QUESTION_ID]
    assert "a window is marked a replacement (Gordium: Replacement window)" in question["reason"]
    assert _rows(got, AREA)["w1"]["outcome"] == "fail"


def test_a_new_house_is_held_to_every_limit():
    """A new house (stated new, no replacement marked): the small window and the low window fail; the sills pass."""
    got = _check(_new_house())
    assert not [i for i in got["items"] if i["id"] == existing_work.HOUSE_QUESTION_ID]
    assert _rows(got, AREA)["w1"]["outcome"] == "fail"
    assert _rows(got, FALL)["w4 (window)"]["outcome"] == "fail"
    assert {r["outcome"] for r in _rows(got, SILL).values()} == {"pass"}
    assert existing_work.BB_KEPT not in _rows(got, SILL)["w1"]["line"]


@pytest.mark.parametrize("building", [{"existing_building_work": True, "bed_and_breakfast": False},
                                      {"existing_building_work": True}, {"bed_and_breakfast": False}, None])
def test_no_variant_passes_a_row_a_new_house_fails(building):
    """Never a false pass: for every reading of the work and the fact, each row that fails when the same house is
    checked as a new one (no replacement marked) is never a pass here; the reliefs only turn fails to needs review."""
    for variant in ({}, {"w1": {"frame": {"left": 0, "right": 24, "bottom": 150, "top": 184}}}):
        got = _check(_house(openings=variant, building=building))
        base = _check(_new_house(variant))
        failed = {(r["rule"], r["id"]) for r in base["rows"] if r["outcome"] == "fail"}
        assert failed
        for r in got["rows"]:
            if (r["rule"], r["id"]) in failed:
                assert r["outcome"] in ("fail", "needs_review"), (r["rule"], r["id"], r["outcome"])


@pytest.mark.parametrize("rule", [ESCAPE, "general.r319_1_loft_room_escape_opening_operable"])
def test_the_bed_and_breakfast_fact_reaches_r319_1s_rows_too(rule):
    """The fact frees every rule the walk turns only through BO108.4, R319.1's escape opening in a sleeping room and in
    the room a loft is open to among them (house 9 measures no operable opening, so its R319.1 rows never pass: pinned
    here on a row as the checker makes it). Stated No: the pass stands, saying so; blank: it needs review."""
    law = next(x for x in FOUND["laws"] if x.get("scope") == existing_work.HOUSE_SCOPE)
    assert rule in existing_work.house_tightened() and existing_work.house_tightened()[rule] == ["BO108.4"]

    def run(building):
        rows = [{"rule": rule, "part": "emergency_escape_opening", "id": "w9", "within": None, "outcome": "pass",
                 "reason": "complies", "line": "complies", "values": {}}]
        results = {rule: "pass"}
        existing_work.apply(law, [], rows, results, building,
                            lambda i, n, s, r: {"id": i, "name": n, "status": s, "reason": r}, {}, None)
        return rows[0], results[rule]

    row, result = run({"existing_building_work": True, "bed_and_breakfast": False})
    assert (row["outcome"], result) == ("pass", "pass") and existing_work.BB_KEPT in row["line"]
    row, result = run({"existing_building_work": True})
    assert (row["outcome"], result) == ("needs_review", "needs_review")
    row, result = run({"bed_and_breakfast": False})
    assert (row["outcome"], result) == ("pass", "pass")


def test_stated_new_beside_a_bed_and_breakfast_is_read_as_neither():
    """Review round 1 (two skeptics): R202 makes a bed and breakfast dwelling only by converting an existing one-family
    house, so a Yes beside a house stated new says two things at once. Neither is read: the sills' passes need review
    and the question names the mark (before, the Yes was dropped unsaid and BO108.4's rows passed)."""
    house = _new_house()
    house["building"] = {"existing_building_work": False, "bed_and_breakfast": True}
    got = _check(house)
    question, = [i for i in got["items"] if i["id"] == existing_work.HOUSE_QUESTION_ID]
    assert "stated a bed and breakfast dwelling (Gordium: Bed and breakfast)" in question["reason"]
    assert {r["outcome"] for r in _rows(got, SILL).values()} == {"needs_review"}
    # a value Gordium can't read may say Yes: read as neither too (needs review, never a pass)
    house["building"] = {"existing_building_work": False, "bed_and_breakfast": "yes"}
    got = _check(house)
    assert [i for i in got["items"] if i["id"] == existing_work.HOUSE_QUESTION_ID]
    assert {r["outcome"] for r in _rows(got, SILL).values()} == {"needs_review"}
    # a Yes in the check's values under the block's No (or blank) is still a sign: stated two ways, never read as No
    for block in (False, None):
        house["building"] = {"existing_building_work": False, "bed_and_breakfast": block}
        got = _check(house, {"bed_and_breakfast": True})
        assert {r["outcome"] for r in _rows(got, SILL).values()} == {"needs_review"}, block
    # a No beside a new house is no sign of existing work
    house["building"] = {"existing_building_work": False, "bed_and_breakfast": False}
    got = _check(house)
    assert not [i for i in got["items"] if i["id"] == existing_work.HOUSE_QUESTION_ID]
    assert {r["outcome"] for r in _rows(got, SILL).values()} == {"pass"}


def test_an_existing_windows_fall_protection_review_names_both_ways_it_fails():
    """Review round 1: Appendix BO spares only an existing window lawfully installed (BO102.1.1); one installed against
    the code of its day may not stay (BO102.1.2). The row says both."""
    got = _check(_house())
    line = _rows(got, FALL)["w4 (window)"]["line"]
    assert "BO102.1.1" in line and "BO102.1.2" in line and "lawfully installed" in line


def test_a_door_marked_a_replacement_gets_no_window_relief():
    """Review round 1: R319.5 and BO105.2.3 relieve replacement windows only; a door (an escape door in a description
    from a host other than Revit, whose mark is a window's alone) marked a replacement keeps its fail."""
    house = _house()
    door = {"id": "dx", "name": "Bedroom 1 escape door", "room": "bed1", "escape": True, "replacement": True,
            "operation": "side_hinged_door", "frame": {"left": 0, "right": 24, "bottom": 104, "top": 128},
            "hinged": {"side": "left", "open_angle": 90, "sash_width": 24, "sash_thickness": 1.75, "hinge_offset": 0},
            "ground_outside": 103}
    house["openings"].append(door)
    assert work_area.replacement_openings(house) == {"w1", "w2"}
    got = _check(house)
    rows = [r for r in got["rows"] if r.get("id") == "dx" and r["outcome"] in ("fail", "needs_review")]
    assert rows and not any(existing_work.REPLACEMENT_R319_2 in (r.get("line") or "") or
                            existing_work.REPLACEMENT_R319 in (r.get("line") or "") for r in rows)
    assert any(r["outcome"] == "fail" for r in rows)


def test_a_window_whose_floor_below_isnt_known_says_so_in_the_houses_words():
    """Review round 4: with the stairs not read, R321.2.1's row said "a stair stands in the window's room" and named the
    Building Code's 1015.8 36 inches. Now it says one may stand there, in words for either code."""
    house = _house()
    house.pop("stairs")
    reason = egress._house_windows(house, 2)["parts"][0]["not_measured"]["window_sill_above_floor"]
    assert "may stand in the window's room" in reason and "1015.8" not in reason and "36 inches" not in reason
