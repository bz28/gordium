"""GOD-249: a stair's door out derived at grade with its landing read to 36 in, not 44 in, only where every stated
occupancy group of the building is R-3 or U (BCNYS 1010.1.5's exception: "Landing length in the direction of travel
in Groups R-3 and U and within individual units of Group R-2 need not exceed 36 inches"). Anything else, a mixed
building, a group missing, a list empty or not a list, a name not known, reads the 44 in landing (the safe side: a
longer landing only refuses more doors). And a door its landing alone refuses says why, with the length read."""

import itertools
import sys
from pathlib import Path

import pytest

from model_measurement.routes import _discharging, _say_landings, _short_landing, measure, work_area
from model_measurement.routes.floor import read

sys.path.insert(0, str(Path(__file__).parent))   # the four-unit helpers (skeptic A: --import-mode=importlib alone)
from test_routes_door_ground import EAST, WEST, _four_unit


def _door(l44, l36, facts):
    """The four-unit eval's two stair doors out, the ground at their floors, landings as given (None: not sent)."""
    d = _four_unit([0, 0, 0])
    for o in d["openings"]:
        o.pop("landing_low")
        if l44 is not None:
            o["landing_low"] = l44
        if l36 is not None:
            o["landing_low_36"] = l36
    return _discharging(read(d).stories, d, None, None, facts)


# a drop between 36 and 44 in out: the 36 in landing at grade, the 44 in one 6 in down
SHORT_ONLY = (-0.5, 0.0)


@pytest.mark.parametrize("groups, short", [
    (["R-3"], True),
    (["U"], True),
    (["R-3", "U"], True),
    (["R-3", "R-3"], True),
    (["R-3", "R-2"], False),        # mixed: an R-2 part (its landings outside a unit are 44 in)
    (["R-3", "B"], False),          # mixed: a business part
    (["R-3", "A-3"], False),
    (["R-2"], False),               # R-2 alone: "within individual units" only, never the building's stair door
    (["B"], False),
    ([], False),                    # stated empty: no group known
    (None, False),                  # not stated
    ("R-3", False),                 # not a list
    (["r-3"], False),               # a name not known as written
    (["R-3", None], False),
    (["R-3", 3], False),
])
def test_36_in_only_where_every_group_is_r3_or_u(groups, short):
    facts = {"r3_decided": True} if groups is None else {"r3_decided": True, "occupancy_groups": groups}
    assert _short_landing(facts) is short
    got = _door(*SHORT_ONLY, facts)
    assert (WEST in got and EAST in got) is short


def test_without_facts_44_in():
    assert _short_landing(None) is False and _short_landing({"r3_decided": True, "occupancy_group": "R-3"}) is False   # never the tag
    assert WEST not in _door(*SHORT_ONLY, None)


def test_a_mixed_building_tagged_by_its_one_group_measure_is_still_mixed():
    # code_scope.building_measures gives occupancy_group "mixed" for R-3 with U; the groups decide, not the tag
    assert _short_landing({"occupancy_group": "mixed", "r3_decided": True, "occupancy_groups": ["R-3", "U"]}) is True
    assert _short_landing({"occupancy_group": "R-3", "r3_decided": True, "occupancy_groups": ["R-3", "B"]}) is False


@pytest.mark.parametrize("l44, l36, short, derived, why", [
    (0.0, None, True, True, "36 in not sent (an older add-in, Rhino): the 44 in landing, at grade"),
    (-0.5, None, True, False, "36 in not sent: the 44 in landing's drop refuses it"),
    (None, 0.0, False, False, "a mixed building with only the 36 in landing read: never at grade"),
    (None, 0.0, True, True, "R-3 with the 44 in landing unread past 36 in (a hole there): the 36 in one decides"),
    (None, None, True, False, "neither read"),
    (0.0, -0.5, True, False, "a 36 in landing lower than the 44 in one can't be: refused"),
    (0.0, -0.5, False, False, "the same, in a mixed building"),
    (-0.06, -0.06, True, False, "both 0.72 in down"),
    (-1.28 / 12, -1.05 / 12, True, False, "a lawn at RCNYS R401.3's 5 percent: under either by more than 1/2 in"),
])
def test_which_landing_decides(l44, l36, short, derived, why):
    facts = {"r3_decided": True, "occupancy_groups": ["R-3"] if short else ["R-3", "R-2"]}
    got = _door(l44, l36, facts)
    assert (WEST in got and EAST in got) is derived, why


