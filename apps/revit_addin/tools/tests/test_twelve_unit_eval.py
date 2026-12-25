"""The twelve-unit test building's Revit eval (test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment): the
check request the add-in sent from the model built and marked in Revit 2027.4 (revit_check_site_request.json),
checked by today's checker, against the hand-worked expected.yaml: the Building Code governs; no measured egress
rule's row is kinder than the hand-worked truth (never a false pass); each rule's rows come out as recorded (a
change, kinder or more cautious, is a change to look at and record, never the truth adjusted); and the three planted
mistakes fail with the hand-worked figures, read from the Revit model itself (since the stair rooms are read: README
finding 1). Plain code, no AI."""

from __future__ import annotations

import collections
import copy
import json
from pathlib import Path

import pytest
import yaml

REPO = Path(__file__).resolve().parents[4]
SITE = REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment"
EXPECTED = yaml.safe_load((SITE / "expected.yaml").read_text(encoding="utf-8"))
REQUEST = json.loads((SITE / "revit_check_site_request.json").read_text(encoding="utf-8"))

# one word per verdict, and how far each goes toward a pass (compare_check_result.py's: a verdict of 2 where the truth
# is under 2 is a false pass)
WORDS = {"pass": "complies", "fail": "does_not_comply", "needs_review": "needs_review",
         "not_applicable": "not_applicable", "not_checked": "not_checked", "met_as_stated": "met_as_stated"}
KINDNESS = {"does_not_comply": 0, "needs_review": 1, "not_checked": 1, "not_applicable": 2, "met_as_stated": 2,
            "complies": 2}


def _answer(request: dict) -> dict:
    from design_checker.__main__ import answer
    from rule_format.published import ensure
    assert not ensure(), "a rulebook isn't published"
    from design_checker.recorders import refusal
    got = answer(request)
    assert got.get("ok") is True, json.dumps(got)[:2000]
    assert refusal(got) is None, refusal(got)     # a law dropped: the eval would grade a check without it (GOD-185)
    return got["result"]


@pytest.fixture(scope="module")
def result():
    return _answer(copy.deepcopy(REQUEST))



def test_the_rows_have_their_check_sets(result):
    """Every rule row carries the check set `python -m rule_format` validates for its rule, and the view lists the
    sets (moved from design_checker's test_ui_data.py, which checked the building again on its own: 219 s on CI once
    the stair rooms were read; here it reads this module's one check)."""
    from design_checker import present
    from rule_format import check_sets
    rows, problems = check_sets.placements()
    assert problems == []
    placed = {(r["folder"], r["id"]): r["set"] for r in rows}
    items = result["view"]["items"]
    ruled = [i for i in items if i.get("rule")]
    assert ruled and all(i.get("check_set") for i in ruled), [i["id"] for i in ruled if not i.get("check_set")][:5]
    for i in ruled:
        folder = "new_york/ithaca_city" if i.get("group") != present.LAW_GROUP else i["law_key"]
        assert i["check_set"] == placed[(folder, i["rule"])], i["id"]
    # a place's own line of what it doesn't check yet is the place's topic (the calm pane, 2026-12-07); any other row of
    # no rule has none (as test_ui_data._check_sets_hold)
    from design_checker.ui_data import PLACE_GAPS
    gaps = [i for i in items if not i.get("rule") and i.get("group") != present.LAW_GROUP and i["id"].startswith(PLACE_GAPS)]
    assert all(i.get("check_set") == check_sets.mapping()["places"] for i in gaps), [i["id"] for i in gaps][:5]
    assert all("check_set" not in i for i in items if not i.get("rule") and i not in gaps)
    assert {i["check_set"] for i in ruled if i.get("group") != present.LAW_GROUP} == {"zoning"}
    assert result["view"]["check_sets"] == check_sets.catalog()

def _named(key: str, row: dict) -> bool:
    """A row named by an expected.yaml key: its id exactly, or its name ending in the key ("(D47)", "(S1-1)"), so
    "(C-2)" names "CORRIDOR (C-2)" and never "CORRIDOR (C-2) (dead end 2)"."""
    return key == row["id"] or row["name"].endswith(key)


