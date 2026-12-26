"""The architect's confirmation that the stated occupancy groups stand though other stated facts disagree with them
(GOD-264, design_checker/code_scope.py confirmed, contradiction and decide; Ben: "check against what they selected").

Where stated facts contradict the stated groups (code_scope.GROUP_CONFLICTS, GOD-259), the decision needs review and no
rule reads the groups. The Setup form asks it up front (model_shows' `contradiction`), and "Check as stated" writes a
stamp (Revit's Gordium: Groups confirmed as stated) of who, when, and a fingerprint of exactly what disagrees
(confirm_key). Pinned: a matching stamp is the only way a contradicted group is read; any change to what it was given
against, or a stamp typed over, forged or unreadable, gives the hold back exactly as before; with no stamp nothing
changes; every answer reading the groups on it says whose confirmation it rests on."""

import copy
import itertools
import json
from pathlib import Path

import pytest

from design_checker import code_scope, model_shows
from rule_format.rulebook import REPO

DRAWN = {code_scope.STORIES_DRAWN: True}
R3 = {"occupancy_groups": ["R-3"], "stories_above_grade_plane": 2, "separate_means_of_egress": True}
R2 = {"occupancy_groups": ["R-2"], "r2_sleeping_units": False, "stories_above_grade_plane": 3}
HOUSE = {"use": "two_family", "stories": 2}
WHO, DAY = "A. Architect", "2026-12-26"


def _marked(n):
    rooms = [{"id": "hall", "name": "hall", "level": "L1", "use": "corridor"}]
    for i in range(1, n + 1):
        rooms.append({"id": f"r{i}", "name": f"r{i}", "level": "L1", "function": "residential", "unit": f"Unit {i}"})
    return {"rooms": rooms}


# each hold of GROUP_CONFLICTS, groups stated: (values, building, interior, the hold, the code once confirmed)
CASES = {
    "use_group": ({**HOUSE}, {**R3, "occupancy_groups": ["R-2"]}, None, code_scope.USE_GROUP_CONFLICT,
                  code_scope.BUILDING),
    "sleeping_use_no_r": ({"use": "multiple_family", "dwelling_units": 4}, {"occupancy_groups": ["B"]}, None,
                          code_scope.USE_GROUP_CONFLICT, code_scope.BUILDING),
    "use_units": ({**HOUSE, "attached_units_in_building": 5}, R3, None, code_scope.USE_UNITS_CONFLICT,
                  code_scope.BUILDING),
    "use_dwelling_units": ({**HOUSE, "dwelling_units": 5}, R3, None, code_scope.USE_DWELLING_UNITS_CONFLICT,
                           code_scope.BUILDING),
    "adu_count": ({**HOUSE, "accessory_dwelling_unit": True, "adus_on_parcel": 0}, R3, None,
                  code_scope.ADU_COUNT_CONFLICT, code_scope.BUILDING),
    "group_units": ({"use": "multiple_family", "dwelling_units": 12}, R3, None, code_scope.GROUP_UNITS_CONFLICT,
                    code_scope.BUILDING),
    "units_group_r3": ({"use": "multiple_family"}, R3, _marked(4), code_scope.UNITS_GROUP_CONFLICT, None),
    "units_group_r2": ({"use": "multiple_family"}, R2, _marked(2), code_scope.UNITS_GROUP_CONFLICT, None),
}


def decide(values, building, interior=None):
    return code_scope.decide({**DRAWN, **values}, building, interior=interior)


def stamp(values, building, interior=None, **change):
    """The stamp the Setup form writes on "Check as stated", from the card's own key (contradiction)."""
    found = code_scope.contradiction({**DRAWN, **values}, building, interior=interior)
    return {"format": found["format"], "key": found["key"], "groups": found["groups"], "against": found["against"],
            "by": WHO, "at": DAY, **change}


def confirmed_block(values, building, interior=None, as_text=True, **change):
    s = stamp(values, building, interior, **change)
    return {**building, code_scope.GROUPS_CONFIRMED: json.dumps(s) if as_text else s}


