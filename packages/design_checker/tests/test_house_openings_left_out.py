"""The escape openings the model may leave out, under the house code (GOD-217, as the Building Code's: GOD-214).

A model that doesn't say its openings are every window and door of the house (`openings_complete`) may leave an
escape window or door out (one on a closed workset, or in a Revit link not loaded), and that opening can carry the
escape mark (a shared parameter on the element, or "EERO" in its notes). Each R319 rule that holds every escape
opening (R319.2's sizes and sill, R319.2.4, R319.1's public way, R319.3, R319.4's area wells) therefore never passes
on the openings sent alone: the stand-in needs review in its own words. A rule that asks each room for one (R319.1's
"not less than one operable emergency escape and rescue opening", R319.6) gets no row for it: a hidden opening can
only add one to a room, never take its pass away. A room with none still fails (Ben's flat-ticks decision of
2026-12-20), its reason saying the model sent it none.

What is pinned (each test fails when the rule it names is undone):
- the ranch, every bedroom sent a window: no stand-in, whether or not its openings are stated complete;
- Bedroom 2 sent none, not stated complete: one stand-in within it; R319.2.3 needs review on it in its words (the
  reading to confirm), never passes; stated complete, none, and R319.2.3 passes on the windows sent;
- R319.1: no stand-in row; Bedroom 2 fails, its reason naming the model sent only where not stated complete;
- the rooms are chosen by the rules' shape (within, when_none), never their ids.
"""

import copy
import sys
from pathlib import Path

import pytest

from design_checker import egress, present
from design_checker.check import check_site
from model_measurement.interior import OPENINGS_LEFT_OUT, OPENINGS_LEFT_OUT_ROOM_WHY, openings_left_out_in
from rule_format import parts as part_rules

sys.path.insert(0, str(Path(__file__).parent))
import test_egress as t  # noqa: E402

EVERY_BEDROOM = "general.r319_1_sleeping_room_escape_opening_operable"
SILL = "general.r319_2_3_escape_opening_max_sill_height"
BED2 = f"{OPENINGS_LEFT_OUT} (bed2)"


def _house(complete, bed2_sent=True):
    house = t.ranch()
    house.pop("openings_complete", None)
    if complete:
        house["openings_complete"] = True
    if not bed2_sent:
        house["openings"] = [o for o in house["openings"] if o["room"] != "bed2"]
    return house


def _stand_ins(got, rule_id):
    return [i for i in t.rows_of(got, rule_id) if str((i.get("part") or {}).get("id", "")).startswith(OPENINGS_LEFT_OUT)]


@pytest.fixture(scope="module")
def checked():
    return {(c, s): check_site(t.SITE, dict(t.FACTS), interior=_house(c, s)) for c in (False, True) for s in (False, True)}


@pytest.mark.parametrize("complete", [False, True])
def test_every_bedroom_sent_a_window_gets_no_stand_in(checked, complete):
    got = checked[(complete, True)]
    assert _stand_ins(got, SILL) == []
    assert got["egress"]["results"][SILL] == "pass"


def test_a_bedroom_sent_none_never_passes_r319_2_on_the_windows_sent(checked):
    got = checked[(False, False)]
    rows = _stand_ins(got, SILL)
    assert [(i["part"]["id"], i["status"]) for i in rows] == [(BED2, present.REVIEW)]
    assert "Gordium's reading, to confirm" in rows[0]["reason"], rows[0]["reason"]
    assert got["egress"]["results"][SILL] == "needs_review"
    stated = checked[(True, False)]                      # stated complete: the windows sent are every one
    assert _stand_ins(stated, SILL) == [] and stated["egress"]["results"][SILL] == "pass"


@pytest.mark.parametrize("complete", [False, True])
def test_r319_1_gets_no_stand_in_and_bedroom_2_fails_saying_the_model_sent_it_none(checked, complete):
    got = checked[(complete, False)]
    assert _stand_ins(got, EVERY_BEDROOM) == []
    assert got["egress"]["results"][EVERY_BEDROOM] == "fail"           # Ben's 2026-12-20 decision, kept
    bed2 = [i for i in t.rows_of(got, EVERY_BEDROOM) if i["status"] == present.FAILS]
    assert len(bed2) == 1
    assert (part_rules.NONE_SENT in (bed2[0].get("reason") or "")) is (not complete), bed2[0].get("reason")
    bed1 = checked[(complete, True)]["egress"]["results"][EVERY_BEDROOM]
    assert bed1 != "fail"


def test_the_rooms_are_chosen_by_the_rules_shape_never_their_ids():
    parts = {"sleeping_room": [{"id": "b1"}, {"id": "b2"}], "basement": [{"id": "bs"}], "kitchen": [{"id": "k"}],
             "emergency_escape_opening": [{"id": "w", "within": "b1"}]}
    rules = [{"id": "any.one", "for_each": "emergency_escape_opening", "within": "sleeping_room", "when_none": "fail"},
             {"id": "any.two", "for_each": "emergency_escape_opening", "within": "basement",
              "when_none": "needs_review"},
             {"id": "any.three", "for_each": "emergency_escape_opening", "within": "kitchen",
              "when_none": "not_applicable"},
             {"id": "any.four", "for_each": "stair", "within": "kitchen", "when_none": "fail"}]
    got = egress._house_openings_left_out(rules, {"openings": [{"id": "w"}]}, copy.deepcopy(parts))
    assert [p["id"] for p in got] == ["w", f"{OPENINGS_LEFT_OUT} (b2)", f"{OPENINGS_LEFT_OUT} (bs)"]
    assert [p.get("within") for p in got[1:]] == ["b2", "bs"]
    assert egress._house_openings_left_out(rules, {"openings": [{"id": "w"}], "openings_complete": True},
                                           copy.deepcopy(parts)) == parts["emergency_escape_opening"]
    assert openings_left_out_in({"openings": []}, parts["sleeping_room"], []) == []   # the format's own "none"


