"""GOD-214: the escape openings the model may leave out, under the Building Code (BCNYS 1031), and 1031.4 asking only a
door.

A model that doesn't state its openings are every window and door of the building (`openings_complete: true`; the Revit
reader never does: a window or door on a closed workset or in an unloaded link isn't sent) gets one more escape opening,
nothing measured and within no room (model_measurement.interior.openings_left_out), so no 1031 rule over escape
openings passes on the openings sent alone; where the rule doesn't apply to the building (a Group B or R-1 building) it
stays not applicable. A room's count of compliant openings (1031.2) is the openings sent: one known to comply passes it,
which no opening left out can undo.

1031.4 ("Where a door is provided as the required emergency escape and rescue opening, it shall be a swinging door or a
sliding door", p.360 lines 36-37) asks nothing of a window: its row is not applicable, where it passed before."""
import functools
from pathlib import Path

import pytest
import yaml

from design_checker import egress, escape_openings
from model_measurement.interior import OPENINGS_LEFT_OUT, OPENINGS_LEFT_OUT_WHY, openings_left_out
from rule_format import parts as part_rules
from rule_format.rulebook import Context, load

REPO = Path(__file__).resolve().parents[3]
NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
HOUSE = REPO / "test_data/interior_houses/2_two_story_small_window/house.yaml"
DOOR_RULE = "general.bc_1031_4_escape_door_swinging_or_sliding"
ROOM_RULE = "general.bc_1031_2_escape_opening_where_required"
R3 = {"occupancy_group": "R-3", **{f"sprinklered_903_3_1_{n}": False for n in (1, 2, 3)}}
# a casement every 1031.3 and 1031.5 limit passes (above grade, so no area well is asked), its room required to have
# one (below the fourth story, one exit, no door to outside, no other opening)
GOOD = {"opening_net_clear_area": 6, "opening_net_clear_height": 30, "opening_net_clear_width": 24,
        "opening_sill_height": 40, "opening_is_door": False, "opening_below_grade": False}
ROOM = {"opening_room_fourth_or_higher": False, "opening_room_one_exit": True, "opening_room_door_to_outside": False,
        "opening_room_other_compliant": False}


@functools.lru_cache(maxsize=1)
def _rulebook():
    return tuple(load(NY / "5_building_code_rules/drafted/general.yaml")["rules"])


def _rules():
    return {r["id"]: r for r in _rulebook()}


def _over_openings():
    return [r for r in _rulebook() if r.get("for_each") == "emergency_escape_opening"]


@functools.lru_cache(maxsize=1)
def _allowed():
    return Context.for_jurisdiction(NY).allowed()


def _given(openings):
    return {"emergency_escape_opening": openings, "sleeping_room": [{"id": "b", "name": "Bedroom", "measures": {}}]}


def _window(**more):
    return {"id": "w", "name": "Bedroom window", "within": "b", "measures": {**GOOD, **ROOM, **more}}


def _result(rule, given, values=R3):
    rows = part_rules.rows(rule, given, values, _allowed())
    return part_rules.rule_result(rows), rows


def _description(**more):
    d = yaml.safe_load(HOUSE.read_text(encoding="utf-8"))
    assert d["openings"] and "openings_complete" not in d
    return {**d, **more}


# ---- the part -----------------------------------------------------------------------------------------------------
def test_the_part_stands_in_only_where_the_openings_may_be_incomplete():
    got = openings_left_out(_description())
    assert got["id"] == OPENINGS_LEFT_OUT and got["measures"] == {} and "within" not in got
    assert got[part_rules.LEFT_OUT] == OPENINGS_LEFT_OUT_WHY
    assert set(got["not_measured"]) == set(part_rules.measure_kinds("emergency_escape_opening"))
    # stated complete; the format's own "none" (openings: []); openings not given or not a list (already unread)
    for d in (_description(openings_complete=True), _description(openings=[]), _description(openings=None),
              _description(openings="w1"), None, []):
        assert openings_left_out(d) is None, d
    # only the statement true settles it: "yes", 1 or false don't
    for said in ("yes", 1, False, None):
        assert openings_left_out(_description(openings_complete=said)) is not None, said