def test_never_derived_where_44_in_refuses_and_the_building_is_not_all_r3_or_u():
    """Brute force: every pair of landings (read or not, within a range of drops) and every set of groups: the door
    is derived only where the landing the law asks for (36 in for all R-3/U, else 44 in) is read and within 1/2 in,
    and never where the 44 in one is read and refuses outside all-R-3/U."""
    values = [None, 0.0, -0.04, -0.045, -0.2, -1.0]
    sets = [["R-3"], ["U"], ["R-3", "U"], ["R-3", "R-2"], ["R-2"], ["B", "U"], [], None]
    for l44, l36, groups in itertools.product(values, values, sets):
        facts = {"r3_decided": True} if groups is None else {"r3_decided": True, "occupancy_groups": groups}
        short = groups is not None and bool(groups) and set(groups) <= {"R-3", "U"}
        got = _door(l44, l36, facts)
        derived = WEST in got and EAST in got
        consistent = l44 is None or l36 is None or l36 >= l44 - 1e-6
        asks = l36 if short and l36 is not None else l44
        want = consistent and asks is not None and asks * 12 >= -0.5 - 1e-9
        assert derived is want, (l44, l36, groups)
        if not short and l44 is not None and l44 * 12 < -0.5 - 1e-9:
            assert not derived


def test_a_door_its_landing_refuses_says_why_and_the_length():
    d = _four_unit([0, 0, 0])
    for o in d["openings"]:
        o["landing_low"] = -1.28 / 12
        o["landing_low_36"] = -1.05 / 12
    got = _discharging(read(d).stories, d, None, None, {"r3_decided": True, "occupancy_groups": ["R-3"]})
    said = list(got.through.values())
    assert any("36 in landing" in w and "R401.3's 5 percent" in w and "Draw the landing" in w for w in said), said
    mixed = _discharging(read(d).stories, d, None, None, {"r3_decided": True, "occupancy_groups": ["R-3", "B"]})
    assert any("44 in landing" in w for w in mixed.through.values())
    at_grade = _four_unit([0, 0, 0])
    ok = _discharging(read(at_grade).stories, at_grade, None, None, {"r3_decided": True, "occupancy_groups": ["R-3"]})
    assert not any("landing" in w for w in ok.through.values())


def test_the_ground_words_say_the_length_read():
    assert work_area.door_ground(False) == work_area.DOOR_GROUND and "44 in landing" in work_area.DOOR_GROUND
    assert "36 in landing" in work_area.door_ground(True, 36)
    d = _four_unit([0, 0, 0])
    for o in d["openings"]:
        o["landing_low_36"] = 0
    assert "36 in landing" in _discharging(read(d).stories, d, None, None, {"r3_decided": True, "occupancy_groups": ["U"]}).ground
    assert "44 in landing" in _discharging(read(d).stories, d, None, None, {"r3_decided": True, "occupancy_groups": ["U", "B"]}).ground


def _said(ground, bottom, l44, l36, groups):
    d = _four_unit(ground)
    for o in d["openings"]:
        o.pop("landing_low")
        o["clear_bottom_between"] = bottom
        if l44 is not None:
            o["landing_low"] = l44
        if l36 is not None:
            o["landing_low_36"] = l36
    got = _discharging(read(d).stories, d, None, None, {"r3_decided": True, "occupancy_groups": groups})
    return [w for w in got.through.values() if "landing" in w]


