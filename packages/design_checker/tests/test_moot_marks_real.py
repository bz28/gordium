"""On the add-in's real recordings, a blank escape-opening or exit-door mark set aside where the law makes it moot
(model_measurement/interior/moot.py) gives exactly the parts an architect's No gives: never a part fewer than No would
leave, never a part more. So no row can come out kinder than with the mark answered No (the labelling decision,
2026-12-05). Expected values: the same measuring run with every mark answered by hand, not the code under test."""

import copy
import json
from pathlib import Path

import pytest

from design_checker import egress
from model_measurement.interior import has_none, measure, moot

REPO = Path(__file__).resolve().parents[3]
SITES = REPO / "test_data/test_sites/new_york/ithaca_city"
REQUESTS = {
    "four_unit": SITES / "four_unit_apartment/revit_check_site_request.json",
    "twelve_unit": SITES / "twelve_unit_apartment/revit_check_site_request.json",
    "288_linwood": REPO / "test_data/permit_models/288_linwood_ave/revit_request_after_setup.json",
}


def interior(name):
    return json.loads(REQUESTS[name].read_text(encoding="utf-8"))["interior"]


def split(desc, items, kind):
    """(the moot items, the others) among the blank ones, as the measuring decides."""
    scope = moot.Scope(desc, desc, has_none.read(desc)[0])
    blank = [i for i in items if isinstance(i, dict) and i.get(kind[1]) is None]
    gone = [i for i in blank if moot.why_moot(kind[0], i, scope)]
    return gone, [i for i in blank if i not in gone]


ESCAPE = ("emergency_escape_opening", "escape")
EXIT = ("egress_door", "exit")


@pytest.mark.parametrize("name", sorted(REQUESTS))
def test_the_building_codes_escape_openings_with_moot_marks_set_aside_are_those_answered_no(name):
    desc = interior(name)
    gone, asked = split(desc, desc["openings"], ESCAPE)
    assert gone, "the recording has a door between two rooms"
    for o in asked:                                    # the architect answers what is still asked (No)
        o["escape"] = False
    answered = copy.deepcopy(desc)
    for o in answered["openings"]:
        if o.get("escape") is None:
            o["escape"] = False                        # and, on main, every moot one too
    got, want = egress._escape_openings(desc), egress._escape_openings(answered)
    # the escape openings and sleeping rooms; the 1015.8 windows read the mark apart (windows.py, untouched here): a
    # blank mark there is left unmeasured, as on main, never read as No
    for kind in egress.BUILDING_ESCAPE_KINDS:
        assert got["parts"][kind] == want["parts"][kind], kind
    assert got["parts"]["emergency_escape_opening"] is not None


@pytest.mark.parametrize("name", sorted(REQUESTS))
def test_an_answer_yes_on_a_moot_opening_reaches_no_sleeping_room(name):
    # answered Yes instead (against the law), the openings set aside would be parts of their own, but never within a
    # sleeping room: every sleeping room's own measures are the same
    desc = interior(name)
    gone, asked = split(desc, desc["openings"], ESCAPE)
    for o in asked:
        o["escape"] = False
    yes = copy.deepcopy(desc)
    for o in yes["openings"]:
        if o.get("escape") is None:
            o["escape"] = True
    got, other = egress._escape_openings(desc)["parts"], egress._escape_openings(yes)["parts"]
    assert got["sleeping_room"] == other["sleeping_room"]
    rooms = {p["id"] for p in got["sleeping_room"] or []}
    extra = [p for p in other["emergency_escape_opening"] or [] if p not in (got["emergency_escape_opening"] or [])]
    assert not [p for p in extra if p.get("within") in rooms]


@pytest.mark.parametrize("name", sorted(REQUESTS))
def test_the_house_exit_doors_with_moot_marks_set_aside_are_those_answered_no(name):
    desc = interior(name)
    gone, asked = split(desc, desc["doors"], EXIT)
    assert gone
    for d in asked:
        d["exit"] = False
    asked[0]["exit"] = True                            # one door to the outside marked the exit
    answered = copy.deepcopy(desc)
    for d in answered["doors"]:
        if d.get("exit") is None:
            d["exit"] = False
    got, want = measure(desc)["parts"]["egress_door"], measure(answered)["parts"]["egress_door"]
    assert got == want and [p["id"] for p in got] == [asked[0]["id"]]


