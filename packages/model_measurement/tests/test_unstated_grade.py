"""GOD-206: spot grades or terrain not stated as finished ground never decide height or stories.

City of Ithaca Chapter 325, §325-3B: HEIGHT OF BUILDING is "the vertical distance measured from grade plane"; GRADE
PLANE is "the average of finished ground level on each side of the building at exterior walls"; GRADE, FINISHED is
"the natural surface of the ground or the surface of the ground after completion of any change in contour abutting a
building". Ground as it is now is the finished grade only where nothing will change it, which only the architect
knows. Revit's plain "Spot grades" send grade_from spot and no grade_is (the ground as it is): before this, Ithaca
measured height from them as if finished, so a 30 ft box passed with no review."""

import sys
from pathlib import Path

import pytest

from model_measurement.places.ithaca_city.measure import ground_not_finished, measure
from model_measurement.stops import stop

sys.path.insert(0, str(Path(__file__).parent))
from test_measure import FACTS, RECT, box, site  # noqa: E402

# a spot 1 ft outside the middle of each wall of box(10, 25, 35, 65)
SPOTS = [[22, 24, 0], [36, 45, 0], [22, 66, 0], [9, 45, 0]]
SPOT_GROUND = {"grade_points": SPOTS, "ground_is_flat": None, "grade_elevation": None}


@pytest.mark.parametrize("tall", [16, 30, 34.5, 40, 60])           # under, at the example, just under, over the 35 ft
@pytest.mark.parametrize("source", [{"grade_from": "spot"}, {"grade_from": "terrain"}, {},
                                    {"grade_from": "spot", "grade_is": None}])
def test_spots_not_stated_finished_leave_height_and_stories_to_review(tall, source):
    m = measure(site(RECT, box(10, 25, 35, 65, 0, tall)), {**FACTS, **SPOT_GROUND, **source})
    for name in ("building_height", "stories"):
        assert m[name]["value"] is None and not m[name].get("readings"), (name, m[name])
        # the words follow the source: Revit's plain spot grades name the add-in; terrain or no source don't
        want = "spots_not_finished" if source.get("grade_from") == "spot" else "ground_not_stated_finished"
        assert m[name]["reason"] == stop(want), m[name]["reason"]
    assert m["building_height"]["measured_as_is"] == pytest.approx(tall)     # shown, never deciding


def test_the_words_for_ground_not_from_spot_grades_name_no_spot_grades_or_add_in():
    """Round 5: terrain, or ground whose source a facts file or the API doesn't say, isn't spot grades, and no
    add-in drew it: its words say only that Gordium can't tell it is the finished ground."""
    words = stop("ground_not_stated_finished")
    assert "Gordium can't tell this ground is the finished ground, so height and stories need review" in words
    assert "spot grades are" not in words and "add-in" not in words
    spots = stop("spots_not_finished")
    assert "terrain" not in spots                      # reached only from spot grades (round 5)
    assert "Gordium can't tell these spot grades are the finished ground, so height and stories need review. In " \
           "Project details, answer \"Spot grades are the finished ground (no regrading near the house)\" Yes (the " \
           "mark \"Gordium: Spot grades are finished ground\"), or choose \"Finished spot grades\" and place them" in spots


@pytest.mark.parametrize("finished", [{"grade_from": "finished_spots"}, {"grade_from": "spot", "grade_is": "finished"},
                                      {"grade_from": "terrain", "grade_is": "finished"}])
def test_spots_stated_finished_are_measured_from(finished):
    m = measure(site(), {**FACTS, **SPOT_GROUND, **finished})
    assert m["building_height"]["value"] == pytest.approx(30.0), m["building_height"]
    assert ground_not_finished({**FACTS, **SPOT_GROUND, **finished}) is None