def test_the_landing_reason_only_where_the_landing_alone_refuses():
    """Skeptic B: each guard of _landing_refused pinned."""
    # a 7 in stoop with the landing as low: refused by its floor, never told it's the landing
    assert _said([-7 / 12] * 3, [0, 0.25], -7 / 12, None, ["R-3", "B"]) == []
    # no landing read at the length asked (only 36 in sent, a mixed building): nothing to say of a fall
    assert _said([0, 0, 0], [0, 0.25], None, -1.0, ["R-3", "B"]) == []
    # R-3 with only 44 in sent: the 44 in landing decides, and is the one named
    said = _said([0, 0, 0], [0, 0.25], -1.28 / 12, None, ["R-3"])
    assert len(said) == 2 and all("44 in landing" in w for w in said), said      # each stair's door
    # the door's bottom 0.4 in up, the landing 0.2 in under the floor: the bottom's, so the words name it too
    said = _said([0, 0, 0], [0.4 / 12, 0.5 / 12], -0.2 / 12, None, ["R-3", "B"])
    assert len(said) == 2 and all("under its floor or the bottom of its opening" in w for w in said), said


def test_a_landing_reason_never_replaces_a_stairs_1028_2_words():
    through = {("L1", "s"): "S discharges through this level (1028.2)"}
    _say_landings(through, {"s": "its landing", "t": "its landing"}, "L1")
    assert through == {("L1", "s"): "S discharges through this level (1028.2)", ("L1", "t"): "its landing"}


def _stoop(groups, **building):
    """The four-unit house, each stair door on a 36 in stoop at grade with the ground 6 in down past it."""
    d = _four_unit([0, 0, 0])
    for o in d["openings"]:
        o["landing_low"], o["landing_low_36"] = -0.5, 0.0
    return d, {"r3_decided": True, "occupancy_groups": groups, **building}


def test_r3_stated_but_the_model_shows_3_or_more_units_reads_44_in():
    """The coordinator (skeptic A's observation): a building with more than two dwelling units is Group R-2 (BCNYS
    310.3, 310.4), whatever is stated; the model's count, where it shows 3 or more, reads 44 in, and says why."""
    from model_measurement.routes import _units_shown, _stair_points
    d, facts = _stoop(["R-3"])
    floor = read(d)
    assert _units_shown(floor.stories, {r["id"]: r for r in d["rooms"]}, _stair_points(d, None, None), d) == (0, False)
    assert WEST in _discharging(floor.stories, d, None, None, facts)   # not counted (its stairs not all ticked): kept
    for r in d["rooms"]:                                          # the architect's unit marks: 2 a story, 4 in all
        if r["name"].startswith("Apartment"):
            r["unit"] = r["name"]
    floor = read(d)
    items = {r["id"]: r for r in d["rooms"]}
    shown, unsure = _units_shown(floor.stories, items, _stair_points(d, None, None), d)
    assert shown >= 3 and not unsure, shown                                      # the four-unit eval shows its units
    assert WEST in _discharging(floor.stories, d, None, None, facts, units_shown=2)   # at most 2: R-3 stands
    got = _discharging(floor.stories, d, None, None, facts, units_shown=shown)
    assert WEST not in got and EAST not in got
    said = " ".join(got.through.values())
    assert work_area.LONG_UNITS.format(n=shown, groups="Group R-3 is") in said and "44 in landing" in said, said
    out = measure(d, facts=facts)                                 # end to end: measure counts them itself
    words = repr(out)
    assert "36 in landing" not in words and work_area.LONG_UNITS.format(n=shown, groups="Group R-3 is") in words


def test_accessory_occupancies_stated_read_44_in():
    """The coordinator: an accessory occupancy is classified by its own group (BCNYS 508.2.1), which the list may not
    name; stated yes, 44 in, said why; stated no or not stated, the list decides."""
    d, facts = _stoop(["R-3"], accessory_occupancies=True)
    floor = read(d)
    got = _discharging(floor.stories, d, None, None, facts)
    assert WEST not in got
    assert any(work_area.LONG_ACCESSORY in w for w in got.through.values())
    for no in ({"accessory_occupancies": False}, {}):
        d, facts = _stoop(["R-3"], **no)
        assert WEST in _discharging(read(d).stories, d, None, None, facts)
    assert _short_landing({"r3_decided": True, "occupancy_groups": ["U"], "accessory_occupancies": True}) is False