def _truth(rule: dict, row: dict) -> str:
    for key, verdict in (rule.get("except") or {}).items():
        if _named(key, row):
            return verdict
    return rule["truth"]


def _kinder(answer: dict) -> list:
    """Each measured row kinder than its hand-worked truth: complies or not applicable where the truth is neither."""
    out = []
    for rule, e in EXPECTED["results"].items():
        for r in answer["egress"]["rows"]:
            if r["rule"] == rule and KINDNESS[WORDS[r["outcome"]]] == 2 and KINDNESS[_truth(e, r)] < 2:
                out.append((rule, r["name"], r["outcome"], _truth(e, r)))
    return out


def test_the_building_code_governs_it(result):
    assert result["which_code"]["code"] == EXPECTED["which_code"]["code"]
    assert result["which_code"]["why"] == EXPECTED["which_code"]["why"]


@pytest.mark.parametrize("rule", sorted(EXPECTED["results"]))
def test_every_rule_worked_by_hand_gives_rows(result, rule):
    assert any(r["rule"] == rule for r in result["egress"]["rows"]), f"{rule} gave no row"


def test_no_row_is_kinder_than_the_hand_worked_truth(result):
    # a false pass: complies or not applicable where the truth is neither (needs review where it fails is cautious)
    assert not _kinder(result), f"false pass: {_kinder(result)}"


UNTRACED_NOTE = ("Stair 2 isn't traced to a door out (fix/untraced-stair-exits): it empties into corridor C-1 (1028.2 "
                 "exception 1, not credited yet), so Levels 2 and 3, which it serves, wait on it; Stair 1 traces "
                 "since the 2026-12-21 re-save marks its door out, D22, an exterior exit door at discharge")


def test_each_corridors_dead_ends_wait_on_its_stair_being_traced(result):
    # review round 1: "(C-2)" must not name "CORRIDOR (C-2) (dead end 2)", the 2.25 ft west end, which complies. Level
    # 1's corridor, reaching Stair 1 (traced) and the entrances, is worked out and passes; until Stair 2 traces
    # (UNTRACED_NOTE) Levels 2 and 3's corridors, which end at its door, aren't: no "(dead end 2)" row, and their 1020.5
    # rows need review, never a pass (merge train 2: main's form, the west ends at 2.25 ft passing, returns once it does)
    rows = [r for r in result["egress"]["rows"] if r["rule"] == "general.bc_1020_5_dead_end_other_groups"]
    assert rows and not [r for r in rows if r["name"].endswith("(dead end 2)")], UNTRACED_NOTE
    assert {r["name"]: r["outcome"] for r in rows} == {"CORRIDOR (C-1)": "pass", "CORRIDOR (C-2)": "needs_review",
                                                        "CORRIDOR (C-3)": "needs_review"}, UNTRACED_NOTE


def test_the_whole_building_flags_are_never_kinder_than_the_truth(result):
    for rule, e in EXPECTED["whole_building"].items():
        got = WORDS[result["egress"]["results"][rule]]
        assert got == WORDS[e["gordium"]]
        assert not (KINDNESS[got] == 2 and KINDNESS[e["truth"]] < 2), rule


@pytest.mark.parametrize("rule", sorted(EXPECTED["results"]))
def test_each_rules_rows_come_out_as_recorded(result, rule):
    rows = [r for r in result["egress"]["rows"] if r["rule"] == rule]
    assert dict(collections.Counter(r["outcome"] for r in rows)) == EXPECTED["results"][rule]["gordium"]


def test_every_except_names_a_row(result):
    # by the same naming _truth applies (review round 2: a substring here let a key no row is named by pass)
    for rule, e in EXPECTED["results"].items():
        rows = [r for r in result["egress"]["rows"] if r["rule"] == rule]
        for key in e.get("except") or {}:
            assert any(_named(key, r) for r in rows), (rule, key)


