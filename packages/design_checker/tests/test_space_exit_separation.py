"""BCNYS 1007.1.1 for a space (GOD-136): the rule `general.bc_1007_1_1_space_remoteness` reads the room's own
`space_exit_remoteness_ratio` from the measuring code, end to end. Hand figures: a room 30 x 20 ft (its diagonal,
the room grown all round by the thickest wall read on its story, 6 in: 37.44 ft); two 36-in doors at either end of one wall are 21 ft apart (0.561, over 1/2: a
pass), two side by side 4 ft apart (0.107, under 1/3: never a pass; the rule sends a close pair in a building of one group to a person,
who checks whether the space needs two at all)."""

import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).parents[2] / "model_measurement/tests"))
from test_routes_space_ratio import shop  # noqa: E402

from model_measurement.routes import measure  # noqa: E402
from rule_format.rulebook import REPO, Context, load  # noqa: E402
from design_checker.each_part import check_parts  # noqa: E402

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULE = "general.bc_1007_1_1_space_remoteness"
# one group, B (two exits required above 49 occupants), not sprinklered: the 1/2 limit
VALUES = {"occupancy_group": "B", "occupancy_group_i4": False, "other_occupancy_present": False,
          "sprinklered_903_3_1_1": False, "sprinklered_903_3_1_2": False, "nfpa_13r_stated": False}