@pytest.mark.parametrize("case", CASES)
def test_each_hold_is_the_card_and_a_matching_stamp_lifts_it(case):
    values, building, interior, headline, _ = CASES[case]
    held = decide(values, building, interior)
    assert held["code"] is None and held["ask_headline"] == headline
    card = code_scope.contradiction({**DRAWN, **values}, building, interior=interior)
    # the card is the very hold decide gives, first
    assert card["headline"] == headline and card["conflicts"][0]["why"] == held["why"]
    assert card["confirmable"] and card["key"] and card["confirmed"] is None and not card["stamp_lapsed"]
    assert card["risk"].startswith("Gordium will check it ") and card["risk"].endswith(".")
    got = decide(values, confirmed_block(values, building, interior), interior)
    assert got.get("ask_headline") not in code_scope.GROUP_CONFLICTS, got
    assert got["confirmed"]["by"] == WHO and got["confirmed"]["at"] == DAY
    assert got["confirmed"]["groups"] == building["occupancy_groups"]
    assert [a["headline"] for a in got["confirmed"]["against"]][0] == headline
    # the answer says whose confirmation it rests on, and against what
    assert f"as {WHO} confirmed on {DAY} (Gordium: Groups confirmed as stated)" in got["why"]
    assert held["why"] in got["why"]
    # and the card says so too, once the stamp is written
    after = code_scope.contradiction({**DRAWN, **values}, confirmed_block(values, building, interior),
                                     interior=interior)
    assert after["confirmed"] == {"by": WHO, "at": DAY} and not after["stamp_lapsed"]


@pytest.mark.parametrize("case", [c for c in CASES if CASES[c][4]])
def test_once_confirmed_the_code_is_the_one_the_groups_give(case):
    values, building, interior, _, code = CASES[case]
    assert decide(values, confirmed_block(values, building, interior), interior)["code"] == code


def test_the_risk_line_says_what_checking_as_stated_means():
    risk = {c: code_scope.contradiction({**DRAWN, **CASES[c][0]}, CASES[c][1], interior=CASES[c][2])["risk"]
            for c in CASES}
    assert risk["group_units"] == ("Gordium will check it by Group R-3's rules under the Building Code, not by Group "
                                   "R-2's, which a building of more than two dwelling units is (BCNYS 310.3).")
    assert risk["sleeping_use_no_r"] == ("Gordium will check it by Group B's rules under the Building Code, not by "
                                         "Group R's, which a use people sleep in is (BCNYS 310).")
    assert "not as the dwelling its use states" in risk["use_group"]
    assert "not by Group R-3's, which a building of two or fewer dwelling units is (BCNYS 310.4)" in risk["units_group_r2"]
    for c in ("use_units", "use_dwelling_units", "adu_count"):
        assert risk[c].endswith(", whatever the right count of dwelling units is."), risk[c]


@pytest.mark.parametrize("case", CASES)
def test_no_stamp_is_the_first_hold_exactly_as_before(case):
    values, building, interior, _, _ = CASES[case]
    v = {**DRAWN, **values}
    assert code_scope.decide(v, building, interior=interior) == code_scope._held(v, building, interior=interior)


FORGED = {
    "another key": {"key": "0" * 16},
    "other groups": {"groups": ["U"]},
    "no one": {"by": " "},
    "not a day": {"at": "26/12/2026"},
    "another format": {"format": "gordium.groups_confirmed/0"},
    "groups not a list": {"groups": "R-3"},
    "confirmed against nothing": {"against": []},
    "confirmed against something else": {"against": ["Correct something else"]},
    "against not a list": {"against": "all"},
}


@pytest.mark.parametrize("case", CASES)
@pytest.mark.parametrize("forged", FORGED)
def test_a_forged_or_typed_over_stamp_holds(case, forged):
    values, building, interior, headline, _ = CASES[case]
    before = decide(values, building, interior)
    got = decide(values, confirmed_block(values, building, interior, **FORGED[forged]), interior)
    assert got == before and got["ask_headline"] == headline
    card = code_scope.contradiction({**DRAWN, **values}, confirmed_block(values, building, interior,
                                                                         **FORGED[forged]), interior=interior)
    assert card["confirmed"] is None and card["stamp_lapsed"]


@pytest.mark.parametrize("text", ["yes", "", "{not json", "[]", "null", "42"])
def test_a_stamp_that_cant_be_read_holds(text):
    values, building, interior, headline, _ = CASES["group_units"]
    got = decide(values, {**building, code_scope.GROUPS_CONFIRMED: text}, interior)
    assert got == decide(values, building, interior)
    # and never an error of its own: no fact Gordium can't read
    assert "can't read" not in got["why"]


