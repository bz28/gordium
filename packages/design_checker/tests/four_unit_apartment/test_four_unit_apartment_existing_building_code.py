"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): the
Existing Building Code's own law, run for work on an existing building (part c2): its work area, EBCNYS 804.8's dead
ends and 804.5.1.1's exits. The building, its fixtures and its stated ground are in four_unit_case.py and conftest.py
beside this file."""

import copy
import sys
from pathlib import Path

import pytest

from design_checker import egress, present
from rule_format.rulebook import REPO

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _work, ALLOWED, build, FLAT, VALUES  # noqa: E402


# ---- part c2 of the Existing Building Code plan: its own law, run for work on an existing building ------------------
EBC = "new_york/new_york_state_existing_building"


def _ebc(got):
    return [i for i in got["items"] if i.get("law_key") == EBC]


def test_the_existing_building_code_runs_only_for_stated_existing_work(routes, got):
    """Stated a new building (the eval's) or left blank, no line of the Existing Building Code's law; stated work on an
    existing building, its section with its flags, each a person's check where the work's stated facts don't rule its
    chapter out, never a pass."""
    assert EBC not in [s["key"] for s in got["sections"]] and not _ebc(got)
    assert not _ebc(_work(routes))
    old = _work(routes, existing_building_work=True)
    assert EBC in [s["key"] for s in old["sections"]]
    mine = _ebc(old)
    assert mine and {i["status"] for i in mine} == {present.REVIEW}
    # since part c3 every piece has its rule or flag: no "not checked yet" line, and no row of the law passes here
    assert not any(i["id"].endswith("not_checked_yet") or "Not checked yet" in i["name"] for i in mine)


def test_the_work_stated_rules_chapters_out_never_in(routes):
    """The flags' applies_when on the work's stated facts: Level 1 with no change of occupancy under the work area
    method takes Chapter 8's flags away (not applicable), never Chapter 7's; the prescriptive method takes both away
    (Chapter 5's method), never part a's frame; Level 2 with no shared exits or corridors and no change of occupancy
    keeps 801 and 802's, takes 804's away (804.1). Nothing becomes a pass."""
    def flags(**facts):
        got = _ebc(_work(routes, existing_building_work=True, **facts))
        return {i["rule"]: i["status"] for i in got if i.get("rule")}
    level_1 = flags(existing_building_method="work_area", alteration_level="level_1", change_of_occupancy=False)
    assert level_1["general.ebc_704_1_general"] == present.REVIEW
    assert level_1["general.ebc_802_4_interior_finish"] == present.NOT_APPLICABLE
    assert level_1["general.ebc_804_7_1_corridor_doors"] == present.NOT_APPLICABLE
    prescriptive = flags(existing_building_method="prescriptive")
    assert prescriptive["general.ebc_704_1_general"] == present.NOT_APPLICABLE
    assert prescriptive["general.ebc_301_3_1_prescriptive_compliance_method"] == present.REVIEW
    level_2 = flags(existing_building_method="work_area", alteration_level="level_2", change_of_occupancy=False,
                    shared_exits_or_corridors=False)
    assert level_2["general.ebc_802_4_interior_finish"] == present.REVIEW
    assert level_2["general.ebc_804_7_1_corridor_doors"] == present.NOT_APPLICABLE
    assert present.COMPLIES not in set(level_1.values()) | set(prescriptive.values()) | set(level_2.values())


def test_a_contradicted_level_is_unread_from_the_values_too(routes):
    """Review round 1 of part c2: a level sent in the check's values was still read after the work area drawn
    contradicted it, hiding Chapter 8's flags. Every room marked in the work area with Level 1 stated, through the
    building block or the values alike: the level line needs review, and 802.4's flag shows."""
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": True} for r in desc["rooms"]]
    base = {k: v for k, v in desc["building"].items() if k != "existing_building_work"}
    for in_values in (False, True):
        level = {"alteration_level": "level_1"}
        desc["building"] = {**base, "existing_building_work": True, "existing_building_method": "work_area",
                            "change_of_occupancy": False, **({} if in_values else level)}
        with pytest.MonkeyPatch.context() as m:
            m.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
            got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc,
                               {**VALUES, **(level if in_values else {})}, ALLOWED, ground=FLAT)
        mine = {i.get("rule") or i["id"]: i["status"] for i in _ebc(got)}
        assert mine["general.ebc_802_4_interior_finish"] == present.REVIEW, in_values
        assert any(k.endswith("existing_building.level_check") for k in mine), in_values


def test_a_level_kept_under_another_method_or_none_is_never_read(routes):
    """GOD-81: the alteration level is read only under the work area method. Every room marked in the work area with
    Level 1 kept under the prescriptive method, or with no method stated: no level line (the level isn't read, so
    nothing contradicts it), the Existing Building Code's line says the level was set aside, and with no method stated
    Chapter 8's flags show (802.4 needs review: before, the unread Level 1 still took them away). Under the work area
    method, the level line is as before. Nothing passes."""
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": True} for r in desc["rooms"]]
    base = {k: v for k, v in desc["building"].items() if k not in ("existing_building_work", "existing_building_method")}
    for method in ("prescriptive", None, "work_area"):
        desc["building"] = {**base, "existing_building_work": True, "alteration_level": "level_1",
                            "change_of_occupancy": False, **({"existing_building_method": method} if method else {})}
        with pytest.MonkeyPatch.context() as m:
            m.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
            got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc,
                               VALUES, ALLOWED, ground=FLAT)
        mine = {i.get("rule") or i["id"]: i["status"] for i in _ebc(got)}
        level_line = any(k.endswith("existing_building.level_check") for k in mine)
        governs = next(i for i in got["items"] if i["id"].endswith("existing_building.governs"))
        assert level_line == (method == "work_area"), method
        assert ("isn't read" in governs["reason"]) == (method != "work_area"), (method, governs["reason"])
        if method is None:
            assert mine["general.ebc_802_4_interior_finish"] == present.REVIEW
        assert present.COMPLIES not in mine.values(), method


