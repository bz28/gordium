"""Rooms the routes don't read are never "no spaces" (the live eval, 2026-12-01: 422 Auburn draws no Rooms, Europa's
are unplaced or in another phase, and every rule over the building's spaces or corridors came out not applicable,
"no spaces", hidden from the results). routes.unread_parts gives an `unread` part for them: the model's rooms not
read, a room on no story read, a story in `levels` with no room drawn on it; rule_format.parts.rows makes every rule
over its kind need review in its words, whatever the rule's applies_when or when_none. And a story with no room drawn
isn't measured as having nothing: its areas and routes need review, never 0."""

import copy
import sys
from pathlib import Path

from model_measurement.routes import AS_CORRIDOR, UNREAD_MODEL, measure
from model_measurement.routes.stops import Stop
from rule_format import parts as part_rules
from rule_format.rulebook import REPO, load

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import room_on_corridor  # noqa: E402

NO_ROOMS_KEYS = {"story_no_rooms", "unread_model", "unread_story", "unread_room", "area_no_rooms", "room_not_on_plan", "unread_off_plan"}
CHAPTERS = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general"
PHASE = ("No room is in the phase Gordium checks, \"New Construction\" (the last): the model's 12 Rooms are in "
         "\"Existing\"")


def _rule(rid):
    return next(r for f in ("chapter_09.yaml", "chapter_10.yaml") for r in load(CHAPTERS / f)["rules"] if r["id"] == rid)


# 1023.2 (an exit enclosure's walls): applies only to an exit or a room a stair stands in, when_none not applicable;
# Table 1020.3 (corridor width): for every group, when_none not applicable. Both read "no spaces" / "no corridors"
# as not applicable on main, for a model whose rooms weren't read
WALLS, WIDTH = "general.bc_1023_2_exit_enclosure_walls_rating", "general.bc_table_1020_3_corridor_width"


def _rows(got, rid, values=None):
    return part_rules.rows(_rule(rid), got["parts"], values or {"occupancy_group": "B"}, {})


def _unread(got, kind):
    return [p for p in got["parts"][kind] if part_rules.UNREAD in p]


def test_a_model_whose_rooms_are_not_sent_has_its_spaces_and_corridors_unread_in_the_hosts_words():
    d = room_on_corridor()
    del d["rooms"]
    d["rooms_not_read"] = [PHASE]
    got = measure(d)
    why = Stop("unread_model", reason="n" + PHASE[1:]).reason            # inside the sentence: "no room is in..."
    assert [(p["id"], p[part_rules.UNREAD]) for p in _unread(got, "space")] == [(UNREAD_MODEL, why)]
    assert [(p["id"], p[part_rules.UNREAD]) for p in _unread(got, "corridor")] == [(UNREAD_MODEL + AS_CORRIDOR, why)]
    for rid in (WALLS, WIDTH):
        rows = _rows(got, rid)
        assert [(r["outcome"], r["reason"]) for r in rows] == [("needs_review", why)], rid
        assert part_rules.rule_result(rows) == "needs_review"


def test_without_the_hosts_words_it_says_the_model_sends_none_and_never_none_with_no_levels_either():
    d = room_on_corridor()
    del d["rooms"]
    got = measure(d)
    assert _unread(got, "space")[0][part_rules.UNREAD] == Stop("unread_model", reason="the model sends none").reason
    del d["levels"]                              # no story read at all: the kinds still never "none"
    got = measure(d)
    assert got["parts"]["story"] is None
    assert [r["outcome"] for r in _rows(got, WALLS)] == ["needs_review"]
    assert [r["outcome"] for r in _rows(got, WIDTH)] == ["needs_review"]


def test_needs_review_whatever_the_rules_applies_when_says():
    """An unread part is a part that can't be read: its row needs review even where the rule wouldn't apply to any
    room drawn (the Group A-2 sprinkler rule in a building stated another group): Ben's fix, every space rule. The
    checker's end-to-end case, with the law's own kinds, is design_checker's test_no_rooms_needs_review.py."""
    d = room_on_corridor()
    del d["rooms"]
    got = measure(d)
    rule = _rule("general.bc_903_2_1_2_group_a2_sprinklers")
    rows = part_rules.rows(rule, got["parts"], {"occupancy_group": "B"}, {})
    assert [(r["outcome"], r["reason"]) for r in rows] ==         [("needs_review", Stop("unread_model", reason="the model sends none").reason)]


