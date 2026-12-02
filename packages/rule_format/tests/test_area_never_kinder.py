"""More floor area is never kinder (the coordinator's condition on the floor-area PR, 2026-12-02). A room's floor area
(`space_floor_area`) is now measured from the host's outline whether or not its story's routes are, and that outline
never counts less floor than the room has (a column, a wall or shelving standing in it isn't taken off:
model_measurement.routes._floor_area). That is safe only where more area, and so more occupants (BCNYS 1004.5), never
makes a rule kinder. So every rule of every Building Code rulebook that reads a floor area or an occupant load worked
out from one is walked over each of its worked examples, the area or load raised step by step across every number
the rule names: its result may only stay or turn stricter (pass or not applicable, then needs review, then fail).

The one family where more is kinder is listed (KINDER): NFPA 101's day-care occupant load "not less than" one per 35
sq ft (16.1.7.1, 17.1.7.1), a story's load checked against `story_day_care_net_area`. That area is measured only where
every room on the story is read with its `floor` (routes.areas._rooms_known), from the same outlines the story's load
is then worked out from, so the two rise together and the floor-area change never reaches it
(model_measurement/tests/test_routes_floor_area.py pins that). A minimum floor area (a habitable room, a sleeping room,
an efficiency unit) reads the house measuring's own areas from `floor` alone, never these measures."""

import re

import pytest

from rule_format import formula, parts
from rule_format.rulebook import REPO, Context, load, outcome

FROM_AREA = {"space_floor_area", "space_occupant_load", "story_occupant_load", "corridor_occupant_load",
             "moe_door_occupant_load", "moe_door_area_occupant_load", "corridor_story_occupant_load",
             "story_occupant_loads_at_most"}
STRICTER = {"pass": 3, "not_applicable": 3, "met_as_stated": 2, "needs_review": 1, "fail": 0}
LAWS = ["new_york/new_york_state_building", "new_york/new_york_state_existing_building", "maine/maine_state"]
KINDER = {"general.nfpa_16_1_7_1_occupant_load": "story_occupant_load",
          "general.nfpa_17_1_7_1_occupant_load": "story_occupant_load"}


def _texts(rule):
    return [t for t in [rule.get("applies_when"), rule.get("check")] + [r.get("when") for r in rule.get("review_when", [])]
            if isinstance(t, str)]


def _steps(rule) -> list[float]:
    """Every number the rule names, a step either side of it, none and very many."""
    named = {float(x) for t in _texts(rule) for x in re.findall(r"(?<![\w.])(\d+(?:\.\d+)?)", t)}
    return sorted({0.0, 1e6} | {max(c + d, 0.0) for c in named for d in (-1, -0.5, 0, 0.5, 1)})


def _rules():
    for law in LAWS:
        folder = REPO / "regulations/jurisdictions" / law
        allowed = Context.for_jurisdiction(folder).allowed()
        for path in sorted((folder / "5_building_code_rules/drafted").glob("*.yaml")):
            for rule in load(path)["rules"]:
                names = set().union(*(formula.names(t) for t in _texts(rule))) if _texts(rule) else set()
                if names & FROM_AREA:
                    yield rule, names & FROM_AREA, allowed


def _turns_kinder(results) -> tuple | None:
    for (v0, o0), (v1, o1) in zip(results, results[1:]):
        if STRICTER[o1] > STRICTER[o0]:
            return v0, o0, v1, o1
    return None


@pytest.fixture(scope="module")
def rules():
    return list(_rules())


def _walk(rules):
    found, kinder = 0, {}
    for rule, read, allowed in rules:
        found += 1
        steps = _steps(rule)
        for ex in rule.get("examples", []):
            given = dict(ex.get("given") or {})
            if not parts.is_part_rule(rule):
                for m in sorted(read):
                    got = _turns_kinder([(v, outcome(rule, {**given, m: v}, allowed)) for v in steps])
                    if got:
                        kinder.setdefault(rule["id"], set()).add((m, got))
                continue
            own = set(parts.measure_kinds(rule["for_each"]))
            mine = read & own
            for p in (ex.get("parts") or {}).get(rule["for_each"], []):
                base = {**parts.building_values(given), **{m: v for m, v in (p.get("measures") or {}).items() if m in own}}
                # each alone, then all together (a room's area and its load rise as one: 100 sq ft a step)
                for m in sorted(mine) + ["together"]:
                    def at(v):
                        if m != "together":
                            return {**base, m: v}
                        return {**base, **{a: v * (100 if a == "space_floor_area" else 1) for a in mine}}
                    got = _turns_kinder([(v, parts.part_outcome(rule, at(v), allowed)) for v in steps])
                    if got:
                        kinder.setdefault(rule["id"], set()).add((m, got))
    return found, kinder


@pytest.fixture(scope="module")
def walked(rules):
    return _walk(rules)


def test_more_floor_area_or_occupants_never_turns_a_rule_kinder(walked):
    found, kinder = walked
    assert found >= 45, found                      # the walk isn't empty: every rule reading an area or a load
    unexpected = {r: k for r, k in kinder.items() if r not in KINDER}
    assert not unexpected, unexpected


def test_the_one_kinder_family_is_still_kinder_and_only_on_its_story_load(walked, rules):
    # listed, not merely tolerated: if it changes, the list (and the reasoning above) must be looked at again
    _, kinder = walked
    assert set(kinder) == set(KINDER), set(kinder) ^ set(KINDER)
    for rid, measure in KINDER.items():
        assert {m for m, _ in kinder[rid]} <= {measure, "together"}, kinder[rid]
        rule = next(r for r, _, _ in rules if r["id"] == rid)
        assert "story_day_care_net_area" in rule["check"], rule["check"]


def test_the_walk_finds_a_rule_more_area_makes_kinder(rules):
    # the walk itself: a minimum floor area (a habitable room's 70 sq ft, say) and a rule that applies only below an
    # occupant load are each caught, on a real rule's examples with its formulas changed
    rule, read, allowed = next((r, m, a) for r, m, a in rules if r["id"] == "general.bc_903_2_1_1_group_a1_sprinklers")
    for change in ({"check": "space_floor_area >= 70", "review_when": []},
                   {"applies_when": "space_occupant_load < 50", "check": "sprinklered_903_3_1_1", "review_when": []}):
        _, kinder = _walk([(dict(rule, **change), read, allowed)])
        assert set(kinder) == {rule["id"]}, change