def _row(desc):
    rule = next(r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"] if r["id"] == RULE)
    parts = measure(desc)["parts"]
    parts = {"space": [p for p in parts["space"] if p["id"] == "r"]}
    parts["space"][0]["measures"]["space_is_exit"] = False
    got = check_parts([rule], parts, VALUES, Context.for_jurisdiction(NY).allowed())
    row, = got["rows"]
    return row


@pytest.mark.parametrize("xs, outcome", [((3, 27), "pass"), ((3, 10), "needs_review"), ((15,), "pass")])
def test_the_rooms_own_doors_decide_the_row(xs, outcome):
    assert _row(shop(xs=xs))["outcome"] == outcome


def test_a_room_open_to_another_needs_review_never_a_pass():
    row = _row(shop(passage=True))
    assert row["outcome"] == "needs_review"
    assert "opens into another without a door" in row["line"]


def test_a_lobby_two_rooms_pass_through_never_passes_on_its_own_diagonal():
    """Round 1 of the review: the lobby's doors are 0.508 of its own diagonal apart but 0.203 of the area they serve
    (test_routes_space_ratio.lobby): needs review, never a pass."""
    from test_routes_space_ratio import lobby
    desc = lobby()
    desc["rooms"] = [dict(r, id="r" if r["id"] == "b" else r["id"]) for r in desc["rooms"]]
    for d in desc["doors"]:
        d["sides"] = ["r" if s == "b" else s for s in d["sides"]]
    assert _row(desc)["outcome"] == "needs_review"


def test_the_pane_says_a_rooms_ratio_as_lengths():
    """Round 3 of the review: the room's doorways apart and its diagonal (ft, `more`), said beside the ratio as the
    story's are: 21 ft apart, needs at least 18.73 ft (1/2 of the room's 37.45 ft diagonal, rounded up)."""
    from design_checker import panel_data
    more = measure(shop())["parts"]["space"]
    more = next(p for p in more if p["id"] == "r")["more"]["space_exit_remoteness_ratio"]
    ratio = more["apart"] / more["diagonal"]
    got = panel_data._ratio_lengths("space_exit_remoteness_ratio", [ratio], [0.5], more)
    assert got["words"] == ("doorways 21 ft apart, needs ≥ 18.73 ft (1/2 of the room's 37.45 ft diagonal, grown by "
                            "the thickest wall read on its story (Gordium's reading))")
    assert "outer faces" not in got["words"]       # what is done, never a claim of the room's own walls (#633 round 1)


def test_a_lobby_whose_doorways_reach_stairs_merging_below_never_passes():
    """#633's round 3 (the coordinator, 2 skeptics, a P0): a lobby's two doorways onto stairs that merge into one exit
    below were read 0.955 of its diagonal apart and the rule passed on what is one exit. The ratio is withheld, so the
    row needs review, never a pass."""
    from test_routes_exits_reached import merged_stairs
    m = merged_stairs()
    next(r for r in m["rooms"] if r["id"] == "c")["use"] = "lobby"
    rule = next(r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"] if r["id"] == RULE)
    parts = measure(m)["parts"]
    parts = {"space": [p for p in parts["space"] if p["id"] == "c"]}
    parts["space"][0]["measures"]["space_is_exit"] = False
    row, = check_parts([rule], parts, VALUES, Context.for_jurisdiction(NY).allowed())["rows"]
    assert row["outcome"] == "needs_review", row


def test_a_room_that_is_itself_an_exit_passes_saying_why_never_a_bare_complies():
    """The live eval of the combined chain D build (four-unit, Revit 2027.4): its stair rooms, each entered by a door
    marked an exit enclosure's, passed 1007.1.1 with a bare "complies" and no figure. An exit's own enclosure is no
    space the exits serve (1007.1: "serving spaces"; 1007.1.1: "required from any portion of the exit access"), so the
    rule's set-aside holds; the line now says so, and a room passing on its figures says nothing of an exit."""
    rule = next(r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"] if r["id"] == RULE)
    parts = measure(shop(xs=(3, 27)))["parts"]
    parts = {"space": [p for p in parts["space"] if p["id"] == "r"]}
    parts["space"][0]["measures"] = {"space_is_exit": True}
    row, = check_parts([rule], parts, VALUES, Context.for_jurisdiction(NY).allowed())["rows"]
    assert row["outcome"] == "pass"
    assert row["line"].endswith(": complies (it is itself an exit, an exit stair's or ramp's enclosure or an exit "
                                "passageway, as a door into it is marked: not a room, area or space within a story "
                                "that exits serve)"), row["line"]
    # turned to review by the existing-building guard (the building not stated new), it never still says "complies"
    # (existing_work.COMPLIES_END: review of #633's fix, P2)
    sys.path.insert(0, str(Path(__file__).parent))
    from test_existing_work import LAW, TIGHT, _item
    from design_checker import existing_work, present
    items = [{**_item(TIGHT, present.COMPLIES), "reason": row["line"]}]
    own = lambda i, n, s, r: {"id": i, "rule": None, "name": n, "status": s, "reason": r}  # noqa: E731
    for given in ({}, {"existing_building_work": True}):
        turned = next(i for i in existing_work.apply(LAW, [dict(i) for i in items], [], {}, given, own)
                      if i.get("rule") == TIGHT)
        assert turned["status"] == present.REVIEW and "complies" not in turned["reason"], turned["reason"]
    from excel_export.code_tabs import _rests_on       # the workbook says what the pass rests on, once
    said = _rests_on({"status": present.COMPLIES, "reason": row["line"]})
    assert said.startswith("it is itself an exit") and said.endswith("exits serve"), said
    passed = _row(shop(xs=(3, 27)))                    # on its own doorways' figures: no exit's words
    assert passed["outcome"] == "pass" and "itself an exit" not in passed["line"]


@pytest.mark.parametrize("check, values, said", [
    ("space_is_exit or space_exit_count < 2", {"space_is_exit": True}, True),
    ("space_is_exit or space_exit_count < 2", {"space_is_exit": False, "space_exit_count": 1}, False),
    # a yes/no set-aside with no words of its own: nothing said, never another's words
    ("space_holds_stairs or space_exit_count < 2", {"space_holds_stairs": True}, False),
    # an arm that isn't a set-aside of its own before it: never said past it (it may be what holds)
    ("space_exit_count < 2 or space_is_exit", {"space_is_exit": True, "space_exit_count": 1}, False),
    ("space_is_exit and space_exit_count < 2", {"space_is_exit": True, "space_exit_count": 1}, False),
    # a building fact first, not among the row's values: it may be what holds, so never said past it (round 4)
    ("sprinklered_903_3_1_1 or space_is_exit", {"space_is_exit": True}, False),
    ("space_holds_stairs or space_is_exit", {"space_holds_stairs": False, "space_is_exit": True}, True)])
def test_the_set_aside_is_said_only_where_it_is_the_first_arm_and_has_words(check, values, said):
    """Round 3 of the review of #633's fix: each way _set_aside_said keeps quiet, pinned."""
    from design_checker.each_part import SET_ASIDE_WORDS, _set_aside_said
    got = _set_aside_said({"check": check}, {"values": values})
    assert got == (f" ({SET_ASIDE_WORDS['space_is_exit']})" if said else ""), got
