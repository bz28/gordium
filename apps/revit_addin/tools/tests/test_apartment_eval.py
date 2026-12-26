"""The Building Code eval's marks file (test_data/test_sites/new_york/ithaca_city/four_unit_apartment/eval_marks.yaml)
says exactly what apartment.yaml says, for the rooms and doors the build data places: so the model checked in Revit
is the interior the Python eval checks (design_checker/tests/four_unit_apartment/)."""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

import yaml

TOOLS = Path(__file__).resolve().parents[1]
REPO = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(TOOLS))
sys.path.insert(0, str(TOOLS / "evals"))

import eval_marks_request as marks_tool  # noqa: E402
import make_ny_build_data as build  # noqa: E402

FOLDER = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment"
MARKS_CS = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
PROJECT_MARKS = set(re.findall(r'"(Gordium: [^"]+)", new\("[0-9a-f-]+"\)', MARKS_CS))


def load(name):
    return yaml.safe_load((FOLDER / name).read_text(encoding="utf-8"))


def test_every_room_is_marked_as_the_building_says():
    marks, data, source = load("eval_marks.yaml"), json.loads((FOLDER / "revit_build_data.json").read_text("utf-8")), \
        load("apartment.yaml")
    by_id = {r["id"]: r for r in source["rooms"]}
    assert [m["number"] for m in marks["rooms"]] == [r["number"] for r in data["rooms"]]
    for m, r in zip(marks["rooms"], data["rooms"]):
        want = by_id[r["house_id"][2:]]
        assert (m["name"], m["use"], m["lockable"], m["pass_through"]) == \
            (r["name"], want["use"], want["lockable"], want["pass_through"])
    made = marks_tool.request(marks, "built.rvt", "marked.rvt")
    assert {e["mark"] for e in made["marks"] if "room" in e} == {"Gordium: Sleeping room", "Gordium: Use",
                                                                 "Gordium: Can be locked", "Gordium: Pass through",
                                                                 "Gordium: Function"}
    # each room's Table 1004.5 function as apartment.yaml states it (the Python eval's interior_of sends the same),
    # the add-in's word for it: a careful architect's (live eval 2026-12-25: without it 1006.2.1.1 needed review)
    words = dict(re.findall(r'\("([^"]+)", "([a-z_]+)"\)', MARKS_CS))
    for m, r in zip(marks["rooms"], data["rooms"]):
        want = by_id[r["house_id"][2:]].get("function")
        said = (m.get("marks") or {}).get("Gordium: Function")
        assert (words.get(said) if said else None) == want, m["number"]


def test_the_exits_are_the_stair_enclosure_doors_and_their_doors_out():
    """The enclosures' doors, and (Revit only: it can't state the flat ground the Python eval derives them from) the
    stairs' doors out on Level 1, apartment.yaml's discharge doors."""
    marks, data = load("eval_marks.yaml"), json.loads((FOLDER / "revit_build_data.json").read_text("utf-8"))
    exits = {e["door"]: e["exit"] for e in marks["exits"]}
    number = {d["house_id"]: f"D{k:02d}" for k, d in enumerate(data["doors"], start=1)}
    enclosure = {n for h, n in number.items() if h[2:] in ("W", "E")}
    out = {n for h, n in number.items() if h[2:] in ("WO", "EO")}
    assert enclosure == {"D01", "D02", "D07", "D08"} and out == {"D05", "D06"}
    assert {d for d, w in exits.items() if w == "Exit stair enclosure"} == enclosure
    assert {d for d, w in exits.items() if w == "Exterior door at discharge"} == out
    assert set(exits) == enclosure | out
    interior = build.interior_of()
    assert sorted(d["id"] for d in interior["doors"] if "exit_kind" in d) == ["L1E", "L1W", "L2E", "L2W"]


