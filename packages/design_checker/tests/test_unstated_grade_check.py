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


def test_a_starting_house_drawn_on_plain_spot_grades_says_its_height_and_stories_wait():
    """Round 1: a house drawn on existing ground said its height and stories need review; on plain spots it said
    nothing (the check that follows did). The same spots stated finished say nothing of it."""
    from design_checker.check import start
    from model_measurement.project import load_facts
    site = REPO / "test_data/test_sites/new_york/ithaca_city/106_ithaca_rd"
    facts = {k: v for k, v in load_facts(site / "spreadsheet_design_model_facts.yaml").items()
             if k not in ("ground_is_flat", "grade_elevation")}
    spots = [[0.0, 0.0, 1.0], [73.0, 0.0, 2.0], [73.0, 90.0, 4.0], [0.0, 90.0, 3.0], [36.5, 45.0, 2.5]]
    model = site / "spreadsheet_design_model.3dm"
    plain = start(model, {**facts, "grade_from": "spot", "grade_points": spots})
    assert plain["floors"] and any("not stated as finished" in n for n in plain["notes"]), plain["notes"]
    # round 2: Revit's finished spot grades are markers of their own, not a word on the existing ones
    assert any(MARKERS in n for n in plain["notes"] if "not stated as finished" in n), plain["notes"]
    # round 3: the drawn note names what to do as the stop does, each control quoted whole
    assert any(all(said in n for said in SAY) for n in plain["notes"] if "not stated as finished" in n), plain["notes"]
    assert not any("place Gordium's" in n or "GOD-" in n for n in plain["notes"]), plain["notes"]
    # round 2: stated existing (Rhino unticked, or Revit's No: the same facts), the note names both hosts' controls
    existing = start(model, {**facts, "grade_from": "spot", "grade_is": "existing", "grade_points": spots})
    said = [n for n in existing["notes"] if "drawn on the ground as it is" in n]
    assert said and all('tick "No regrading near the house" (Rhino)' in n and
                        '(Rhino: click "I\'ll regrade: set finished ground…"; Revit: choose "Finished spot grades" and '
                        'place them, "Place finished spot grades")' in n and
                        'answer "Spot grades are the finished ground (no regrading near the house)" Yes' in n
                        for n in said), existing["notes"]
    stated = start(model, {**facts, "grade_from": "spot", "grade_is": "finished", "grade_points": spots})
    assert stated["floors"] and not any("not stated as finished" in n for n in stated["notes"]), stated["notes"]
    # round 5: terrain through a facts file or the API: words of its own, naming no spot grades or add-in
    terrain = start(model, {**facts, "grade_from": "terrain", "grade_points": spots})
    said = [n for n in terrain["notes"] if "not stated as finished" in n]
    assert said and all("can't tell this ground is the finished ground" in n and "add-in" not in n
                        for n in said), terrain["notes"]


MARKERS = "Gordium can't tell these spot grades are the finished ground"
# GOD-218 PR 2: the two things the architect can now do in Revit, named by the words they see in Project details
SAY = ('answer "Spot grades are the finished ground (no regrading near the house)" Yes',
       'choose "Finished spot grades" and place them ("Place finished spot grades")')


def test_the_advice_says_only_what_the_architect_can_do_today():
    """Round 2: "set Ground from to Finished spot grades" read as relabelling the spots already placed (Revit reads a
    set of finished-grade markers of their own, SiteReader: read.FinishedGrades). Round 4: and nothing in the add-in
    places those markers (only the eval tools make plain ones), so the words say only what is true: never an action
    the architect can't take, never an issue number. GOD-218: both are now in the add-in (the Ground row's Place
    finished spot grades; "Spot grades are the finished ground"), so the words name them as the form says them."""
    from model_measurement.stops import stop
    words = stop("spots_not_finished")
    assert MARKERS in words
    for said in SAY:
        assert said in words, said
    assert "can't place" not in words
    for never in ("place Gordium's", "set Gordium: Ground from", "Ground from to", "GOD-"):
        assert never not in words, never

