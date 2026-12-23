"""GOD-74 live re-check: a maker's clear opening resting on a test stamp (the Revit trial's Record houses: a size made
up for a hand-worked house, not an architect's) is never measured from, so every rule that needs it is needs
review, never a pass. The add-in says so in the description (`test_stamp` in the opening's or door's stated_clear); only
the recorded houses' own comparison (recordings.house_sizes) takes it, as the house's own figure."""

import copy
import json
import sys
from pathlib import Path

import pytest

from model_measurement.interior import measure, recordings
from model_measurement.routes import measure as routes_measure

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402

RECORDED = recordings.RECORDED / "revit"
WITH_CLEAR = sorted(p.stem for p in RECORDED.glob("*.json")
                    if any(isinstance(i, dict) and isinstance(i.get("stated_clear"), dict)
                           for k in ("openings", "doors")
                           for i in json.loads(p.read_text(encoding="utf-8"))["interior"].get(k) or []))


def _stamped(interior, value=True):
    out = copy.deepcopy(interior)
    n = 0
    for kind in ("openings", "doors"):
        for item in out.get(kind) or []:
            if isinstance(item.get("stated_clear"), dict):
                item["stated_clear"]["test_stamp"] = value
                n += 1
    assert n, "the recording has a maker's clear opening"
    return out


def _recording(name):
    return json.loads((RECORDED / f"{name}.json").read_text(encoding="utf-8"))


def _measured(got):
    """{(kind, id): (measures, not_measured)} for every part."""
    return {(k, p["id"]): (p["measures"], p["not_measured"]) for k, parts in got["parts"].items() if parts for p in parts}


def test_the_recorded_houses_with_a_maker_clear_opening_are_those_expected():
    # the five Record houses' recordings carrying a stated clear opening (all from test stamps: HouseDraw)
    assert WITH_CLEAR == ["1_ranch_compliant", "2_two_story_small_window", "3_tall_riser", "5_basement_window_well",
                          "6_door_stated_clear"]


@pytest.mark.parametrize("name", WITH_CLEAR)
def test_a_test_stamped_clear_opening_is_never_measured_from(name):
    interior = _recording(name)["interior"]
    plain, stamped = _measured(measure(interior)), _measured(measure(_stamped(interior)))
    lost = []
    for key, (m, _) in plain.items():
        for k in m:
            if k not in stamped[key][0]:
                lost.append((key, k, stamped[key][1].get(k)))
    assert lost, "a measure taken from the maker's clear opening"
    # every stamped window and door itself loses a measure, never only the house as a whole (review round 2: a house's
    # doors could hide its windows still measured from the stamp)
    stamped_ids = {i["id"] for k in ("openings", "doors") for i in interior.get(k) or []
                   if isinstance(i.get("stated_clear"), dict)}
    assert stamped_ids <= {key[1] for key, _, _ in lost}, stamped_ids - {key[1] for key, _, _ in lost}
    for key, k, why in lost:
        assert why and "test stamp" in why, (key, k, why)
    # nothing is measured that wasn't before: the stamp only ever takes a value away
    for key, (m, _) in stamped.items():
        assert set(m) <= set(plain[key][0]), key


@pytest.mark.parametrize("name", WITH_CLEAR)
def test_the_recorded_houses_comparison_alone_takes_the_stamp_as_the_houses_figure(name):
    rec = _recording(name)
    assert recordings.recording_problems(rec) == []
    stamped = {**rec, "interior": _stamped(rec["interior"])}
    assert recordings.recording_problems(stamped) == []                # re-recorded with the stamp said: still passes
    # only `true` is taken off: any other value is left for the measuring code, which refuses it
    odd = {**rec, "interior": _stamped(rec["interior"], value="yes")}
    assert recordings.recording_problems(odd) != []
    # and the recording itself is never changed by the comparison
    assert "test_stamp" in json.dumps(stamped["interior"])


def test_a_route_door_on_a_test_stamp_has_no_size_and_says_why():
    stated = {"width": 34 / 12, "height": 80 / 12, "source": "maker's catalogue, p.4"}

    def parts(clear):
        d = door("d", (10, 15.25), (1, 0), ("r", "c"), width=34 / 12, stated_clear=clear, leaves=1)
        x = door("x", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="A")
        desc = description([room("r", rect(0, 0, 20, 15), use="other", lockable=True),
                            room("c", rect(0, 15.5, 30, 23.5))], [d, x])
        return {p["id"]: p for p in routes_measure(desc)["parts"]["means_of_egress_door"]}["d"]

    assert parts(dict(stated))["measures"]["moe_door_clear_width"] == pytest.approx(34)
    got = parts({**stated, "test_stamp": True})
    for k in ("moe_door_clear_width", "moe_door_clear_height"):
        assert k not in got["measures"]
        assert "test stamp" in got["not_measured"][k]


def test_a_route_door_on_a_test_stamp_never_places_the_routes_though_its_plan_is_sent():
    """Review round 1: the add-in sends no plan for such a door (RouteReader), but the measuring code checks it too
    (principle 2): a plan's clear width beside a test-stamped stated clear opening never places a route through it."""
    stated = {"width": 34 / 12, "height": 80 / 12, "source": "maker's catalogue, p.4"}

    def got(clear):
        d = door("d", (10, 15.25), (1, 0), ("r", "c"), width=34 / 12, stated_clear=clear, leaves=1)
        x = door("x", (-0.25, 19.5), (0, 1), ("c", "outside"), exit_id="A")
        return routes_measure(description([room("r", rect(0, 0, 20, 15), use="other", lockable=True),
                                           room("c", rect(0, 15.5, 30, 23.5))], [d, x]))

    def story(clear):
        return got(clear)["parts"]["story"][0]

    assert "story_exit_count" in story(dict(stated))["measures"]
    stamped = story({**stated, "test_stamp": True})
    assert "story_exit_count" not in stamped["measures"]
    assert "rests on a test stamp" in stamped["not_measured"]["story_exit_count"]