def test_its_words_say_why_and_what_the_architect_reviews():
    assert "closed workset" in OPENINGS_LEFT_OUT_WHY and "unloaded link" in OPENINGS_LEFT_OUT_WHY
    assert "review that every sleeping room's escape windows and doors are in the model sent" in OPENINGS_LEFT_OUT_WHY


def test_the_building_codes_escape_openings_carry_it_unless_the_openings_are_stated_complete():
    got = egress._escape_openings(_description())["parts"]["emergency_escape_opening"]
    assert [p["id"] for p in got].count(OPENINGS_LEFT_OUT) == 1
    stand_in = next(p for p in got if p["id"] == OPENINGS_LEFT_OUT)
    assert "within" not in stand_in and "described_id" not in stand_in["more"]     # never a description's opening
    complete = egress._escape_openings(_description(openings_complete=True))["parts"]["emergency_escape_opening"]
    assert OPENINGS_LEFT_OUT not in [p["id"] for p in complete]
    assert [p["id"] for p in complete] == [p["id"] for p in got if p["id"] != OPENINGS_LEFT_OUT]


def test_the_house_measuring_doesnt_add_it_yet():
    """The Residential Code's R319 rules read the house measuring, which this change leaves as it was (a follow-up)."""
    got = egress.measure_interior(_description())["parts"]["emergency_escape_opening"]
    assert OPENINGS_LEFT_OUT not in [p["id"] for p in got]


# ---- no 1031 rule passes on the openings sent alone ----------------------------------------------------------------
@pytest.mark.parametrize("rid", sorted(r["id"] for r in _over_openings()))
def test_no_rule_over_escape_openings_passes_beside_the_openings_left_out(rid):
    rule = _rules()[rid]
    alone, _ = _result(rule, _given([_window()]))
    assert alone in ("pass", "not_applicable"), (rid, alone)        # the window sent complies (or isn't asked)
    got, rows = _result(rule, _given([_window(), openings_left_out(_description())]))
    assert got == "needs_review", rid
    mine = [r for r in rows if r["id"] == OPENINGS_LEFT_OUT]
    assert len(mine) == 1 and mine[0]["outcome"] == "needs_review" and mine[0]["reason"] == OPENINGS_LEFT_OUT_WHY
    assert mine[0]["within"] is None


@pytest.mark.parametrize("group", ["B", "R-1", "I-1"])
def test_where_1031_doesnt_apply_the_openings_left_out_are_not_applicable(group):
    """A building of one group 1031.2 asks nothing of: the stand-in's row is not applicable, never a review on every
    office building sent without the statement."""
    values = {**R3, "occupancy_group": group}
    for rule in _over_openings():
        got, rows = _result(rule, _given([openings_left_out(_description())]), values)
        assert got == "not_applicable", (rule["id"], group)
        assert [r["outcome"] for r in rows if r["id"] == OPENINGS_LEFT_OUT] == ["not_applicable"]


def test_a_building_of_two_or_more_groups_still_reviews_it():
    for rule in _over_openings():
        got, _ = _result(rule, _given([openings_left_out(_description())]), {**R3, "occupancy_group": "mixed"})
        assert got == "needs_review", rule["id"]


def test_a_room_with_no_opening_sent_keeps_its_own_row():
    """The stand-in is no room's: a room with no opening sent keeps its own answer (1031.2 asks it for one), and the
    stand-in's one row keeps the rule from passing."""
    rule = _rules()["general.bc_1031_3_1_escape_opening_min_area"]
    got, rows = _result(rule, _given([openings_left_out(_description())]))
    room = [r for r in rows if r["id"] is None]
    assert [r["outcome"] for r in room] == ["not_applicable"] and got == "needs_review"