# every value the key reads, changed: the stamp lapses and the hold comes back exactly as before (or, where the change
# ends the contradiction, there is nothing to confirm and the decision is the plain one)
CHANGES = {"use": "multiple_family", "dwelling_units": 7, "primary_buildings": 1, "attached_units_in_building": 3,
           "accessory_dwelling_unit": False, "adu_detached": True, "adus_on_parcel": 1, "home_occupation": True}
BLOCK_CHANGES = {"occupancy_groups": ["R-3", "B"], "townhouse_units": True, "r2_sleeping_units": True,
                 "follows_building_code": True}


@pytest.mark.parametrize("case", CASES)
@pytest.mark.parametrize("change", sorted(CHANGES) + sorted(BLOCK_CHANGES) + ["a unit mark"])
def test_any_change_to_what_was_confirmed_lapses_it(case, change):
    values, building, interior, _, _ = CASES[case]
    block = confirmed_block(values, building, interior)
    if change in CHANGES:
        if values.get(change) == CHANGES[change]:
            values = {**values, change: None}
        else:
            values = {**values, change: CHANGES[change]}
    elif change in BLOCK_CHANGES:
        block = {**block, change: BLOCK_CHANGES[change]}
    else:
        interior = copy.deepcopy(interior or _marked(0))
        interior["rooms"].append({"id": "new", "name": "new", "level": "L1", "function": "residential",
                                  "unit": "Unit 99"})
    plain = {k: v for k, v in block.items() if k != code_scope.GROUPS_CONFIRMED}
    assert code_scope.confirm_key({**DRAWN, **values}, block, interior) != json.loads(
        block[code_scope.GROUPS_CONFIRMED])["key"]
    assert decide(values, block, interior) == decide(values, plain, interior)


@pytest.mark.parametrize("values, building", [
    ({**HOUSE, "dwelling_units": 5}, {"stories_above_grade_plane": 2, "separate_means_of_egress": True}),
    ({"use": "two_family"}, {"occupancy_groups": "R-3, office"})])
def test_with_no_groups_stated_and_read_nothing_can_be_confirmed(values, building):
    card = code_scope.contradiction({**DRAWN, **values}, building)
    if card is None:                         # groups that can't be read: their own hold, never a group conflict
        assert decide(values, building).get("ask_headline") not in code_scope.GROUP_CONFLICTS
        return
    assert not card["confirmable"] and card["key"] is None and card["risk"] is None
    key = code_scope.confirm_key({**DRAWN, **values}, building, None)
    forged = {**building, code_scope.GROUPS_CONFIRMED: {"format": code_scope.CONFIRMED_FORMAT, "key": key,
                                                         "groups": [], "against": card["against"], "by": WHO,
                                                         "at": DAY}}
    assert decide(values, forged) == decide(values, building)


def test_a_whole_float_and_its_int_are_one_count():
    values, building, interior, _, _ = CASES["group_units"]
    block = confirmed_block(values, building, interior)
    assert decide({**values, "dwelling_units": 12.0}, block)["confirmed"]["by"] == WHO


def test_the_stamp_is_read_from_the_check_values_too_and_the_building_blocks_comes_first():
    values, building, interior, _, _ = CASES["group_units"]
    s = stamp(values, building)
    assert decide({**values, code_scope.GROUPS_CONFIRMED: s}, building)["confirmed"]["by"] == WHO
    bad = {**building, code_scope.GROUPS_CONFIRMED: {**s, "key": "0" * 16}}
    assert decide({**values, code_scope.GROUPS_CONFIRMED: s}, bad)["ask_headline"] == code_scope.GROUP_UNITS_CONFLICT


def test_the_stamp_is_never_a_question_nor_a_fact_that_decides():
    from design_checker import setup_facts
    assert code_scope.GROUPS_CONFIRMED in setup_facts.NOT_ASKED
    assert code_scope.GROUPS_CONFIRMED in code_scope.NOT_FOR_DECIDING
    assert code_scope.MARK[code_scope.GROUPS_CONFIRMED] == "Gordium: Groups confirmed as stated"


# ---- the walk: confirmation is the only path ------------------------------------------------------------------------