def test_no_row_asks_the_level_while_the_method_is_unstated(routes):
    """GOD-81 (review of the hidden fields): with no method stated, Setup doesn't ask the alteration level, and the
    level given then is set aside unread; so no row's asks name the level (they name the method), with a level given or
    not. Under the work area method, rows ask it again; nothing passes."""
    from design_checker import ui_data
    ctx = {"site": None, "place": None, "open_ids": [], "rule_kinds": {}}

    def asked(**facts):
        got = _ebc(_work(routes, existing_building_work=True, **facts))
        assert present.COMPLIES not in {i["status"] for i in got}
        return [{a.get("field") for a in ui_data.asks_of(i, ctx) or []} for i in got]
    for facts in ({}, {"alteration_level": "level_2"}):
        rows = asked(**facts)
        assert any(ui_data.METHOD_FIELD in f for f in rows), facts
        assert not any(ui_data.LEVEL_FIELD in f for f in rows), facts
    assert any(ui_data.LEVEL_FIELD in f for f in asked(existing_building_method="work_area"))


def test_a_level_set_aside_asks_and_settles_as_no_level_does(routes):
    """Review round 1 of #616 (finding A): a level kept under another method, or none, is set aside unread, so it never
    counts as an answer: every row asks what it asks with no level given (a blank is never read as an answer, never a
    question silenced; the four-unit with Level 2 and no method left 43 rows asking nothing), and Setup's counts of
    what each fact settles are those with no level. With no method stated, 802.4 asks the method."""
    from design_checker import ui_data
    ctx = {"site": None, "place": None, "open_ids": [], "rule_kinds": {}}
    keys = ("setup_facts", "setup_fact_sets", "setup_fact_rules", "setup_fact_rules_with", "setup_fact_whole")

    def seen(**facts):
        got = _work(routes, existing_building_work=True, **facts)
        rows = {i.get("rule") or i["id"]: (i["status"], i.get("waiting_facts"),
                                           sorted(a.get("field") or "" for a in ui_data.asks_of(i, ctx) or []))
                for i in _ebc(got)}
        return rows, {k: got.get(k) for k in keys}
    for method in (None, "prescriptive", "performance"):
        given = {"existing_building_method": method} if method else {}
        kept, kept_counts = seen(alteration_level="level_2", **given)
        none, none_counts = seen(**given)
        assert kept == none, method
        assert kept_counts == none_counts, method
        if method is None:
            assert "work_area_method" in (kept["general.ebc_802_4_interior_finish"][1] or [])
        assert present.COMPLIES not in {s for s, *_ in kept.values()}, method