def test_the_planted_mistakes_fail_with_the_hand_worked_figures(result):
    rows = result["egress"]["rows"]
    dead = "general.bc_1020_5_dead_end_other_groups"      # the planted 30.75 ft dead ends: needs review until the
    for f in EXPECTED["planted"]["fails"]:                # stairs are traced (UNTRACED_NOTE), never a pass
        if f["rule"] == dead:
            assert {r["outcome"] for r in rows if r["rule"] == dead and _named(f["part"], r)} == {"needs_review"}, (
                UNTRACED_NOTE)
            continue
        got = [r for r in rows if r["rule"] == f["rule"] and _named(f["part"], r) and r["outcome"] == "fail"]
        assert got, f
        for k, v in f["figure"].items():
            assert any(r["values"].get(k) == pytest.approx(v, abs=1e-6) for r in got), (f, [r["values"] for r in got])
    # nothing else fails: every other failing row would be a mistake not planted
    planted = {(f["rule"], f["part"]) for f in EXPECTED["planted"]["fails"]}
    others = [(r["rule"], r["name"]) for r in rows if r["outcome"] == "fail"
              and not any(rule == r["rule"] and _named(part, r) for rule, part in planted)]
    assert not others, others
    stories = {p["name"]: p for p in result["egress"]["interior"]["parts"]["story"]}
    for level in EXPECTED["planted"]["figures"]:                     # withheld until the stairs are traced
        for m in ("exit_remoteness_ratio", "egress_travel_distance", "story_exit_count"):
            assert m not in stories[level]["measures"], (level, m, UNTRACED_NOTE)
            assert "aren't traced" in stories[level]["not_measured"][m], (level, m)
    return                                                           # (the common paths too: below, once traced)
    # (once traced) the figures, EXPECTED["planted"]["figures"]: the ratio within 5e-5, the travel at most its figure,
    # two exits on the story; each space's common path: never over the hand-worked most, and each named room's as
    # recorded, never under its hand-worked figure by more than 0.5 ft (this eval's own: a figure stopped short, as
    # x02's was where its routes part inside the dead end, README finding 10), never over it by more than 2 ft or 2
    # percent (the decision note's eval tolerance; Gordium's routes keep 12 in from every corner, the hand figures are
    # straight lines)
    paths = {r["name"]: r["values"]["space_common_path"] for r in rows if r["rule"] == "general.bc_table_1006_2_1_r2"
             and r["values"].get("space_common_path") is not None}
    assert paths and max(paths.values()) <= EXPECTED["hand_work"]["common_path_at_most"]
    for room, c in EXPECTED["planted"]["common_path"].items():
        got = [v for name, v in paths.items() if name.endswith(f"({room})")]
        assert len(got) == 1, room
        assert got[0] == pytest.approx(c["gordium"], abs=0.05), room
        assert c["hand_worked"] - 0.5 <= got[0] <= c["hand_worked"] + max(2.0, 0.02 * c["hand_worked"]), room


def test_level_1_measured_with_stair_1_traced_gives_its_figures(result):
    """Review round 4: Stair 1 traced (D22 marked), Level 1's exit count and separation are measured: Gordium's figures
    pinned (EXPECTED["traced"]), each within 0.01 of the hand-worked ratio and over the 1/3 needed."""
    stories = {p["name"]: p for p in result["egress"]["interior"]["parts"]["story"]}
    for level, want in EXPECTED["traced"].items():
        got = stories[level]["measures"]
        assert got["story_exit_count"] == want["story_exit_count"], level
        assert got["exit_remoteness_ratio"] == pytest.approx(want["exit_remoteness_ratio"], abs=5e-5), level
        hand = EXPECTED["hand_work"]["separation"][level]["ratio"]
        assert abs(got["exit_remoteness_ratio"] - hand) < 0.01 and got["exit_remoteness_ratio"] > 1 / 3, level


def _enclosure_rows(answer: dict) -> list:
    return [r for r in answer["egress"]["rows"] if r["rule"] == "general.bc_1023_2_exit_enclosure_walls_rating"
            and any(f"({k})" in r["name"] for k in ("S1-1", "S1-2", "S1-3", "S2-1", "S2-2", "S2-3"))]


