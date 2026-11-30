"""The twelve-unit test building's Revit eval (test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment): the
check request the add-in sent from the model built and marked in Revit 2027.4 (revit_check_site_request.json),
checked by today's checker, against the hand-worked expected.yaml: the Building Code governs; no measured egress
rule's row is kinder than the hand-worked truth (never a false pass); each rule's rows come out as recorded (a
change, kinder or more cautious, is a change to look at and record, never the truth adjusted); and once the stair
rooms' floors are read (what the Revit reader leaves out today), the three planted mistakes fail with the hand-worked
figures. Plain code, no AI."""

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
LOT = yaml.safe_load((SITE / "lot.yaml").read_text(encoding="utf-8"))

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
    got = answer(request)
    assert got.get("ok") is True, json.dumps(got)[:2000]
    return got["result"]


@pytest.fixture(scope="module")
def result():
    return _answer(copy.deepcopy(REQUEST))


def _with_stair_rooms_read(request: dict) -> dict:
    """The request with each stair room's floor given: its enclosure in the building's plan (make_twelve_unit_building:
    Stair 1 x 0 to 16, Stair 2 x 28 to 44, y 32 to 40), moved by lot.yaml's building_origin, at its level."""
    ox, oy = LOT["building_origin"]
    enclosures = {"STAIR 1 (": (0, 32, 16, 40), "STAIR 2 (": (28, 32, 44, 40)}
    levels = {lv["id"]: lv["elevation"] for lv in request["interior"]["levels"]}
    out = copy.deepcopy(request)
    done = 0
    for room in out["interior"]["rooms"]:
        for prefix, (x0, y0, x1, y1) in enclosures.items():
            if room["name"].startswith(prefix):
                assert "floor" not in room                        # read today, this stand-in would be needless
                room["floor"] = [[x0 + ox, y0 + oy], [x1 + ox, y0 + oy], [x1 + ox, y1 + oy], [x0 + ox, y1 + oy]]
                room["floor_elevation"] = levels[room["level"]]
                room["holes"], room["obstructions"] = [], []
                room["floor_unconfirmed"] = []           # a stand-in: on its slab, as if no opening
                done += 1
    assert done == 6
    return out


@pytest.fixture(scope="module")
def stair_rooms_read():
    return _answer(_with_stair_rooms_read(REQUEST))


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


def test_no_row_is_kinder_than_the_hand_worked_truth(result, stair_rooms_read):
    # a false pass: complies or not applicable where the truth is neither (needs review where it fails is cautious);
    # today's answer, and the answer once the stair rooms are read (where most rows are decided)
    assert not _kinder(result), f"false pass: {_kinder(result)}"
    assert not _kinder(stair_rooms_read), f"false pass once the stair rooms are read: {_kinder(stair_rooms_read)}"


def test_each_corridors_west_dead_end_is_its_own_row_and_complies(stair_rooms_read):
    # review round 1: "(C-2)" must not name "CORRIDOR (C-2) (dead end 2)", the 2.25 ft west end, which complies
    rule = EXPECTED["results"]["general.bc_1020_5_dead_end_other_groups"]
    west = [r for r in stair_rooms_read["egress"]["rows"]
            if r["rule"] == "general.bc_1020_5_dead_end_other_groups" and r["name"].endswith("(dead end 2)")]
    assert len(west) == 2
    for r in west:
        assert _truth(rule, r) == "complies" and r["outcome"] == "pass"
        assert r["values"]["corridor_dead_end_length"] == pytest.approx(EXPECTED["hand_work"]["dead_end_west"])


def test_the_whole_building_flags_are_never_kinder_than_the_truth(result):
    for rule, e in EXPECTED["whole_building"].items():
        got = WORDS[result["egress"]["results"][rule]]
        assert got == WORDS[e["gordium"]]
        assert not (KINDNESS[got] == 2 and KINDNESS[e["truth"]] < 2), rule


@pytest.mark.parametrize("rule", sorted(EXPECTED["results"]))
def test_each_rules_rows_come_out_as_recorded(result, rule):
    rows = [r for r in result["egress"]["rows"] if r["rule"] == rule]
    assert dict(collections.Counter(r["outcome"] for r in rows)) == EXPECTED["results"][rule]["gordium"]


def test_every_except_names_a_row(result, stair_rooms_read):
    # by the same naming _truth applies (review round 2: a substring here let a key no row is named by pass)
    for answer in (result, stair_rooms_read):
        for rule, e in EXPECTED["results"].items():
            rows = [r for r in answer["egress"]["rows"] if r["rule"] == rule]
            for key in e.get("except") or {}:
                assert any(_named(key, r) for r in rows), (rule, key)


