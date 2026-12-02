"""Rooms not read never make a rule "not applicable (no spaces)" (the live eval, 2026-12-01: 422 Auburn, a brewery
drawn with no Room elements, and Europa, whose Rooms the reader didn't take, showed every rule over the building's
spaces and corridors as not applicable, so a model failing them showed nothing). The four-unit apartment, as the
Revit reader reads it, checked end to end with its rooms taken away three ways: none sent (the host's words for why:
none drawn, or every one in another phase), none drawn on Level 2, and one room on no story read. Every rule over
spaces or corridors needs review, in words naming the cause, and reaches the results; none is not applicable. Its
rooms all drawn, the apartment's own answers stand (four_unit_apartment/), and its not-applicable space rules stay
where the model shows it (no room of that kind)."""

import copy
import sys

import pytest

from design_checker import egress
from model_measurement.routes import AS_CORRIDOR
from model_measurement.routes.stops import Stop
from rule_format.rulebook import REPO, Context

sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
import make_ny_build_data as build  # noqa: E402

VALUES = {"use": "multiple_family", "dwelling_units": 4}
ALLOWED = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/ithaca_city").allowed()
FLAT = {"flat": 0.0}
NONE_DRAWN = "no Rooms are drawn in the model"     # the Revit reader's words (InteriorReader.NoRoomsSent)
PHASE = ("No room is in the phase Gordium checks, \"New Construction\" (the last): the model's 12 Rooms are in "
         "\"Existing\"")
OVER = ("space", "corridor")


@pytest.fixture(scope="module")
def laws():
    return egress.laws("regulations/jurisdictions/new_york/ithaca_city")


def _check(laws, desc):
    return egress.check(laws, desc, VALUES, ALLOWED, ground=FLAT)


def _over_rooms(laws) -> set:
    """Every rule id of a law that checks the building, written for each space or corridor."""
    return {r["id"] for law in laws["laws"] for r in law["rules"]
            if isinstance(r, dict) and r.get("for_each") in OVER}


def _rows(got, ids):
    return [r for r in got["rows"] if r["rule"] in ids]


@pytest.mark.parametrize("words", [NONE_DRAWN, PHASE])
def test_no_room_sent_every_space_and_corridor_rule_needs_review_in_the_hosts_words(laws, words):
    desc = build.interior_of()
    del desc["rooms"]
    desc["rooms_not_read"] = [words]
    got = _check(laws, desc)
    ids = _over_rooms(laws)
    rows = _rows(got, ids)
    ran = {r["rule"] for r in rows}
    assert len(ran) > 40                                   # every Building Code rule over spaces and corridors ran
    assert [r for r in rows if r["outcome"] == "not_applicable"] == []
    said = words[0].lower() + words[1:]                    # inside the sentence ("no room is in the phase...")
    assert {r["rule"] for r in rows if said in (r.get("reason") or "")} == ran
    for rid in ran:                                        # each reaches the results (never hidden as not applicable)
        assert got["results"][next(k for k in got["results"] if k.startswith(rid))] == "needs_review"
    shown = {i.get("rule") for i in got["items"]}
    assert {rid for rid in ran} <= {s for s in shown if isinstance(s, str)} | \
        {s.split("@")[0] for s in shown if isinstance(s, str)}


def test_no_room_on_level_2_keeps_every_space_and_corridor_rule_open_naming_the_story(laws):
    desc = build.interior_of()
    level2 = next(lv for lv in desc["levels"] if lv["name"] == "Level 2")
    desc["rooms"] = [r for r in desc["rooms"] if r.get("level") != level2["id"]]
    desc["doors"] = [d for d in desc["doors"] if d.get("level") != level2["id"]]
    got = _check(laws, desc)
    rows = _rows(got, _over_rooms(laws))
    said = "no room is drawn on Level 2, so its spaces and corridors aren't known"
    open_ = {r["rule"] for r in rows if r["outcome"] == "needs_review" and said in (r.get("reason") or "")}
    assert open_ == {r["rule"] for r in rows}             # every one of them, Level 1's rooms read as before
    for r in rows:
        if r["outcome"] == "not_applicable":               # only a room of Level 1 the rule doesn't reach
            assert r["id"] is not None, r
    story = next(s for s in got["interior"]["parts"]["story"] if s["id"] == level2["id"])
    for m in ("story_occupant_load", "story_dwelling_units", "story_accessory_area", "egress_travel_distance"):
        assert m not in story["measures"], m             # never 0 people, 0 units or 0 sq ft on a story unread
    # its load's reason is the story's own words, never a room's (review round 1: "a room on the story has no
    # occupant load worked out (Level 2)" named the story as a room)
    assert story["not_measured"]["story_occupant_load"] == Stop("unread_story", name="Level 2").reason
    unread = next(p for p in got["interior"]["parts"]["space"] if p["id"] == f"{level2['id']} (no rooms)")
    assert unread["not_measured"]["space_occupant_load"] == Stop("unread_story", name="Level 2").reason


def test_a_room_on_no_story_read_keeps_the_rules_open_for_it(laws):
    desc = build.interior_of()
    lost = copy.deepcopy(next(r for r in desc["rooms"] if r.get("use") == "corridor"))
    lost.update(id="lost-hall", name="Hall 9", level="no-such-level")
    desc["rooms"].append(lost)
    got = _check(laws, desc)
    width = [r for r in got["rows"] if r["rule"] == "general.bc_table_1020_3_corridor_width"]
    assert any(r["outcome"] == "needs_review" and (r.get("reason") or "").startswith("the room Hall 9 isn't on any "
                                                                                       "story read")
               for r in width)
    assert got["results"][next(k for k in got["results"] if k.startswith("general.bc_table_1020_3_corridor_width"))] \
        == "needs_review"


def test_rooms_all_drawn_no_part_is_unread(laws):
    got = egress.measure_routes(build.interior_of(), ground=FLAT)
    assert not [p for k in OVER for p in got["parts"][k] if "unread" in p]
    assert not [p for p in got["parts"]["corridor"] if p["id"].endswith(AS_CORRIDOR) and "unread" in p]