GROUPS_WALKED = (["R-3"], ["R-2"], ["B"], ["B", "R-3"], None)
WALK = {"use": ("one_family_detached", "two_family", "one_family_attached", "multiple_family", "bed_and_breakfast_inn"),
        "dwelling_units": (None, 1, 2, 3, 12), "attached_units_in_building": (None, 1, 4),
        "accessory_dwelling_unit": (None, True), "adu_detached": (None, False), "adus_on_parcel": (None, 0),
        "primary_buildings": (None, 2)}


def _walk():
    keys = list(WALK)
    for groups in GROUPS_WALKED:
        for combo in itertools.product(*(WALK[k] for k in keys)):
            values = {k: v for k, v in zip(keys, combo) if v is not None}
            yield {**DRAWN, "stories": 2, **values}, {**R3, "occupancy_groups": groups} if groups else \
                {k: v for k, v in R3.items() if k != "occupancy_groups"}


def test_over_the_walk_a_contradicted_group_is_read_only_on_a_matching_stamp():
    """For every design walked: no stamp, the first hold exactly (_held, the decision as before GOD-264); a stamp for
    other facts (another design's key), the same; the card's own stamp, the hold lifted only where the card says one
    can be confirmed, and every answer that lifts one names the confirmation."""
    walked = held = lifted = 0
    keys = {}
    for values, building in _walk():
        keys.setdefault(code_scope.confirm_key(values, building, None), []).append((values, building))
    others = list(keys)
    for i, (values, building) in enumerate(_walk()):
        walked += 1
        plain = code_scope.decide(values, building)
        assert plain == code_scope._held(values, building)
        card = code_scope.contradiction(values, building)
        if card is None:
            assert plain.get("ask_headline") not in code_scope.GROUP_CONFLICTS
            continue
        held += 1
        assert plain["ask_headline"] == card["headline"]
        other = next(k for k in others[i % len(others):] + others if k != card["key"])
        groups = card["groups"] or []
        wrong = {**building, code_scope.GROUPS_CONFIRMED: {"format": card["format"], "key": other, "groups": groups,
                                                            "against": card["against"], "by": WHO, "at": DAY}}
        assert code_scope.decide(values, wrong) == plain
        if not card["confirmable"]:
            continue
        right = {**building, code_scope.GROUPS_CONFIRMED: {"format": card["format"], "key": card["key"],
                                                            "groups": groups, "against": card["against"], "by": WHO,
                                                            "at": DAY}}
        got = code_scope.decide(values, right)
        assert got.get("ask_headline") not in code_scope.GROUP_CONFLICTS and got["confirmed"]["by"] == WHO
        lifted += 1
    assert walked > 1000 and held > 100 and lifted > 50, (walked, held, lifted)


def test_a_hold_a_fact_outside_the_key_unmasks_was_never_confirmed():
    """Review round 1 (#750): a two-family use with five dwelling units, Group R-3, a care facility stated: the card
    shows only what the care leaves (the groups against the units), and is confirmed. Care then no longer stated (a
    fact the key doesn't read): the use against the units is held too, and the stamp, never given against it, holds."""
    values = {**DRAWN, **HOUSE, "dwelling_units": 5}
    building = {**R3, "care_facility": True}
    card = code_scope.contradiction(values, building)
    block = {**building, code_scope.GROUPS_CONFIRMED: {"format": card["format"], "key": card["key"],
                                                        "groups": card["groups"], "against": card["against"],
                                                        "by": WHO, "at": DAY}}
    assert code_scope.decide(values, block).get("confirmed")
    after = {**block, "care_facility": False}
    assert code_scope.confirm_key(values, after, None) == card["key"]          # the key alone can't see it
    held = code_scope._held(values, {**building, "care_facility": False})
    got = code_scope.decide(values, after)
    assert got == held and got["ask_headline"] in code_scope.GROUP_CONFLICTS
    assert set(h["ask_headline"] for h in code_scope._conflicts(values, after, None, None, None)[0]) - set(card["against"])


