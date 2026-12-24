"""GOD-206 through the check: Ithaca's height and stories rules never pass on spot grades not stated as finished
(Revit's plain "Spot grades": grade_from spot, no grade_is). §325-3B measures height from the grade plane, "the average
of finished ground level" (model_measurement/tests/test_unstated_grade.py has the law and the measuring's cases)."""

import sys

import pytest

from design_checker.check import _envelope_facts, check_site
from rule_format.rulebook import REPO

sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
from test_measure import FACTS, RECT, box  # noqa: E402

CITY = "regulations/jurisdictions/new_york/ithaca_city"
SPOTS = [[22, 24, 0], [36, 45, 0], [22, 66, 0], [9, 45, 0]]          # 1 ft outside each wall of the box below
GROUND = {**FACTS, "jurisdiction": CITY, "zone": "R-1b", "grade_points": SPOTS, "ground_is_flat": None,
          "grade_elevation": None}


def _errors(tall, **ground):
    site = {"units": "ft", "lot": RECT, "buildings": [box(10, 25, 35, 65, 0, tall)], "problems": []}
    rows = check_site(site, {**GROUND, **ground})["rows"]
    return {r["Rule id"]: r["Error"] for r in rows if r["Rule id"] in ("R-1b.height", "R-1b.stories")}


@pytest.mark.parametrize("tall", [20, 30, 34])
def test_a_house_under_the_limit_on_plain_spot_grades_needs_review_never_a_pass(tall):
    """The issue's example (a 30 ft box passed) and two more under R-1b's 35 ft."""
    assert _errors(tall, grade_from="spot") == {"R-1b.height": "NEEDS REVIEW", "R-1b.stories": "NEEDS REVIEW"}
    assert _errors(tall, grade_from="finished_spots") == {"R-1b.height": "PASS", "R-1b.stories": "PASS"}


def test_a_house_over_the_limit_on_plain_spot_grades_needs_review_too():
    """40 ft over spots as they are: the finished ground may be higher (fill), so even a fail isn't certain."""
    assert _errors(40, grade_from="spot")["R-1b.height"] == "NEEDS REVIEW"
    assert _errors(40, grade_from="finished_spots")["R-1b.height"] == "FAIL"


def test_no_height_plane_is_drawn_from_spots_not_stated_finished():
    site = {"units": "ft", "lot": RECT, "buildings": [box(10, 25, 35, 65)], "problems": []}
    assert _envelope_facts(site, {**GROUND, "grade_from": "spot"})["ground_is_flat"] is None
    assert _envelope_facts(site, {**GROUND, "grade_from": "finished_spots"})["ground_is_flat"] is True