def test_a_unit_name_on_several_stories_reads_44_in():
    """The coordinator, round 3: the same unit name on more than one story leaves the count unsure (a duplex, each
    unit on both floors; or a triplex marked "Unit A" on each of 3 stories, which counted once would be 1): the 44 in
    landing, said plainly, never "Group R-2". Names on one story count apart."""
    from model_measurement.routes import _units_shown, _stair_points
    d, facts = _stoop(["R-3"])
    for r in d["rooms"]:                                          # the duplex: Unit South, Unit North on both floors
        if r["name"].startswith("Apartment"):
            r["unit"] = "Unit " + r["name"].split()[1]
    floor = read(d)
    items = {r["id"]: r for r in d["rooms"]}
    assert _units_shown(floor.stories, items, _stair_points(d, None, None), d) == (4, True)
    out = repr(measure(d, facts=facts))
    assert work_area.LONG_MARKS in out and "Group R-2 (" not in out and "36 in landing" not in out
    names = {"L1N": "Unit A", "L1S": "Unit B", "L2N": "Unit A", "L2S": "Unit C"}   # one name repeated, others not:
    for r in d["rooms"]:                                          # as a triplex's "Unit A" on each story, unsure
        if r["id"] in names:
            r["unit"] = names[r["id"]]
    shown, unsure = _units_shown(read(d).stories, {r["id"]: r for r in d["rooms"]}, _stair_points(d, None, None), d)
    assert unsure and shown == 4, shown
    got = _discharging(read(d).stories, d, None, None, facts, shown, unsure)
    assert WEST not in got and any(work_area.LONG_MARKS in w for w in got.through.values())
    for r in d["rooms"]:                                          # distinct names on one story: counted apart
        if r["name"].startswith("Apartment"):
            r["unit"] = r["name"]
    assert _units_shown(read(d).stories, {r["id"]: r for r in d["rooms"]}, _stair_points(d, None, None), d) == (4, False)


def test_the_units_words_name_the_groups_stated():
    """Round 3, a skeptic: U stated, never told R-3 is."""
    d, facts = _stoop(["U"])
    for r in d["rooms"]:
        if r["name"].startswith("Apartment"):
            r["unit"] = r["name"]
    out = repr(measure(d, facts=facts))
    assert work_area.LONG_UNITS.format(n=4, groups="Group U is") in out and "Group R-3 is stated" not in out
    d, facts = _stoop(["R-3", "U"])
    for r in d["rooms"]:
        if r["name"].startswith("Apartment"):
            r["unit"] = r["name"]
    assert work_area.LONG_UNITS.format(n=4, groups="Groups R-3 and U are") in repr(measure(d, facts=facts))


def test_the_44_in_note_only_where_the_groups_alone_allow_36_in():
    """Round 3, a skeptic: a B building with accessory occupancies stated was told 36 in would have applied."""
    d, facts = _stoop(["B"], accessory_occupancies=True)
    got = _discharging(read(d).stories, d, None, None, facts)
    said = " ".join(got.through.values())
    assert "44 in landing" in said and work_area.LONG_ACCESSORY not in said, said
    d, facts = _stoop(["R-3"], r3_decided=False, decided_why="3 dwelling units in one building")
    said = " ".join(_discharging(read(d).stories, d, None, None, facts).through.values())
    assert work_area.LONG_DECIDED.format(why="3 dwelling units in one building") in said, said


def test_36_in_only_where_the_code_decision_settles_the_building():
    """The coordinator (one source of truth): code_scope.decide's own answer, never a count worked out again; not
    settled (no answer, or one held at review) reads 44 in and says so."""
    for facts in ({"occupancy_groups": ["R-3"]}, {"occupancy_groups": ["R-3"], "r3_decided": False},
                  {"occupancy_groups": ["R-3"], "r3_decided": "yes"}):
        assert _short_landing(facts) is False, facts
        d, _ = _stoop(["R-3"])
        got = _discharging(read(d).stories, d, None, None, facts)
        assert WEST not in got and any("Gordium reads 36 in only where its code decision settles" in w for w in got.through.values())