NO_BASEMENT = [{"kind": "basement", "source": "Gordium: This house has no basements", "reading": False},
               {"kind": "habitable_attic", "source": "Gordium: This house has no habitable attics", "reading": False}]


@pytest.mark.parametrize("stated", ["as sent", "no basement", "no basement, four stories"])
def test_1023_2_asks_one_hour_of_a_three_story_enclosure_only_once_no_basement_may_be_a_fourth(stated, result):
    """README finding 8: 1023.2 asks 2 hours only of an enclosure connecting four stories or more, basements counted.
    As sent (3 stories above grade plane; the marks state no basement since the 2026-12-21 re-save, but a habitable
    attic isn't ruled out) the stories connected aren't known; stated NO_BASEMENT (no basement and no habitable attic), three stories connect at most, so the 1 hr walls meet what the stories ask, and only the floors' ratings
    (not read) and the walls' completeness are left; with four stories stated, four may connect. Never a pass at 1 hr:
    every enclosure row needs review whichever is stated."""
    request = copy.deepcopy(REQUEST)
    if stated != "as sent":
        request["interior"]["has_none"] = NO_BASEMENT
    if stated.endswith("four stories"):
        request["interior"]["building"]["stories_above_grade_plane"] = 4
    # as sent, the request is REQUEST itself: this module's one check of it (`result`), never a second
    rows = _enclosure_rows(result if stated == "as sent" else _answer(request))
    assert len(rows) == 6 and {r["outcome"] for r in rows} == {"needs_review"}
    # the rated ones (Level 3's and Level 1's Stair 2 carry no ratings: README finding 8)
    rated = [r for r in rows if r["values"].get("space_enclosure_rating_hours") is not None]
    assert rated and {r["values"]["space_enclosure_rating_hours"] for r in rated} == {1.0}
    unknown = ["stories an exit stairway may connect" in r["line"] for r in rated]
    assert all(unknown) if stated == "as sent" else not any(unknown), stated


def _faces_split(request: dict) -> dict:
    """The request with each building face's loops split as the reader now sends them (ElementReader.Regions): a loop
    inside an even number of the face's others is its own face's outline, a loop inside an odd number a hole of the
    smallest holding it (README finding 9). Worked in the face's plane, seen along its thinnest axis."""
    from shapely.geometry import Polygon
    out = copy.deepcopy(request)
    for b in out["site"]["buildings"]:
        faces = []
        for f in b.get("faces") or []:
            loops = [f["points"], *(f.get("holes") or [])]
            if len(loops) == 1:
                faces.append(f)
                continue
            spans = [max(p[i] for p in f["points"]) - min(p[i] for p in f["points"]) for i in range(3)]
            drop = spans.index(min(spans))
            flat = [Polygon([tuple(p[i] for i in range(3) if i != drop) for p in loop]) for loop in loops]
            depth = [[j for j in range(len(loops)) if j != i and flat[j].buffer(1e-6).contains(flat[i])]
                     for i in range(len(loops))]
            for i in range(len(loops)):
                if len(depth[i]) % 2 == 0:
                    holes = [loops[k] for k in range(len(loops)) if len(depth[k]) == len(depth[i]) + 1
                             and i in depth[k]]
                    faces.append({"points": loops[i], **({"holes": holes} if holes else {})})
        if b.get("faces"):
            b["faces"] = faces
    return out


def _faces_joined(request: dict) -> dict:
    """The request with one wall's faces as the old reader sent them (README finding 9; broken_face_wall.json, kept
    from the 2026-11-29 request): a face cut in two by a door's opening sent as one face, its second piece a hole
    outside its outline. The rebuild put the wall at the same place, so only its faces change."""
    fixture = json.loads((SITE / "broken_face_wall.json").read_text(encoding="utf-8"))
    out = copy.deepcopy(request)
    walls = [b for b in out["site"]["buildings"] if b["id"].endswith("-" + fixture["wall"])]
    assert len(walls) == 1, fixture["wall"]
    walls[0]["faces"] = fixture["faces"]
    return out


def _zoning(answer: dict) -> dict:
    return {r["Rule id"]: r for r in answer["rows"]}