def test_a_hold_only_a_tall_building_gives_is_shown_and_confirmable_but_never_waited_on():
    """Review rounds 1 and 2 (#750): attached townhouse units, Group R-3, no stories stated and none drawn in Setup
    (model_shows can't count them). A low building would be under the Residential Code, with no hold, so Check project
    never waits on it (blocking False, each conflict not sure). A tall one, as the check may count it, is held, so the
    card still shows it and its stamp lifts it there."""
    values = {"use": "one_family_attached", "attached_units_in_building": 4}
    building = {"occupancy_groups": ["R-3"], "townhouse_units": True, "separate_means_of_egress": True}
    card = code_scope.contradiction(values, building, interior=_marked(4))
    assert card and not card["blocking"] and not any(c["sure"] for c in card["conflicts"]) and card["confirmable"]
    low = {**values, **DRAWN, "stories": 2}
    assert code_scope.decide(low, building, interior=_marked(4))["code"] == code_scope.RESIDENTIAL
    tall = {**values, **DRAWN, "stories": 5}
    held = code_scope.decide(tall, building, interior=_marked(4))
    assert held["code"] is None and held["ask_headline"] in code_scope.GROUP_CONFLICTS
    block = {**building, code_scope.GROUPS_CONFIRMED: {"format": card["format"], "key": card["key"],
                                                        "groups": card["groups"], "against": card["against"],
                                                        "by": WHO, "at": DAY}}
    got = code_scope.decide(tall, block, interior=_marked(4))
    # the group holds lifted on the stamp; what remains is the drawn count's own question (R316.3), never a group's
    assert got.get("confirmed") and got.get("ask_headline") not in code_scope.GROUP_CONFLICTS


def test_a_card_whose_holds_stand_whatever_the_stories_is_waited_on():
    card = code_scope.contradiction({**DRAWN, "use": "multiple_family", "dwelling_units": 12}, R3)
    assert card["blocking"] and all(c["sure"] for c in card["conflicts"])


def test_confirmed_groups_never_read_a_landing_to_36_in():
    """Review round 2 (#750): a 36 in landing read on the confirmed groups would rest on them in measuring, where no
    row's formula names them to cite it: 44 in (r3_decided False) whenever the decision rests on a confirmation."""
    from design_checker import egress
    values = {**DRAWN, "use": "two_family", "stories": 4}
    building = {"occupancy_groups": ["R-3"], "stories_above_grade_plane": 4, "separate_means_of_egress": True}
    interior = _marked(3)
    card = code_scope.contradiction(values, building, interior=interior)
    block = {**building, code_scope.GROUPS_CONFIRMED: {"format": card["format"], "key": card["key"],
                                                        "groups": card["groups"], "against": card["against"],
                                                        "by": WHO, "at": DAY}}
    scope = code_scope.decide(values, block, interior=interior)
    assert scope.get("confirmed") and egress.r3_decided(scope)         # the decision alone would allow 36 in
    assert egress._route_facts({**interior, "building": block}, values, scope)["r3_decided"] is False

def test_a_row_reading_the_groups_only_in_a_review_when_or_through_a_measure_they_change_cites_it():
    """Review round 1 (#750): every formula of a rule counts (a review_when's too), and every measure the groups change
    in this building (code_scope.building_measures with and without them), not only code_scope.DERIVED's."""
    from design_checker import egress
    assert egress._reads_groups({"check": "true", "review_when": [{"when": "'R-2' in occupancy_groups"}]})
    assert not egress._reads_groups({"check": "width >= 36", "review_when": [{"when": "width < 0"}]})
    building = {"occupancy_groups": ["R-2"], "sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 3,
                "nfpa_13r_heights_within": True}
    names = egress._measures_from_groups({}, building, None, ["R-2"])
    full = code_scope.building_measures(building)
    bare = code_scope.building_measures(egress._without_groups(building, ["R-2"]))
    moved = {m for m in set(full) | set(bare) if full.get(m) != bare.get(m)}
    assert moved and moved <= names and egress.GROUP_MEASURES <= names
    assert egress._reads_groups({"check": f"{sorted(moved)[0]} == true"}, names)


def test_confirmed_groups_never_lift_chapter_10_on_a_change_of_occupancy(monkeypatch):
    """Review round 3 (#750): a change of occupancy worked out from the confirmed groups (Table 1011.5) would let
    Chapter 10's passes stand on them, rows whose formulas don't name the groups to cite it: on a confirmation the
    lift isn't taken (those rows stay guarded), and without one it is, as before."""
    from design_checker import existing_work
    asked = []
    monkeypatch.setattr(existing_work, "chapter_10_lift", lambda *a, **k: asked.append(1))
    law = {"scope": existing_work.SCOPE, "rules": []}
    building = {"occupancy_groups": ["R-3"], "existing_building_work": True, "existing_building_method": "work_area",
                "change_of_occupancy": True, "previous_occupancy_groups": ["S-2"]}
    own = lambda i, n, s, r: {"id": i, "name": n, "status": s, "reason": r}
    existing_work.apply(law, [], [], {}, building, own, {}, None, confirmed=True)
    assert not asked
    existing_work.apply(law, [], [], {}, building, own, {}, None)
    assert asked