def test_a_work_fact_the_block_and_values_state_two_ways_is_read_as_neither(routes):
    """Review round 2 of part c2: Level 1 and no change of occupancy in the building block, but a change of occupancy
    in the check's values: neither is read, so Chapter 8's flags show (802.4 needs review), never hidden by the
    block's no."""
    desc = build.interior_of()
    base = {k: v for k, v in desc["building"].items() if k != "existing_building_work"}
    desc["building"] = {**base, "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_1", "change_of_occupancy": False}
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc,
                           {**VALUES, "change_of_occupancy": True}, ALLOWED, ground=FLAT)
    mine = {i.get("rule"): i["status"] for i in _ebc(got) if i.get("rule")}
    assert mine["general.ebc_802_4_interior_finish"] == present.REVIEW


def test_the_existing_building_codes_measured_rules_run_on_the_work_area(routes):
    """Part c3: 804.6.1.1 and 804.6.2 run on the rooms and doors marked in the work area. Stated Level 3 under the work
    area method with every room marked: the exit enclosures pass 804.6.1.1 (they are exits); the rooms whose occupant
    load isn't worked out need review, never a pass. With no room marked, no row of either passes."""
    def rows(mark):
        desc = build.interior_of()
        desc["rooms"] = [{**r, **({"in_work_area": True} if mark else {})} for r in desc["rooms"]]
        desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                            "existing_building_work": True, "existing_building_method": "work_area",
                            "alteration_level": "level_3", "change_of_occupancy": False}
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
        return {(r["rule"], r["id"]): r["outcome"] for r in got["rows"] if r["rule"] in (
            "general.ebc_804_6_1_1_two_egress_doorways", "general.ebc_804_6_2_door_swing")}
    marked = rows(True)
    assert marked[("general.ebc_804_6_1_1_two_egress_doorways", "L1SE")] == "pass"
    for room in ("L1N", "L1S"):                       # their occupant loads not worked out: never a pass
        assert marked[("general.ebc_804_6_1_1_two_egress_doorways", room)] == "needs_review", room
    assert {o for (rule, _), o in marked.items() if rule == "general.ebc_804_6_2_door_swing"} == {"needs_review"}
    unmarked = rows(False)
    assert unmarked and "pass" not in set(unmarked.values())


def test_a_doors_work_area_ask_opens_its_rooms_never_the_door(routes):
    """Review rounds 2 and 3 of part c3: a door whose rooms aren't marked asked the architect to mark the door, which
    can't hold Gordium: Work area: the ask names the rooms not marked, and the field is the room's."""
    from design_checker import ui_data
    desc = build.interior_of()
    desc["rooms"] = [{**r, **({"in_work_area": True} if r["level"] == "L1" else {})} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    level2 = {r["id"] for r in desc["rooms"] if r["level"] == "L2"}
    asks = [c for i in got["items"] if i.get("rule") == "general.ebc_804_6_2_door_swing" and "L2" in i["id"]
            for c in i.get("causes") or [] if c.get("measure") == "moe_door_in_work_area"]
    assert asks and all(set(c["elements"]) <= level2 and c.get("field") == "rooms[].in_work_area" for c in asks)


def _dead_end_rows(room_function=None, story_outside=None, length=80.0, group="R-1"):
    """804.8's row per corridor, every room marked in the work area under stated Level 3, the Level 1 corridor's dead
    end set to `length` (least width 4 ft), L1S given `room_function`, and L1's rooms-exit-outside set where given."""
    real = egress.measure_routes

    def measured(interior, **kw):
        got = real(interior, **kw)
        for c in got["parts"]["corridor"]:
            if c["id"] == "L1C":
                c["measures"].update(corridor_dead_end_length=length, corridor_dead_end_least_width=4.0)
        for s in got["parts"]["story"]:
            if s["id"] == "L1" and story_outside is not None:
                s["measures"]["story_rooms_exit_directly_outside"] = story_outside
                s["not_measured"].pop("story_rooms_exit_directly_outside", None)
        return got
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": True, **({"function": room_function} if room_function and r["id"] == "L1S"
                                                    else {})} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False, "occupancy_groups": [group]}
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", measured)
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    return {r["id"]: r for r in got["rows"] if r["rule"] == "general.ebc_804_8_dead_end_corridors"}