def test_a_face_sent_with_a_hole_outside_its_outline_still_sends_zonings_building_rows_to_review():
    """README finding 9, kept pinned now the request is re-saved: the old reader sent a wall face cut in two as one
    face with its second piece a hole outside its outline; the wall then enclosed no volume, so every zoning row that
    measures the building needed review, never a pass (as the 2026-11-29 request did)."""
    rows = _zoning(_answer(_faces_joined(REQUEST)))
    for rid in EXPECTED["zoning"]["closed_solid_rows"]:
        assert rows[rid]["Error"] == "NEEDS REVIEW", rid
    assert any("closed solid" in str(r.get("Why")) for r in rows.values())


def test_the_reader_sends_each_faces_loops_split():
    """README finding 9: the request re-saved on 2026-12-21 is what the fixed reader sends, each face cut in two sent
    as two faces, so splitting them (the eval's stand-in until then) changes nothing."""
    assert _faces_split(REQUEST) == REQUEST


def test_as_sent_the_yards_pass_with_the_hand_worked_figures(result):
    """README finding 9: every wall is a closed solid, and the yards and the building's area are measured as worked by
    hand from lot.yaml; what still needs review does so for its own reason (the survey, the grade plane), never the
    outline."""
    got = result
    rows, measured = _zoning(got), got["measurements"]
    want = EXPECTED["zoning"]["as_sent"]
    for rid, figures in want["passes"].items():
        assert rows[rid]["Error"] == "PASS", (rid, rows[rid].get("Why"))
        for k, v in figures.items():
            assert measured[k]["value"] == pytest.approx(v, abs=0.002), (rid, k)
    for rid in want["needs_review"]:
        assert rows[rid]["Error"] == "NEEDS REVIEW", rid
        assert "closed solid" not in str(rows[rid].get("Why")), rid
    assert not any("closed solid" in str(r.get("Why")) for r in rows.values())
    shown = {r["Rule id"]: r["Error"] for r in got["not_applicable"]}
    for rid in want["not_applicable"]:                                       # said not to apply, never dropped
        assert rid not in rows and shown.get(rid) == "NOT APPLICABLE", rid
    assert measured["building_area"]["value"] == pytest.approx(want["building_area"], abs=0.01)


def test_the_hand_work_is_its_own_arithmetic():
    h = EXPECTED["hand_work"]
    assert h["diagonal"] == pytest.approx((73.5 ** 2 + 59 ** 2) ** 0.5, abs=5e-5)
    assert h["separation_needed"] == pytest.approx(h["diagonal"] / 3, abs=5e-5)
    half = 33.5 / 24
    assert h["separation"]["Level 2"]["apart"] == pytest.approx((41.75 - half) - (2.25 + half), abs=5e-5)
    assert h["separation"]["Level 3"]["apart"] == pytest.approx((41.75 - 29.5 / 24) - (2.25 + half), abs=5e-5)
    for level in ("Level 2", "Level 3"):
        s = h["separation"][level]
        assert s["ratio"] == pytest.approx(s["apart"] / h["diagonal"], abs=5e-6)
        assert s["ratio"] > 1 / 3
        assert h["dead_end_east"][level] == pytest.approx(72.5 - 41.75) and h["dead_end_east"][level] > h["dead_end_east"]["limit"]


