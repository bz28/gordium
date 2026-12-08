"""Same design, same rulebook, same answer, on every computer (principle 3): Europa's zoning (the permit-model
eval's bug 6, PR #391).

Europa (365 Connecticut St) is a real permit model read in Revit 2027; each request here is what the add-in sent the
checker (test_data/permit_models/365_connecticut/revit_request_<pass>.json). Its zoning used to differ by computer:
on Linux the check answered (lot coverage does not comply), on Windows every zoning row needed review, "the drawing's
geometry couldn't be worked out (TopologyException)". The numbers were the same on both and so was GEOS (3.13.1, in
shapely 2.1.2), and every union up to the failing one had byte-identical input; GEOS's floating-point union (its
Windows and Linux builds are separate binaries) failed on Windows only, on one solid's walls seen edge-on. The
closed-solid test now works on a fixed grid (model_measurement measure.GRID, a millionth of a foot).

This runs on Linux and on Windows in CI. Each pass is pinned to the one answer both give: the zoning summary, every
zoning row's status, the lot area as drawn, and no geometry error anywhere. The zone is an Ithaca stand-in (Buffalo
has no zoning in Gordium), but the code is the same for every Ithaca lot."""

import json
from pathlib import Path

import pytest

from design_checker.__main__ import answer

REPO = Path(__file__).resolve().parents[3]
EUROPA = REPO / "test_data/permit_models/365_connecticut"
REVIEW = "needs_review"
# the buildings that reach past the lot line (lot coverage's "does not comply"), as Revit names them
PAST_THE_LOT = ["b1e3b6b4-6e7c-4082-afae-65257b9ee898-0004b72b", "7991584a-04aa-42ea-b24a-3f00c557165e-0004bc15",
                "3846447f-81cf-4399-b9c5-0dce42d44d15-000616ee", "3846447f-81cf-4399-b9c5-0dce42d44d15-000616ef"]
ROWS = {"lot_width", "stories", "height", "side_yards", "rear_yard", "yard_projections", "accessory_buildings",
        "transition_yards", "stream_setback", "yards_not_shared", "accessory_dwelling_unit", "parking", "loading"}
EXPECTED = {
    "as_received": {
        "summary": "1 does not comply · 19 need review · 1 not checked in this release · 3 use details to answer",
        "rows": {**dict.fromkeys(ROWS | {"use", "lot_area", "lot_area_hotel_motel", "occupancy_one_family",
                                         "occupancy_two_family", "home_occupation_size", "motel_standards"}, REVIEW),
                 "lot_coverage": "does_not_comply"}},
    "after_setup": {
        "summary": "1 does not comply · 15 need review · 2 comply · 1 not checked in this release",
        "rows": {**dict.fromkeys(ROWS, REVIEW), "use": "complies", "lot_area": "complies",
                 "lot_coverage": "does_not_comply"}},
}


@pytest.fixture(scope="module", params=sorted(EXPECTED))
def replayed(request):
    sent = json.loads((EUROPA / f"revit_request_{request.param}.json").read_text(encoding="utf-8"))
    got = answer(sent)
    assert got["ok"] is True, json.dumps(got)[:2000]
    return request.param, got["result"]


def test_europa_s_zoning_is_one_answer_on_every_computer(replayed):
    which, result = replayed
    want = EXPECTED[which]
    zoning = next(s for s in result["view"]["sections"] if s["key"] == "zoning")
    assert zoning["summary"] == want["summary"]
    rows = {i["rule"].split(".", 1)[1]: i["status"] for i in result["view"]["items"]
            if i.get("check_set") == "zoning" and i.get("rule")}       # zoning's rules (its not-checked-yet lines too are zoning's)
    assert rows == want["rows"]
    coverage = next(i for i in result["view"]["items"] if i["rule"] == "B-2a.lot_coverage")
    assert all(f'"{b}" is not entirely on the lot' in coverage["reason"] for b in PAST_THE_LOT), coverage["reason"]


def test_no_geometry_error_and_the_lot_is_measured_as_drawn(replayed):
    """The geometry is worked out (no measurement carries the geometry error the whole check fell back to on
    Windows), and the lot's area is the drawn outline's: the new grid decides only whether a solid is closed, so it
    never moves the lot area or a yard (11,609.225 sf, the 99.65 by 116.5 ft rectangle drawn)."""
    _, result = replayed
    measured = result["measurements"]
    assert not [k for k, m in measured.items() if m.get("geometry_error")]
    assert not [k for k, m in measured.items() if "couldn't be worked out" in (m.get("reason") or "")]
    assert not result["envelope"]["notes"] or all("worked out" not in n for n in result["envelope"]["notes"])
    assert [r["value"] for r in measured["lot_area"]["readings"]] == [pytest.approx(11609.225, abs=1e-6)]