# ---- 1031.2: the openings sent are the room's ----------------------------------------------------------------------
def _linked(openings):
    parts = {"sleeping_room": [{"id": "b", "name": "Bedroom", "measures": {}, "not_measured": {}}],
             "story": [{"id": "L1", "measures": {"story_exit_count": 1, "story_fourth_or_higher_above_grade_plane":
                                                 False}}],
             "emergency_escape_opening": openings, "means_of_egress_door": [{"id": "d", "more": {"sides": ["b", "c"]}}]}
    escape_openings.link(parts, {"rooms": [{"id": "b", "level": "L1"}]}, list(_rulebook()))
    return parts


def test_the_openings_left_out_never_change_a_rooms_count_or_a_neighbours_compliance():
    small = {**GOOD, "opening_net_clear_area": 4, "opening_at_grade": False}
    for own, count in ((GOOD, 1), (small, 0)):
        stand_in = openings_left_out(_description())
        parts = _linked([{"id": "w", "within": "b", "measures": dict(own)}, stand_in])
        room = parts["sleeping_room"][0]
        assert room["measures"]["sleeping_room_escape_openings"] == 1
        assert room["measures"]["sleeping_room_compliant_openings"] == count
        assert parts["emergency_escape_opening"][0]["measures"]["opening_room_other_compliant"] is False
        # the stand-in keeps its own words: no room's facts, no compliance of its own
        assert not set(stand_in["measures"]) & {*escape_openings.FROM_ROOM, escape_openings.COMPLIES}
        assert set(stand_in["not_measured"].values()) == {OPENINGS_LEFT_OUT_WHY}
    rule = _rules()[ROOM_RULE]
    passed = _linked([{"id": "w", "within": "b", "measures": dict(GOOD)}, openings_left_out(_description())])
    assert _result(rule, passed)[0] == "pass"          # a window sent known to comply: no opening left out undoes it



def test_a_stand_in_within_a_room_is_never_its_counted_or_compliant_opening():
    """One within a room (the house's, GOD-217), even claiming figures that comply, is no opening of it: never counted,
    never compliant, so 1031.2 never passes on it (a skeptic's note on GOD-214's live-eval fix)."""
    stand_in = {**openings_left_out(_description()), "within": "b", "measures": dict(GOOD)}
    parts = _linked([stand_in])
    room = parts["sleeping_room"][0]["measures"]
    assert room["sleeping_room_escape_openings"] == 0 and room["sleeping_room_compliant_openings"] == 0
    assert _result(_rules()[ROOM_RULE], parts)[0] != "pass"

# ---- 1031.4 asks only a door ---------------------------------------------------------------------------------------
@pytest.mark.parametrize("measures, outcome", [
    ({"opening_is_door": False}, "not_applicable"),                                   # a window: not asked
    ({"opening_is_door": True, "opening_door_hinged_or_sliding": True}, "pass"),
    ({"opening_is_door": True, "opening_door_hinged_or_sliding": False}, "fail"),
    ({"opening_is_door": True}, "needs_review"),                                      # its kind not known
    ({}, "needs_review"),                                                             # a door or not, not known
])
def test_1031_4_asks_only_a_door(measures, outcome):
    rule = _rules()[DOOR_RULE]
    got, _ = _result(rule, _given([{"id": "o", "within": "b", "measures": {**ROOM, **measures}}]))
    assert got == outcome


def test_1031_4_still_holds_every_opening_when_counting_compliant_ones():
    """Section group 8d: 1031.4's requirement, folded with whom it asks, is held to every opening: a window complies,
    a door that is neither swinging nor sliding doesn't, one not known to be a door or not isn't known."""
    held = escape_openings.limits(list(_rulebook()))
    assert "not ((opening_is_door)) or (opening_door_hinged_or_sliding)" in held
    assert escape_openings.complies({"measures": dict(GOOD)}, held) is True
    folding = {**GOOD, "opening_is_door": True, "opening_door_hinged_or_sliding": False}
    assert escape_openings.complies({"measures": folding}, held) is False
    assert escape_openings.complies({"measures": {**GOOD, "opening_is_door": True,
                                                  "opening_door_hinged_or_sliding": True}}, held) is True
    assert escape_openings.complies({"measures": {k: v for k, v in GOOD.items() if k != "opening_is_door"}}, held) \
        is None