def test_a_story_with_no_room_drawn_keeps_every_space_rule_open_and_has_no_areas_or_routes_measured():
    d = room_on_corridor()
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 12})
    got = measure(d)
    why = Stop("unread_story", name="Level 2").reason
    assert [(p["id"], p.get("within"), p[part_rules.UNREAD]) for p in _unread(got, "space")] == [("L2 (no rooms)", "L2", why)]
    assert [p["id"] for p in _unread(got, "corridor")] == ["L2 (no rooms)" + AS_CORRIDOR]
    # the rooms drawn on Level 1 are read as before; the rule needs review for Level 2's
    assert {(r["outcome"], r["reason"]) for r in _rows(got, WALLS)} >= {("needs_review", why)}
    assert ("needs_review", why) in {(r["outcome"], r["reason"]) for r in _rows(got, WIDTH)}
    l2 = next(s for s in got["parts"]["story"] if s["id"] == "L2")
    assert "story_day_care_net_area" not in l2["measures"]           # never 0 sq ft of day care on a story unread
    assert Stop("area_no_rooms", name="Level 2").reason in l2["not_measured"]["story_day_care_net_area"]
    assert Stop("story_no_rooms", name="Level 2").reason in l2["not_measured"]["egress_travel_distance"]
    l1 = next(s for s in got["parts"]["story"] if s["id"] == "L1")
    assert "egress_travel_distance" in l1["measures"]               # Level 1 measured as before


def test_a_room_on_no_story_read_is_its_own_unread_part_by_its_use():
    d = room_on_corridor()
    lost = copy.deepcopy(d["rooms"][0])
    lost.update(id="z", name="Office 9", level="L9", use="workroom")
    hall = copy.deepcopy(d["rooms"][1])
    hall.update(id="h", name="Hall 9", level="L9", use="corridor")
    unsaid = copy.deepcopy(d["rooms"][0])
    unsaid.update(id="u", name="Room 9", level="L9")
    del unsaid["use"]
    d["rooms"] += [lost, hall, unsaid]
    got = measure(d)
    assert sorted(p["id"] for p in _unread(got, "space")) == ["u", "z"]
    assert sorted(p["id"] for p in _unread(got, "corridor")) == ["h" + AS_CORRIDOR, "u" + AS_CORRIDOR]
    words = next(p for p in _unread(got, "space") if p["id"] == "z")[part_rules.UNREAD]
    assert words.startswith("the room Office 9 isn't on any story read (")
    assert any(r["outcome"] == "needs_review" and r["reason"] == words for r in _rows(got, WALLS))


def test_a_model_whose_rooms_are_read_and_on_their_stories_has_no_unread_part():
    got = measure(room_on_corridor())
    assert not _unread(got, "space") and not _unread(got, "corridor")


def test_rooms_read_and_none_an_exit_is_still_not_applicable_where_the_model_shows_it():
    """Not applicable stays only where the model shows it: every room read, none an exit, and the model saying it has
    no stairs (one story), so no room holds one."""
    d = room_on_corridor()
    d["stairs"] = []
    got = measure(d)
    assert part_rules.rule_result(_rows(got, WALLS)) == "not_applicable"


def test_an_empty_list_of_rooms_with_no_story_read_is_never_none():
    """Review round 1 (F1): no story read and `rooms: []` gave both kinds as [] (none), so every space and corridor
    rule read not applicable, where main gave needs review."""
    for levels in (None, []):
        d = room_on_corridor()
        d["rooms"] = []
        if levels is None:
            del d["levels"]
        else:
            d["levels"] = levels
        got = measure(d)
        why = Stop("unread_model", reason="no room is drawn yet").reason
        assert [(r["outcome"], r["reason"]) for r in _rows(got, WALLS)] == [("needs_review", why)]
        assert [(r["outcome"], r["reason"]) for r in _rows(got, WIDTH)] == [("needs_review", why)]


def test_rooms_stopped_before_any_is_placed_are_the_models_never_each_rooms_or_each_storys():
    """Review round 1 (F3): an id given twice stops the floor reading before any room is placed; every room was said
    to be "on no story" and every story "no room drawn", both false. One part for the model, in the floor's words."""
    d = room_on_corridor()
    d["rooms"].append(copy.deepcopy(d["rooms"][0]))
    got = measure(d)
    assert [p["id"] for p in _unread(got, "space")] == [UNREAD_MODEL]
    assert [p["id"] for p in _unread(got, "corridor")] == [UNREAD_MODEL + AS_CORRIDOR]
    words = _unread(got, "space")[0][part_rules.UNREAD]
    assert words.startswith("no room is read from this model (") and "'r'" in words