def _rule(**k):
    return {"id": "x.rule", "kind": "rule", "title": "T", "for_each": "emergency_escape_opening",
            "check": "opening_sill_height <= 44", **k}


@pytest.mark.parametrize("when_none, stand_in_row", [("fail", False), ("needs_review", False),
                                                     ("not_applicable", True)])
@pytest.mark.parametrize("where", ["b2", None])
def test_a_rule_asking_each_room_for_one_gets_no_stand_in_row(when_none, stand_in_row, where):
    """where None: a stand-in within no room (the Building Code's shape): every room's none says the model sent it
    none (review round 1: that branch was never reached)."""
    why = OPENINGS_LEFT_OUT_ROOM_WHY.format(room="Bedroom 2", its="its")
    stand_in = {"id": BED2, "measures": {}, part_rules.LEFT_OUT: why, **({"within": where} if where else {})}
    parts = {"sleeping_room": [{"id": "b1", "name": "Bedroom 1"}, {"id": "b2", "name": "Bedroom 2"}],
             "emergency_escape_opening": [{"id": "w", "within": "b1", "measures": {"opening_sill_height": 40}},
                                          stand_in]}
    rows = part_rules.rows(_rule(within="sleeping_room", when_none=when_none), parts, {}, {})
    mine = [r for r in rows if r.get("id") == BED2]
    assert [r["outcome"] for r in mine] == (["needs_review"] if stand_in_row else [])
    assert [r["outcome"] for r in rows if r.get("id") == "w"] == ["pass"]
    none = [r for r in rows if r.get("none")]
    assert [r["outcome"] for r in none] == ([] if stand_in_row and where else [when_none])
    assert all((part_rules.NONE_SENT in r["reason"]) is (not stand_in_row) for r in none), none
    # a room with none beside one sent: its none names the model sent only where a stand-in may be in it
    bare = dict(parts, sleeping_room=parts["sleeping_room"] + [{"id": "b3", "name": "Bedroom 3"}])
    nones = {r["within"]["id"]: r["reason"] for r in part_rules.rows(_rule(within="sleeping_room", when_none=when_none),
                                                                     bare, {}, {}) if r.get("none")}
    if not stand_in_row:
        assert (part_rules.NONE_SENT in nones["b3"]) is (where is None), nones
    # a rule not within a room (R319.2): the stand-in's row, a review in its words
    flat = part_rules.rows(_rule(when_none="not_applicable"), parts, {}, {})
    assert [(r["id"], r["outcome"], r["reason"]) for r in flat if r.get("id") == BED2] == \
        [(BED2, "needs_review", why)]


def test_the_pane_asks_one_review_per_room_naming_no_element(checked):
    """As the Building Code's stand-in (GOD-214 review round 1): one person's review in its words per room, never a
    card per measure naming the stand-in as if it were a Revit element."""
    from design_checker import panel_data
    rows = _stand_ins(checked[(False, False)], SILL)
    assert [(c["kind"], c["key"], c["elements"]) for c in rows[0]["causes"]] == \
        [(panel_data.DECIDE, "drawing:openings_left_out:bed2", [])]
    assert rows[0]["causes"][0]["words"] == OPENINGS_LEFT_OUT_ROOM_WHY.format(room="Bedroom 2", its="its")
    # no rule's card names it as an element (round 2: BF103.2, a flag, did)
    every = [i for i in checked[(False, False)]["view"]["items"] if OPENINGS_LEFT_OUT in str((i.get("part") or {}).get("id"))]
    assert {i["rule"] for i in every} >= {SILL, "general.bf103_2_escape_opening_into_patio_cover_unenclosed"}
    assert all(c.get("elements") == [] for i in every for c in i.get("causes") or []), \
        [(i["rule"], c) for i in every for c in i.get("causes") or [] if c.get("elements")]


def test_the_houses_claims_of_none_speak_of_the_openings_left_out_too():
    """Review round 1: "no patio covers", "no deck, porch or cantilever over an escape opening" speak of every escape
    opening of the house, one the model leaves out too: the stand-in takes their measures (BF103.2 and R319.2.4 not
    applicable on it, as on the openings sent); every other rule still needs review on it."""
    claimed = [{"kind": "patio_cover", "source": "A-2"},
               {"kind": "deck_porch_or_cantilever_over_escape_opening", "source": "A-2"}]
    for stated in (False, True):
        house = _house(False, bed2_sent=False)
        if stated:
            house["has_none"] = claimed
        got = check_site(t.SITE, dict(t.FACTS), interior=house)
        res = got["egress"]["results"]
        for rid in ("general.bf103_2_escape_opening_into_patio_cover_unenclosed",
                    "general.r319_2_4_under_projection_openable_path"):
            assert res[rid] == ("not_applicable" if stated else "needs_review"), (rid, stated)
        assert res[SILL] == "needs_review"