@pytest.mark.parametrize("before", [["B"], ["B", "R-3"]])
def test_on_confirmed_groups_the_change_of_occupancy_line_says_why_and_asks_nothing(before):
    """Review round 4 (#750): with the lift not taken on confirmed groups, the governs line's sentence is its own reason
    (never the marks' or a shared group's, and no ask that couldn't settle it), for a whole-building change and one
    whose groups before and after share one."""
    from design_checker import existing_work
    building = {"occupancy_groups": ["R-3"], "existing_building_work": True, "existing_building_method": "work_area",
                "change_of_occupancy": True, "previous_occupancy_groups": before}
    said, ask, fields = existing_work.chapter_10_words(True, "work_area", building, {}, None, _marked(2), confirmed=True)
    assert said == existing_work.CH10_CONFIRMED.format(line=existing_work.CONFIRMED_LINE) and ask is None and not fields
    plain = existing_work.chapter_10_words(True, "work_area", building, {}, None, _marked(2))
    assert plain[0] != said


# ---- the check end to end -------------------------------------------------------------------------------------------

TWELVE = REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json"


def _answer(request, strip=True):
    from design_checker import egress
    from design_checker.__main__ import answer
    real = egress._without_groups
    if not strip:
        egress._without_groups = lambda f, g=None: f
    try:
        a = answer(copy.deepcopy(request))
    finally:
        egress._without_groups = real
    assert a["ok"], a.get("error")
    return a["result"]


def _outcomes(result):
    got = {(x["rule"], x["part"], x["id"]): x["outcome"] for x in result["egress"]["rows"]}
    got.update({(k, "result", None): o for k, o in result["egress"]["results"].items()})
    return got


@pytest.fixture(scope="module")
def twelve():
    """The twelve-unit apartment restated Group R-3 (its rooms' unit marks name twelve units): held; the card
    model_shows gives for it; and checked again with the card's stamp written."""
    request = json.loads(TWELVE.read_text(encoding="utf-8"))
    request["interior"]["building"]["occupancy_groups"] = ["R-3"]
    from design_checker.__main__ import answer
    shown = answer({"cmd": "model_shows", "id": 1, "protocol": "1.0", "interior": request["interior"],
                    "facts": request["facts"]})
    assert shown["ok"], shown.get("error")
    card = shown["result"]["shown"]["contradiction"]
    stamped = copy.deepcopy(request)
    stamped["interior"]["building"][code_scope.GROUPS_CONFIRMED] = json.dumps(
        {"format": card["format"], "key": card["key"], "groups": card["groups"], "against": card["against"], "by": WHO,
         "at": DAY})
    return {"card": card, "held": _answer(request), "unheld": _answer(request, strip=False),
            "confirmed": _answer(stamped)}


FOUR = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json"
# what the Revit Setup form sends model_shows of each room (GroupsShown.Rooms: its id and name, its level as the check
# sends it, Room.Level.UniqueId, and the room marks RouteReader.RoomMarks writes), with no geometry read
SETUP_ROOM = ("id", "name", "level", "use", "function", "unit", "lockable", "pass_through", "not_occupied",
              "in_addition", "in_work_area", "fire_rating_hours", "walls_smoke_partitions", "previous_occupancy_group")


def _setup_view(interior):
    view = {"format": interior["format"], "units": interior["units"],
            "rooms": [{k: r[k] for k in SETUP_ROOM if k in r} for r in interior["rooms"]]}
    if "building" in interior:
        view["building"] = copy.deepcopy(interior["building"])
    return view


def _restated(path, groups, **facts):
    request = json.loads(path.read_text(encoding="utf-8"))
    request["interior"].setdefault("building", {})["occupancy_groups"] = groups
    request["facts"].update(facts)
    return request


