"""The building facts' marks, PR D (docs/decisions/2026-11-28_revit_marks_building_facts.md): three rules on the fire
ratings Gordium reads from what Revit already holds (the walls' and doors' Fire Rating, as typed). Each walked over
every rating, group (one, two or more, not stated) and atrium fact against an oracle written from the law's words,
never from the rules: never a pass short of what the law asks, never a fail where an exception may apply.

- 1023.2 and 1024.3: an exit enclosure's walls rated at least 1 hour, 2 hours where it connects four stories or more,
  and never less than the floor assembly it penetrates (need not exceed 2 hours); exceptions: Group I-3 (408.3.8's
  glazing), an exit stairway within an atrium (404.6); 510.2 never under 1 hour (p.151: 2 hours through the horizontal
  assembly, 1 hour above it).
- Table 716.1(2): a door in a 2-hour exit enclosure's fire barrier rated 1 1/2 hours, in a 1-hour one 1 hour; Group I-3's
  3/4-hour exit doors (408.3.8 item 2); an atrium's stairway.
- Table 716.1(2) and 716.2.2.1: a door in a rated corridor's wall rated 20 minutes; Group I-2's corridor doors need no
  rating (407.3.1); a Group A-1 multitheater's corridors may have unprotected openings (716.2.2.1 exception 3); a corridor
  stated over 1 hour may be a fire barrier too (Table 1020.2 asks none more), and so may a door's own wall rated over
  1 hour or not read; an exterior door is in the exterior wall.
- 1023.7: an exit stairway's exterior walls follow 705 and may be unrated, so the walls rule fails only where every
  wall bounding the space is under 1 hour."""

import itertools

import pytest

from design_checker import code_scope
from rule_format import parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
GROUPS = [None, ["B"], ["R-2"], ["I-2"], ["I-3"], ["A-1"], ["A-2", "B"], ["R-2", "I-3"]]
ATRIUM = [None, True, False]
HOURS = [None, 0, 0.5, 0.75, 1, 1.25, 1.5, 2, 3]


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def book():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def _row(rule, kind, measures, building, allowed):
    values = code_scope.building_measures(building)
    [row] = parts.rows(rule, {kind: [{"id": "p1", "name": "p1", "measures": measures}]}, values, allowed)
    return row["outcome"]


def _building(groups, atrium):
    b = {"occupancy_groups": groups, "building_has_atrium": atrium}
    return {k: v for k, v in b.items() if v is not None}


def _exception_may_apply(groups, atrium):
    """Group I-3 may be the building's (stated, among two or more, or not stated), or an atrium isn't ruled out."""
    return groups is None or "I-3" in groups or len(groups) > 1 or atrium is not False


def _walls_law(least, most, groups, atrium, complete=None):
    """`least` and `most`: the lowest and highest of the walls' ratings. An exterior wall may be unrated (1023.7: an
    exit stairway's exterior walls per 705), so the enclosure's own walls are known under 1 hour only where every wall
    is (review round 3 of PR D). `complete`: the walls shown to be every wall round the room on its story (PR E)."""
    if least is None:
        return {"needs_review"}
    if least >= 2:
        # no enclosure asks more (need not exceed 2 hours): met where the walls read are every wall round it, which the
        # rule passes on only with the walls measured complete (never measured yet: PR E converted)
        return {"pass"} if complete is True else {"needs_review"}
    if most >= 1:
        return {"needs_review"}               # 2 hours at four stories or more, the floor's rating, an exterior wall
    return {"needs_review"} if _exception_may_apply(groups, atrium) else {"fail"}


def _enclosure_door_law(rating, groups, atrium):
    if rating is None:
        return {"needs_review"}
    if rating >= 1.5:
        # meets either enclosure row, but the wall may also be a fire wall's or a 3- or 4-hour fire barrier's (3
        # hours), and which wall the door is in is the model's rooms' say: never a pass yet
        return {"needs_review"}
    if rating >= 1:
        return {"needs_review"}               # a 2-hour barrier asks 1 1/2: the required rating isn't read
    return {"needs_review"} if _exception_may_apply(groups, atrium) else {"fail"}


