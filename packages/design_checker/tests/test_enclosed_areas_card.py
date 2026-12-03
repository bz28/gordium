"""Enclosed areas with no Room are one card (the enclosed-areas PR, 2026-12-02): the four-unit apartment, as the
Revit reader reads it, with three enclosed areas with no Room added on Level 2. They are checked as one space, one
corridor and one sleeping room that may be one for the story (model_measurement/interior/enclosed.py), every row about
them needs review (never a pass, never "none"), and each such row asks one thing, the same for every area: place a Room
in each, or tick the level (panel_data.ENCLOSED_KEY). One area alone is still its own part, with the same one card."""

import sys

import pytest

from design_checker import egress, panel_data, ui_data
from rule_format.rulebook import REPO, Context

sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
import make_ny_build_data as build  # noqa: E402

VALUES = {"use": "multiple_family", "dwelling_units": 4}
ALLOWED = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/ithaca_city").allowed()


@pytest.fixture(scope="module")
def laws():
    return egress.laws("regulations/jurisdictions/new_york/ithaca_city")


def _with_areas(n):
    desc = build.interior_of()
    level2 = next(lv for lv in desc["levels"] if lv["name"] == "Level 2")
    desc["unknown_spaces"] = [{"id": f"area-{k}", "name": f"An enclosed area on Level 2 has no Room ({k} sq ft)",
                               "level": level2["id"], "area_sq_ft": float(k)} for k in (2, 30, 140)[:n]]
    return desc, level2


def _check(laws, desc):
    return egress.check(laws, desc, VALUES, ALLOWED, ground={"flat": 0.0})


def _theirs(got, ids):
    return [r for r in got["rows"] if any(str(r.get("id") or "").startswith(i) for i in ids)]


def test_a_storys_areas_are_one_part_per_kind_every_row_needing_review_and_one_card(laws):
    desc, level2 = _with_areas(3)
    got = _check(laws, desc)
    together = f"{level2['id']} (enclosed areas)"
    rows = _theirs(got, [together])
    assert rows and {r["outcome"] for r in rows} <= {"needs_review", "not_applicable"}
    assert not [r for r in rows if r["outcome"] == "not_applicable" and r.get("none")]
    assert not _theirs(got, ["area-"])                       # never one part per area where they are together
    per_rule = {}
    for r in rows:
        per_rule.setdefault((r["rule"], r["part"]), []).append(r)
    assert all(len(v) == 1 for v in per_rule.values())       # one row per rule and kind for the story
    asks = {(a["kind"], a["key"]) for i in got["items"]
            if str((i.get("part") or {}).get("id") or "").startswith(together) and i.get("status") == "needs_review"
            for a in i.get("causes") or []}
    assert asks == {("fix_model", panel_data.ENCLOSED_KEY)}
    words = next(r["reason"] for r in rows if r["part"] == "space" and r["outcome"] == "needs_review")
    assert words.startswith("3 enclosed areas on Level 2 have no Room drawn in them (2 to 140 sq ft): any may be a space")
    assert "Gordium: No rooms on this level" in words


def test_one_area_alone_is_its_own_part_with_the_same_card(laws):
    desc, _ = _with_areas(1)
    got = _check(laws, desc)
    rows = _theirs(got, ["area-2"])
    assert rows and {r["outcome"] for r in rows} <= {"needs_review", "not_applicable"}
    asks = {(a["kind"], a["key"]) for i in got["items"] if str((i.get("part") or {}).get("id") or "").startswith("area-2")
            and i.get("status") == "needs_review" for a in i.get("causes") or []}
    assert asks == {("fix_model", panel_data.ENCLOSED_KEY)}


def test_the_answer_sends_the_areas_for_place_rooms_for_me_on_the_card_and_no_rule_reads_them(laws):
    """The card's "Place Rooms for me" (docs/decisions/2026-12-02_place_rooms_for_me.md): the answer's view lists each
    enclosed area with no Room once, with its level and size, so the add-in finds each again by its id, and names the
    card the button is on; with none, the view says nothing. Words only: no rule reads it (the goldens' rows are
    unchanged by it)."""
    desc, level2 = _with_areas(3)
    got = _check(laws, desc)
    want = [{"id": f"area-{k}", "level": level2["id"], "level_name": "Level 2", "area_sq_ft": float(k)} for k in (2, 30, 140)]
    assert got["place_rooms"] == {"areas": want}
    view = {"items": got["items"]}
    egress.add_to_view(view, got, "City of Ithaca")
    ui_data.place_rooms_cards(_asked(view))
    assert view["place_rooms"] == {"areas": want, "cards": [panel_data.ENCLOSED_KEY]}
    assert got["place_rooms"] == {"areas": want}                  # the view's own copy: the answer's left as it was
    plain = _check(laws, build.interior_of())
    assert plain["place_rooms"] is None
    view = {"items": []}
    egress.add_to_view(view, plain, "City of Ithaca")
    assert "place_rooms" not in view


def _asked(view):
    """The view's items with each cause as the ask ui_data makes of it (its key), as ui_data.add leaves them."""
    for i in view["items"]:
        i["asks"] = [{"key": c.get("key")} for c in i.get("causes") or []]
    return view


def test_where_no_room_is_read_every_level_is_offered_on_the_no_room_cards(laws):
    """No room read (the reader's rooms_not_read, as Auburn's Rooms all in an earlier phase): no area is sent, so the
    offer is every enclosed area of the model, found in Revit, on each "no room is read" card, never another."""
    desc = build.interior_of()
    desc.pop("rooms", None)
    desc["rooms_not_read"] = ["No room is in the phase Gordium checks, \"Project Completion\" (the last): the model's 21 "
                              "Rooms are in \"Existing\" (15), \"New Construction\" (6)"]
    got = _check(laws, desc)
    assert got["place_rooms"] == {"every_level": True}
    view = _asked({"items": got["items"]})
    egress.add_to_view(view, got, "City of Ithaca")
    _asked(view)
    ui_data.place_rooms_cards(view)
    cards = view["place_rooms"]["cards"]
    assert cards and all(k.startswith("reason:no room is read from this model (no room is in the phase") for k in cards)
    asked = {a["key"] for i in view["items"] for a in i.get("asks") or []}
    assert set(cards) == {k for k in asked if k.startswith("reason:no room is read from this model (")}
    # no card for it: no offer (a button needs a card)
    lone = {"items": [], "place_rooms": {"every_level": True}}
    ui_data.place_rooms_cards(lone)
    assert "place_rooms" not in lone


def test_the_offer_lists_each_area_once_and_only_what_the_host_gave():
    from model_measurement.interior import enclosed
    odd = {"unknown_spaces": [{"id": "a", "level": 7, "area_sq_ft": -1}, {"id": "a"}, {"id": 3}, "x",
                              {"id": "b", "level": "L9", "area_sq_ft": True}]}
    assert enclosed.to_place(odd) == {"areas": [{"id": "a"}, {"id": "b", "level": "L9", "level_name": "L9"}]}
    assert enclosed.to_place(None) is None and enclosed.to_place({"unknown_spaces": 3}) is None
    assert enclosed.to_place({"rooms_not_read": []}) is None
    assert enclosed.to_place({"rooms_not_read": ["x"], "unknown_spaces": [{"id": "a"}]}) == {"areas": [{"id": "a"}]}


def test_the_no_room_reasons_share_one_start_the_cards_are_found_by():
    assert ui_data._unread_prefix() == "reason:no room is read from this model ("