@pytest.mark.parametrize("path, groups, facts", [
    (TWELVE, ["R-3"], {}),                                   # its unit marks name twelve units
    (FOUR, ["R-3"], {"dwelling_units": 4}),                  # four dwelling units stated
    (FOUR, ["R-3"], {"use": "two_family", "dwelling_units": 4}),   # a two-family use beside four dwelling units
])
def test_a_stamp_from_setups_view_matches_the_checks_own_key(path, groups, facts):
    """The real Revit requests: the key Setup's light view gives (model_shows over the rooms' marks and levels alone,
    as GroupsShown.Rooms sends them) is the very key the check computes over its whole description, and a stamp
    written from it is honoured by the check (coordinator, 2026-12-26: never a stamp that can't match)."""
    from design_checker.__main__ import answer
    request = _restated(path, groups, **facts)
    shown = answer({"cmd": "model_shows", "id": 1, "protocol": "1.0", "interior": _setup_view(request["interior"]),
                    "facts": request["facts"]})
    assert shown["ok"], shown.get("error")
    card = shown["result"]["shown"].get("contradiction")
    assert card and card["confirmable"], card
    assert card["key"] == code_scope.confirm_key(request["facts"], request["interior"]["building"], request["interior"])
    stamped = copy.deepcopy(request)
    stamped["interior"]["building"][code_scope.GROUPS_CONFIRMED] = json.dumps(
        {"format": card["format"], "key": card["key"], "groups": card["groups"], "against": card["against"], "by": WHO,
         "at": DAY})
    scope = _answer(stamped)["which_code"]
    assert scope.get("confirmed") and scope["code"] is not None, scope


def test_the_card_before_any_check_is_the_hold_the_check_gives(twelve):
    held = twelve["held"]["which_code"]
    assert held["code"] is None and held["ask_headline"] == twelve["card"]["headline"]
    assert twelve["card"]["conflicts"][0]["why"] == held["why"] and twelve["card"]["confirmable"]


def test_the_cards_stamp_matches_in_the_check_and_the_rows_read_the_groups(twelve):
    """The key model_shows gives is the check's own: confirmed, the rows read Group R-3 exactly as an unheld check
    reads it, and every row whose rule reads the groups says whose confirmation it rests on."""
    scope = twelve["confirmed"]["which_code"]
    assert scope.get("ask_headline") not in code_scope.GROUP_CONFLICTS
    assert scope["confirmed"]["by"] == WHO and f"as {WHO} confirmed on {DAY}" in scope["why"]
    confirmed, unheld = _outcomes(twelve["confirmed"]), _outcomes(twelve["unheld"])
    same = [k for k in confirmed if k in unheld]
    assert len(same) > 100 and all(confirmed[k] == unheld[k] for k in same), \
        [(k, confirmed[k], unheld[k]) for k in same if confirmed[k] != unheld[k]][:5]
    from design_checker import egress
    items = twelve["confirmed"]["view"]["items"]
    cited = [i for i in items if i.get("groups_confirmed")]
    assert len(cited) > 10 and all(f"as {WHO} confirmed on {DAY}" in i["reason"] for i in cited)
    # each a row whose rule reads the groups, and every such row cites it
    rules = {r["id"]: r for law in egress.laws(json.loads(TWELVE.read_text(encoding="utf-8"))["facts"]["jurisdiction"])
             ["laws"] for r in law["rules"] if isinstance(r, dict)}
    reading = [i for i in items if i.get("rule") in rules and egress._reads_groups(rules[i["rule"]])]
    assert reading and all(i.get("groups_confirmed") for i in reading)
    # and the held check said none of it
    assert not [i for i in twelve["held"]["view"]["items"] if i.get("groups_confirmed")]


# ---- Rhino ------------------------------------------------------------------------------------------------------------

def test_rhino_never_states_the_groups_so_never_confirms_them():
    """Rhino sends no occupancy groups (host_core's stated facts hold none), so no group conflict arises there and it
    never writes or sends a confirmation."""
    from design_checker.host_core import facts as host_facts
    assert "occupancy_groups" not in host_facts.STATED_FACTS
    assert code_scope.GROUPS_CONFIRMED not in host_facts.STATED_FACTS
    from host_source import host_files, host_text_of
    for path in host_files("rhino", scripts=True):
        text = host_text_of(path, purpose="lint")
        assert "groups_confirmed" not in text and "occupancy_groups" not in text, path
