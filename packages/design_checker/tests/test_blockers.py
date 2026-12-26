"""Whose fix a blocker is (GOD-18): "Your fix" or "Gordium can't measure this yet", from one reviewed table
(design_checker/blockers.yaml), never "Fix the model" for a Gordium limit."""

import pytest

from design_checker import blockers
from model_measurement.routes.stops import STOPS, Stop


def test_every_route_reason_is_decided_once():
    t = blockers.table()
    assert not t["gordium"] & t["you"], sorted(t["gordium"] & t["you"])
    assert t["gordium"] | t["you"] == set(STOPS), (sorted(set(STOPS) - (t["gordium"] | t["you"])),
                                                    sorted((t["gordium"] | t["you"]) - set(STOPS)))
    assert set(t["kinds"]) == {"mark", "fix_model", "survey", "measure"}
    assert set(t["kinds"].values()) <= set(blockers.OWNERS)


@pytest.mark.parametrize("key, blanks, owner", [
    # the brief's: another story's occupants may pass through a door, which Gordium doesn't work out: not the model's
    ("door_load_other_levels", {"name": "D01", "rooms": "STAIR 1"}, "gordium"),
    # (main's #519/#520: a way between stories that may stand anywhere, and the four readings of two open questions)
    ("door_load_other_levels_unplaced", {"name": "D01", "ways": "an elevator", "rooms": "HALL 1"}, "gordium"),
    ("readings_both", {"words": "the exit stair's door"}, "gordium"),
    ("egress_side_unclear", {"name": "D01"}, "gordium"),
    ("exits_not_traced", {"names": "STAIR 1"}, "gordium"),
    ("not_measured_yet", {}, "gordium"),
    # the model's own: a room not read, a door that doesn't say how it swings, no ground stated
    ("room_not_read", {"name": "BEDROOM 1", "reason": "its outline isn't closed"}, "you"),
    ("door_swing_not_given", {"name": "D01"}, "you"),
    ("no_ground", {}, "you"),
    # Revit's plain spot grades not stated finished: the architect answers the Spot grades question (GOD-218 round 5)
    ("ground_spots_not_finished", {}, "you"),
    ("ground_existing_spots", {}, "you"),
])
def test_a_route_reason_is_known_by_its_words_and_owned_as_the_table_says(key, blanks, owner):
    words = Stop(key, **{k: v for k, v in blanks.items()}).reason if "{" in STOPS[key] else STOPS[key]
    for kind in ("fix_model", "mark"):
        ask = {"kind": kind, "why": f"door occupant load not measured: {words}", "headline": "Fix the model so x can be measured"}
        assert blockers.owner(ask) == (owner, key)


def test_the_levels_a_door_load_comes_from_keep_its_reason():
    """The door load's reason with the levels they may come from added (routes/doors.py other_levels_reason): the
    reason found is still the door load's, Gordium's limit (merge of main's #519 into GOD-18)."""
    from model_measurement.routes.doors import other_levels_reason
    from types import SimpleNamespace as NS
    for placed, unplaced, key in ((["r1"], [], "door_load_other_levels"),
                                  ([], ["an elevator"], "door_load_other_levels_unplaced")):
        got = NS(placed=placed, unplaced=unplaced, other_levels=["r1"], above=[["L2"]], below=[], beside=[])
        why = other_levels_reason("D01", got, {"r1": {"name": "HALL 1"}}, {"L2": "Level 2"})
        assert "they may come from Level 2" in why, why
        assert blockers.owner({"kind": "measure", "why": why}) == ("gordium", key)


def test_every_route_reason_found_by_its_own_words():
    for key, words in STOPS.items():
        said = Stop(key, **{b: "X1" for b in __import__("re").findall(r"\{(\w+)", words)}).reason
        got = blockers.stop_of("a measure not measured: " + said)
        # its own reason, or one that says the same with more fixed words (never one the table owns otherwise)
        assert got is not None, key
        t = blockers.table()
        assert (got in t["gordium"]) == (key in t["gordium"]), (key, got)


def test_a_gordium_limit_is_never_said_as_a_fix_of_the_model():
    why = "door occupant load not measured: " + Stop("door_load_other_levels", name="D01", rooms="STAIR 1").reason
    got = blockers.label({"kind": "fix_model", "why": why, "headline": "Fix the model so the door occupant load can be measured"},
                         "door occupant load")
    assert got["owner"] == "gordium" and got["stop"] == "door_load_other_levels"
    assert got["headline"] == "Gordium can't measure this yet (door occupant load): review it"
    # a name that isn't a noun reads too (review round 1: "Gordium can't measure the holds stairs yet")
    assert blockers.headline({}, "holds stairs") == "Gordium can't measure this yet (holds stairs): review it"
    assert got["kind"] == "fix_model"                     # its kind, and so every count, unchanged
    mine = blockers.label({"kind": "fix_model", "why": "window sill not measured: the opening's frame isn't given",
                           "headline": "Fix the model so the window sill can be measured"})
    assert (mine["owner"], mine["headline"]) == ("you", "Fix the model so the window sill can be measured")


@pytest.mark.parametrize("kind", ["decide", "confirm", "open_question"])
def test_a_decision_or_a_question_is_no_blocker(kind):
    ask = {"kind": kind, "why": STOPS["not_measured_yet"], "headline": "h"}
    assert blockers.label(ask) == ask


def test_a_measure_by_hand_is_gordiums():
    assert blockers.owner({"kind": "measure", "why": "exit remoteness: Gordium doesn't measure this yet: measure it by hand"})[0] == "gordium"


def test_a_fact_the_architect_states_is_theirs_whatever_else_its_words_name():
    """Review round 1: "say on the building that none do (...), or <a Gordium limit>": the question the architect answers
    stays theirs, its headline as asked."""
    from design_checker import occupant_load
    ask = {"kind": "mark", "field": "building.other_level_egress_into_corridors", "why": occupant_load.CORRIDOR_NOT_RULED_OUT,
           "headline": "Say whether another level's occupants reach the corridors"}
    got = blockers.label(ask)
    assert (got["owner"], got["headline"]) == ("you", ask["headline"])