def _corridor_door_law(minutes, groups, corridor, wall):
    """A corridor rated over 1 hour (none is asked more, Table 1020.2) may be a fire barrier too, and so may a door's
    own wall rated over 1 hour or not read (a fire barrier's or a shaft's doors are rated 1 hour or more, Table
    716.1(2)): a person checks; Group I-2's corridor doors (407.3.1) and a Group A-1 multitheater's unprotected
    openings (716.2.2.1 exception 3)."""
    if minutes is None:
        return {"needs_review"}
    if minutes >= 20:
        return {"needs_review"}               # the wall may ask more (a shaft's, a fire barrier's): never a pass yet
    may = groups is None or len(groups) > 1 or groups[0] in ("I-2", "A-1")
    return {"needs_review"} if may else {"fail"}


def test_the_enclosure_walls_rule_gives_the_laws_answer(book, ctx):
    rule, allowed, wrong = book["general.bc_1023_2_exit_enclosure_walls_rating"], ctx.allowed(), []
    for least, most, groups, atrium, complete in itertools.product(HOURS, HOURS, GROUPS, ATRIUM, (None, True)):
        if (least is None) != (most is None) or (least is not None and most < least):
            continue
        m = {"space_is_exit": True, **({} if least is None else {"space_enclosure_rating_hours": least,
                                                                  "space_enclosure_rating_most_hours": most}),
             **({} if complete is None else {"space_enclosure_walls_complete": complete})}
        got = _row(rule, "space", m, _building(groups, atrium), allowed)
        if got not in _walls_law(least, most, groups, atrium, complete):
            wrong.append((least, most, groups, atrium, complete, got))
        assert _row(rule, "space", dict(m, space_is_exit=False, space_holds_stairs=False), _building(groups, atrium),
                    allowed) == "not_applicable"
        # a room holding a flight with no exit door into it on this story (its discharge story), or stairs not placed:
        # its enclosure is 1023.2's all the same, never "not applicable" (the skeptics' check of PR D)
        bare = {"space_is_exit": False}
        for held in ({"space_holds_stairs": True}, {}):
            assert _row(rule, "space", dict(bare, **held), _building(groups, atrium), allowed) == "needs_review", held
        unknown = {k: v for k, v in m.items() if k != "space_is_exit"}        # whether it is an exit not known
        assert _row(rule, "space", unknown, _building(groups, atrium), allowed) in \
            (_walls_law(least, most, groups, atrium, complete) - {"pass"}) | {"needs_review"}
    assert not wrong, wrong[:5]


def test_the_enclosure_door_rule_gives_the_laws_answer(book, ctx):
    rule, allowed, wrong = book["general.bc_table_716_1_2__exit_enclosure_doors_rating"], ctx.allowed(), []
    for rating, groups, atrium in itertools.product(HOURS, GROUPS, ATRIUM):
        m = {"moe_door_in_exit_enclosure": True, "moe_door_exterior": False,
             **({} if rating is None else {"moe_door_fire_rating_hours": rating})}
        got = _row(rule, "means_of_egress_door", m, _building(groups, atrium), allowed)
        if got not in _enclosure_door_law(rating, groups, atrium):
            wrong.append((rating, groups, atrium, got))
        for aside in ({"moe_door_in_exit_enclosure": False}, {"moe_door_exterior": True}):
            assert _row(rule, "means_of_egress_door", dict(m, **aside), _building(groups, atrium), allowed) == \
                "not_applicable", aside
        # whether the door is in an enclosure not known: never a pass or not applicable short of the law
        for k in ("moe_door_in_exit_enclosure", "moe_door_exterior"):
            unknown = {x: v for x, v in m.items() if x != k}
            assert _row(rule, "means_of_egress_door", unknown, _building(groups, atrium), allowed) in \
                (_enclosure_door_law(rating, groups, atrium) - {"pass"}) | {"needs_review"}, k
    assert not wrong, wrong[:5]