def test_1023_2_stories_connected_from_the_levels_or_the_stated_facts():
    """The model's levels (every one holding rooms or marked not a story) or the stated stories with no basement and
    no habitable attic bound the stories an exit stairway connects; the four-story line is the rule's own: three
    stories ask 1 hr of the stories (only the floors' ratings left), four don't say so."""
    from design_checker import code_scope
    from rule_format import formula, parts
    interior = copy.deepcopy(REQUEST["interior"])                             # its stair rooms read (#319)
    assert code_scope.levels_with_rooms(interior) is None                      # the Roof level: nothing on it
    interior["all_levels"][-1]["not_a_story"] = True
    assert code_scope.levels_with_rooms(interior) == 4                         # 3, and one may stand under the lowest
    assert code_scope.stories_connected_most({}, interior) == 4
    del interior["all_levels"][-1]["not_a_story"]
    assert code_scope.stories_connected_most({"stories_above_grade_plane": 3}, interior) is None
    interior["has_none"] = NO_BASEMENT[:1]                                    # a habitable attic not ruled out
    assert code_scope.stories_connected_most({"stories_above_grade_plane": 3}, interior) is None
    assert code_scope.stories_connected_ask(interior) == "has_none: habitable_attic"
    interior["has_none"] = NO_BASEMENT
    assert code_scope.stories_connected_most({"stories_above_grade_plane": 3}, interior) == 3
    from rule_format.rulebook import load
    rule = next(r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/"
                                       "5_building_code_rules/drafted/general/chapter_10.yaml")["rules"]
                if r["id"] == "general.bc_1023_2_exit_enclosure_walls_rating")
    kinds = parts.measure_kinds("space") | {"stories_connected_most": "number"}
    base = {"space_enclosure_rating_hours": 1, "space_enclosure_rating_most_hours": 1}
    fewer, other = rule["review_when"][0]["when"], rule["review_when"][1]["when"]
    for n, want in ((3, (True, False)), (4, (False, True))):
        values = {**base, "stories_connected_most": n}
        assert (formula.evaluate(fewer, values, kinds), formula.evaluate(other, values, kinds)) == want, n
    # review round 2: the levels' count refuses what story_place refuses (a room on no listed level, one level's
    # floors more than 4 ft apart, an enclosed space with no room)
    whole = copy.deepcopy(REQUEST["interior"])
    whole["all_levels"][-1]["not_a_story"] = True
    assert code_scope.levels_with_rooms(whole) == 4
    top = whole["levels"][-1]["id"]
    for spoil in ("room off the levels", "floors apart", "unknown space", "floor not read", "level's rooms all up",
                  "an id not text"):
        bad = copy.deepcopy(whole)
        if spoil == "room off the levels":
            bad["rooms"][0]["level"] = "nowhere"
        elif spoil == "floors apart":
            bad["rooms"][0]["floor_elevation"] = bad["rooms"][0].get("floor_elevation", 0) + 30
        elif spoil == "unknown space":
            bad["unknown_spaces"] = [{"id": "u", "name": "void", "level": bad["levels"][0]["id"]}]
        elif spoil == "floor not read":
            bad["rooms"].append({**copy.deepcopy(next(r for r in bad["rooms"] if r["level"] == top)), "id": "x"})
            bad["rooms"][-1].pop("floor_elevation", None)
        elif spoil == "level's rooms all up":
            for r in bad["rooms"]:
                if r["level"] == top:
                    r["floor_elevation"] = 30            # the level at 20 ft, its rooms a story up
        else:
            bad["all_levels"][0]["id"] = ["x"]
        assert code_scope.levels_with_rooms(bad) is None, spoil
    # and the panel's ask is the tick still waiting
    one = copy.deepcopy(REQUEST["interior"])
    one["has_none"] = NO_BASEMENT[:1]
    known = code_scope.building_measures({"stories_above_grade_plane": 3}, one)
    assert code_scope.field_of("stories_connected_most", known) == "has_none: habitable_attic"
    bare = copy.deepcopy(REQUEST["interior"])
    bare.pop("has_none", None)                                                # nothing stated: the basement asked first
    known = code_scope.building_measures({"stories_above_grade_plane": 3}, bare)
    assert code_scope.field_of("stories_connected_most", known) == "has_none: basement"
    # as sent (the 2026-12-21 marks state no basements): the habitable attic is the tick still waiting
    known = code_scope.building_measures({"stories_above_grade_plane": 3}, REQUEST["interior"])
    assert code_scope.field_of("stories_connected_most", known) == "has_none: habitable_attic"
    # a tick stated but not taken (an enclosed space with no room may be a basement): never asked again
    refused = copy.deepcopy(REQUEST["interior"])
    refused["has_none"] = NO_BASEMENT
    refused["unknown_spaces"] = [{"id": "u", "name": "void", "level": refused["levels"][0]["id"]}]
    known = code_scope.building_measures({"stories_above_grade_plane": 3}, refused)
    if "stories_connected_most" not in known:
        assert code_scope.field_of("stories_connected_most", known) is None


