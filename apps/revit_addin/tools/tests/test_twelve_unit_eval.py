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
         "not_applicable": "not_applicable", "not_checked": "not_checked"}
KINDNESS = {"does_not_comply": 0, "needs_review": 1, "not_checked": 1, "not_applicable": 2, "complies": 2}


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
                done += 1
    assert done == 6
    return out


@pytest.fixture(scope="module")
def stair_rooms_read():
    return _answer(_with_stair_rooms_read(REQUEST))


def _truth(rule: dict, row: dict) -> str:
    for key, verdict in (rule.get("except") or {}).items():
        if key == row["id"] or key in row["name"]:
            return verdict
    return rule["truth"]


def test_the_building_code_governs_it(result):
    assert result["which_code"]["code"] == EXPECTED["which_code"]["code"]
    assert result["which_code"]["why"] == EXPECTED["which_code"]["why"]


@pytest.mark.parametrize("rule", sorted(EXPECTED["results"]))
def test_no_row_is_kinder_than_the_hand_worked_truth(result, rule):
    rows = [r for r in result["egress"]["rows"] if r["rule"] == rule]
    assert rows, f"{rule} gave no row"
    # a false pass: complies or not applicable where the truth is neither (needs review where it fails is cautious)
    kinder = [(r["name"], r["outcome"], _truth(EXPECTED["results"][rule], r)) for r in rows
              if KINDNESS[WORDS[r["outcome"]]] == 2 and KINDNESS[_truth(EXPECTED["results"][rule], r)] < 2]
    assert not kinder, f"false pass: {kinder}"


@pytest.mark.parametrize("rule", sorted(EXPECTED["results"]))
def test_each_rules_rows_come_out_as_recorded(result, rule):
    rows = [r for r in result["egress"]["rows"] if r["rule"] == rule]
    assert dict(collections.Counter(r["outcome"] for r in rows)) == EXPECTED["results"][rule]["gordium"]


def test_every_except_names_a_row(result):
    for rule, e in EXPECTED["results"].items():
        rows = [r for r in result["egress"]["rows"] if r["rule"] == rule]
        for key in e.get("except") or {}:
            assert any(key == r["id"] or key in r["name"] for r in rows), (rule, key)


def test_once_the_stair_rooms_are_read_the_planted_mistakes_fail_with_the_hand_worked_figures(stair_rooms_read):
    rows = stair_rooms_read["egress"]["rows"]
    for f in EXPECTED["if_stair_rooms_read"]["fails"]:
        got = [r for r in rows if r["rule"] == f["rule"] and (f["part"] == r["id"] or r["name"].endswith(f["part"]) or f["part"] in r["name"])
               and r["outcome"] == "fail"]
        assert got, f
        for k, v in f["figure"].items():
            assert any(r["values"].get(k) == pytest.approx(v, abs=1e-6) for r in got), (f, [r["values"] for r in got])
    # nothing else fails: every other failing row would be a mistake not planted
    planted = {(f["rule"], f["part"]) for f in EXPECTED["if_stair_rooms_read"]["fails"]}
    others = [(r["rule"], r["name"]) for r in rows if r["outcome"] == "fail"
              and not any(rule == r["rule"] and (part == r["id"] or part in r["name"]) for rule, part in planted)]
    assert not others, others
    stories = {p["name"]: p for p in stair_rooms_read["egress"]["interior"]["parts"]["story"]}
    for level, want in EXPECTED["if_stair_rooms_read"]["figures"].items():
        m = stories[level]["measures"]
        assert m["exit_remoteness_ratio"] == pytest.approx(want["exit_remoteness_ratio"], abs=5e-5)
        assert m["egress_travel_distance"] <= want["egress_travel_distance_at_most"]
        assert m["story_exit_count"] == 2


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