def test_the_project_marks_are_the_add_ins_and_state_the_building_block():
    marks = load("eval_marks.yaml")
    given = {e["mark"]: e["value"] for e in marks["project_information"]}
    assert set(given) <= PROJECT_MARKS
    # the add-in's BuildingFacts reads these two into the building block apartment.yaml states
    assert [g.strip() for g in given["Gordium: Occupancy groups"].split(",")] == \
        load("apartment.yaml")["building"]["occupancy_groups"]
    assert given["Gordium: Sprinkler system"].lower() == load("apartment.yaml")["building"]["sprinkler_system"]
    # and Gordium: Project work (Marks.cs ProjectWorkWords: "New building" -> new, sent as false) is the new building
    # interior_of states, which the Python eval checks (the Existing Building Code plan, part b; review round 3)
    assert given["Gordium: Project work"] == "New building"
    assert build.interior_of()["building"]["existing_building_work"] is False
    assert marks_tool.check_request(marks, "m.rvt")["marks"]["Gordium: Stories"] == 2


def test_the_real_workers_answer_compares_as_worked_out(tmp_path):
    """The eval building's interior as the Revit reader reads it, sent as Check my project sends it (a stand-in site:
    no egress rule reads the outside), compared with expected.yaml by the comparison Ben runs on the Revit result."""
    import compare_check_result as compare
    from design_checker.__main__ import answer

    site = json.loads((REPO / "test_data/host_conformance/expected/01_box_house.site.json").read_text(encoding="utf-8"))
    facts = {"jurisdiction": "regulations/jurisdictions/new_york/ithaca_city", "zone": "R-3a",
             "use": "multiple_family", "lot_surveyed": False, "street_line": [[[0, 0], [60, 0]]],
             # the eval's ground (apartment.yaml: flat at 0), as the architect's Setup states it: each stair's door
             # out is derived from the model (#357), never marked by hand (merge train 2)
             "ground_is_flat": True, "grade_elevation": 0}
    got = answer({"id": 1, "cmd": "check_site", "protocol": "1.3", "site": site, "facts": facts,
                  "interior": build.interior_of()})
    assert got["ok"], got.get("error")
    (tmp_path / "a.json").write_text(json.dumps(got), encoding="utf-8")
    made = compare.compare_apartment(compare.result_of(tmp_path / "a.json"))
    assert made["ok"], made["summary"]
    # every rule of the Building Code's rulebook (read whole: one file per chapter), each worked out in expected.yaml,
    # counted from the rulebook itself, never a number a law PR edits by hand (it grew 74, 77, 88 ... 814 that way)
    from rule_format.rulebook import load as read_rulebook
    every = {r["id"] for r in read_rulebook(REPO / "regulations/jurisdictions/new_york/new_york_state_building/"
                                                   "5_building_code_rules/drafted/general.yaml")["rules"]}
    assert set(load("expected.yaml")["results"]) == every and len(every) >= 814
    assert made["summary"]["as_worked_out"] == len(every)
    # and a kinder verdict than the hand-work is named a false pass, never ok
    got["result"]["egress"]["results"]["general.bc_table_1006_3_4_1__r2_dwelling_units"] = "pass"
    (tmp_path / "b.json").write_text(json.dumps(got), encoding="utf-8")
    worse = compare.compare_apartment(compare.result_of(tmp_path / "b.json"))
    assert not worse["ok"] and worse["summary"]["false_passes"] == ["general.bc_table_1006_3_4_1__r2_dwelling_units"]


def test_every_door_has_its_types_clear_opening_stamped_as_the_description_reads_it():
    """The first Revit run (2026-11-22): no door type's clear opening was stamped, so the reader sent no door's plan
    (RouteReader: a route passes a door only through its type's confirmed clear width) and no story's routes were
    measured. Every door the build places is in a door_types entry, with the width the description reads."""
    marks, data = load("eval_marks.yaml"), json.loads((FOLDER / "revit_build_data.json").read_text("utf-8"))
    stamped = {d: t for t in marks["door_types"] for d in t["doors"]}
    assert set(stamped) == {f"D{k:02d}" for k in range(1, len(data["doors"]) + 1)}
    door = load("apartment.yaml")["door"]
    for k, d in enumerate(data["doors"], start=1):
        t = stamped[f"D{k:02d}"]
        assert (t["leaf_in"], t["clear_width_in"], t["clear_height_in"]) == \
            (d["width_in"], door["clear_width_in"], door["clear_height_in"])
    made = marks_tool.request(marks, "built.rvt", "marked.rvt")
    assert sum("clear" in e for e in made["marks"]) == len(data["doors"])
    assert all(d["plan"]["clear_width"] == d["stated_clear"]["width"] == door["clear_width_in"] / 12
               for d in build.interior_of()["doors"])
