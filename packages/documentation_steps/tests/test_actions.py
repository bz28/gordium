import json
import subprocess
import sys
from pathlib import Path

import pytest
from steps_model import read, room
from documentation_steps import actions, stage1, stated, tables


def apply(rd, action):
    got = actions.writes(rd, action)
    for w in got["writes"]:
        if w["element"] == "project":
            rd["building"][w["mark"]] = w["text"]
        else:
            next(r for r in rd["rooms"] if r["id"] == w["element"])[w["mark"]] = w["text"]
    return got


def test_a_walk_from_names_to_approved():
    rd = read(room("Office"), room("Hall"), room("Storage"))
    for i in [i for i in stage1.check(rd)["view"]["items"] if i["id"].startswith("use:")]:
        apply(rd, {"do": "use", "rooms": [i["room"]], "use": i["use"]})
    assert stage1.check(rd)["steps"]["1"]["done"]
    store = rd["rooms"][2]["id"]
    apply(rd, {"do": "fact", "key": "hazard_any", "value": "No", "rooms": [store]})
    apply(rd, {"do": "fact", "key": "accessory", "value": "Yes", "rooms": [store]})
    for i in [i for i in stage1.check(rd)["view"]["items"] if i["step"] == 2]:
        assert i["suggested"] == ["B"], i
        apply(rd, {"do": "group", "rooms": [i["room"]], "group": "B"})
    got = stage1.check(rd)
    assert got["steps"]["2"]["done"] and all(r["occupancy"] == "B" for r in rd["rooms"])
    assert set(got["steps"]) == {str(s["n"]) for stage in got["tree"] for s in stage["steps"] if s["live"]} == {"1", "2", "3", "4", "5", "6", "7"}      # no other step is said done


def test_taking_back_clears_only_what_was_written():
    r = room("Office", use="office", group="B", occupancy="Business (existing)")
    rd = read(r)
    got = apply(rd, {"do": "group", "rooms": [r["id"]], "group": None})
    assert [w["mark"] for w in got["writes"]] == ["group"]


def test_occupancy_the_architect_typed_is_never_written_over():
    typed, ours, blank = room("A", use="office", occupancy="Business (existing)"), room("B", use="office", group="M", occupancy="M"), room("C", use="office")
    rd = read(typed, ours, blank)
    got = apply(rd, {"do": "group", "rooms": [r["id"] for r in (typed, ours, blank)], "group": "B"})
    assert [(w["element"], w["text"]) for w in got["writes"] if w["mark"] == "occupancy"] == [(ours["id"], "B"), (blank["id"], "B")]


def test_a_space_that_changed_is_never_said_not_a_room():
    s = {"id": "area:L1:1,2:100", "level": "L1", "area_sf": 100.0, "at": [1.0, 2.0]}
    with pytest.raises(ValueError):
        actions.writes(read(spaces=[s]), {"do": "not_rooms", "spaces": [s["id"], "area:L1:1,2:90"]})


@pytest.mark.parametrize("action", [{"do": "erase"}, {"do": "use", "rooms": ["nope"], "use": "office"}, {"do": "use", "rooms": [], "use": "office"},
                                    {"do": "fact", "key": "seats", "value": "many", "rooms": []}, {"do": "fact", "key": "zz", "value": "1"}])
def test_refused(action):
    with pytest.raises(ValueError):
        actions.writes(read(room()), action)


def test_facts_read_back_strictly():
    assert stated.read("accessory=Yes; seats=12; seats2=1; stay=Over 30 days; grades=All", "room") == {"accessory": "Yes", "seats": 12}
    assert stated.read("seats=-4; accessory=yes", "room") == {}
    for k, f in tables.facts().items():
        for a in f.get("answers") or []:
            assert stated.read(stated.write({k: a}), f["scope"]) == {k: a}


def test_the_worker_answers_each_line_and_says_errors():
    lines = [json.dumps({"read": read(room("Café ½"))}), "not json", json.dumps({"read": {"format": "x"}})]
    out = subprocess.run([sys.executable, "-m", "documentation_steps", "serve"], input="\n".join(lines) + "\n", capture_output=True, text=True, encoding="utf-8",
                         cwd=Path(__file__).resolve().parents[1], check=True).stdout.splitlines()
    assert "view" in json.loads(out[0]) and "Café ½" in out[0]
    assert all("error" in json.loads(x) for x in out[1:])


def test_a_count_typed_and_the_click_after_it_are_both_kept():
    r = room("Dining", use="dining", area=600.0, facts="accessory=No")
    rd, ids = read(r), {"rooms": [r["id"]]}
    got = apply(rd, {"do": "several", "actions": [{"do": "fact", "key": "tenant_load", "value": "160", **ids}, {"do": "fact", "key": "accessory", "value": "Yes", **ids}]})
    assert stated.read(r["facts"], "room") == {"accessory": "Yes", "tenant_load": 160} and len(got["writes"]) == 1


def test_what_the_marks_hold_beside_answers_is_left_out():
    """Files answered on 2026-12-20 may hold "key.source=..." too: never read as an answer, gone at the next one."""
    text = "hazard_any=No; hazard_any.source=hazard_any=Yes"
    assert stated.read(text, "building") == {"hazard_any": "No"} and stated.write(stated.read(text, "building")) == "hazard_any=No"