def test_with_every_flight_read_each_doors_load_is_its_rooms_and_none_serves_50():
    """README finding 7 (PR #329): the stair rooms read and, as if every flight were read, the four first flights
    (no nosings today, finding 3) left out and no ramps, alternating tread devices or ship's ladders stated: each
    Level 2 and 3 door's occupant load is its rooms' (a unit's entry door about 4 to 5.5, the hand-worked 5 a unit
    or fewer; a stair door at most the story's 22), none 50, so 1010.1.2.1 asks none to swing with egress and passes
    each one whose sides are read."""
    request = copy.deepcopy(REQUEST)                  # its stair rooms read (#319)
    interior = request["interior"]
    interior["stairs"] = [st for st in interior["stairs"] if st.get("nosings")]
    interior.update(ramps=[], alternating_tread_devices=[], ships_ladders=[])
    got = _answer(request)
    doors = [d for d in got["egress"]["interior"]["parts"]["means_of_egress_door"]
             if d.get("within") in {lv["id"] for lv in interior["levels"] if lv["name"] in ("Level 2", "Level 3")}]
    loads = {}
    for d in doors:
        values = ([d["measures"]["moe_door_occupant_load"]] if "moe_door_occupant_load" in d["measures"] else
                  [r["value"] for r in (d.get("readings") or {}).get("moe_door_occupant_load") or []])
        loads[d["name"]] = values
    assert loads and all(v for v in loads.values()), {k: v for k, v in loads.items() if not v}
    assert max(max(v) for v in loads.values()) <= EXPECTED["hand_work"]["story_occupant_load"]
    rows = [r for r in got["egress"]["rows"] if r["rule"] == "general.bc_1010_1_2_1_direction_of_swing"
            and any(r["name"].endswith(f"({d['name'].split('(')[-1]}") for d in doors)]
    assert rows and not [r for r in rows if r["outcome"] == "fail"]



def test_a_ramp_tick_held_back_changes_its_rows_words_only_never_a_status_or_a_count():
    """GOD-223: the add-in held back the "no ramps" tick (something could hide a ramp), so it sends no ramp claim but
    says so in `has_none_held`. Checked with and without that list, this building's answer is the same rule by rule,
    row by row and count by count: only the ramp rows' words differ, saying the statement isn't used and why."""
    plain = copy.deepcopy(REQUEST)
    plain["interior"]["has_none"] = [c for c in plain["interior"]["has_none"] if c.get("kind") != "ramp"]
    held = copy.deepcopy(plain)
    why = 'generic model "Ramp Box" may be a stair, ramp or ladder'
    held["interior"]["has_none_held"] = [{"kind": "ramp", "why": why}]
    a, b = _answer(plain), _answer(held)

    def statuses(r):
        return sorted((i["id"], i.get("status")) for i in r["view"]["items"])

    assert statuses(a) == statuses(b)
    # the whole answer, with the held words taken out, is the plain one's: every status, count, ask, card and what each
    # row waits on (words only, never a claim)
    said_words = f' "Gordium: This house has no ramps" is ticked, but isn\'t used: {why}.'

    def without(x):
        if isinstance(x, str):           # the row's words, and its card's (ticked, never "not stated")
            return x.replace(said_words, "").replace(f": ticked, but isn't used: {why}", ": not stated for the project")
        if isinstance(x, list):
            return [without(v) for v in x]
        if isinstance(x, dict):            # the request's fingerprint, and the held words it carries
            return {k: without(v) for k, v in x.items() if k not in ("interior_sha256", "has_none_unused")}
        return x

    assert without(b) == without(a)
    said = [i for i in b["view"]["items"] if why in (i.get("reason") or "")]
    assert said and all(i["status"] == "needs_review" for i in said)
    assert all("1012" in i["id"] or "ramp" in i["id"] for i in said), [i["id"] for i in said]
    assert not any(why in (i.get("reason") or "") for i in a["view"]["items"])