def test_the_corridor_door_rule_gives_the_laws_answer(book, ctx):
    rule, allowed, wrong = book["general.bc_table_716_1_2__corridor_doors_rating"], ctx.allowed(), []
    for minutes, groups, corridor, wall in itertools.product([None, 0, 15, 20, 45, 90], GROUPS, (0.5, 1, 1.5, 2),
                                                             (None, 0, 0.5, 1, 2)):
        m = {"moe_door_to_corridor": True, "moe_door_corridor_rating_hours": corridor,
             "moe_door_in_exit_enclosure": False, "moe_door_exterior": False,
             **({} if minutes is None else {"moe_door_fire_rating_minutes": minutes,
                                             "moe_door_fire_rating_hours": minutes / 60}),
             **({} if wall is None else {"moe_door_wall_rating_hours": wall})}
        got = _row(rule, "means_of_egress_door", m, _building(groups, None), allowed)
        if got not in _corridor_door_law(minutes, groups, corridor, wall):
            wrong.append((minutes, groups, corridor, wall, got))
        for aside in ({"moe_door_corridor_rating_hours": 0}, {"moe_door_in_exit_enclosure": True},
                      {"moe_door_exterior": True}, {"moe_door_to_corridor": False}):
            assert _row(rule, "means_of_egress_door", dict(m, **aside), _building(groups, None), allowed) == \
                "not_applicable", aside
    assert not wrong, wrong[:5]


