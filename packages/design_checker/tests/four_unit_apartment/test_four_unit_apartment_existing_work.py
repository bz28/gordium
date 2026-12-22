"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): new
building or work on an existing one (part b of docs/decisions/2026-11-29_ny_existing_building_code.md). The building,
its fixtures and its stated ground are in four_unit_case.py and conftest.py beside this file."""

import sys
from pathlib import Path

from design_checker import present

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _work, build  # noqa: E402


# ---- part b of docs/decisions/2026-11-29_ny_existing_building_code.md: new building or work on an existing one ------
# The eval building states it is a new building (eval_marks.yaml's Gordium: Project work; interior_of): every test
# above reads the Building Code's answers as worked. Left unstated, or stated work on an existing building, no pass of
# the Building Code's stands alone (design_checker/existing_work.py)

PASSES = {"general.bc_1007_1_1_remoteness", "general.bc_1007_1_1_space_remoteness",
          "general.bc_1007_1_2_space_three_or_more", "general.bc_1006_2_1_1_three_or_more_exits",
          "general.bc_1020_5_dead_end_other_groups", "general.bc_1010_1_1_door_height", "general.bc_1010_2_8_panic_hardware",
          # 1003.2 (2026-12-01): every room's and the corridor's 9 ft ceiling, 108 in, at least 90 in
          "general.bc_1003_2_ceiling_height", "general.bc_1003_2_ceiling_height_corridors",
          # GOD-129: no accessory occupancy on either story (expected.yaml)
          "general.bc_508_2_3_accessory_area"}


def test_stated_a_new_building_the_hand_worked_passes_stand(got, expected):
    assert build.interior_of()["building"]["existing_building_work"] is False
    assert {k for k, v in expected["results"].items() if v == "pass"} == PASSES
    assert all(got["results"][k] == "pass" for k in PASSES)
    assert not [i for i in got["items"] if i["id"].startswith("existing_building.")]


def test_not_stated_no_pass_stands_alone_fails_stand_and_one_line_asks(routes, got):
    unsaid = _work(routes)
    asked = [i for i in unsaid["items"] if i["id"].startswith("existing_building.question")]
    assert len(asked) == 1 and asked[0]["status"] == present.REVIEW and "rules turned to needs review" in asked[0]["reason"]
    assert all(unsaid["results"][k] == "needs_review" for k in PASSES)
    assert {k for k, v in unsaid["results"].items() if v == "fail"} == {k for k, v in got["results"].items() if v == "fail"}
    assert {k: v for k, v in unsaid["results"].items() if k not in PASSES} ==         {k: v for k, v in got["results"].items() if k not in PASSES}          # nothing else moves


def test_stated_work_on_an_existing_building_no_answer_of_the_building_codes_stands(routes):
    old = _work(routes, existing_building_work=True, existing_building_method="work_area")
    assert not {"pass", "fail"} & set(old["results"].values())
    governs = [i for i in old["items"] if i["id"].startswith("existing_building.governs")]
    assert len(governs) == 1 and "Part 1227" in governs[0]["reason"]


def test_a_guarded_row_asks_the_setup_question_through_a_real_check(routes):
    """Review round 1 (skeptic 1, the cold reviewer): the guard's cause, set on the rows after the panel had read
    them, never reached an item. Through egress.check: not stated, every turned row and the question line ask one
    question on Project Information (ui_data's ask: a mark on building.existing_building_work, which the pane counts
    as a question for the architect, never a person's check), its reason never ending in "complies" and its how far
    off said for a row in review; stated existing, a person's check by hand."""
    from design_checker import panel_data, ui_data
    unsaid = _work(routes)
    turned = [i for i in unsaid["items"] if i.get("rule") in PASSES and i["status"] == present.REVIEW]
    asked = [i for i in unsaid["items"] if i["id"].startswith("existing_building.question")]
    assert len(turned) >= len(PASSES) and len(asked) == 1
    for i in turned + asked:
        [c] = i["causes"]
        assert c["kind"] == panel_data.MARK and c["field"] == "building.existing_building_work", i["id"]
        [a] = ui_data.asks_of(i, {"rule_kinds": {}})
        assert a["kind"] == ui_data.MARK and a["field"] == "building.existing_building_work", i["id"]
        assert not i["reason"].endswith("complies") and not (i.get("how_far") or "").endswith("to spare"), i["id"]
    old = _work(routes, existing_building_work=True)
    for i in [i for i in old["items"] if i.get("rule") in PASSES]:
        assert [c["kind"] for c in i["causes"]] == [panel_data.CONFIRM], i["id"]
        [a] = ui_data.asks_of(i, {"rule_kinds": {}})
        assert a["kind"] == ui_data.CONFIRM, i["id"]          # "confirm against the code", never "from you"