def test_once_the_stair_rooms_are_read_the_planted_mistakes_fail_with_the_hand_worked_figures(stair_rooms_read):
    rows = stair_rooms_read["egress"]["rows"]
    for f in EXPECTED["if_stair_rooms_read"]["fails"]:
        got = [r for r in rows if r["rule"] == f["rule"] and _named(f["part"], r) and r["outcome"] == "fail"]
        assert got, f
        for k, v in f["figure"].items():
            assert any(r["values"].get(k) == pytest.approx(v, abs=1e-6) for r in got), (f, [r["values"] for r in got])
    # nothing else fails: every other failing row would be a mistake not planted
    planted = {(f["rule"], f["part"]) for f in EXPECTED["if_stair_rooms_read"]["fails"]}
    others = [(r["rule"], r["name"]) for r in rows if r["outcome"] == "fail"
              and not any(rule == r["rule"] and _named(part, r) for rule, part in planted)]
    assert not others, others
    stories = {p["name"]: p for p in stair_rooms_read["egress"]["interior"]["parts"]["story"]}
    for level, want in EXPECTED["if_stair_rooms_read"]["figures"].items():
        m = stories[level]["measures"]
        assert m["exit_remoteness_ratio"] == pytest.approx(want["exit_remoteness_ratio"], abs=5e-5)
        assert m["egress_travel_distance"] <= want["egress_travel_distance_at_most"]
        assert m["story_exit_count"] == 2
    # each space's common path: never over the hand-worked most, and each named room's as recorded, never under its
    # hand-worked figure by more than 0.5 ft (this eval's own: a figure stopped short, as x02's was where its routes
    # part inside the dead end, README finding 10), never over it by more than 2 ft or 2 percent (the decision note's
    # eval tolerance; Gordium's routes keep 12 in from every corner, the hand figures are straight lines)
    paths = {r["name"]: r["values"]["space_common_path"] for r in rows if r["rule"] == "general.bc_table_1006_2_1_r2"
             and r["values"].get("space_common_path") is not None}
    assert paths and max(paths.values()) <= EXPECTED["hand_work"]["common_path_at_most"]
    for room, c in EXPECTED["if_stair_rooms_read"]["common_path"].items():
        got = [v for name, v in paths.items() if name.endswith(f"({room})")]
        assert len(got) == 1, room
        assert got[0] == pytest.approx(c["gordium"], abs=0.05), room
        assert c["hand_worked"] - 0.5 <= got[0] <= c["hand_worked"] + max(2.0, 0.02 * c["hand_worked"]), room


def _enclosure_rows(answer: dict) -> list:
    return [r for r in answer["egress"]["rows"] if r["rule"] == "general.bc_1023_2_exit_enclosure_walls_rating"
            and any(f"({k})" in r["name"] for k in ("S1-1", "S1-2", "S1-3", "S2-1", "S2-2", "S2-3"))]


NO_BASEMENT = [{"kind": "basement", "source": "Gordium: This house has no basements", "reading": False},
               {"kind": "habitable_attic", "source": "Gordium: This house has no habitable attics", "reading": False}]


@pytest.mark.parametrize("stated", ["as sent", "no basement", "no basement, four stories"])
def test_1023_2_asks_one_hour_of_a_three_story_enclosure_only_once_no_basement_may_be_a_fourth(stated):
    """README finding 8: 1023.2 asks 2 hours only of an enclosure connecting four stories or more, basements counted.
    As sent (3 stories above grade plane, a basement not ruled out) the stories connected aren't known; stated no
    basement, three stories connect at most, so the 1 hr walls meet what the stories ask, and only the floors' ratings
    (not read) and the walls' completeness are left; with four stories stated, four may connect. Never a pass at 1 hr:
    every enclosure row needs review whichever is stated."""
    request = copy.deepcopy(_with_stair_rooms_read(REQUEST))
    if stated != "as sent":
        request["interior"]["has_none"] = NO_BASEMENT
    if stated.endswith("four stories"):
        request["interior"]["building"]["stories_above_grade_plane"] = 4
    rows = _enclosure_rows(_answer(request))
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


def _zoning(answer: dict) -> dict:
    return {r["Rule id"]: r for r in answer["rows"]}


def test_as_sent_the_walls_cut_by_openings_arent_closed_solids_so_zonings_building_rows_need_review(result):
    rows = _zoning(result)
    for rid in EXPECTED["zoning"]["closed_solid_rows"]:
        assert rows[rid]["Error"] == "NEEDS REVIEW", rid
    assert any("closed solid" in str(r.get("Why")) for r in rows.values())


def test_with_each_faces_loops_split_the_yards_pass_with_the_hand_worked_figures():
    """README finding 9: once a face cut in two is two faces, every wall is a closed solid, and the yards and the
    building's area are measured as worked by hand from lot.yaml; what still needs review does so for its own reason
    (the survey, the grade plane), never the outline."""
    got = _answer(_faces_split(REQUEST))
    rows, measured = _zoning(got), got["measurements"]
    want = EXPECTED["zoning"]["if_faces_split"]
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
    assert code_scope.levels_with_rooms(REQUEST["interior"]) is None          # its stair rooms' floors unread
    interior = copy.deepcopy(_with_stair_rooms_read(REQUEST)["interior"])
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
    whole = copy.deepcopy(_with_stair_rooms_read(REQUEST)["interior"])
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
    known = code_scope.building_measures({"stories_above_grade_plane": 3}, REQUEST["interior"])
    assert code_scope.field_of("stories_connected_most", known) == "has_none: basement"
    # a tick stated but not taken (an enclosed space with no room may be a basement): never asked again
    refused = copy.deepcopy(REQUEST["interior"])
    refused["has_none"] = NO_BASEMENT
    refused["unknown_spaces"] = [{"id": "u", "name": "void", "level": refused["levels"][0]["id"]}]
    known = code_scope.building_measures({"stories_above_grade_plane": 3}, refused)
    if "stories_connected_most" not in known:
        assert code_scope.field_of("stories_connected_most", known) is None

