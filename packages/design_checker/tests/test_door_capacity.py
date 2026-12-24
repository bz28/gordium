"""1005.3.2 for doors (GOD-107): each door's clear width against 0.2 in (0.15 with exception 1's facts stated) for the
most occupants it may serve (never failed: a short door needs review), on the twelve-unit test building's Revit request
(test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment). It complies only at the door's most; with the
model's readings of none not yet confirmed, its rows need review (no door's load is worked out until they are). The
request as sent carries the architect's own Yes for each (no ramps, alternating tread devices or ship's ladders), so
the unconfirmed case takes them off. Plain code, no AI."""

from __future__ import annotations

import copy
import json
from pathlib import Path

import pytest

from design_checker.__main__ import answer

REPO = Path(__file__).resolve().parents[3]
SITE = REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment"
RULE = "general.bc_1005_3_2_other_components"
FT = 12.0       # inches in a foot: the request gives clear widths in feet
# the confirmations C2 offers the architect (the model's readings of none), as an eval assumption standing in for
# the architect's clicks
NONE_KINDS = ("ramp", "alternating_tread_device", "ships_ladder")


def _request():
    return json.loads((SITE / "revit_check_site_request.json").read_text(encoding="utf-8"))


def _confirmed(req):
    req = copy.deepcopy(req)
    req["interior"]["has_none"] = [{"kind": k, "source": "eval assumption: the architect's click"} for k in NONE_KINDS]
    return req


def _unconfirmed(req):
    """The request with the readings of none for the kinds a door's load waits on taken off (the architect hasn't
    confirmed them yet): every other statement stays as sent."""
    req = copy.deepcopy(req)
    req["interior"]["has_none"] = [h for h in req["interior"].get("has_none") or [] if h.get("kind") not in NONE_KINDS]
    return req


def _egress(req):
    got = answer(req)
    assert got["ok"], got.get("error")
    return got["result"]["egress"]


def _rows(eg):
    return {r["name"]: r for r in eg["rows"] if r["rule"] == RULE}


def _most(eg):
    """{door name: the most occupants it may serve, or None where not worked out}."""
    out = {}
    for p in eg["interior"]["parts"]["means_of_egress_door"]:
        readings = (p.get("readings") or {}).get("moe_door_occupant_load")
        vals = [r["value"] for r in readings] if readings else [p["measures"].get("moe_door_occupant_load")]
        out[p["name"]] = None if any(v is None for v in vals) else max(vals)
    return out


@pytest.fixture(scope="module")
def unconfirmed():
    return _egress(_unconfirmed(_request()))


@pytest.fixture(scope="module")
def confirmed():
    return _egress(_confirmed(_request()))


def test_unconfirmed_no_door_passes_with_its_load_not_worked_out(unconfirmed):
    # the request as sent states each of these kinds' none itself: the case tests nothing unless they're taken off
    assert {h["kind"] for h in _request()["interior"]["has_none"]} >= set(NONE_KINDS)
    rows = _rows(unconfirmed)
    assert len(rows) == 60
    assert {r["outcome"] for r in rows.values()} == {"needs_review"}
    assert unconfirmed["results"][RULE] == "needs_review"


def test_once_ruled_out_every_door_complies_and_only_with_room_for_its_most(confirmed):
    rows, most = _rows(confirmed), _most(confirmed)
    assert confirmed["results"][RULE] == "pass"
    assert {r["outcome"] for r in rows.values()} == {"pass"}
    for p in confirmed["interior"]["parts"]["means_of_egress_door"]:
        # never a pass where the most isn't known, and each passes at 0.2 in for its most (no 0.15: the building states
        # no voice/alarm system)
        assert most[p["name"]] is not None, p["name"]
        assert p["measures"]["moe_door_clear_width"] >= most[p["name"]] * 0.2, p["name"]
    # the stair doors carry the stories above (1005.3.1, 1004.2.3): their most is more than their own story gives
    assert max(most.values()) > 60


def test_a_door_narrower_than_its_most_needs_review_and_never_fails_on_a_least_of_none(confirmed):
    """D22 (Stair 1's door out) narrowed to 10 in: under 0.2 in for its most (63 occupants: 12.6 in), but its least is
    none (another story's occupants may all leave by another way), so it is never shown short: review, never a pass."""
    req = _confirmed(_request())
    for d in req["interior"]["doors"]:
        if "(D22)" in d["name"]:
            d["stated_clear"]["width"] = 10 / FT
    eg = _egress(req)
    row = next(r for n, r in _rows(eg).items() if "(D22)" in n)
    assert _most(eg)[row["name"]] * 0.2 > 10
    assert row["outcome"] == "needs_review"
    assert eg["results"][RULE] == "needs_review"
