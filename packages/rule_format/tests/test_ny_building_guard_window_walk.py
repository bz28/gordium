"""A property walk over New York's Building Code guard and window rules (section group 7f of
docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md: 1015.3, 1015.4 and 1015.8, pp.339-340).

Every drafted rule reading a guard's or a window's measures is walked (found from the formulas, never listed), over
every occupancy group (and a building of two or more, and one whose group isn't stated) and a grid around every
printed limit. The oracle is written from the law here, never from the rules:
- 1015.3: a pass needs 42 in (every exception only loosens it); a fail is allowed only below every height an exception
  that may apply allows: 36 in on a level surface and 34 on a stair in Group R-2 or R-3 (exceptions 1 to 4: within a
  dwelling unit isn't in the model), 34 on a stair in Group F (exception 7), 30 on any stair (exception 6: an
  alternating tread device or ship's ladder isn't told from a stair), and no limit at all in Group A (exception 5,
  1030.17). A drop of 30 in or less needs no guard, so neither rule limits it.
- 1015.4: a pass needs openings under 4 in; a fail is allowed only at 21 in or more (exceptions 3 and 4: an equipment
  walking surface, any building, and alternating tread devices); the stair triangle the same with 6 in.
- 1015.8: in reach only in Group R-2 or R-3 (a building of two or more groups: maybe), an operable window, its clear
  opening's bottom less than 36 in above the floor and more than 72 in above the grade. It complies with a 4 in
  sphere limit (not for an escape opening below 75 ft, item 1.1), an ASTM F2090 fall prevention device, or 75 ft up
  or more an ASTM F2006 one; an F2090 opening control device below 75 ft (item 1.3) may comply (its released opening
  is a person's check), never at 75 ft or more (item 2 doesn't list it).
So a guard or window whose rule passes is one the law can't fault on these measures, and one that fails is past every
exception that could reach it."""

import itertools

import pytest

from rule_format import formula, parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
RULEBOOK = NY / "5_building_code_rules/drafted/general.yaml"
GROUPS = ["A-1", "A-2", "A-3", "A-4", "A-5", "B", "E", "F-1", "F-2", "H-1", "H-2", "H-3", "H-4", "H-5", "I-1", "I-2",
          "I-3", "I-4", "M", "R-1", "R-2", "R-3", "R-4", "S-1", "S-2", "U"]
WHERE = GROUPS + ["mixed", "unstated"]
UNSTATED = object()
TRI = (True, False, UNSTATED)
DROPS = (24, 30, 30.0625, 120, UNSTATED)
HEIGHTS = (25, 29.9375, 30, 33.9375, 34, 35.9375, 36, 41.9375, 42, 48, UNSTATED)
SPHERES = (0, 3.9375, 4, 4.375, 6, 8, 20.9375, 21, 30, UNSTATED)
GUARD_RULES = {"general.bc_1015_3_guard_height", "general.bc_1015_4_guard_openings",
               "general.bc_1015_4_guard_stair_triangle"}
WINDOW_RULES = {"general.bc_1015_8_window_openings"}


def _group(where):
    return UNSTATED if where == "unstated" else where


def _any(group, *these):
    return group is UNSTATED or group == "mixed" or group in these


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


@pytest.fixture(scope="module")
def rules():
    return {r["id"]: r for r in load(RULEBOOK)["rules"]}


def _reads(r):
    out = set()
    for t in [r.get("applies_when"), r.get("check")] + [w["when"] for w in r.get("review_when") or []]:
        if t:
            out |= formula.names(t)
    return out


def _row(r, kind, measures, group, ctx):
    m = {k: v for k, v in measures.items() if v is not UNSTATED}
    given = {} if group is UNSTATED else {"occupancy_group": group}
    return parts.rows(r, {kind: [{"id": "p", "measures": m}]}, given, ctx.allowed())[0]["outcome"]


def test_the_walk_finds_every_guard_and_window_rule(rules):
    guards = {rid for rid, r in rules.items() if r["kind"] == "rule" and r.get("for_each") == "open_side"}
    windows = {rid for rid, r in rules.items() if r["kind"] == "rule" and r.get("for_each") == "window"}
    assert guards == GUARD_RULES and windows == WINDOW_RULES


def _required(drop):
    """True where a guard is required, False where it isn't, None where the drop isn't known."""
    return None if drop is UNSTATED else drop > 30


@pytest.mark.parametrize("where", WHERE)
def test_guard_height(ctx, rules, where):
    r, group, bad = rules["general.bc_1015_3_guard_height"], _group(where), []
    for drop, stair, h in itertools.product(DROPS, TRI, HEIGHTS):
        least = 42
        if _any(group, "R-2", "R-3"):
            least = 34 if stair is not False else 36
        if stair is not False and _any(group, "F-1", "F-2"):
            least = min(least, 34)
        if stair is not False:
            least = min(least, 30)
        if _any(group, "A-1", "A-2", "A-3", "A-4", "A-5"):
            least = 0
        req = _required(drop)
        got = _row(r, "open_side", {"open_side_drop": drop, "open_side_on_stair": stair, "guard_present": True,
                                    "guard_height": h}, group, ctx)
        known = h is not UNSTATED
        wrong = (got == "pass" and not (known and h >= 42 and req is True)) or \
                (got == "fail" and not (known and h < least and req is True)) or \
                (got == "not_applicable" and req is not False) or (req is False and got != "not_applicable")
        if wrong:
            bad.append((where, drop, stair, h, got))
    assert not bad, f"{len(bad)} wrong, e.g. {bad[:5]}"


