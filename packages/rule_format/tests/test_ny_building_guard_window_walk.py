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


def _row(r, kind, measures, group, ctx, assembly=UNSTATED):
    m = {k: v for k, v in measures.items() if v is not UNSTATED}
    given = {} if group is UNSTATED else {"occupancy_group": group}
    if assembly is not UNSTATED:
        given.update(assembly_spaces=assembly, assembly_fixed_seating=assembly)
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
    for drop, stair, h, assembly in itertools.product(DROPS, TRI, HEIGHTS, TRI):
        least = 42
        if _any(group, "R-2", "R-3"):
            least = 34 if stair is not False else 36
        if stair is not False and _any(group, "F-1", "F-2"):
            least = min(least, 34)
        if stair is not False:
            least = min(least, 30)
        if _any(group, "A-1", "A-2", "A-3", "A-4", "A-5") or assembly is not False:
            least = 0                     # exception 5: assembly seating, in a Group A building or any assembly space
        req = _required(drop)
        got = _row(r, "open_side", {"open_side_drop": drop, "open_side_on_stair": stair, "guard_present": True,
                                    "guard_height": h}, group, ctx, assembly)
        known = h is not UNSTATED
        wrong = (got == "pass" and not (known and h >= 42 and req is True)) or \
                (got == "fail" and not (known and h < least and req is True)) or \
                (got == "not_applicable" and req is not False) or (req is False and got != "not_applicable")
        if wrong:
            bad.append((where, drop, stair, h, assembly, got))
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
# (marked as its escape opening, in a sleeping room, in a basement): each way item 1.1's proviso may hold or not
ROOM_CASES = ((False, False, False), (True, False, False), (False, True, False), (False, False, True),
              (UNSTATED, False, False), (False, UNSTATED, False), (False, False, UNSTATED))
FLOOR_SILLS = (0, 24, 35.9375, 36, UNSTATED)
# (the most the bottom could stand above the grade, the least): on sloping ground the two differ
GRADE_SILLS = ((60, 60), (72, 72), (72.0625, 72.0625), (150, 150), (899.9375, 899.9375), (900, 900), (1200, 1200),
               (960, 880), (920, 899.9375), (150, 60), (UNSTATED, UNSTATED))


def _devices(d):
    names = ("window_fall_prevention_device_f2090", "window_opening_control_device_f2090",
             "window_fall_prevention_device_f2006")
    if d is UNSTATED:
        return {n: UNSTATED for n in names}
    return {n: (d == k) for n, k in zip(names, ("f2090_fall", "f2090_control", "f2006"))}


def _all(*xs):
    """Three-valued and: False if any is False, True if all are True, else None."""
    return False if any(x is False for x in xs) else (True if all(x is True for x in xs) else None)


def _either(*xs):
    """Three-valued or."""
    return True if any(x is True for x in xs) else (False if all(x is False for x in xs) else None)


def _not(x):
    return None if x is None else not x


def _known(v):
    return None if v is UNSTATED else v


@pytest.mark.parametrize("where", WHERE)
def test_window_openings(ctx, rules, where):
    r, group, bad = rules["general.bc_1015_8_window_openings"], _group(where), []
    for op, (esc, sleeping, basement), floor, (grade, least), sphere, dev in itertools.product(
            TRI, ROOM_CASES, FLOOR_SILLS, GRADE_SILLS, TRI, DEVICES):
        reach = _all(group in ("R-2", "R-3") if group not in (UNSTATED, "mixed") else None, _known(op),
                     None if floor is UNSTATED else floor < 36, None if grade is UNSTATED else grade > 72)
        if group not in (UNSTATED, "mixed") and group not in ("R-2", "R-3"):
            reach = False
        high = None if least is UNSTATED else least >= 900          # 75 ft or more at every point
        if grade is not UNSTATED and least is not UNSTATED and grade >= 900 > least:
            high = None                     # 75 ft up at one point and less at another: the law doesn't say which
        # item 1.1 (item 1, below 75 ft): its opening stops a 4 in sphere and it isn't required for escape; item 2.2 has
        # no proviso. Only a window marked no escape opening, in a room stated no sleeping room and no basement, is
        # surely not required; a marked, sleeping room's or basement's window may or may not be (1031.2's question)
        not_required = True if (esc is False and sleeping is False and basement is False) else None
        sphere_ok = _all(_not(_known(sphere)), _either(not_required, high))
        fall = None if dev is UNSTATED else dev == "f2090_fall"
        f2006 = _all(high, None if dev is UNSTATED else dev == "f2006")
        control = _all(_not(high), None if dev is UNSTATED else dev == "f2090_control")   # maybe (item 1.3)
        complies = _either(sphere_ok, fall, f2006)
        surely_not = complies is False and control is False
        got = _row(r, "window", {"window_operable": op, "window_marked_escape": esc, "window_room_sleeping": sleeping,
                                 "window_room_basement": basement,
                                 "window_sill_above_floor": floor, "window_sill_above_grade": grade,
                                 "window_sill_above_grade_least": least, "window_admits_4_in_sphere": sphere,
                                 **_devices(dev)}, group, ctx)
        wrong = ((got == "pass" and not (reach is True and complies is True))
                 or (got == "fail" and not (reach is True and surely_not))
                 or (got == "not_applicable" and reach is not False) or (reach is False and got != "not_applicable"))
        if wrong:
            bad.append((where, op, esc, sleeping, basement, floor, grade, least, sphere, dev, got))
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