def test_the_house_checks_answer_with_a_door_set_aside_is_the_answer_with_it_answered_no():
    # the check's own answer, not only the parts: a blank interior door set aside adds no row (no "marked as an escape
    # opening but isn't checked" to check by hand), exactly as the architect's No (review round 1)
    import sys
    sys.path.insert(0, str(Path(__file__).parent))
    import test_egress as t
    from design_checker.check import check_site

    def answer(marks):
        house = t.ranch()
        door = next(d for d in house["doors"] if d["id"] == "d2")
        door.pop("exit", None)
        door.update(between_rooms=["bed1", "living"], **marks.get("exit", {}))
        house["openings"].append({"id": "d2", "name": "Door 2", "operation": "side_hinged_door",
                                  "between_rooms": ["bed1", "living"], **marks.get("escape", {})})
        items = t.law_items(check_site(t.SITE, dict(t.FACTS), interior=house))
        # the set-aside items (shown, never counted: the labelling eval, 2026-12-06) apart; every other row as No gives
        moot = [i for i in items if ".set_aside." in str(i.get("id"))]
        rows = sorted((i.get("rule") or i.get("id"), i.get("status"), i.get("why")) for i in items if i not in moot)
        return rows, moot

    blank, moot = answer({})
    answered, none = answer({"exit": {"exit": False}, "escape": {"escape": False}})
    assert blank == answered and none == []
    assert not [r for r in blank if "is marked as an escape opening" in str(r[2])]
    # each set-aside mark reaches the architect, with why, and counts toward nothing (status not applicable)
    assert sorted(i["set_aside"]["kind"] for i in moot) == ["egress_door", "emergency_escape_opening"]
    assert all(i["status"] == "not_applicable" for i in moot)
    exit_item = next(i for i in moot if i["set_aside"]["kind"] == "egress_door")
    assert exit_item["name"].startswith("1 door not asked as the exit door")
    assert "Back door: left blank, and not needed: it is between two rooms" in exit_item["reason"]
    assert "the required egress door opens to the outside (R318.1, R318.2)" in exit_item["reason"]


@pytest.mark.parametrize("name", sorted(REQUESTS))
def test_on_the_real_recordings_every_set_aside_mark_reaches_the_answer_with_why(name):
    # the labelling eval (2026-12-06): the measuring's set-aside list reached no one. Now the Building Code's check of
    # each recording lists every opening whose escape mark it set aside, by name and why, in one not-applicable item
    desc = interior(name)
    gone, asked = split(desc, desc["openings"], ESCAPE)
    for o in asked:                                    # the architect answers what is still asked (No)
        o["escape"] = False
    items = egress._moot_items({"short": "BCNYS", "title": "t", "key": "k",
                                "rules": [{"for_each": "emergency_escape_opening"}]},
                               egress._escape_openings(desc)["set_aside"])
    assert len(items) == 1 and items[0]["status"] == "not_applicable"
    assert [e["id"] for e in items[0]["set_aside"]["elements"]] == [o["id"] for o in gone]
    assert all(f"{e['name']}: left blank, and not needed" in items[0]["reason"] for e in items[0]["set_aside"]["elements"])


def test_every_door_set_aside_leaves_r318_2_in_review_never_a_fail():
    # review round 2: every door between two rooms, each blank: the doors are unread, so R318.2 needs review (an
    # architect's No to each would fail it: the one exception, towards review)
    import sys
    sys.path.insert(0, str(Path(__file__).parent))
    import test_egress as t
    from design_checker.check import check_site
    house = t.ranch()
    for d in house["doors"]:
        d.pop("exit", None)
        d["between_rooms"] = ["bed1", "living"]
    items = t.law_items(check_site(t.SITE, dict(t.FACTS), interior=house))
    r318 = [i for i in items if i.get("rule") == "general.r318_2_egress_door_per_dwelling_unit"]
    assert r318 and all(i["status"] == "needs_review" for i in r318)
    assert any("every one drawn is between two rooms" in repr(i) for i in items)


def test_one_opening_set_aside_is_named_in_the_singular():
    # review of the labelling eval's fixes (2026-12-06): one opening read "1 window or door not asked as escape openings"
    law = {"short": "RCNYS", "title": "t", "key": "k", "rules": [{"for_each": "emergency_escape_opening"}]}
    one = [{"kind": "emergency_escape_opening", "id": "w", "name": "Window W1", "why": "left blank, and not needed"}]
    assert egress._moot_items(law, one)[0]["name"].startswith("1 window or door not asked as an escape opening: ")
    two = one + [dict(one[0], id="w2", name="Window W2")]
    assert egress._moot_items(law, two)[0]["name"].startswith("2 windows and doors not asked as escape openings: ")