@pytest.mark.parametrize("rid, limit", [("general.bc_1015_4_guard_openings", 4),
                                        ("general.bc_1015_4_guard_stair_triangle", 6)])
@pytest.mark.parametrize("where", WHERE)
def test_guard_openings(ctx, rules, where, rid, limit):
    r, group, bad = rules[rid], _group(where), []
    triangle = rid.endswith("triangle")
    measure = "guard_triangle_sphere" if triangle else "guard_opening_sphere"
    for drop, stair, s in itertools.product(DROPS, TRI, SPHERES):
        req = _required(drop)
        reach = req if not triangle else (None if req is None or stair is UNSTATED else req and stair)
        if triangle and (req is False or stair is False):
            reach = False
        got = _row(r, "open_side", {"open_side_drop": drop, "open_side_on_stair": stair, "guard_present": True,
                                    measure: s}, group, ctx)
        known = s is not UNSTATED
        wrong = (got == "pass" and not (known and s < limit and reach is True)) or \
                (got == "fail" and not (known and s >= 21 and reach is True)) or \
                (got == "not_applicable" and reach is not False) or (reach is False and got != "not_applicable")
        if wrong:
            bad.append((where, drop, stair, s, got))
    assert not bad, f"{len(bad)} wrong, e.g. {bad[:5]}"


DEVICES = ("f2090_fall", "f2090_control", "f2006", "none", UNSTATED)
FLOOR_SILLS = (0, 24, 35.9375, 36, UNSTATED)
GRADE_SILLS = (60, 72, 72.0625, 150, 899.9375, 900, 1200, UNSTATED)


def _devices(d):
    names = ("window_fall_prevention_device_f2090", "window_opening_control_device_f2090",
             "window_fall_prevention_device_f2006")
    if d is UNSTATED:
        return {n: UNSTATED for n in names}
    return {n: (d == k) for n, k in zip(names, ("f2090_fall", "f2090_control", "f2006"))}


@pytest.mark.parametrize("where", WHERE)
def test_window_openings(ctx, rules, where):
    r, group, bad = rules["general.bc_1015_8_window_openings"], _group(where), []
    for op, esc, floor, grade, sphere, dev in itertools.product(TRI, TRI, FLOOR_SILLS, GRADE_SILLS, TRI, DEVICES):
        facts = [group in ("R-2", "R-3") if group not in (UNSTATED, "mixed") else None,
                 None if op is UNSTATED else op,
                 None if floor is UNSTATED else floor < 36,
                 None if grade is UNSTATED else grade > 72]
        out_of_reach = any(f is False for f in facts)
        in_reach = all(f is True for f in facts)            # "mixed" is never surely in reach
        high = None if grade is UNSTATED else grade >= 900
        # each way to comply: True (surely), None (maybe), False (surely not)
        def maybe(*xs):
            return False if any(x is False for x in xs) else (True if all(x is True for x in xs) else None)
        no_sphere = None if sphere is UNSTATED else not sphere
        not_escape = None if esc is UNSTATED else not esc
        sphere_ok = maybe(no_sphere, None if not_escape is None and high is None else
                          (True if not_escape is True or high is True else
                           (False if not_escape is False and high is False else None)))
        fall = None if dev is UNSTATED else dev == "f2090_fall"
        f2006 = maybe(high, None if dev is UNSTATED else dev == "f2006")
        control = maybe(None if high is None else not high, None if dev is UNSTATED else dev == "f2090_control")
        surely = any(x is True for x in (sphere_ok, fall, f2006))
        surely_not = all(x is False for x in (sphere_ok, fall, f2006, control))
        got = _row(r, "window", {"window_operable": op, "window_marked_escape": esc, "window_sill_above_floor": floor,
                                 "window_sill_above_grade": grade, "window_passes_4_in_sphere": sphere,
                                 **_devices(dev)}, group, ctx)
        wrong = (got == "pass" and not (in_reach and surely)) or \
                (got == "fail" and not (in_reach and surely_not)) or \
                (got == "not_applicable" and not out_of_reach) or (out_of_reach and got != "not_applicable")
        if wrong:
            bad.append((where, op, esc, floor, grade, sphere, dev, got))
    assert not bad, f"{len(bad)} wrong, e.g. {bad[:5]}"


@pytest.mark.parametrize("rid", sorted(GUARD_RULES | WINDOW_RULES))
def test_a_part_with_nothing_measured_never_passes_or_fails(ctx, rules, rid):
    r = rules[rid]
    kind = r["for_each"]
    for where in WHERE:
        got = _row(r, kind, {}, _group(where), ctx)
        assert got in ("needs_review", "not_applicable"), (where, got)
        if _group(where) in ("R-2", "R-3", "mixed", UNSTATED) or kind == "open_side":
            assert got == "needs_review", (where, got)
