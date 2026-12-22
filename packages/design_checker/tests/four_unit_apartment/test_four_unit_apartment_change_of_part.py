"""The four-unit apartment (Group R-2) as a change of occupancy of PART of the building (part d3 of
docs/decisions/2026-11-29_ny_existing_building_code.md): Level 1's rooms were offices (each marked Gordium: Previous
occupancy group B), Level 2 was already apartments (left blank). Worked by hand before the code ran:

- **The building's groups before and after share R-2**, so the whole building can't be read as changed (part d2 lifts
  nothing); the rooms marked B say which part did: Level 1, B (category 4) to R-2 (category 3), a change to a higher
  hazard (1011.5.1).
- **Level 1's rows** (its rooms and corridor, the doors between its rooms or to outside, the story itself) are the
  four-unit eval's new-building answers where Chapter 10 makes the Building Code the law: the passes of three or more
  exits (1006.2.1.1), exit and doorway remoteness (1007.1.1), a space needing three exits (1007.1.2), door height
  (1010.1.1), intervening spaces (1016.2) and dead ends (1020.5) stand; panic hardware (1010.2.8) and a space's one exit
  in R-2 (Table 1006.2.1) can be stricter under 804, so their passes need review; Table 1006.2.1's R-2 fails stand.
- **Level 2's rows**, its rooms unchanged, keep the guard: every Building Code pass and fail needs review.
- The sprinkler fail (903.2.8) is no Chapter 10 rule: review on both levels."""

import sys
from pathlib import Path

import pytest

from design_checker import existing_work, present

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, build  # noqa: E402

BC = "new_york/new_york_state_building"
WORK = {"existing_building_work": True, "existing_building_method": "work_area", "change_of_occupancy": True,
        "occupancy_groups": ["R-2"]}
STAND = {"general.bc_1006_2_1_1_three_or_more_exits", "general.bc_1007_1_1_remoteness",
         "general.bc_1007_1_1_space_remoteness", "general.bc_1007_1_2_space_three_or_more",
         "general.bc_1010_1_1_door_height", "general.bc_1016_2_intervening_spaces_other_groups",
         "general.bc_1020_5_dead_end_other_groups"}
# 1010.2.8's panic hardware no longer passes in an R-2 (it doesn't apply: Group H, or A or E with 50 or more; the
# 2026-12-21 correctness audit), so it isn't a pass the Existing Building Code turns into review
PASS_REVIEW = {"general.bc_table_1006_2_1_r2"}
# 1003.2's ceiling heights (merge train 5's #382), walked in merge train 6: never stricter in the Existing Building Code
STAND |= {"general.bc_1003_2_ceiling_height", "general.bc_1003_2_ceiling_height_corridors"}
FAIL_STANDS = {"general.bc_table_1006_2_1_r2"}


def _changed(routes, mark: dict, **facts):
    """The apartment checked with the rooms of `mark`'s levels marked with that group they had."""
    desc = build.interior_of()
    desc["rooms"] = [{**r, "previous_occupancy_group": mark[r["level"]]} if r.get("level") in mark else r
                     for r in desc["rooms"]]
    building = {k: v for k, v in (desc.get("building") or {}).items() if k != "existing_building_work"}
    desc["building"] = {**building, **WORK, **facts}
    return _check(desc, routes), desc


def _level(item: dict, desc: dict):
    """The level an item's part stands on: a room's, a door's, a story's own id."""
    p = item.get("part") or {}
    rooms = {r["id"]: r for r in desc["rooms"]}
    doors = {d["id"]: d for d in desc.get("doors") or []}
    pid = (p.get("id") or "").split(" (")[0]
    if p.get("part") == "story":
        return pid
    if pid in rooms:
        return rooms[pid].get("level")
    return (doors.get(pid) or {}).get("level")


@pytest.mark.parametrize("facts", [{}, {"previous_occupancy_groups": ["B", "R-2"]}])
def test_level_1_changed_from_offices_lifts_and_level_2_keeps_the_guard(routes, got, facts):
    new = {i["id"]: i for i in got["items"] if i.get("law_key") == BC}
    changed, desc = _changed(routes, {"L1": "B"}, **facts)
    here = {i["id"]: i for i in changed["items"] if i.get("law_key") == BC}
    seen = set()
    for k, i in new.items():
        if i["status"] not in (present.COMPLIES, present.FAILS):
            continue
        level, now = _level(i, desc), here[k]["status"]
        seen.add(level)
        if level == "L2" or i["rule"] not in existing_work.chapter_10():
            assert now == present.REVIEW, (k, now)
        elif i["status"] == present.COMPLIES:
            assert now == (present.COMPLIES if i["rule"] in STAND else present.REVIEW), (k, now)
            assert i["rule"] in STAND | PASS_REVIEW, k
        else:
            assert now == (present.FAILS if i["rule"] in FAIL_STANDS else present.REVIEW), (k, now)
    assert seen >= {"L1", "L2"}
    gov = next(i for i in changed["items"] if i["id"].endswith(existing_work.GOVERNS_ID))["reason"]
    assert "B (category 4) to R-2 (category 3)" in gov and "part of the building" in gov


@pytest.mark.parametrize("mark, facts", [
    ({"L1": "R-2"}, {}),                                      # the group it still has: may not have changed
    ({"L1": "garage"}, {}),                                   # no group: can't be read
    ({"L1": "B"}, {"previous_occupancy_groups": ["S-1", "R-2"]}),   # B isn't among the building's groups before
    ({"L1": "B"}, {"change_of_occupancy": False}),
    ({"L1": "B"}, {"existing_building_method": "prescriptive"})])
def test_rooms_marked_with_a_group_kept_unread_or_contradicted_lift_nothing(routes, got, mark, facts):
    new = {i["id"]: i for i in got["items"] if i.get("law_key") == BC}
    changed, _ = _changed(routes, mark, **facts)
    here = {i["id"]: i for i in changed["items"] if i.get("law_key") == BC}
    for k, i in new.items():
        if i["status"] in (present.COMPLIES, present.FAILS):
            assert here[k]["status"] == present.REVIEW, (k, mark, facts)