# whether the room's floor is proved at most 36 in over the surface outside (GOD-99): then no sill can be both under 36 in
# over the floor and over 72 in over the ground, so 1015.8 is surely not reached; not proved (no), the row is exactly the
# rule's before it (review round 1: a sill known decides as before); not given, reached as before or not known to be
FLOOR_PROVED = (UNSTATED, True, False)


@pytest.mark.parametrize("where", WHERE)
def test_window_openings_floor_bound(ctx, rules, where):
    r, group, bad = rules["general.bc_1015_8_window_openings"], _group(where), []
    clause = " and not window_floor_proved_within_36"
    assert clause in " ".join(r["applies_when"].split())
    r0 = {**r, "applies_when": " ".join(r["applies_when"].split()).replace(clause, "")}   # the rule before GOD-99
    for op, proved, floor, (grade, least), sphere, dev in itertools.product(
            TRI, FLOOR_PROVED, FLOOR_SILLS, GRADE_SILLS, TRI, DEVICES):
        if proved is True and floor is not UNSTATED and grade is not UNSTATED and grade - floor > 36:
            continue                        # a sill can't stand further over the ground than the proved floor lets it
        m = {"window_operable": op, "window_marked_escape": True, "window_room_sleeping": True,
             "window_room_basement": False, "window_sill_above_floor": floor, "window_sill_above_grade": grade,
             "window_sill_above_grade_least": least, "window_admits_4_in_sphere": sphere, **_devices(dev)}
        before = _row(r0, "window", m, group, ctx)
        got = _row(r, "window", {**m, "window_floor_proved_within_36": proved}, group, ctx)
        if proved is UNSTATED:
            want = before if before == "not_applicable" else "needs_review"
        else:
            want = "not_applicable" if proved else before
        if got != want:
            bad.append((where, op, proved, floor, grade, least, sphere, dev, got, want))
    assert not bad, f"{len(bad)} wrong, e.g. {bad[:5]}"



@pytest.mark.parametrize("where", ["unstated"])
def test_r321_2_1_floor_bound_leaves_the_rule_as_before_unless_proved(where):
    """The house law's R321.2.1 (review round 2 of GOD-99): proved within 48 in, not applicable; not proved, exactly the
    rule before the clause; not given, reached as before or not known to be."""
    house = REPO / "regulations/jurisdictions/new_york/new_york_state"          # the house law's rulebook
    r = next(x for x in load(house / "5_building_code_rules/drafted/general.yaml")["rules"]
             if x["id"] == "general.r321_2_1_window_fall_protection")
    ctx, group, bad = Context.for_jurisdiction(house), UNSTATED, []
    clause = " and not window_floor_proved_within_48"
    assert clause in " ".join(r["applies_when"].split())
    r0 = {**r, "applies_when": " ".join(r["applies_when"].split()).replace(clause, "")}
    for op, proved, floor, (grade, least), sphere, dev in itertools.product(
            TRI, FLOOR_PROVED, FLOOR_SILLS, GRADE_SILLS, TRI, DEVICES):
        if proved is True and floor is not UNSTATED and grade is not UNSTATED and grade - floor > 48:
            continue
        m = {"window_operable": op, "window_sill_above_floor": floor, "window_sill_above_grade": grade,
             "window_admits_4_in_sphere": sphere, **_devices(dev)}
        before = _row(r0, "window", m, group, ctx)
        got = _row(r, "window", {**m, "window_floor_proved_within_48": proved}, group, ctx)
        want = ((before if before == "not_applicable" else "needs_review") if proved is UNSTATED
                else "not_applicable" if proved else before)
        if got != want:
            bad.append((where, op, proved, floor, grade, sphere, dev, got, want))
    assert not bad, f"{len(bad)} wrong, e.g. {bad[:5]}"
