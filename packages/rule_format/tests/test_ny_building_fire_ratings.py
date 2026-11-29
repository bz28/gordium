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
    is the add-in's evidence only, after five rounds of review each found shapes it missed)."""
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