def test_the_openings_own_conditions_keep_their_brackets_in_the_limit_held():
    """Review round 3: each of the opening's own conditions is bracketed where they are joined. "(a or b) and c" read
    as "a or (b and c)" held a door the rule doesn't ask (not below grade) to it: counted not compliant, a wrong
    1031.2 fail."""
    groups = 'occupancy_group in ["R-2", "R-3", "R-4", "mixed"]'
    changed = [dict(r, applies_when=f"{groups} and (opening_is_door or opening_at_grade) and opening_below_grade")
               if r["id"] == DOOR_RULE else r for r in _rulebook()]
    assert part_rules.limit_problems(_rules()[DOOR_RULE] | {"applies_when": changed[[r["id"] for r in changed].index(
        DOOR_RULE)]["applies_when"]}) == []
    held = escape_openings.limits(changed)
    assert held
    door_not_below = {**GOOD, "opening_is_door": True, "opening_door_hinged_or_sliding": False,
                      "opening_at_grade": False, "opening_below_grade": False}
    assert escape_openings.complies({"measures": door_not_below}, held) is True       # not asked: never held to it
    assert escape_openings.complies({"measures": {**door_not_below, "opening_below_grade": True}}, held) is False


def test_a_rule_asking_only_doors_must_say_so_beside_1031_2s_groups():
    """The part's own condition stands beside 1031.2's groups ("<1031.2's> and <the opening's>"): one joined any other
    way, or a group list that isn't 1031.2's, holds no limit (no opening is counted, never a wrong fail or pass)."""
    rules = list(_rulebook())
    door = _rules()[DOOR_RULE]
    groups = 'occupancy_group in ["R-2", "R-3", "R-4", "mixed"]'
    assert door["applies_when"] == f"{groups} and opening_is_door"
    for when in (f"{groups} or opening_is_door", f'occupancy_group in ["R-3"] and opening_is_door',
                 f"{groups} and (opening_is_door or occupancy_group in [\"R-2\"])",
                 f"{groups} and opening_room_one_exit"):            # a figure copied from the room, not the opening's
        changed = [dict(r, applies_when=when) if r["id"] == DOOR_RULE else r for r in rules]
        assert escape_openings.limits(changed) == [], when
    assert escape_openings.limits(rules)


# ---- what the pane shows ------------------------------------------------------------------------------------------
@pytest.mark.parametrize("rid", ["general.bc_1031_3_1_escape_opening_min_area", DOOR_RULE,
                                 "general.bc_1031_5_area_well_required"])
def test_the_pane_asks_one_review_for_it_never_a_card_per_measure(rid):
    """Review round 1: each stand-in row gave one "fix the model" card per measure, naming the stand-in as if it were a
    Revit element. One person's review in its words, naming no element (as the stairs' stand-in)."""
    from design_checker import each_part, panel_data
    got = each_part.check_parts([_rules()[rid]], _given([_window(), openings_left_out(_description())]), R3, _allowed())
    mine = [i for i in got["items"] if i.get("element") == "Escape openings the model may leave out"]
    assert len(mine) == 1, [i.get("element") for i in got["items"]]
    assert [(c["kind"], c["words"], c["elements"]) for c in mine[0]["causes"]] == \
        [(panel_data.DECIDE, OPENINGS_LEFT_OUT_WHY, [])]
    assert OPENINGS_LEFT_OUT not in repr([c.get("elements") for i in got["items"] for c in i.get("causes") or []])
    # its item says it names no element (the live eval: "Show in model" on it said its elements aren't in the model);
    # a real opening's never does
    assert mine[0]["part"].get("no_element") is True
    assert all(not (i.get("part") or {}).get("no_element") for i in got["items"] if i not in mine)