def test_no_rule_passes_on_the_model_alone(book, ctx):
    """The coordinator's redesign of PR D: which room is an exit enclosure, a corridor or a shaft, and whether a wall
    list is complete, are read from the model's geometry, and every round found a false pass resting on them. So no
    rule passes on what is measured today: each pass waits on a measure never measured yet (PR E's proof of the walls
    is the add-in's evidence only, after five rounds of review each found shapes it missed). One narrowed exception
    (GOD-95): the corridor door rule passes a door whose two rooms Revit records are a rated corridor and a room the
    architect marks a unit's, on the building's statements (moe_door_corridor_unit_wall; never a room's walls), which
    the door here, with no such measure, never is."""
    allowed = ctx.allowed()
    walls = book["general.bc_1023_2_exit_enclosure_walls_rating"]
    m = {"space_is_exit": True, "space_enclosure_rating_hours": 4, "space_enclosure_rating_most_hours": 4}
    assert _row(walls, "space", m, _building(["B"], False), allowed) == "needs_review"
    assert _row(walls, "space", dict(m, space_enclosure_walls_complete=True), _building(["B"], False), allowed) == "pass"
    door = {"moe_door_in_exit_enclosure": True, "moe_door_exterior": False, "moe_door_fire_rating_hours": 4,
            "moe_door_to_corridor": True, "moe_door_corridor_rating_hours": 0.5, "moe_door_fire_rating_minutes": 240,
            "moe_door_wall_rating_hours": 0.5}
    assert _row(book["general.bc_table_716_1_2__exit_enclosure_doors_rating"], "means_of_egress_door", door,
                _building(["B"], False), allowed) == "needs_review"
    door = dict(door, moe_door_in_exit_enclosure=False)
    assert _row(book["general.bc_table_716_1_2__corridor_doors_rating"], "means_of_egress_door", door,
                _building(["R-2"], False), allowed) == "needs_review"
    # nothing measures, bounds or reads the two measures a pass needs: every line of code naming one only says why it
    # isn't measured (the final skeptics' check: parts.py decides a measure from `bounds` or `readings` without
    # looking at `not_measured`, so either one given would let a pass through)
    for name, allowed_lines in (("space_enclosure_walls_complete", 0), ("moe_door_required_rating_hours", 0)):
        hits = []
        for path in list((REPO / "packages").rglob("*.py")) + list((REPO / "apps").rglob("*.cs")):
            if "tests" in path.parts or "bin" in path.parts or "obj" in path.parts:
                continue
            for n, line in enumerate(path.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
                if name in line and '["not_measured"]' not in line:
                    hits.append((f"{path.relative_to(REPO)}:{n}", line.strip()))
        # nothing measures either (PR E converted: the walls' proof is the add-in's evidence only)
        assert len(hits) == allowed_lines, (name, hits)
        for _, line in hits:
            assert line == 'p["measures"]["space_enclosure_walls_complete"] = True', line


def test_the_oracles_catch_a_rule_loosened(book, ctx):
    # each oracle's own check: a rule passing at 1 hour, or failing an I-3 door, disagrees with it
    allowed = ctx.allowed()
    loose = dict(book["general.bc_1023_2_exit_enclosure_walls_rating"], check="space_enclosure_rating_hours >= 1",
                 review_when=[])
    got = _row(loose, "space", {"space_is_exit": True, "space_enclosure_rating_hours": 1,
                                "space_enclosure_rating_most_hours": 1}, _building(["B"], False), allowed)
    assert got not in _walls_law(1, 1, ["B"], False)
    exterior = dict(book["general.bc_1023_2_exit_enclosure_walls_rating"], review_when=[])   # an unrated exterior wall
    got = _row(exterior, "space", {"space_is_exit": True, "space_enclosure_rating_hours": 0,
                                   "space_enclosure_rating_most_hours": 2}, _building(["B"], False), allowed)
    assert got not in _walls_law(0, 2, ["B"], False)
    strict = dict(book["general.bc_table_716_1_2__exit_enclosure_doors_rating"], review_when=[])
    got = _row(strict, "means_of_egress_door", {"moe_door_in_exit_enclosure": True, "moe_door_exterior": False,
                                                "moe_door_fire_rating_hours": 0.75}, _building(["I-3"], False), allowed)
    assert got not in _enclosure_door_law(0.75, ["I-3"], False)


# GOD-95: a door joining a rated corridor to a dwelling unit's room alone (moe_door_corridor_unit_wall, measured from
# the rooms' marks: routes/doors.py). BCNYS 420.2 (p.127) makes fire partitions of walls between dwelling units, or
# between them and sleeping units or other occupancies, never of a unit's wall to its own building's corridor: that wall
# is the corridor's (708.1 item 3), whose doors Table 716.1(2) rates 20 minutes. The wall may still be a fire wall's
# (706), another fire barrier's (707.3) or another fire partition's (708.1: an elevator lobby's, item 4; units' 1-hour
# separations taken for 907.2.9.1's exception 1, item 7), each rating more, so a pass needs both stated none, one Group
# R, and the wall not stated rated beyond its corridor
STATED = (None, True, False)
R_GROUPS = [None, ["R-2"], ["R-3"], ["B"], ["R-2", "B"], ["I-2"]]


def _corridor_unit_law(minutes, groups, corridor, wall, fire_walls, separations):
    if minutes is None:
        return {"needs_review"}
    if minutes >= 20:
        sure = (wall is not None and wall <= corridor <= 1 and fire_walls is False and separations is False
                and groups is not None and len(groups) == 1 and groups[0].startswith("R-"))
        return {"pass"} if sure else {"needs_review"}
    return _corridor_door_law(minutes, groups, corridor, wall)


def test_the_corridor_door_rule_passes_a_units_door_only_where_the_law_and_the_statements_settle_it(book, ctx):
    rule, allowed, wrong = book["general.bc_table_716_1_2__corridor_doors_rating"], ctx.allowed(), []
    for minutes, groups, corridor, wall, fw, fs in itertools.product(
            [None, 0, 15, 20, 45], R_GROUPS, (0.5, 1, 2), (None, 0.5, 1, 2), STATED, STATED):
        m = {"moe_door_to_corridor": True, "moe_door_corridor_rating_hours": corridor,
             "moe_door_in_exit_enclosure": False, "moe_door_exterior": False, "moe_door_corridor_unit_wall": True,
             **({} if minutes is None else {"moe_door_fire_rating_minutes": minutes,
                                             "moe_door_fire_rating_hours": minutes / 60}),
             **({} if wall is None else {"moe_door_wall_rating_hours": wall})}
        b = {**_building(groups, None), **{k: v for k, v in (("fire_walls", fw), ("other_fire_separations", fs))
                                           if v is not None}}
        got = _row(rule, "means_of_egress_door", m, b, allowed)
        if got not in _corridor_unit_law(minutes, groups, corridor, wall, fw, fs):
            wrong.append((minutes, groups, corridor, wall, fw, fs, got))
        if got == "pass":                       # the same door with the corridor-unit wall not measured: never a pass
            m2 = {k: v for k, v in m.items() if k != "moe_door_corridor_unit_wall"}
            assert _row(rule, "means_of_egress_door", m2, b, allowed) == "needs_review"
    assert not wrong, wrong[:5]


def test_the_corridor_unit_oracle_catches_a_guard_dropped(book, ctx):
    # each guard dropped from the rule's check makes the walk disagree with the oracle somewhere
    rule, allowed = book["general.bc_table_716_1_2__corridor_doors_rating"], ctx.allowed()
    m = {"moe_door_to_corridor": True, "moe_door_corridor_rating_hours": 1, "moe_door_in_exit_enclosure": False,
         "moe_door_exterior": False, "moe_door_corridor_unit_wall": True, "moe_door_fire_rating_minutes": 20,
         "moe_door_fire_rating_hours": 1 / 3, "moe_door_wall_rating_hours": 1}
    full = {"occupancy_groups": ["R-2"], "fire_walls": False, "other_fire_separations": False}
    assert _row(rule, "means_of_egress_door", m, full, allowed) == "pass"
    for guard, short in (("not fire_walls and ", {**full, "fire_walls": None}),
                         ("not other_fire_separations and ", {**full, "other_fire_separations": True}),
                         ("moe_door_wall_rating_hours <= moe_door_corridor_rating_hours and ", None)):
        loose = dict(rule, check=rule["check"].replace(guard, ""), review_when=[])
        assert loose["check"] != rule["check"], guard
        measures, b = (m, short) if short else ({**m, "moe_door_wall_rating_hours": 2}, full)
        assert _row(rule, "means_of_egress_door", measures, b, allowed) == "needs_review", guard
        assert _row(loose, "means_of_egress_door", measures, b, allowed) == "pass", guard


def test_no_where_provided_feature_helps_a_pass(book):
    # review round 1 of GOD-95: a where-provided feature's No only ever sets rows aside
    # (docs/decisions/2026-12-01_where_provided_features.md), so none is read in a rule's check or review_when
    from rule_format import formula
    for rule in book.values():
        read = set().union(*(formula.names(t) for t in [rule.get("check"), rule.get("met_when")]
                             + [r.get("when") for r in rule.get("review_when") or []] if isinstance(t, str)))
        assert not read & set(code_scope.WHERE_PROVIDED), (rule["id"], sorted(read & set(code_scope.WHERE_PROVIDED)))


@pytest.mark.parametrize("shows, interior", [
    ({"horizontal_exits": True}, None),                                    # the architect's own answer
    ({"building_has_atrium": True}, None),
    ({"discharge_vestibule_fire_partition": True}, None),                  # review round 4
    ({"exit_passageways": True}, None),                                    # review round 5
    ({}, {"doors": [{"id": "x", "name": "x", "exit_kind": "exit_passageway", "exit_id": "p"}]}),
    ({}, {"doors": [{"id": "h", "name": "h", "exit_kind": "horizontal_exit", "exit_id": "x"}]}),   # the model's door
    ({}, {"doors": "x"}),                                       # review round 14: doors that can't be read may show one
    ({}, {"doors": [{"id": "d", "name": "d", "exit_kind": "not_a_kind"}]}),   # an exit mark that can't be read
])
def test_a_stated_no_other_separation_beside_a_horizontal_exit_or_an_atrium_is_not_read(book, ctx, shows, interior):
    # review round 3 of GOD-95: a horizontal exit's (1026.2) or an atrium's (404.6) separation is a fire barrier, so a
    # No to other fire separations beside one is contradicted: never a pass resting on it
    building = {"occupancy_groups": ["R-2"], "fire_walls": False, "other_fire_separations": False, **shows}
    values = code_scope.building_measures(building, interior)
    assert "other_fire_separations" not in values
    assert "other_fire_separations" in values[code_scope.FEATURE_CLASHES]
    rule = book["general.bc_table_716_1_2__corridor_doors_rating"]
    door = {"moe_door_to_corridor": True, "moe_door_corridor_rating_hours": 1, "moe_door_in_exit_enclosure": False,
            "moe_door_exterior": False, "moe_door_corridor_unit_wall": True, "moe_door_wall_rating_hours": 1,
            "moe_door_fire_rating_minutes": 20, "moe_door_fire_rating_hours": 0.3333}
    [row] = parts.rows(rule, {"means_of_egress_door": [{"id": "p1", "name": "p1", "measures": door}]}, values,
                       ctx.allowed())
    assert row["outcome"] == "needs_review"
    plain = code_scope.building_measures({"occupancy_groups": ["R-2"], "fire_walls": False,
                                          "other_fire_separations": False})
    [row] = parts.rows(rule, {"means_of_egress_door": [{"id": "p1", "name": "p1", "measures": door}]}, plain,
                       ctx.allowed())
    assert row["outcome"] == "pass"                                       # and without either, it passes


def test_the_other_separations_question_covers_exit_passageways():
    # review round 6 of GOD-95: an exit passageway drawn as a corridor, no door marked entering it, shows nowhere,
    # so the architect's No must cover it (its walls are fire barriers, 1024.3, whose doors are rated more)
    from design_checker import ui_data
    asked = ui_data.FIELD_HEADLINES["building.other_fire_separations"]
    assert "an exit passageway (1024)" in asked and "shafts and exit passageways" not in asked
    from design_checker import each_part                               # review round 7: its plain name too
    named = each_part.MEASURE_NAMES["other_fire_separations"]
    assert "exit passageway" in named and "exit enclosures" not in named


def test_a_building_stated_of_more_than_one_type_never_reads_a_no_to_fire_walls(book, ctx):
    # review round 8 of GOD-95: "mixed" is portions separated by fire walls (503.1) or 510's fire barriers
    building = {"occupancy_groups": ["R-2"], "fire_walls": False, "other_fire_separations": False,
                "construction_type": "mixed"}
    values = code_scope.building_measures(building)
    assert "fire_walls" not in values and "other_fire_separations" not in values
    assert {"fire_walls", "other_fire_separations"} <= set(values[code_scope.FEATURE_CLASHES])
    rule = book["general.bc_table_716_1_2__corridor_doors_rating"]
    door = {"moe_door_to_corridor": True, "moe_door_corridor_rating_hours": 1, "moe_door_in_exit_enclosure": False,
            "moe_door_exterior": False, "moe_door_corridor_unit_wall": True, "moe_door_wall_rating_hours": 1,
            "moe_door_fire_rating_minutes": 20, "moe_door_fire_rating_hours": 0.3333}
    [row] = parts.rows(rule, {"means_of_egress_door": [{"id": "p1", "name": "p1", "measures": door}]}, values,
                       ctx.allowed())
    assert row["outcome"] == "needs_review"
    one = code_scope.building_measures({**building, "construction_type": "VA"})
    assert one["fire_walls"] is False and one["other_fire_separations"] is False


@pytest.mark.parametrize("values, building, interior", [
    ({}, {"horizontal_exits": True}, None),
    ({"construction_type": "mixed"}, {}, None),
    ({}, {}, {"doors": [{"id": "h", "name": "h", "exit_kind": "horizontal_exit", "exit_id": "x"}]}),
    ({}, None, None),                                                    # nothing contradicts: the Nos hold
    ({}, {"other_fire_separations": "x", "horizontal_exits": True}, None),   # round 11: the block's unreadable
    ({}, {"fire_walls": 2, "other_fire_separations": 2, "construction_type": "mixed"}, None),   # answer outranks
    ({}, {"fire_walls": "x"}, None),                                     # the values' No
], ids=["block_horizontal_exit", "values_mixed", "model_horizontal_exit", "no_clash", "block_unreadable_beside_exit",
        "block_unreadable_mixed", "block_unreadable"])
def test_a_no_sent_in_the_values_is_set_aside_as_in_the_block(book, ctx, values, building, interior):
    # review round 10 of GOD-95: the state-law path sends the facts in the check's values (code_books.stated_values);
    # a No building_measures sets aside must not be read back from them
    from design_checker import egress
    sent = {"occupancy_groups": ["R-2"], "fire_walls": False, "other_fire_separations": False, **values}
    got, allowed = egress._law_values({"scope": code_scope.BUILDING}, sent, ctx.allowed(), building, interior, None)
    door = {"moe_door_to_corridor": True, "moe_door_corridor_rating_hours": 1, "moe_door_in_exit_enclosure": False,
            "moe_door_exterior": False, "moe_door_corridor_unit_wall": True, "moe_door_wall_rating_hours": 1,
            "moe_door_fire_rating_minutes": 20, "moe_door_fire_rating_hours": 0.3333}
    [row] = parts.rows(book["general.bc_table_716_1_2__corridor_doors_rating"],
                       {"means_of_egress_door": [{"id": "p1", "name": "p1", "measures": door}]}, got, allowed)
    clashed = got.get(code_scope.FEATURE_CLASHES) or {}
    unread = isinstance(building, dict) and any(not isinstance(building.get(k, False), bool)
                                                for k in code_scope.STATEMENTS_A_PASS_RESTS_ON)
    assert row["outcome"] == ("pass" if not clashed and not unread else "needs_review")
    assert not (set(clashed) & {k for k, v in got.items() if v is False})
    if unread:
        assert not any(got.get(k) is False for k in code_scope.STATEMENTS_A_PASS_RESTS_ON if k in building)


def test_a_clashed_fact_outside_the_stripped_sets_is_never_read_back_from_the_values(ctx, monkeypatch):
    # review round 12 of GOD-95: any fact building_measures sets aside as contradicted, not only today's, stays out
    from design_checker import egress
    fact = "care_facility"
    assert fact not in set(code_scope.WHERE_PROVIDED) | {code_scope.RAMPS} | set(code_scope.STATEMENTS_A_PASS_RESTS_ON)
    real = code_scope.building_measures

    def clashing(facts, *a, **k):
        out = real(facts, *a, **k)
        out.pop(fact, None)
        out[code_scope.FEATURE_CLASHES] = {**(out.get(code_scope.FEATURE_CLASHES) or {}), fact: "shown"}
        return out
    monkeypatch.setattr(code_scope, "building_measures", clashing)
    got, _ = egress._law_values({"scope": code_scope.BUILDING}, {"occupancy_groups": ["R-2"], fact: False},
                                ctx.allowed(), None, None, None)
    assert fact not in got


@pytest.mark.parametrize("said", [{"construction_type": "IIIB and VB"}, {"building_has_atrium": "maybe"},
                                  {"discharge_vestibule_fire_partition": 1}])
def test_an_unreadable_answer_that_may_contradict_the_nos_sets_them_aside(book, ctx, said):
    # review round 13 of GOD-95: an unread type may be more than one; an unread atrium or vestibule answer may be one
    values = code_scope.building_measures({"occupancy_groups": ["R-2"], "fire_walls": False,
                                           "other_fire_separations": False, **said})
    assert "other_fire_separations" not in values
    assert "other_fire_separations" in values[code_scope.FEATURE_CLASHES]
    if "construction_type" in said:
        assert "fire_walls" not in values
    door = {"moe_door_to_corridor": True, "moe_door_corridor_rating_hours": 1, "moe_door_in_exit_enclosure": False,
            "moe_door_exterior": False, "moe_door_corridor_unit_wall": True, "moe_door_wall_rating_hours": 1,
            "moe_door_fire_rating_minutes": 20, "moe_door_fire_rating_hours": 0.3333}
    [row] = parts.rows(book["general.bc_table_716_1_2__corridor_doors_rating"],
                       {"means_of_egress_door": [{"id": "p1", "name": "p1", "measures": door}]}, values, ctx.allowed())
    assert row["outcome"] == "needs_review"