def test_a_level_holding_only_an_outdoor_room_keeps_its_indoor_rooms_open():
    """Review round 4 (F2): a level holding only a balcony or deck was taken as drawn, so an upper floor drawn only
    outside (its rooms not drawn) let 1006.2.1.1 and 1007.1.x pass on the rooms drawn below and 29 rules read not
    applicable. Only the architect's tick spares a level; a deck alone is a level with no indoor room drawn (round 1's
    words, "no room is drawn", said "indoor" since: the deck is drawn)."""
    d = room_on_corridor()
    d["levels"].append({"id": "L2", "name": "Balcony level", "elevation": 12})
    deck = copy.deepcopy(d["rooms"][0])
    deck.update(id="k", name="Balcony", level="L2", function="balcony", floor_elevation=12)
    deck.pop("use", None)
    d["rooms"].append(deck)
    got = measure(d)
    why = Stop("unread_story", name="Balcony level").reason
    assert why.startswith("no indoor room is drawn on Balcony level, so")
    assert [(p["id"], p[part_rules.UNREAD]) for p in _unread(got, "space")] == [("L2 (no rooms)", why)]


def test_the_hosts_words_read_inside_the_sentence_and_a_room_on_no_story_names_its_own_cause():
    d = room_on_corridor()
    del d["rooms"]
    d["rooms_not_read"] = ["No Rooms are drawn in the model", "3 Rooms are unplaced, not enclosed or redundant"]
    got = measure(d)
    assert _unread(got, "space")[0][part_rules.UNREAD] == Stop(
        "unread_model", reason="no Rooms are drawn in the model; 3 Rooms are unplaced, not enclosed or redundant").reason
    d = room_on_corridor()
    lost = copy.deepcopy(d["rooms"][0])
    lost.update(id="z", name="Office 9", level="L9")
    d["rooms"].append(lost)
    got = measure(d)
    words = next(p for p in _unread(got, "space") if p["id"] == "z")[part_rules.UNREAD]
    assert words == Stop("unread_room", name="Office 9",
                         reason=Stop("level_unknown", what="room", name="Office 9", level="L9").reason).reason


def test_a_level_the_architect_marks_no_story_adds_no_unread_part():
    """A roof level with its access door on it, marked Gordium: Not a story: the architect's statement, so no room
    nobody drew is looked for there (both skeptics of review round 1)."""
    d = room_on_corridor()
    d["levels"].append({"id": "R", "name": "Roof", "elevation": 12})
    d["all_levels"] = [dict(lv) for lv in d["levels"]]
    assert [p["id"] for p in _unread(measure(copy.deepcopy(d)), "space")] == ["R (no rooms)"]
    d["all_levels"][-1]["not_a_story"] = True
    assert not _unread(measure(d), "space")