def test_existing_ground_keeps_its_own_reason():
    """Existing ground never decides, and its words name the host's own control (GOD-218: Revit's plain spot grades
    stated No now send grade_is existing; Rhino's tick doesn't exist in Revit)."""
    f = {**FACTS, **SPOT_GROUND, "grade_from": "spot", "grade_is": "existing"}
    assert ground_not_finished(f) == stop("existing_spots")
    m = measure(site(), f)
    assert m["building_height"]["reason"] == stop("existing_spots")
    # round 2: Rhino's unticked spot ground sends these same facts (host_core.facts.ground_facts), so the words name
    # each host's own control, each quoted whole, never one host's alone
    assert 'in Rhino, tick "No regrading near the house"' in stop("existing_spots")
    assert 'in Revit, answer "Spot grades are the finished ground (no regrading near the house)" Yes' in stop("existing_spots")
    assert 'in Rhino, click "I\'ll regrade: set finished ground…"' in stop("existing_spots")
    from design_checker.host_core.facts import ground_facts
    rhino_spots = ground_facts({"ground": {"kind": "spots"}, "no_regrading": False}, 0.0, flat=False)
    assert ground_not_finished({**FACTS, **SPOT_GROUND, **rhino_spots}) == stop("existing_spots")
    rhino = {**FACTS, **SPOT_GROUND, "grade_from": "terrain", "grade_is": "existing"}
    assert ground_not_finished(rhino) == stop("existing_grade")


def test_spot_grades_stated_existing_with_no_heights_sent_say_so_never_no_ground():
    """GOD-218 (skeptics on #713, 2026-12-25): Revit's plain spot grades answered not finished send no heights (each
    would be the design's ground, never the existing one), so nothing is measured; the existing-ground stop says what
    to do, never "the ground level isn't given" to an architect who placed spot grades and answered. A missing ground
    with nothing stated keeps its own words."""
    f = {**FACTS, "grade_points": None, "ground_is_flat": None, "grade_elevation": None,
         "grade_from": "spot", "grade_is": "existing"}
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 30)), f)
    for name in ("building_height", "stories"):
        assert m[name]["value"] is None and not m[name].get("readings"), (name, m[name])
        assert m[name]["reason"] == stop("existing_spots_unread"), m[name]["reason"]
        assert "measured from" not in m[name]["reason"]           # nothing was (PR #18; round 6)
    for other in ({"grade_is": None}, {"grade_from": None}, {"grade_from": "terrain"}):     # nothing placed: its own
        bare = measure(site(RECT, box(10, 25, 35, 65, 0, 30)), {**f, **other})
        assert bare["building_height"]["reason"] == stop("no_ground"), other


# each tick, question or mark is named whole, in quotes, as the host shows it (#661, GOD-164)
REVIT_QUESTION = '"Spot grades are the finished ground (no regrading near the house)"'
REVIT_MARK = '"Gordium: Spot grades are finished ground"'


@pytest.mark.parametrize("key", ["existing_spots", "existing_spots_unread", "spots_not_finished"])
def test_revit_stops_quote_its_question_and_mark_whole(key):
    assert REVIT_QUESTION in stop(key) and REVIT_MARK in stop(key)


def test_rhino_stop_quotes_its_tick_whole():
    assert 'tick "No regrading near the house"' in stop("existing_grade")


def test_flat_ground_stated_with_its_elevation_is_the_architects_grade_plane():
    """grade_elevation is "the ground level heights are measured from (a flat site)" (the README's fact list): the
    architect's own statement of the level the code measures from, so it decides, with or without grade_is."""
    assert ground_not_finished(FACTS) is None and "grade_is" not in FACTS
    assert measure(site(), FACTS)["building_height"]["value"] == pytest.approx(30.0)


def test_the_adus_height_and_stories_wait_the_same_way():
    house, adu = box(10, 25, 35, 55, id="house"), box(30, 70, 45, 90, 0, 18, id="adu")
    spots = [[22, 24, 0], [36, 40, 0], [22, 56, 0], [9, 40, 0],          # the house's walls
             [37, 69, 0], [46, 80, 0], [37, 91, 0], [29, 80, 0]]         # the ADU's
    facts = {**FACTS, "grade_points": spots, "ground_is_flat": None, "grade_elevation": None,
             "accessory_dwelling_unit": True, "adu_detached": True, "adu_building": "adu", "main_building": "house"}
    s = site(RECT, house, adu)
    stated = measure(s, {**facts, "grade_from": "finished_spots"})
    assert stated["adu_height"]["value"] == pytest.approx(18.0), stated["adu_height"]
    plain = measure(s, {**facts, "grade_from": "spot"})
    for name in ("adu_height", "adu_stories", "building_height", "stories"):
        assert plain[name]["value"] is None and plain[name]["reason"] == stop("spots_not_finished"), (name, plain[name])
    assert plain["adu_height"]["measured_as_is"] == pytest.approx(18.0)