def test_804_8_passes_the_apartments_corridors_and_reads_the_building_codes_occupant_loads():
    """804.8 on the drawn apartment: neither corridor has a dead end, so both pass. The Existing Building Code has no
    Table 1004.5 of its own: its rooms' occupant loads are now worked out from the Building Code's (cross-law
    citation), so 804.6.1.1's apartments are held on the two readings of their load, not on a load never worked out."""
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": True} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    rows = {(r["rule"], r["id"]): r for r in got["rows"]}
    assert rows[("general.ebc_804_8_dead_end_corridors", "L1C")]["outcome"] == "pass"
    assert rows[("general.ebc_804_8_dead_end_corridors", "L2C")]["outcome"] == "pass"
    # the apartment's 690 / 200 against 690 / 7: the readings differ by 1004.5.1's increase alone, not stated (GOD-140)
    assert "whether the design takes 1004.5.1's increased occupant load" in rows[("general.ebc_804_6_1_1_two_egress_doorways", "L1N")]["reason"]


def test_804_8_fails_a_long_dead_end_only_where_the_story_surely_needs_two_exits():
    """The eval of 804.8's fail: an 80 ft dead end (4 ft wide) on a Group R-1 story whose occupant load is over 49 under
    both readings (a gaming floor in L1S), its rooms shown not to exit directly outside: over every allowance, a fail.
    The same dead end where the rooms' exits outside aren't known (1006.3.4 item 2 may allow one exit), or where the
    story holds 49 or fewer (Table 1006.3.4(2) may allow one exit, and then 1020.5 sets no dead-end limit), or in
    Group R-2 (Table 1006.3.4(1) counts dwelling units), needs review: never a pass. A 45 ft one needs review
    (exceptions 2 to 4 may allow an existing one)."""
    assert _dead_end_rows("gaming_floor", story_outside=False)["L1C"]["outcome"] == "fail"
    assert _dead_end_rows("gaming_floor")["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows(None, story_outside=False)["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows("gaming_floor", story_outside=False, group="R-2")["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows("gaming_floor", story_outside=False, length=45.0)["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows("gaming_floor", story_outside=False, length=33.0)["L1C"]["outcome"] == "pass"


def test_804_8_a_dead_end_across_the_work_area_line_is_a_persons_check_never_a_mark():
    """Review round 2 of 804.8: a dead end running through corridor rooms marked in the work area and out of it needs
    review, and its card asked the architect to mark a room already marked (Gordium: Work area). No mark settles it:
    the card is a person's check. L1C's dead end (80 ft, 4 ft) is set to run through L1C, marked in, and L2C, marked
    out (the rooms only stand in for two corridor rooms: the marks are what is read)."""
    from model_measurement.routes import work_area
    real = egress.measure_routes

    def measured(interior, **kw):
        got = real(interior, **kw)
        for c in got["parts"]["corridor"]:
            if c["id"] == "L1C":
                c["measures"].update(corridor_dead_end_length=80.0, corridor_dead_end_least_width=4.0)
                c.setdefault("more", {})["dead_end"] = {"rooms": ["L1C", "L2C"]}
        work_area.annotate(got["parts"], interior)
        return got
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": r["id"] != "L2C"} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False, "occupancy_groups": ["R-1"]}
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", measured)
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    (row,) = [r for r in got["rows"] if r["rule"] == "general.ebc_804_8_dead_end_corridors" and r["id"] == "L1C"]
    assert row["outcome"] == "needs_review"
    (item,) = [i for i in got["items"] if i.get("rule") == "general.ebc_804_8_dead_end_corridors" and i["id"].endswith("/L1C")]
    mine = [c for c in item.get("causes") or [] if "work area" in c["words"]]
    assert mine and all(c["kind"] == "decide" and c.get("measure") is None and "a person checks" in c["words"]
                        for c in mine), mine


def test_804_5_1_1_needs_review_on_the_apartment_whose_stairs_this_story_cant_show_lead_out():
    """804.5.1.1 on the drawn apartment, every room in the work area under stated Level 3. Level 2 has no door to
    outside: its stairs are shown to reach the exit discharge only where each is traced to its door out by a flight
    drawn between the stories (BCNYS 1006.3.3; #351's guard, dropped where the trace shows it: the coordinator, after
    merge train 2); the eval draws no flights, so its trace is by plan alone: needs review. Level 1's stairs may discharge back through the story (1028.1) where
    their doors out aren't known: with no ground stated nothing is derived, and it needs review too. (Merge train 2:
    with the eval's stated ground, flat at 0, each stair's door straight outside is derived as its discharge (#357),
    so every room of Level 1 reaches the two stairs, 0.599 of the diagonal apart: it passes where the building states
    no corridor is within a dwelling unit, and needs review where that isn't stated (a corridor is then never taken as
    shared: #351), never a fail.)"""
    def rows(within, ground=FLAT):
        desc = build.interior_of()
        desc["rooms"] = [{**r, "in_work_area": True} for r in desc["rooms"]]
        desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                            "existing_building_work": True, "existing_building_method": "work_area",
                            "alteration_level": "level_3", "change_of_occupancy": False,
                            **({"corridors_within_dwelling_units": within} if within is not None else {})}
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                           ground=ground)
        rows.items = [i for i in got["items"] if i.get("rule") == "general.ebc_804_5_1_1_single_exit_buildings"]
        return {r["id"]: r["outcome"] for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"}
    assert rows(False) == {"L1": "pass", "L2": "needs_review"}
    # the pass says what it rests on: the stairs' doors out derived from the model, at the ground stated (the
    # coordinator, merge train 2), beside the corridors read as shared
    (l1,) = [i for i in rows.items if i["status"] == present.COMPLIES]
    assert ("Stair East L1 and Stair West L1 are taken to discharge by their doors out worked out from the model, not "
            "marked" in l1["reason"] and "at the ground stated, flat at 0 ft" in l1["reason"]
            and "counted as shared" in l1["reason"]), l1["reason"]
    assert rows(None) == {"L1": "needs_review", "L2": "needs_review"}
    assert rows(False, None) == {"L1": "needs_review", "L2": "needs_review"}      # no ground: no door out derived


def _corridor_story(tenant_hall=False, rows=False):
    """A corridor with an exterior exit door at each end, 35.5 ft apart, and three rooms off it, every room in the work
    area under stated Level 3 (test_routes_exits_reached.corridor). `tenant_hall`: its east exit instead in a back
    corridor of another tenant's, entered by an ordinary door from the public one (or, "passage", joined to it by an
    opening, no door: round 3)."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor
    from routes_layouts import door, rect, room
    desc = corridor(exits=("x",) if tenant_hall else ("x", "y"), within=False)
    if tenant_hall == "passage":
        desc["rooms"].append(room("cA", rect(35.5, -6.5, 50, -0.5), use="corridor", pass_through=True))
        desc["passages"] = desc.get("passages", []) + [{"rooms": ["c", "cA"], "line": [[35.5, -6.5], [35.5, -0.5]]}]
        desc["doors"].append(door("dy", (50.25, -3.5), (0, 1), ("cA", "outside"), exit_id="y"))
    elif tenant_hall:
        desc["rooms"].append(room("cA", rect(36, -6.5, 50, -0.5), use="corridor", pass_through=True))
        desc["doors"] += [door("cAd", (35.75, -3.5), (0, 1), ("c", "cA")),
                          door("dy", (50.25, -3.5), (0, 1), ("cA", "outside"), exit_id="y")]
    if tenant_hall:
        desc["story_outlines"] = [{"level": "L1", "outer": [list(p) for p in rect(-0.5, -7, 50.5, 18.5)],
                                   "inner": [list(p) for p in rect(0, -6.5, 50, 18)]}]
    for r in desc["rooms"]:
        r["in_work_area"] = True
    desc["building"] = {**desc.get("building", {}), "existing_building_work": True, "existing_building_method":
                        "work_area", "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    mine = [r for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"]
    return mine if rows else {r["id"]: r["outcome"] for r in mine}


def test_804_5_1_1_passes_a_story_whose_every_room_reaches_two_exits():
    """End to end: each room's one door opens onto the corridor, whose exterior exit doors at its two ends are over
    half the story's diagonal apart: every room reaches two separate exits, the story's single exit isn't relied on,
    a pass. With the east exit in another tenant's own back corridor (entered by an ordinary door), the rooms may reach
    it only through that tenant's space (1016.2.1, a skeptic on 804.5.1.1): needs review, never a pass."""
    assert _corridor_story() == {"L1": "pass"}
    assert _corridor_story(tenant_hall=True) == {"L1": "needs_review"}
    assert _corridor_story(tenant_hall="passage") == {"L1": "needs_review"}   # joined by an opening (round 3)
    (row,) = _corridor_story(rows=True)                        # the pass says what it rests on: the corridor, with no
    assert any("no Gordium: Unit mark are counted as shared" in w for w in row.get("rests_on") or []), row   # unit


def test_804_5_1_1_a_corridor_marked_one_units_own_never_lends_its_exits():
    """Round 4 (a skeptic): the corridor story with its hall marked dwelling unit 1's own room (Gordium: Unit), bedrooms
    of unit 2 opening only onto it: they reached both exits only through unit 1, and the story passed. BCNYS 1016.2.1:
    "without passing through adjacent tenant spaces, dwelling units and sleeping units": needs review."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor
    desc = corridor(within=False)
    for r in desc["rooms"]:
        r["unit"] = {"c": "1", "b0": "1", "b1": "2", "b2": "2"}[r["id"]]
        r["in_work_area"] = True
    desc["building"] = {**desc.get("building", {}), "existing_building_work": True, "existing_building_method":
                        "work_area", "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    assert {r["id"]: r["outcome"] for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"} \
        == {"L1": "needs_review"}


@pytest.mark.parametrize("kind", ["exit_passageway", "exit_enclosure"])
def test_804_5_1_1_an_exit_room_marked_one_units_own_never_lends_its_exit(kind):
    """#351's confirming skeptic: dwelling unit 1's own back hall h (Gordium: Unit "1", use other), entered from the
    shared corridor by a door marked an exit (a passageway, or a unit's private stair), with its own door out: unit 2's
    bedrooms reached their second exit only by entering unit 1's room (BCNYS 1016.2.1), and the story passed. An exit
    room carrying a unit mark now holds the figure: needs review."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor, outline
    from routes_layouts import door, rect, room
    desc = corridor(within=False, exits=("x",))
    for r in desc["rooms"]:
        r["unit"] = {"c": None, "b0": "2", "b1": "2", "b2": "1"}[r["id"]]
    desc["rooms"].append(room("h", rect(36, -6.5, 46, 10), use="other", lockable=False, pass_through=False, unit="1"))
    desc["doors"] += [door("dh", (35.75, -3.5), (0, 1), ("c", "h"), exit_id="h", kind=kind),
                      door("ho", (46.25, 0), (0, 1), ("h", "outside"), exit_id="h")]
    desc["story_outlines"] = [outline(-0.5, -7, 46.5, 18.5)]
    for r in desc["rooms"]:
        r["in_work_area"] = True
    desc["building"] = {**desc.get("building", {}), "existing_building_work": True, "existing_building_method":
                        "work_area", "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    assert {r["id"]: r["outcome"] for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"} \
        == {"L1": "needs_review"}