def test_a_story_with_nothing_read_may_hold_a_sleeping_room():
    """Review round 1 (F7, both skeptics: a false pass, on main too): the sleeping-room rules (BCNYS 1031.2, and the
    house code's) were checked on the bedrooms drawn only, so a story listed with nothing read on it passed 1031.2 on
    a bedroom drawn elsewhere. Now it is an unread sleeping room: every such rule needs review, saying which story."""
    from test_interior_measures import base
    from model_measurement.interior import measure as measure_interior
    from model_measurement.interior.stops import Stop as InteriorStop
    d = base()
    for r in d["rooms"]:
        r["level"] = "L1"
    d["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "L2", "name": "Level 2", "elevation": 10}]
    got = measure_interior(d)
    why = InteriorStop("unread_story", name="Level 2", what="a sleeping room").reason
    assert [(p["id"], p.get(part_rules.UNREAD)) for p in got["parts"]["sleeping_room"] if part_rules.UNREAD in p] == \
        [("L2 (no rooms)", why)]
    rows = part_rules.rows(next(r for r in load(CHAPTERS / "chapter_10.yaml")["rules"]
                                if r["id"] == "general.bc_1031_2_escape_opening_where_required"),
                           got["parts"], {"occupancy_group": "R-2"}, {})
    assert ("needs_review", why) in {(r["outcome"], r["reason"]) for r in rows}
    assert part_rules.rule_result(rows) != "pass"
    d["all_levels"] = [dict(d["levels"][0]), dict(d["levels"][1], not_a_story=True)]
    assert not [p for p in measure_interior(d)["parts"]["sleeping_room"] if part_rules.UNREAD in p]


def test_a_level_stated_to_hold_no_room_is_set_aside():
    """Review round 2 (F4): a level ticked Gordium: No rooms on this level (`no_rooms`) is the architect's word, as
    Not a story is: no unread part, and its routes and areas aren't stopped for "no indoor room drawn"; given a
    whole-number id too in the house reading (review round 4, F4; the routes read no level whose id isn't text)."""
    for gid in ("G",):
        d = room_on_corridor()
        d["levels"].append({"id": gid, "name": "Garage level", "elevation": 12})
        d["all_levels"] = [dict(lv) for lv in d["levels"]]
        d["all_levels"][-1]["no_rooms"] = True
        got = measure(d)
        assert not _unread(got, "space") and not _unread(got, "corridor")
        if gid == "G":
            g = next(s for s in got["parts"]["story"] if s["id"] == "G")
            assert Stop("story_no_rooms", name="Garage level").reason not in g["not_measured"]["egress_travel_distance"]
            assert g["measures"].get("story_day_care_net_area") == 0      # none, as stated
    from test_interior_measures import base
    from model_measurement.interior import measure as measure_interior
    h = base()
    for r in h["rooms"]:
        r["level"] = 1
    h["levels"] = [{"id": 1, "name": "Level 1", "elevation": 0}, {"id": 2, "name": "Level 2", "elevation": 10}]
    h["all_levels"] = [dict(h["levels"][0]), dict(h["levels"][1], no_rooms=True)]
    assert not [p for p in measure_interior(h)["parts"]["sleeping_room"] if part_rules.UNREAD in p]


def test_a_room_on_no_story_is_given_its_own_cause_never_a_room_of_a_like_name():
    """Review round 2 (F6): "Room 1" was given "Room 10"'s cause too (a name matched inside another)."""
    d = room_on_corridor()
    one, ten = copy.deepcopy(d["rooms"][0]), copy.deepcopy(d["rooms"][0])
    one.update(id="r1", name="Room 1", level="L9")
    ten.update(id="r10", name="Room 10")
    del ten["level"]
    d["rooms"] += [one, ten]
    got = {p["id"]: p[part_rules.UNREAD] for p in _unread(measure(d), "space")}
    assert got["r1"] == Stop("unread_room", name="Room 1",
                             reason=Stop("level_unknown", what="room", name="Room 1", level="L9").reason).reason
    assert got["r10"] == Stop("unread_room", name="Room 10",
                              reason=Stop("no_level", what="room", name="Room 10").reason).reason


def test_work_area_and_addition_rooms_may_be_on_a_story_with_nothing_read():
    """Review round 2 (F1, on main too): with the basement's rooms not drawn, R313.1.2 (each room in the work area)
    read not applicable, "no work area rooms". A story listed with nothing on it may hold one: an unread part."""
    from test_interior_measures import base
    from model_measurement.interior import work_area
    from model_measurement.interior.stops import Stop as InteriorStop
    d = base()
    for r in d["rooms"]:
        r["level"] = "L1"
    d["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}, {"id": "B", "name": "Basement", "elevation": -9}]
    got = work_area.work_area_rooms(d)
    assert [(p["id"], p[part_rules.UNREAD]) for p in got if part_rules.UNREAD in p] == \
        [("B (no rooms) (work area)", InteriorStop("unread_story", name="Basement", what="a room in the work area").reason)]
    got = work_area.addition_rooms(d)
    assert [p["id"] for p in got if part_rules.UNREAD in p] == ["B (no rooms) (addition)"]
    house = REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml"
    rule = next(r for r in load(house)["rules"] if r["id"] == "general.r313_1_2_work_area_room_ceiling_height")
    rows = part_rules.rows(rule, {"work_area_room": work_area.work_area_rooms(d)}, {}, {})
    assert part_rules.rule_result(rows) == "needs_review"          # main: not applicable, "no work area rooms"


def test_the_hosts_words_reach_the_sleeping_room_rules_too():
    """Review round 2 (F7): with no rooms sent, the sleeping-room rows said only "the sleeping rooms aren't read
    yet"; with the host's words they say why, as the space rows do."""
    from test_interior_measures import base
    from model_measurement.interior import measure as measure_interior
    from model_measurement.interior.stops import Stop as InteriorStop
    d = base()
    del d["rooms"]
    d["rooms_not_read"] = ["No Rooms are drawn in the model"]
    got = measure_interior(d)
    why = InteriorStop("unread_model", reason="no Rooms are drawn in the model", what="sleeping rooms").reason
    assert [(p["id"], p[part_rules.UNREAD]) for p in got["parts"]["sleeping_room"]] == [("rooms not read", why)]
    rule = next(r for r in load(CHAPTERS / "chapter_10.yaml")["rules"]
                if r["id"] == "general.bc_1031_2_escape_opening_where_required")
    assert [(r["outcome"], r["reason"]) for r in part_rules.rows(rule, got["parts"], {}, {})] == [("needs_review", why)]
    del d["rooms_not_read"]                                   # no words: not read, as before
    assert measure_interior(d)["parts"]["sleeping_room"] is None


def test_whole_number_levels_count_and_a_house_stated_new_keeps_its_work_area_and_addition_open():
    """A level given a whole-number id (the format allows it) is a story listed like any other (review round 3); and
    an empty level keeps the work-area and addition rules open on a house stated new too (review round 4, F1: round
    3's shortcut dropped them there, and with a room marked in the addition the house guard doesn't read "new", so
    BO106.1 passed on the addition rooms drawn while the attic held none drawn)."""
    from test_interior_measures import base
    from model_measurement.interior import measure as measure_interior, work_area
    d = base()
    for r in d["rooms"]:
        r["level"] = 1
    d["levels"] = [{"id": 1, "name": "Level 1", "elevation": 0}, {"id": 2, "name": "Level 2", "elevation": 10}]
    assert [p["id"] for p in measure_interior(d)["parts"]["sleeping_room"] if part_rules.UNREAD in p] == \
        ["2 (no rooms)"]
    d["building"] = {"existing_building_work": False}
    d["rooms"][0]["in_addition"] = True
    assert [p["id"] for p in work_area.addition_rooms(d) if part_rules.UNREAD in p] == ["2 (no rooms) (addition)"]
    assert [p["id"] for p in work_area.work_area_rooms(d) if part_rules.UNREAD in p] == ["2 (no rooms) (work area)"]


def test_a_model_of_decks_alone_says_no_indoor_room_is_drawn():
    """Review round 3: rooms all outdoors (a deck) read as an empty list indoors; the deck is drawn."""
    d = room_on_corridor()
    for r in d["rooms"]:
        r["function"] = "deck"
        r.pop("use", None)
    got = measure(d)
    assert _unread(got, "space")[0][part_rules.UNREAD] == Stop("unread_model", reason="no indoor room is drawn").reason


def test_a_room_the_host_says_is_off_the_plan_is_checked_by_a_person_never_failed_or_dropped():
    """The unplaced Rooms PR (review round 2): a Room not enclosed, redundant, or unplaced and maybe a bedroom is sent
    with `on_plan: false` and no floor. Its story's routes stop in its own words (one on no level stops none: it stands
    on no story); the house measuring reads it as a sleeping room that may not be one, so R319.1 needs review for it,
    never "no escape opening" fails the house, and an unset sleeping mark on it never drops the other rooms."""
    from test_interior_measures import base
    from model_measurement.interior import measure as measure_interior
    from model_measurement.interior.stops import Stop as InteriorStop
    d = room_on_corridor()
    d["rooms"].append({"id": "x", "name": "Den 9", "level": "L1", "on_plan": False})
    d["rooms"].append({"id": "y", "name": "Bedroom 9", "on_plan": False})
    got = measure(d)
    story = got["parts"]["story"][0]
    assert Stop("room_not_on_plan", name="Den 9").reason in story["not_measured"]["egress_travel_distance"]
    assert not [w for w in got["problems"] if "Bedroom 9" in w]               # no story-wide stop for one on no story
    words = {p["id"]: p[part_rules.UNREAD] for p in _unread(got, "space")}
    assert words["y"] == Stop("unread_off_plan", name="Bedroom 9").reason       # its own words, once (round 3)
    h = base()
    h["rooms"].append({"id": "y", "name": "Bedroom 9", "on_plan": False})         # its sleeping mark not set
    parts = measure_interior(h)["parts"]
    off = [p for p in parts["sleeping_room"] if p["id"] == "y"]
    assert [p["maybe"] for p in off] == [InteriorStop("room_off_plan", name="Bedroom 9").reason]
    assert len(parts["sleeping_room"]) > 1                                     # the house's own bedrooms still read
    house = REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml"
    rule = next(r for r in load(house)["rules"] if r["id"] == "general.r319_1_sleeping_room_escape_opening_operable")
    rows = [r for r in part_rules.rows(rule, parts, {}, {}) if (r.get("within") or {}).get("id") == "y"]
    assert rows and {r["outcome"] for r in rows} == {"needs_review"}
    h["rooms"][-1]["sleeping"] = False                                        # marked not a bedroom: none
    assert not [p for p in measure_interior(h)["parts"]["sleeping_room"] if p["id"] == "y"]


def test_rooms_off_the_plan_review_round_3():
    """Review round 3 of the unplaced Rooms PR: a room off the plan with no id never crashes; one marked a sleeping
    room is said to be one; the "no basements, attics or lofts" claims aren't taken beside one (any host, not Revit's
    alone); an opening in one whose sleeping mark isn't set never crashes; a room on no story that may be in the work
    area leaves no story "no work area"; and the work area's share isn't measured beside one."""
    from test_interior_measures import base
    from model_measurement.interior import measure as measure_interior
    from model_measurement.interior.stops import Stop as InteriorStop
    from model_measurement.routes import work_area as routes_work_area
    from design_checker.existing_work import work_area_share
    h = base()
    h["rooms"].append({"name": "No id", "on_plan": False})
    measure_interior(h)                                                         # never a crash
    h = base()
    h["rooms"].append({"id": "y", "name": "Bedroom 9", "on_plan": False, "sleeping": True})
    off = next(p for p in measure_interior(h)["parts"]["sleeping_room"] if p["id"] == "y")
    assert off["maybe"] == InteriorStop("room_off_plan_sleeping", name="Bedroom 9").reason
    h["has_none"] = [{"kind": k, "source": "A-1"} for k in ("basement", "habitable_attic", "sleeping_loft")]
    got = measure_interior(h)
    assert not got["has_none"]
    assert sum(1 for w in got["problems"] if w.startswith("the model says the house has no ")
               and "room(s) not on the plan" in w) == 3
    h = base()
    h["rooms"].append({"id": "y", "name": "Bedroom 9", "on_plan": False})
    h["openings"][0]["room"] = "y" if "room" in h["openings"][0] else h["openings"][0].get("room")
    for o in h["openings"]:
        o["room"] = "y"
    measure_interior(h)                                                         # an opening in it: never a crash
    d = room_on_corridor()
    for r in d["rooms"]:
        r["in_work_area"] = False
    d["rooms"].append({"id": "y", "name": "Bedroom 9", "on_plan": False, "in_work_area": True})
    parts = {"story": [{"id": "L1", "name": "Level 1", "measures": {}, "not_measured": {}, "more": {}}],
             "space": [], "corridor": [], "means_of_egress_door": []}
    routes_work_area.annotate(parts, d)
    story = parts["story"][0]
    assert "story_has_work_area" not in story["measures"]
    assert story["not_measured"]["story_has_work_area"].startswith("Bedroom 9, on no story read, may be in the work area")
    # the stated level beside a room off the plan (review round 4: round 3's "no share" kept a wrong Level 1 and hid
    # Chapter 8): Level 1 is still taken away by any room marked in the work area; Level 2 or 3 isn't read
    from design_checker.existing_work import LEVEL_OFF_PLAN, level_contradiction
    d["rooms"][0]["in_work_area"] = True
    assert work_area_share(d) is not None
    assert level_contradiction({"alteration_level": "level_1"}, d) is not None
    for level in ("level_2", "level_3"):
        got = level_contradiction({"alteration_level": level}, d)
        assert got is not None and got.endswith("Enclose, place or delete those Rooms"), level
    d["rooms"].pop()                                                           # no room off the plan: as before
    assert level_contradiction({"alteration_level": "level_1"}, d) is not None
    # a room on no story whose level or name isn't text never crashes the work area (review round 4)
    d["rooms"] += [{"id": "q", "name": 7, "on_plan": False}, {"id": "w", "name": "Odd", "level": ["L1"]}]
    routes_work_area.annotate({"story": [{"id": "L1", "name": "Level 1", "measures": {}, "not_measured": {}, "more": {}}],
                               "space": [], "corridor": [], "means_of_egress_door": []}, d)
