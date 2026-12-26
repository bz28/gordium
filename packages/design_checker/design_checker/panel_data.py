"""What the results panel needs beyond a row's words (docs/revit/ui_design_pass.md section 4, PR 5): each
needs-review row's causes as data, how far off as words, a limit beside its figure (a ratio's as a length, a
story area's A_t), and each quote's source.

Presentation only, plain code, no AI: nothing here reads or changes a status (a row's verdict is parts.rows' or the
checker's), and every figure is one the measuring or the rule gave, worked one way only and rounded so it is never
kinder than the figures (room to spare rounds down; a certain shortfall is never overstated as room).

New fields on an item (each optional; a host that doesn't know them ignores them):

  causes      [{kind, key, words, elements, rooms?, field?, fields?, ask_key?}] for a needs-review row, the first the one to act
              on first.
              kind: "mark" (a fact or a mark the architect states), "fix_model" (the model or its marks, as the
              cause's words say), "measure_by_hand" (Gordium doesn't read or measure this yet), "decide" (a person
              decides: a flag rule, an open question, a reading to confirm), "confirm" (a person checks the design
              against another code's words, which governs here: the Existing Building Code for work on an existing
              building, design_checker/existing_work.py; its topic names the card). key: rows sharing a key share the cause
              (one card, one job). elements: the element ids the cause names (the rooms with no route). field: on a
              mark, the description field it needs the architect to state ("doors[].exit", "openings[].escape",
              "rooms[].sleeping", "stairs", "facts.zone"), so a host names its own mark (Revit's Gordium: Exit door
              feeds doors[].exit); fields: every one, when it needs several facts. No field where the description
              has none for it yet (a mark Gordium doesn't have) or the cause is a pick, never a field guessed.
              ask_key: on a model fix whose reason names its part, the key the pane's ask takes instead (same_fix:
              the reason with the part's name left out), so the same fix on several parts is one card there.
  how_far     how far off, in words that always carry their direction ("2.5 ft short", "1.2 ft over",
              "116.16 ft to spare if confirmed", "at the limit"), never a bare signed number; over several readings,
              what is true whichever is right ("at least …", "up to …").
  (The rebuilt pane reads each row's `asks` instead: one per clause, each with its kind and a headline, the
  causes' words as its why; ui_data.py, docs/revit/checker_ui_data.md. These fields stay as they are.)
  figure      a part's row's measured figure against its limit, in a length or area: {measured, limit, unit, sign,
              readings, words: "33.5 in measured · ≥ 32 in needed"} (panel_data.figure), on a pass as on a fail, so
              a pass card says what was measured (the pane redesign, 2026-12-20).
  limit_length  the measured figure against its limit, for the panel's bar: for a rule whose limit is a ratio of
              two lengths (IBC 1015.2.1's 1/3 of the diagonal), the two lengths and the limit as a length,
              {measure, measured, limit, of, ratio, unit: "ft", words}; for a story's area under Equation 5-1 (Table
              506.2), the largest reading against the table's A_t, {measure, measured, limit, unit: "sq ft", words}.
"""

import ast
import math
import re
from fractions import Fraction

from rule_format import formula, parts
from rule_format.rulebook import _kinds

from model_measurement.interior import OPENINGS_LEFT_OUT, OPENINGS_LEFT_OUT_WHY, STAIRS_LEFT_OUT, TICK_ASKED
from model_measurement.interior.openings import WELL_FIELDS
from model_measurement.interior.stops import STOPS as INTERIOR_STOPS
from model_measurement.routes import discharge_level, room_use
from model_measurement.routes.work_area import PERSON_CHECK_MARK, UNMARKED

from design_checker import element_ratings, present

MARK, FIX_MODEL, BY_HAND, DECIDE, CONFIRM = "mark", "fix_model", "measure_by_hand", "decide", "confirm"
# the one card for every enclosed area with no Room drawn in it (causes): what the architect does, in the marks' words
ENCLOSED_KEY = "enclosed_areas"
ENCLOSED_WORDS = ("Enclosed areas with no Room drawn in them: place a Room in each (marked Sleeping room No if no one "
                  "sleeps there), or tick its level Gordium: No rooms on this level if the level holds no rooms; each "
                  "is listed with its place in Mark for egress")
KINDS = (MARK, FIX_MODEL, BY_HAND, DECIDE, CONFIRM)
UNIT_WORDS = {"ft": "ft", "in": "in", "sf": "sq ft"}
# a ratio of two lengths the measuring gives beside the ratio (`more`): the measure, its numerator and denominator
# keys, and how the row says them. Only where the ratio is exactly their quotient (checked) is a length worked out.
RATIO_LENGTHS = {"exit_remoteness_ratio": ("nearest_edges", "diagonal", "exits {measured} apart",
                                           "of the {of} diagonal"),
                 "space_exit_remoteness_ratio": ("apart", "diagonal", "doorways {measured} apart",   # a room's own
                                                 # (GOD-136): the room's outline grown all round by the
                                                 # thickest door wall on its story, never its own walls' faces
                                                 "of the room's {of} diagonal, grown by the thickest wall read on "
                                                 "its story (Gordium's reading)")}
FLAG_WORDS = "a flag rule: a person decides, even once it is measured"
REVIEW_WHEN_WORDS = "the law asks a person to decide here (its review condition holds)"
NO_ROUTE = ("no_route", "no_route_host_blocked", "no_route_via_host", "no_exit_access")
OUTCOME_STATUS = {"pass": present.COMPLIES, "fail": present.FAILS, "needs_review": present.REVIEW}
STEP = 0.01                      # the step a how-far is shown in, in its unit
# a reason that asks for a mark says so in the word itself ("mark", "marks", "marked", "unmarked"), never inside a
# room's name or a value a reason quotes ("Supermarket", "Landmark hall", a function "market": group 3 review round 8)
MARK_WORD = re.compile(r"\b(un)?mark(s|ed)?\b")
# a part's measure the description's own field states, as a host's mark gives it (never one measured): its cause is
# a mark, naming that field, so the host's card opens its mark (the door-type mark Gordium: Leaves; before it the
# reason said "no mark for it in the model yet", a dead end in Revit)
MEASURE_FIELDS = {"moe_door_leaves": "doors[].leaves",
                  # a corridor's facts its room states (model_measurement.routes CORRIDOR_STATED); in Revit the room marks
                  # Gordium: Corridor rating minutes (sent in hours) and Gordium: Smoke partition walls
                  "corridor_fire_rating_hours": "rooms[].fire_rating_hours",
                  "corridor_walls_smoke_partitions": "rooms[].walls_smoke_partitions",
                  # the work area of work on an existing building: the room's own mark, Revit's Gordium: Work area
                  # (model_measurement/routes/work_area.py; part c3 of the Existing Building Code plan)
                  "space_in_work_area": "rooms[].in_work_area", "corridor_in_work_area": "rooms[].in_work_area",
                  "moe_door_in_work_area": "rooms[].in_work_area", "story_has_work_area": "rooms[].in_work_area"}
# a part's measure a field of the description states, as a host's mark gives it: {measure: (the field, the mark its
# reasons name)}. Its cause is that mark only where the measuring's reason names the mark (its "not given" and "can't
# read" reasons do; any other is the drawing's or Gordium's, as before: a latch's electric lock isn't asked, a drawn
# well's floor isn't given): what latches or locks a door (1010.2.8, group 6e: Revit's Gordium: Hardware), and what the
# architect states of an escape opening and its area well (model_measurement.interior.openings.stated_well: the
# window's or door's own marks)
# a room's use (Revit's room mark Gordium: Use): asked where a figure waits on a use Gordium read from the room's
# function (model_measurement/routes/room_use.py), its reason ending in room_use.MARK_USE
USE_FIELD = "rooms[].use"
STATED_FIELDS = {**{m: ("doors[].hardware", "a door's hardware mark")
                    for m in ("moe_door_latched", "moe_door_panic_hardware", "moe_door_electric_lock")},
                 **WELL_FIELDS}


# a story with no outline whose 1004.5.1 increase isn't ruled out (GOD-197): the fact that settles it, asked
INCREASE_WHY = ("not worked out: the story's outline isn't drawn or isn't read, so its whole floor at 1004.5.1's "
                "increase isn't known; if the design doesn't take the increase, say so (Gordium: Occupant load "
                "increased); otherwise draw the story's outline so it can be read")
# (review round 3: one drawn may not be read; round 5: only "doesn't take it" settles it, "takes it" still needs the
# outline)


def _no_floor_at_seven() -> str:   # (occupant_load's reason, read late: it imports nothing of this module)
    from design_checker.occupant_load import NO_FLOOR_AT_SEVEN as said
    return said


def _door_floor_unknown() -> str:  # a door's (or a passed room's) most at 7 waiting on the same floor (GOD-201)
    from design_checker.occupant_load import DOOR_FLOOR_UNKNOWN as said
    return said.split(" ({why})")[0]


# a door whose most at 1004.5.1's increase waits on the story's floor outside its rooms (GOD-201): the same fact
# settles it (not taken: its rooms' count), beside the model's fix
DOOR_INCREASE_WHY = ("not worked out: its most at 1004.5.1's increase takes the story's floor outside its rooms, "
                     "which isn't known; if the design doesn't take the increase, say so (Gordium: Occupant load "
                     "increased); otherwise fix the model so the story's floor can be read")


# 1023.2's count (code_scope.stories_connected_most): the ask's words, whichever fact it waits on
STORIES_CONNECTED_WORDS = ("stories an exit stairway may connect: not worked out (1023.2 counts basements, a cellar "
                           "among them, and every story, a habitable attic too): the model's levels, each holding rooms "
                           "or marked Gordium: Not a story, settle it; or state the stories above grade plane and that "
                           "the building has no basement and no habitable attic")

# a stair discharging through the level of exit discharge (BCNYS 1028.2, model_measurement routes/discharge_level.py)
# that waits on a building fact not stated: the fact's own card, by the words its reason says it in
DISCHARGE_FACT_SAID = dict(discharge_level.UNSTATED)
DISCHARGE_FACT_WHY = ("{what}: not stated for the project, so a stair that discharges through the level of exit "
                      "discharge isn't counted as an exit on the stories above")


# a stated NFPA 13R system's first 903.3.1.2 limit not stated, in the words its card says it
LIMIT_13R_WHAT = {"building.occupancy_groups": "the occupancy groups",
                  "building.stories_above_grade_plane": "the stories above grade plane",
                  "building.nfpa_13r_heights_within":
                      "whether its heights are within 903.3.1.2's (Gordium: 13R heights within limits)"}


def discharge_facts(why) -> list:
    """The 1028.2 building facts a measure's reason says aren't stated, in its order (none: [])."""
    if not isinstance(why, str):
        return []
    return sorted((f for f, said in DISCHARGE_FACT_SAID.items() if said in why), key=lambda f: why.index(
        DISCHARGE_FACT_SAID[f]))


# a building fact a rule reads that no host's mark or Setup question states (host_states): its cause's words after the
# fact's name, a person's review (never a card naming a field no pane has)
NO_MARK_STATES = "no mark in the model or Project details answer states this yet: review it"
# the building facts a rule reads that are no project's to state: each a part's own geometry the rulebook asks as one
# yes/no (R318.7.2 exception 1: whether a stair's tread nosings run under a floor opening's edge), which no mark, Setup
# question or facts file is meant to answer; listed by name, so a fact a facts file states (Maine's NFPA 101 facts,
# answered in the project's facts) keeps its card
NOT_A_PROJECT_FACT = ("stair_nosings_under_floor_opening",)
# Table 601's ratings (the Stack B eval's P2): read from each wall's and floor's type, so the card says where to set them
TABLE_601_NOT_SENT = "the walls' and floors' Fire Ratings weren't sent"


def host_states(measure: str) -> bool:
    """Whether the project states this building fact (a mark, a Setup question or the facts file): every one but
    NOT_A_PROJECT_FACT's."""
    return measure not in NOT_A_PROJECT_FACT


def field_of_why(measure: str, why: str) -> str | None:
    """The description's field a host's mark answers for this measure's reason, or None (MEASURE_FIELDS always;
    STATED_FIELDS only where the reason names its mark)."""
    if measure in MEASURE_FIELDS:
        return MEASURE_FIELDS[measure]
    if isinstance(why, str) and room_use.MARK_USE in why:   # a room's use read from its function: its own mark,
        return USE_FIELD                                   # Gordium: Use on the rooms the reason names
    field, mark = STATED_FIELDS.get(measure, (None, None))
    return field if field and isinstance(why, str) and mark in why else None


# ---- how far off ------------------------------------------------------------------------------------------------


_CENT = Fraction(1, 100)                         # STEP, exactly


def _to_step(x, up: bool) -> float:
    """<paramref x> rounded to a STEP (a cent of its unit) up or down, worked on its exact decimal digits: x / STEP in
    floats is off by more than any fixed allowance above about 223,696, which pushed a limit sitting on a cent
    (333,333.34) a whole cent (review round 10 of GOD-28). Within 1e-11 of a cent, or a few of its last float digits,
    it is that cent: float noise (32 - 1e-12) is never said as a step."""
    exact = x if isinstance(x, Fraction) else Fraction(repr(float(x)))   # a margin worked out exactly: as it is
    cents = exact / _CENT
    near = round(cents)
    if abs(cents - near) * _CENT <= Fraction(1, 10 ** 11) + 4 * Fraction(math.ulp(float(x))):
        return float(near * _CENT)
    return float((math.ceil(cents) if up else math.floor(cents)) * _CENT)


def _floor(x: float) -> float:
    return _to_step(x, up=False)


def _ceil(x: float) -> float:
    return _to_step(x, up=True)


# the finest fraction of an inch the codes write a limit in (3/8 in: BCNYS 1011.5.4, RCNYS R318.7.5.1; 1/16 in: a
# door's or a riser's tolerances): a length in inches that is an exact multiple of it, and that 2 decimals can't say
# (0.375 reads "0.37"), is written as the law writes it, "3/8 in" (the 2026-12-21 correctness audit)
INCH_DENOMINATOR = 16


def inch_fraction(x) -> str | None:
    """An exact length in inches that two decimals can't write, as the law writes it ("3/8", "1 1/8"); None for
    any other (0.5, 7.75, 0.37 stay decimals)."""
    try:
        exact = x if isinstance(x, Fraction) else Fraction(repr(float(x)))
    except (TypeError, ValueError, OverflowError):
        return None
    if exact <= 0 or (exact * INCH_DENOMINATOR).denominator != 1 or (exact * 100).denominator == 1:
        return None
    whole, part = divmod(exact, 1)
    return (f"{whole} " if whole else "") + f"{part.numerator}/{part.denominator}"


def _inches(x, unit: str) -> str | None:
    """`x` in inches written as the law writes a fraction of one ("3/8 in"), or None (inch_fraction)."""
    got = inch_fraction(x) if unit == "in" else None
    return f"{got} in" if got else None


def _amount(x: float, unit: str) -> str:
    text = f"{x:,.2f}".rstrip("0").rstrip(".")
    if text == "-0":
        text = "0"                                   # never "-0" (a -0.001 rounded up)
    return f"{text} {UNIT_WORDS.get(unit, unit)}".rstrip() if unit else text


def how_far_words(status: str, margins: list, unit: str, maximum: bool, near: list | None = None,
                  strict: bool = False) -> str | None:
    """How far off, from the margin under each reading (room to spare positive), in words with their direction:
    `maximum`: the rule is a most (≤, <), so a shortfall is "over"; else "short". Never overstated: room rounds
    down (the least over the readings), "at least" short rounds down, "up to" and one reading's shortfall round up
    (as zoning's delta, present.delta_words). Never kinder than the status: room on a row in review says "if
    confirmed", on a row that fails another way "room here; see why"; a shortfall on a row not failing says "see
    why".

    It follows the checker's status, never contradicts it (GOD-32): a reading within the checker's AT_LIMIT of its
    limit, apart (`near`, each reading's _near), is counted at the limit, as the checker counts it, and said "about at the
    limit", never a made-up distance either way ("0.01 in short" of a pass 1e-7 under); and a pass whose margins still
    read short (a length worked out from the ratio the checker compared) says nothing rather than "short". Under a
    strict limit (`strict`: < or >) at the limit is a miss: said "at the limit, not under it" (or over), never "if
    confirmed" nor "here; see why", which read as met (GOD-32 review round 2)."""
    if not margins or any(not isinstance(m, (int, float, Fraction)) or m != m or abs(m) == math.inf for m in margins):
        return None
    near = list(near or [False] * len(margins))
    if len(near) != len(margins):
        return None
    raw = margins
    margins = [0 if n else m for m, n in zip(margins, near)]     # within AT_LIMIT: the checker's equal
    if status == present.COMPLIES and min(margins) < 0:
        return None                                              # a pass never says "short" or "over"
    gap = "over" if maximum else "short"
    low, high = min(margins), max(margins)
    one = low == high
    if low >= 0:
        room = _floor(low)
        # "about": the worst reading (the least margin, as figure() picks it) within AT_LIMIT, apart
        about = "about " if low == 0 and near[min(range(len(raw)), key=lambda k: raw[k])] else ""
        if room <= 0 and low > 0:
            # room under a cent: said as room, never "at the limit", which reads as failing a strict limit (< or >) the
            # checker passed (GOD-32 review round 1: 0.00088 of room under < 333,333.33)
            words = "less than " + _amount(STEP, unit) + " to spare" + ("" if one else " at worst")
        elif room <= 0 and strict and low == 0:      # at a strict limit: this very comparison isn't met
            if status == present.COMPLIES:
                return None
            words = about + ("at the limit" if one else "at the limit at worst") + (", not under it" if maximum
                                                                                     else ", not over it")
            return words if status == present.FAILS else words + "; see why"
        elif room <= 0:
            words = about + ("at the limit" if one else "at the limit at worst")
        else:       # an exact fraction of an inch (3/8 in to spare) as the law writes one, never rounded off
            words = ("" if one else "at least ") + (_inches(low, unit) or _amount(room, unit)) + " to spare"
        if status == present.REVIEW:
            return words + " if confirmed"
        if status == present.FAILS:
            if room > 0 or low > 0:                  # room on a row failing another way
                return ("less than " + _amount(STEP, unit) if room <= 0 else ("" if one else "at least ")
                        + (_inches(low, unit) or _amount(room, unit))) + " room here" + ("" if one or room > 0 else " at worst") + "; see why"
            # "about": counted equal on the decimal the limit was read as, where the checker may hold the exact one
            # (100 / 7) a hair the other way; never "here", which says this comparison is met (review round 4)
            return words + ("; see why" if about else " here; see why")
        return words
    if high < 0:
        if one:
            words = (_inches(-high, unit) or _amount(max(_ceil(-high), STEP), unit)) + " " + gap
        elif _floor(-high) <= 0:     # the least shortfall rounds to nothing, another may be far more: the
            words = f"{gap} under every reading"          # direction alone, never "less than 0.01 short"
        else:
            words = "at least " + (_inches(-high, unit) or _amount(_floor(-high), unit)) + " " + gap
        return words if status == present.FAILS else words + "; see why"
    return f"up to {_inches(-low, unit) or _amount(max(_ceil(-low), STEP), unit)} {gap} under some reading" + (
        "" if status == present.FAILS else "; see why")


def _one_compare(check: str, values: dict, kinds: dict):
    """The check's one numeric comparison with a measure on its left (`a <= 20`, or `ok and a <= 200` where every
    other term holds), as (measure, op, limit, frontage), or None: two comparisons, or anything not worked out has no
    one margin, so no how-far (never a guess). An `or` is followed into the one branch that decides it, every other
    branch worked out false on these values, and an `and` into the one term holding the comparison, every other term
    worked out true (Tables 504.4 and 506.2: `construction_type in [...] or (...)`, under a sprinkler column's `and`;
    the #495 eval: a pass showed no figure); so the check's value is the comparison's. A branch not worked out, or
    none left (an NP cell), has none. `frontage`: the limit's split (_frontage) where it is Equation 5-1's, else
    None."""
    try:
        node = _deciding(formula.parse(check).body, values, kinds)
    except formula.FormulaError:
        return None
    if node is None:
        return None
    try:
        limit = formula.evaluate(ast.unparse(node.comparators[0]), values, kinds)
    except Exception:
        return None
    if type(limit) not in (int, float):
        return None
    return node.left.id, type(node.ops[0]), float(limit), _frontage(node, values, kinds)


def _holds(node, values: dict, kinds: dict):
    """The node's value on these values (True, False…), or None where it isn't worked out."""
    try:
        return formula.evaluate(ast.unparse(node), values, kinds)
    except Exception:
        return None


def _deciding(node, values: dict, kinds: dict) -> ast.Compare | None:
    """The one comparison (a measure on its left, ≤ < ≥ >) whose value is the node's on these values (_one_compare),
    or None."""
    if isinstance(node, ast.BoolOp) and isinstance(node.op, ast.Or):
        left = []
        for t in node.values:
            got = _holds(t, values, kinds)
            if got is None:
                return None
            if got is not False:
                left.append(t)
        if not left:                    # every branch false (a fail): the branches a gate of theirs shuts are no way
            return _failed_or(node, values, kinds)      # to comply, so the rest decide it (_failed_or)
        return _deciding(left[0], values, kinds) if len(left) == 1 else None
    terms = node.values if isinstance(node, ast.BoolOp) and isinstance(node.op, ast.And) else [node]
    found, rest = [], []
    for t in terms:
        if (isinstance(t, ast.Compare) and len(t.ops) == 1 and isinstance(t.left, ast.Name)
                and type(t.ops[0]) in (ast.GtE, ast.Gt, ast.LtE, ast.Lt)):
            found.append(t)
        elif isinstance(t, ast.BoolOp) and (inner := _deciding(t, values, kinds)) is not None:
            found.append(inner)
        else:
            rest.append(t)
    if len(found) != 1 or any(_holds(t, values, kinds) is not True for t in rest):
        return None
    return found[0]


def _shut(branch, values: dict, kinds: dict, compared: set) -> bool:
    """Whether an `or` branch is shut on these values by a gate: an `and` one of whose terms names none of the `or`'s
    compared measures (`compared`: every name an ordering comparison in it reads, either side) and is worked out
    false (`occupancy_group == "R-3"`), so no value of its measure could make it hold. A false term that reads a
    compared measure (`7.75 >= riser`, a nested `or` of limits) is never a gate: the branch stays open (review round
    1: it was set aside, and "1 in over" overstated a 0.25 in miss)."""
    if not (isinstance(branch, ast.BoolOp) and isinstance(branch.op, ast.And)):
        return False
    return any(not ({n.id for n in ast.walk(t) if isinstance(n, ast.Name)} & compared)
               and _holds(t, values, kinds) is False for t in branch.values)


def _compared(node) -> set:
    """Every name an ordering comparison (<, <=, >, >=) under `node` reads, on either side."""
    return {n.id for c in ast.walk(node) if isinstance(c, ast.Compare)
            and any(type(op) in (ast.GtE, ast.Gt, ast.LtE, ast.Lt) for op in c.ops)
            for side in (c.left, *c.comparators) for n in ast.walk(side) if isinstance(n, ast.Name)}


def _failed_or(node: ast.BoolOp, values: dict, kinds: dict) -> ast.Compare | None:
    """The comparison an `or` that fails is missed by, for how far off: its branches a gate shuts set aside (_shut),
    the one left's own comparison; several left, each one comparison of the same measure the same way, the loosest
    limit's (meeting it is the least that would comply: 1011.5.2's `riser <= 7 or (R-3 and riser <= 7.75)` in Group
    R-3, 7.75). None where that can't be told (a gate not worked out, measures or ways that differ). Words only."""
    compared = _compared(node)
    open_ = [b for b in node.values if not _shut(b, values, kinds, compared)]
    if not open_ or any(_holds(b, values, kinds) is not False for b in open_):
        return None
    if len(open_) == 1 and not (isinstance(open_[0], ast.BoolOp) and isinstance(open_[0].op, ast.Or)):
        # its terms all hold but the comparison: _deciding finds it as it finds a pass's
        return _gated(open_[0], values, kinds)
    found = [_gated(b, values, kinds) for b in open_]
    if any(f is None for f in found) or len({(f.left.id, type(f.ops[0])) for f in found}) != 1:
        return None
    limits = []
    for f in found:
        got = _holds(f.comparators[0], values, kinds)
        if type(got) not in (int, float):
            return None
        limits.append(got)
    loosest = max if type(found[0].ops[0]) in (ast.LtE, ast.Lt) else min
    return found[limits.index(loosest(limits))]


def _gated(branch, values: dict, kinds: dict) -> ast.Compare | None:
    """A failed branch's one comparison: the branch itself, or an `and` whose every other term holds."""
    if isinstance(branch, ast.Compare):
        return branch if (isinstance(branch.left, ast.Name) and len(branch.ops) == 1
                          and type(branch.ops[0]) in (ast.GtE, ast.Gt, ast.LtE, ast.Lt)) else None
    if isinstance(branch, ast.BoolOp) and isinstance(branch.op, ast.And):
        comps = [t for t in branch.values if isinstance(t, ast.Compare) and isinstance(t.left, ast.Name)
                 and len(t.ops) == 1 and type(t.ops[0]) in (ast.GtE, ast.Gt, ast.LtE, ast.Lt)
                 and _holds(t, values, kinds) is False]
        rest = [t for t in branch.values if not any(t is c for c in comps)]
        if len(comps) == 1 and all(_holds(t, values, kinds) is True for t in rest):
            return comps[0]
    return None


# a building measure a part's rule compares that counts (no part registry gives its unit): Table 504.4's stories
BUILDING_COUNTS = {"stories_above_grade_plane": "count"}
# Equation 5-1 (BCNYS 506.2.1): a story's area limit A_a = A_t + NS × I_f, written in Table 506.2's rules as
# `story_building_area <= A_t + 0.75 * NS` (I_f at most 0.75, Table 506.3.3). The frontage increase isn't measured, so
# at most A_t passes and between is a person's check (the rules' review): the figures are said against A_t
FRONTAGE_MEASURE = "story_building_area"


def _frontage(node: ast.Compare, values: dict, kinds: dict) -> tuple | None:
    """(A_t, NS, the most I_f) of a `story_building_area <= A_t + f * NS` comparison, each worked out on these values,
    or None for any other comparison."""
    limit = node.comparators[0]
    if not (node.left.id == FRONTAGE_MEASURE and type(node.ops[0]) is ast.LtE and isinstance(limit, ast.BinOp)
            and isinstance(limit.op, ast.Add) and isinstance(limit.right, ast.BinOp)
            and isinstance(limit.right.op, ast.Mult) and isinstance(limit.right.left, ast.Constant)
            and type(limit.right.left.value) in (int, float) and 0 < limit.right.left.value < 1):
        return None
    try:
        at = formula.evaluate(ast.unparse(limit.left), values, kinds)
        ns = formula.evaluate(ast.unparse(limit.right.right), values, kinds)
    except Exception:
        return None
    if type(at) not in (int, float) or type(ns) not in (int, float) or at <= 0 or ns <= 0:
        return None
    return float(at), float(ns), float(limit.right.left.value)


def _past(v: float, at: float, most_if: float = 0.0, ns: float = 0.0) -> Fraction:
    """How far v is past A_t (with most_if and ns: past the most a frontage increase allows, at + most_if * ns), worked
    out exactly on the numbers' decimal digits (GOD-32 review round 5: in floats, above about 131,072 sq ft, a cent
    over was said 0.65 of 0.64)."""
    e = [formula._exact(float(x)) for x in (v, at, most_if, ns)]
    return e[0] - (e[1] + e[2] * e[3])


def _frontage_figures(status: str, values: list, split: tuple) -> dict:
    """{how_far?, limit_length} of an Equation 5-1 row (_frontage), against the table's A_t: the room to spare under
    it; in the band a frontage increase may reach (a person's check), how far over it and the least I_f that would
    cover it (the #495 eval: "913.5 sq ft to spare if confirmed" was the margin to the most a frontage increase can
    add, never the table's area); over the most, how far over that. Never kinder: an area over rounds up, room
    rounds down, an I_f needed rounds up; over several readings each end is said."""
    at, ns, most_if = split
    most = at + most_if * ns
    most_exact = (formula._exact(float(at)) + formula._exact(float(most_if)) * formula._exact(float(ns))   # as the checker
                  if all(math.isfinite(float(x)) for x in (at, most_if, ns)) else most)
    low, high = min(values), max(values)
    said_most = _amount(_floor(most_exact if isinstance(most_exact, Fraction) else most), "sf")   # a most: down

    def said_area(v: float, up: bool, unit: str) -> str:
        # an area the checker counts at A_t or at the most (within its AT_LIMIT) is said "about" it, never a cent over
        # beside "about at the limit" (review round 6)
        if _near(v, at):
            return "about " + _amount(_floor(at), unit)
        if isinstance(most_exact, Fraction) and math.isfinite(float(v))                 and 0 < abs(formula._exact(float(v)) - most_exact) <= formula._at_limit(formula._exact(float(v)), most_exact):
            return "about " + _amount(_floor(most_exact), unit)
        return _amount(_ceil(v) if up else _floor(v), unit)
    area = (said_area(high, True, "sf") if low == high else
            f"{said_area(low, False, '')} to {said_area(high, True, 'sf')}")
    words = (f"building area {area}, needs ≤ {_amount(at, 'sf')} (Table 506.2's A_t), or ≤ {said_most} "
             f"with the most frontage increase (506.3)")
    out = {"limit_length": {"measure": FRONTAGE_MEASURE, "measured": high, "limit": at, "unit": "sq ft",
                            "words": words}}
    def within(v: float, most_: float) -> bool:      # v ≤ most_ as the checker compares (within its AT_LIMIT, GOD-32)
        if not (math.isfinite(float(v)) and math.isfinite(float(most_))):
            return v <= most_
        m = most_ if isinstance(most_, Fraction) else formula._exact(float(most_))
        return formula._ORDERING[ast.LtE](formula._exact(float(v)), m)
    if within(high, at):
        said = how_far_words(status, [_margin(v, ast.LtE, at) for v in values], "sf", True,
                             [_near(v, at) for v in values])
    elif not within(low, at) and within(high, most_exact) and status == present.REVIEW:
        def need(v: float) -> str:
            # the least I_f, a cent up, whose area the checker counts v within (exact, within its AT_LIMIT: GOD-32)
            e, a_t, n = (formula._exact(float(x)) for x in (v, at, ns))
            got = Fraction(math.ceil((e - a_t) / n * 100), 100)
            while got > 0 and formula._ORDERING[ast.LtE](e, a_t + (got - _CENT) * n):
                got -= _CENT
            return f"{float(got):.2f}"
        over = (_amount(_ceil(_past(high, at)), "sf") if low == high else
                f"{_amount(_ceil(_past(low, at)), '')} to {_amount(_ceil(_past(high, at)), 'sf')}")
        frontage = need(high) if low == high else f"{need(low)} to {need(high)}, by reading"
        said = (f"{over} over the table's {_amount(at, 'sf')}; complies only with a frontage increase (I_f) of at "
                f"least {frontage}")
    elif not within(low, most_exact):      # over the most a frontage increase allows: said against that, named
        if low == high:
            over = _amount(max(_ceil(_past(high, at, most_if, ns)), STEP), "sf") + " over"
        elif _floor(_past(low, at, most_if, ns)) <= 0:
            over = "over"
        else:
            over = "at least " + _amount(_floor(_past(low, at, most_if, ns)), "sf") + " over"
        said = (f"{over} the most a frontage increase allows ({said_most})"
                + ("" if low == high else " under every reading") + ("" if status == present.FAILS else "; see why"))
    else:
        said = how_far_words(status, [_margin(v, ast.LtE, at) for v in values], "sf", True,
                             [_near(v, at) for v in values])
    if said:
        out["how_far"] = said
    return out


def _margin(value: float, op, limit: float):
    """The room to spare (positive) of value against limit under op, worked out exactly on the numbers' decimal digits
    (formula._exact, as the checker compares them: in floats it is a cent off above about 10,000, GOD-32); a number
    that isn't finite keeps its float margin (how_far_words says nothing of it)."""
    if not (math.isfinite(float(value)) and math.isfinite(float(limit))):
        return value - limit if op in (ast.GtE, ast.Gt) else limit - value
    v, l = formula._exact(float(value)), formula._exact(float(limit))
    return v - l if op in (ast.GtE, ast.Gt) else l - v


def _near(value: float, limit: float) -> bool:
    """Whether value and limit are apart but within the checker's AT_LIMIT (formula._at_limit): the checker counts
    them equal, so the words say "about at the limit", never a distance."""
    if not (math.isfinite(float(value)) and math.isfinite(float(limit))):
        return False
    v, l = formula._exact(float(value)), formula._exact(float(limit))
    return 0 < abs(v - l) <= formula._at_limit(v, l)


def figures(rule: dict, row: dict, part: dict | None, building: dict, allowed: dict,
            more: dict | None) -> dict:
    """{how_far?, figure?, limit_length?} for a part's row: from its own measured values (each reading's, where the measure
    is given as readings), never from a value it doesn't have."""
    if row.get("outcome") not in ("pass", "fail", "needs_review") or not isinstance(rule.get("check"), str):
        return {}
    kind = rule.get("for_each")
    own = set(parts.measure_kinds(kind))
    kinds = _kinds(allowed, parts.measure_kinds(kind))
    mine = {m: v for m, v in ((part or {}).get("measures") or {}).items() if m in own}
    known = {**parts.building_values(building), **mine}
    combos = parts.reading_combinations(rule, part or {}, own, mine) if part else None
    trials = [known] if combos is None else [{**known, **v} for _, v in combos]
    if not trials:
        return {}
    got = [_one_compare(rule["check"], t, kinds) for t in trials]
    if any(g is None for g in got) or len({(g[0], g[1]) for g in got}) != 1:
        return {}
    name, op = got[0][0], got[0][1]
    values = [t.get(name) for t in trials]
    if any(type(v) not in (int, float) for v in values):
        return {}
    splits = {g[3] for g in got}
    if len(splits) == 1 and None not in splits:
        return _frontage_figures(OUTCOME_STATUS[row["outcome"]], values, splits.pop())
    unit = ((parts.registry().get(kind, {}).get("measures", {}).get(name) or {}).get("unit")
            or BUILDING_COUNTS.get(name, ""))
    maximum = op in (ast.LtE, ast.Lt)
    out = {}
    lengths = _ratio_lengths(name, values, [g[2] for g in got], (more or {}).get(name))
    if lengths is not None:
        margins = [_margin(lengths["measured"], op, lim) for lim in lengths["_limits"]]
        near = [_near(lengths["measured"], lim) for lim in lengths["_limits"]]
        unit = "ft"
        out["limit_length"] = {k: v for k, v in lengths.items() if not k.startswith("_")}
    elif unit in UNIT_WORDS or (unit == "count" and not name.endswith("_ratio")):
        margins = [_margin(v, op, g[2]) for v, g in zip(values, got)]
        near = [_near(v, g[2]) for v, g in zip(values, got)]
        # never a figure of a measure that isn't a real number (review round 11: _floor raised on inf); the checker
        # treats one as missing, so the row is in review and says why
        if unit in UNIT_WORDS and all(math.isfinite(float(x)) for x in [*values, *(g[2] for g in got)]):
            out["figure"] = figure(values, [g[2] for g in got], op, unit, OUTCOME_STATUS[row["outcome"]])
        unit = "" if unit == "count" else unit
    else:                                            # a ratio with no lengths beside it, yes/no, text: no how-far
        return out
    words = how_far_words(OUTCOME_STATUS[row["outcome"]], margins, unit, maximum, near, op in (ast.Lt, ast.Gt))
    if words:
        out["how_far"] = words
    return out


SIGNS = {ast.GtE: "≥", ast.Gt: ">", ast.LtE: "≤", ast.Lt: "<"}


def figure(values: list, limits: list, op, unit: str, status: str | None = None) -> dict:
    """{measured, limit, unit, sign, readings, words} of a part's row: the figure measured set against the rule's
    limit, the same numbers its comparison used ("33.5 in measured · ≥ 32 in needed"), so a pass card can say what
    was measured and not only that it complies (the pane redesign, 2026-12-20). Over several readings, the worst one
    (the least room), said "worst". Rounded so it is never kinder than the figures: a measured value under a least (≥)
    rounds down and under a most (≤) up; a limit worked out to more than two places rounds the stricter way.

    It never decides meet or miss itself (review rounds 4 to 6 of GOD-28 re-decided it, each time a new edge): the
    row's status, the checker's, is <paramref status>, and the numbers are only formatted so they never visibly
    contradict it. Two numbers the checker counts as equal (apart, but within its AT_LIMIT: geometry's noise) are said
    "about" the limit, reading neither way, whatever the status (review rounds 8 to 10: rounding the stricter way
    pushed noise a whole step, "31.99 in" of 31.99999999). Otherwise, a pass whose rounded figures read as missing
    (32.006 against ≥ 32.005; 3.99996 under < 4), or a fail whose read as meeting, is said to the fewest places (3 and
    up) that read its way, which outside AT_LIMIT always exist; a status the numbers can't give keeps the true
    numbers, never a made-up figure. A row in review, or failing another way, whose every reading the checker's
    comparison meets reads as met, as its how-far's room does (GOD-32 review round 3: "7.75 in measured · < 7.75 in
    allowed" beside "less than 0.01 in to spare"); otherwise a row in review keeps the stricter rounding. Words only:
    never a status word."""
    maximum = op in (ast.LtE, ast.Lt)
    want = {present.COMPLIES: True, present.FAILS: False}.get(status)
    if status in (present.REVIEW, present.FAILS) and all(
            math.isfinite(float(v)) and math.isfinite(float(lim))
            and formula._ORDERING[op](formula._exact(float(v)), formula._exact(float(lim))) for v, lim in zip(values, limits)):
        want = True                                  # this comparison is met: the row is open or fails elsewhere
    # a fail's worst reading is one the checker fails (review round 9: by raw margin alone, a strict limit's reading
    # it passes could have the least room where AT_LIMIT, which grows with the number, failed another)
    shown = range(len(values))
    if want is False:
        failing = [k for k in shown if not formula._ORDERING[op](formula._exact(float(values[k])), formula._exact(float(limits[k])))]
        shown = failing or shown
    worst = min(shown, key=lambda k: _margin(values[k], op, limits[k]))
    got, limit = float(values[worst]), float(limits[worst])
    said_got = _amount(_ceil(got) if maximum else _floor(got), unit)
    # a limit the law writes as a fraction of an inch two decimals can't say (3/8 in), as the law writes it
    said_need = _inches(limit, unit) or _amount(_floor(limit) if maximum else _ceil(limit), unit)
    apart = abs(formula._exact(got) - formula._exact(limit))
    if 0 < apart <= formula._at_limit(formula._exact(got), formula._exact(limit)):
        said_got = "about " + said_need
    elif apart == 0:
        said_got = said_need          # exactly at it: the same number twice, never a made-up gap (review round 5)
    elif want is not None and _reads_met(op, said_got, said_need) != want:
        said_got, said_need = _reading(got, limit, op, unit, want) or (said_got, said_need)
    sign = SIGNS[op]
    words = (("worst " if len(values) > 1 else "") + said_got + " measured · " + sign + " "
             + said_need + (" allowed" if maximum else " needed"))
    return {"measured": got, "limit": limit, "unit": UNIT_WORDS[unit], "sign": sign, "readings": len(values),
            "words": words}


def said_number(said: str) -> Fraction | None:
    """The number a said amount reads as ("1,200.5 sq ft" -> 2401/2), exactly as written; None for "at …" words."""
    words = said.split(" ")
    text = words[0].replace(",", "")
    try:
        got = Fraction(text)
    except ValueError:
        return None
    if len(words) > 1 and "/" in words[1] and "/" not in text:        # "1 1/8 in" (inch_fraction)
        try:
            got += Fraction(words[1])
        except ValueError:
            pass
    return got


def _reads_met(op, said_got: str, said_need: str) -> bool:
    """Whether the said figure reads as meeting the said limit, to a reader comparing the two numbers as written."""
    a, b = said_number(said_got), said_number(said_need)
    return {ast.GtE: a >= b, ast.Gt: a > b, ast.LtE: a <= b, ast.Lt: a < b}[op]


def _amount_to(x: float, unit: str, places: int) -> str:
    text = f"{x:,.{places}f}".rstrip("0").rstrip(".")
    if text == "-0":
        text = "0"                                   # never "-0 in" (review round 6)
    return f"{text} {UNIT_WORDS.get(unit, unit)}".rstrip() if unit else text


def _reading(got: float, limit: float, op, unit: str, want: bool) -> tuple[str, str] | None:
    """The figure and its limit, to the fewest places (3 to 12) that read as meeting it (<paramref want>) or as
    missing it; None where none does (a status the numbers can't give)."""
    for places in range(3, 13):
        a, b = _amount_to(got, unit, places), _amount_to(limit, unit, places)
        if _reads_met(op, a, b) == want:
            return a, b
    return None


def _ratio_lengths(name: str, values: list, limits: list, more) -> dict | None:
    """The ratio's limit as a length: {measure, measured, limit, of, unit, words}, from the two lengths the
    measuring gives beside the ratio, only when the ratio is their quotient (one value: no readings)."""
    spec = RATIO_LENGTHS.get(name)
    if spec is None or not isinstance(more, dict) or len(set(values)) != 1 or len(set(limits)) != 1:
        return None
    top, bottom = more.get(spec[0]), more.get(spec[1])
    if type(top) not in (int, float) or type(bottom) not in (int, float) or bottom <= 0:
        return None
    if abs(top / bottom - values[0]) > 1e-9:
        return None                                  # not the quotient of these two: no length is said
    limit = limits[0] * bottom
    # the limit said rounded up (stricter for an at-least), the length found rounded down: never kinder
    words = (spec[2].format(measured=_amount(_floor(top), "ft")) + ", needs ≥ " + _amount(_ceil(limit), "ft") +
             f" ({_fraction(limits[0])} " + spec[3].format(of=_amount(_ceil(bottom), "ft")) + ")")
    return {"measure": name, "measured": top, "limit": limit, "of": bottom, "ratio": limits[0], "unit": "ft",
            "words": words, "_limits": [limit]}


def _fraction(x: float) -> str:
    for d in (2, 3, 4, 5, 10):
        if abs(x * d - round(x * d)) < 1e-9:
            return f"{round(x * d)}/{d}"
    return f"{x:g} times"


# ---- causes -----------------------------------------------------------------------------------------------------

def _plural(n: int, one: str, many: str) -> str:
    return f"{n} {one if n == 1 else many}"


def _rooms_cause(found: dict) -> dict:
    ids = sorted(found)
    no_route = all(found[r].get("stop") in NO_ROUTE for r in ids)
    names = ", ".join(found[r].get("name") or r for r in ids)
    words = (_plural(len(ids), "room has", "rooms have") + " no route to an exit" if no_route else
             _plural(len(ids), "room isn't", "rooms aren't") + " measured") + f": {names}"
    return {"kind": FIX_MODEL, "key": "rooms:" + ",".join(ids), "words": words, "elements": ids,
            "rooms": [{"id": r, "name": found[r].get("name"), "why": found[r].get("why"), "stop": found[r].get("stop")}
                      for r in ids]}


def needed(rule: dict, known: dict, kinds: dict, depth: int = 3, readings: dict | None = None) -> list[str]:
    """The measures the rule's formulas read that the row has no usable value for, on the way they are worked out
    (a formula stops at the first measure it lacks; `not a or b` with `a` true never reads `b`): every name a
    formula stops at, then each yes/no one tried both ways to find what it would read next, and each measure given
    as an open question's readings (`readings`: the part's {measure: [{"value", ...}]}) tried at each of its values,
    so a fact the formula reads past the question (a building fact a row waits on whatever the answer) is asked
    beside the question, never only once it is answered. A measure the formulas never reach on these values is no
    cause (each_part.unsettled lists every name, which is more cautious for its words; a cause names only what the
    architect has to give)."""
    texts = [t for t in [rule.get("applies_when"), rule.get("check")] + [w.get("when") for w in
             rule.get("review_when") or [] if isinstance(w, dict)] if isinstance(t, str)]
    out = []

    def walk(text, vals, left):
        try:
            formula.evaluate(text, vals, kinds)
        except formula.MissingMeasure as e:
            if e.name not in out:
                out.append(e.name)
            if left and kinds.get(e.name) == "boolean":
                for v in (False, True):
                    walk(text, {**vals, e.name: v}, left - 1)
            given = (readings or {}).get(e.name)
            if left and isinstance(given, list):         # an open question's readings: on past it at each value
                values = []
                for r in given:
                    v = r.get("value") if isinstance(r, dict) else None
                    if isinstance(v, (int, float)) and not isinstance(v, bool) and v not in values:
                        values.append(v)                 # a reading's figure (anything else: not walked, never a crash)
                for v in values:
                    walk(text, {**vals, e.name: v}, left - 1)
        except Exception:
            pass
    for t in texts:
        walk(t, dict(known), depth)
    return out


MAX_ASK_TRIALS = 1024     # more rule evaluations than this (a row's facts' settings x its readings): every fact asked
_BLANK = object()
# a number not stated is tried at each value the rule compares it with and between and beyond them (_number_values):
# the settings of the facts a compared value reads tried to find its values (more: every fact asked), the largest
# value worked with (a number past it: every fact asked), and the least gap between two values (closer: every fact
# asked). Together they keep each limit's at-limit band (formula.AT_LIMIT_*: a millionth, or a billionth of the
# number, so at most a ten-thousandth up to MAX_THRESHOLD) well apart from the next limit's and from the values tried
# between them: no two limits are ever mistaken for one (a band of a millionth of a million reached the next limit)
MAX_THRESHOLD_SETTINGS = 64
MAX_THRESHOLD = 10 ** 5
MIN_THRESHOLD_GAP = 1e-3
NEAR = 5e-7               # half the least at-limit band: a value this near a limit compares as at it, yet isn't equal


def _texts(rule: dict) -> list[str]:
    return [t for t in [rule.get("applies_when"), rule.get("check")] + [w.get("when") for w in
            rule.get("review_when") or [] if isinstance(w, dict)] if isinstance(t, str)]


def _read(node) -> set:
    """The measure names an expression reads (min and max, the only functions, aren't measures)."""
    called = {n.func.id for n in ast.walk(node) if isinstance(n, ast.Call) and isinstance(n.func, ast.Name)}
    return {n.id for n in ast.walk(node) if isinstance(n, ast.Name)} - called


def _possible(node, settings: list, kinds: dict) -> set | None:
    """Every number the expression can give under these settings (one that gives none, a missing measure or an
    error, compares as unknown whatever the number compared with it is: no value is needed for it); None where one
    isn't a number."""
    text = ast.unparse(node)
    out = set()
    for values in settings:
        try:
            got = formula.evaluate(text, values, kinds)
        except (formula.MissingMeasure, formula.EvaluationError, ArithmeticError):
            continue
        if type(got) not in (int, float) or not math.isfinite(got):
            return None
        out.add(float(got))
    return out


def _number_values(rule: dict, m: str, base: dict, kinds: dict, finite: dict, combos: list) -> tuple | None:
    """The values a number measure not stated is tried at, or None where it can't be worked out so (every fact then
    asked, as before). Only where every place the rule's formulas read it is one side of a comparison (<, <=, >, >=,
    ==, !=, or `in` a [list]) whose other side reads no number not stated (only values known, the yes/no and listed
    facts not stated, `finite`, and the open question's readings, `combos`): then each formula's truth turns only on
    where the number lies among the values compared with it, so a value at each, one between each two, one below
    the least (0: measures are never negative) and one beyond the greatest give it every truth it can have. Where it
    is compared for equality too, a value within the at-limit band of each (NEAR: ordered as at it, never equal to
    it). In arithmetic, a function, or beside another number not stated: None (the number's own setting can't be
    bounded so)."""
    import itertools
    found, equal = set(), False
    for text in _texts(rule):
        if m not in formula.names(text):
            continue
        tree = formula.parse(text).body
        parent = {id(c): n for n in ast.walk(tree) for c in ast.iter_child_nodes(n)}
        for node in ast.walk(tree):
            if not (isinstance(node, ast.Name) and node.id == m):
                continue
            p = parent.get(id(node))
            if not isinstance(p, ast.Compare):
                return None
            operands = [p.left, *p.comparators]
            i = next(j for j, o in enumerate(operands) if o is node)
            for j, op in ((i - 1, p.ops[i - 1] if i > 0 else None), (i + 1, p.ops[i] if i < len(p.ops) else None)):
                if op is None:
                    continue
                other = operands[j]
                if isinstance(op, (ast.In, ast.NotIn)):
                    if j != i + 1 or not isinstance(other, (ast.List, ast.Tuple)):
                        return None
                    sides, equal = list(other.elts), True
                elif isinstance(op, (ast.Lt, ast.LtE, ast.Gt, ast.GtE, ast.Eq, ast.NotEq)):
                    sides = [other]
                    equal = equal or isinstance(op, (ast.Eq, ast.NotEq))
                else:
                    return None
                for side in sides:
                    names = _read(side)
                    if m in names or any(n not in base and n not in finite and not all(n in c for c in combos)
                                         for n in names):
                        return None          # beside the number itself, or another number not stated
                    open_ = sorted(n for n in names if n in finite)
                    if math.prod(len(finite[n]) for n in open_) * len(combos) > MAX_THRESHOLD_SETTINGS:
                        return None
                    settings = [{**base, **c, **dict(zip(open_, pick))}
                                for pick in itertools.product(*[finite[n] for n in open_]) for c in combos]
                    got = _possible(side, settings, kinds)
                    if got is None:
                        return None
                    found |= got
    if any(abs(v) > MAX_THRESHOLD or -MIN_THRESHOLD_GAP < v < 0 for v in found):
        return None                          # (a limit just below 0 would sit in 0's at-limit band)
    at = sorted({0.0} | {v for v in found if v >= 0})
    if any(b - a < MIN_THRESHOLD_GAP for a, b in zip(at, at[1:])):
        return None
    tried = set(at) | {(a + b) / 2 for a, b in zip(at, at[1:])} | {at[-1] + 1}
    if equal:
        tried |= {v + d for v in at for d in (-NEAR, NEAR) if v + d >= 0}
    return tuple(sorted(tried))


def _text_values(rule: dict, m: str, listed: tuple) -> tuple:
    """The listed values a text measure not stated is tried at: one of each kind the rule's formulas tell apart.
    Where every place they read it is one side of a comparison with quoted text (==, != or `in` a [list] of quoted
    texts), two values every comparison gives the same answer for give every formula the same answer, so one stands
    for both (the first, in order); anywhere else (compared with another measure, say), every listed value."""
    found = []
    for text in _texts(rule):
        if m not in formula.names(text):
            continue
        tree = formula.parse(text).body
        parent = {id(c): n for n in ast.walk(tree) for c in ast.iter_child_nodes(n)}
        for node in ast.walk(tree):
            if not (isinstance(node, ast.Name) and node.id == m):
                continue
            p = parent.get(id(node))
            if not isinstance(p, ast.Compare):
                return listed
            operands = [p.left, *p.comparators]
            i = next(j for j, o in enumerate(operands) if o is node)
            for j, op in ((i - 1, p.ops[i - 1] if i > 0 else None), (i + 1, p.ops[i] if i < len(p.ops) else None)):
                if op is None:
                    continue
                other = operands[j]
                sides = other.elts if isinstance(other, (ast.List, ast.Tuple)) and j == i + 1 and isinstance(
                    op, (ast.In, ast.NotIn)) else [other] if isinstance(op, (ast.Eq, ast.NotEq)) else None
                if sides is None or not all(isinstance(e, ast.Constant) and type(e.value) is str for e in sides):
                    return listed
                found.append(frozenset(e.value for e in sides))
    kinds = {}
    for v in listed:                                  # (in order: the first of each kind stands for it)
        kinds.setdefault(tuple(v in f for f in found), v)
    return tuple(kinds.values())


def _status(rule: dict, values: dict, allowed: dict, combos: list, memo: dict | None = None) -> str:
    """The row's status on these values under its readings' combinations, as parts.rows combines them: pass, fail or
    not applicable only where every combination gives it, else needs review. Its rule's own outcome only: the proofs
    rows adds where a measure is missing (fails whatever it is; bounds) aren't tried, so a fact is never hidden for
    them; one may be hidden whose answer only settles early what answering the asked facts settles anyway. `memo`:
    each formula's answer kept by the values of the measures it reads (_part_outcome), for one row's settings."""
    got = {parts.part_outcome(rule, {**values, **c}, allowed) if memo is None else
           _part_outcome(rule, {**values, **c}, allowed, memo) for c in combos}
    return got.pop() if len(got) == 1 and not got & {"needs_review"} else "needs_review"


_KINDS = object()


def _part_outcome(rule: dict, values: dict, allowed: dict, memo: dict) -> str:
    """parts.part_outcome, each formula worked out once for the values of the measures it reads (a formula's answer
    is formula.evaluate's on those alone: the same values, the same answer, its error the same error), kept in
    `memo` for one row's settings (each_part's worked_out tries hundreds that share most of their values). The same
    steps as rule_format.rulebook._outcome, in its order (a test checks they agree on every real rule)."""
    from rule_format.rulebook import _condition
    if _KINDS not in memo:
        memo[_KINDS] = _kinds(allowed, parts.measure_kinds(rule.get("for_each")))
    kinds = memo[_KINDS]

    def holds(text):
        key = (text, tuple((n, type(values.get(n)), values.get(n)) for n in sorted(formula.names(text))))
        if key not in memo:
            try:
                memo[key] = (True, _condition(text, values, kinds))
            except (formula.MissingMeasure, formula.EvaluationError, formula.FormulaError, ArithmeticError) as e:
                memo[key] = (False, e)
        ok, got = memo[key]
        if not ok:
            raise got
        return got
    plain = {k: v for k, v in rule.items() if k not in parts.PART_FIELDS}
    try:
        if "applies_when" in plain and not holds(plain["applies_when"]):
            return "not_applicable"
        if plain["kind"] == "flag":
            return "needs_review"
        if any(holds(r["when"]) for r in plain.get("review_when", [])):
            return "needs_review"
        return "pass" if holds(plain["check"]) else "fail"
    except (formula.MissingMeasure, formula.EvaluationError, formula.FormulaError, ArithmeticError):
        return "needs_review"


class _TooMany(Exception):
    """More settings worked out than MAX_ASK_TRIALS allows: nothing is left unasked."""


def _can_change(i: int, ways: list, at) -> bool:
    """Whether some answer to the i-th measure changes the row's status from some setting of the others, each blank
    or stated (`at`: the status at a setting, _BLANK for one not stated): the whole grid, every setting against every
    other, without working out each one. The row's status only ever settles as more is stated (formulas are worked
    out in three-valued logic, formula.evaluate: a pass, fail or not applicable stays so whatever is stated next), so
    a setting where the measure left blank still needs review, and no answer to it settles the row, has none below it
    (fewer stated) where one does: if one did, the same answer would settle this one too. So the search starts at
    each setting with every other measure stated and goes to fewer stated only below a setting already settled with
    the measure blank; at every setting reached, each answer is tried against it left blank."""
    import itertools
    others = [w for j, w in enumerate(ways) if j != i]
    seen = set()
    stack = [q[:i] + (_BLANK,) + q[i:] for q in itertools.product(*others)]
    while stack:
        p = stack.pop()
        if p in seen:
            continue
        seen.add(p)
        now = at(p)
        if any(at(p[:i] + (v,) + p[i + 1:]) != now for v in ways[i]):
            return True
        if now != "needs_review":            # settled with it blank: a setting with one fewer stated may not be
            stack += [p[:j] + (_BLANK,) + p[j + 1:] for j in range(len(p)) if j != i and p[j] is not _BLANK]
    return False


def unasked(rule: dict, known: dict, kinds: dict, allowed: dict, part: dict | None, own: set,
            question: bool = False) -> tuple:
    """(the measures a row in review has no value for that no answer can change its status: never asked; the
    reasons of its review_when entries that hold whatever they are, where it then asks for none; the others, each of
    which some answer can change it by: asked, or None where they weren't worked out). Ben's rule: ask the architect
    only what can change a result (the Setup form's, PR #328, for one row's own asks). Only a part's own row is
    worked out: a row with no part (the rule's "none" row: parts._none_outcome decides it, not the check) asks as
    before.

    Every measure the rule reads with no usable value is tried blank and at each value it can be stated as (yes and
    no; a text fact's listed values), every one with every other, under each combination of the part's readings
    (parts.reading_combinations). A measure is left unasked only where, whatever the others are, blank or stated
    (the row's own state among them), leaving it blank gives the row the status stating it any way gives: no answer
    to it ever changes the row (review round 2: tried only with the others stated, a fact that settles the row
    alone, from where it stands, was hidden beside another that does too). So leaving every such measure blank
    together changes nothing either (each, blanked in turn, keeps every status). A number is tried at the values the
    rule compares it with, one between each two and one beyond (_number_values): where the formulas only compare it
    with values that read no other number not stated, those give it every truth any value can. Where one is a
    number read otherwise (in arithmetic, a function, beside another number not stated) or open text (it can't be
    tried at every value), the readings can't be combined, or the settings are more than MAX_ASK_TRIALS, every one
    is asked, as before: never a question hidden on a guess. Words and data only: the row's status is parts.rows',
    never changed here.

    A flag is worked out the same way: parts.rows gives it needs review wherever its applies_when isn't false, so a
    figure no answer to which can set it aside is left unasked, and all of them may be (its own card, FLAG_WORDS,
    always remains: the person decides with the law's words; Ben's rule, under his standing autonomy). So may every
    fact of a row whose reason is its open question (`question`): the question's card remains. A figure its
    check or a review condition reads is always asked: it is what the person decides with, though Gordium's status
    doesn't turn on it."""
    from design_checker.each_part import _usable
    none = set(), [], None
    if not isinstance(part, dict):
        return none
    try:
        names = sorted(parts.formula_names(rule))
    except (formula.FormulaError, AttributeError, TypeError):
        return none
    measures = part.get("measures") if isinstance(part.get("measures"), dict) else {}
    mine = {m: v for m, v in measures.items() if m in own}
    got = parts.reading_combinations(rule, part, own, mine)
    if got == []:
        return none
    combos = [v for _, v in got] if got else [{}]
    given = {m for c in combos for m in c}
    blank = [m for m in names if m not in given and not _usable(known.get(m), kinds.get(m))]
    if not blank:
        return none
    base = {m: v for m, v in known.items() if m not in blank}
    try:
        live = _live(rule, base, kinds, combos) & set(blank)
    except (formula.FormulaError, AttributeError, TypeError, KeyError):
        return none
    finite, numbers = {}, []
    for m in blank:
        k = kinds.get(m)
        if k == "boolean":
            finite[m] = (False, True)
        elif isinstance(k, frozenset) and k and all(isinstance(v, str) for v in k):   # (MAX_ASK_TRIALS caps them)
            try:                             # one value of each kind the formulas tell apart
                finite[m] = _text_values(rule, m, tuple(sorted(k)))
            except (formula.FormulaError, TypeError, ValueError):
                return none
        elif k == "number":
            numbers.append(m)
        elif m in live:                      # open text: it can't be tried at every value
            return none
    tried = {}
    for m in numbers:                        # each at the values the rule compares it with, between and beyond them
        try:
            tried[m] = _number_values(rule, m, base, kinds, finite, combos)
        except (formula.FormulaError, ArithmeticError, TypeError, ValueError):
            tried[m] = None
        if tried[m] is None and m in live:
            return none
    ways = {m: finite.get(m) or tried.get(m) for m in blank}       # (None: a measure no live formula reads, unbounded)
    # the same rule on the same values (a story's two levels, a building's spaces alike): worked out once per check
    key = repr((MAX_ASK_TRIALS, question, rule.get("kind"), rule.get("for_each"), rule.get("applies_when"),
                rule.get("check"), [(w.get("when"), w.get("reason")) if isinstance(w, dict) else w
                                    for w in rule.get("review_when") or []],
                sorted((n, type(base.get(n)).__name__, repr(base.get(n))) for n in names if n in base),
                blank, sorted(live), [ways[m] for m in blank], repr(combos),
                sorted((n, repr(kinds.get(n))) for n in names)))
    if key not in _WORKED:
        got = _unasked(rule, base, kinds, allowed, blank, live, ways, combos, question)
        _WORKED[key] = (frozenset(got[0]), tuple(got[1]), None if got[2] is None else tuple(got[2]))
        while len(_WORKED) > WORKED_KEPT:
            _WORKED.popitem(last=False)
    _WORKED.move_to_end(key)
    out, held, kept = _WORKED[key]
    return set(out), list(held), None if kept is None else list(kept)


WORKED_KEPT = 512                # unasked's answers kept, the oldest let go first (a long-running worker never grows)
_WORKED = __import__("collections").OrderedDict()


def _live(rule: dict, base: dict, kinds: dict, combos: list) -> set:
    """The measures the row's status can turn on: those read by a formula of the rule not already settled on what is
    stated (true or false under every combination of the readings, so the same whatever is stated next: formulas
    are worked out in three-valued logic, formula.evaluate) that the outcome can reach (rulebook._outcome: a flag,
    or a rule whose review condition already holds, is needs review wherever it applies, so only its applies_when
    is reached). A measure no such formula reads never changes the row's status: it is left unasked without
    trying it."""
    from rule_format.rulebook import _condition

    def settled(text, value=None):
        for c in combos:
            try:
                got = _condition(text, {**base, **c}, kinds)
            except (formula.MissingMeasure, formula.EvaluationError, ArithmeticError):
                return False
            if value is not None and got is not value:
                return False
        return True
    applies = [rule["applies_when"]] if "applies_when" in rule else []
    reviews = [w["when"] for w in rule.get("review_when") or []]
    held = rule["kind"] == "flag" or any(settled(w, True) for w in reviews)
    texts = applies if held else applies + reviews + [rule["check"]]
    return {n for t in texts if not settled(t) for n in formula.names(t)}


def _unasked(rule: dict, base: dict, kinds: dict, allowed: dict, blank: list, live: set, ways: dict,
             combos: list, question: bool = False) -> tuple:
    """unasked's search, on its settings: (left unasked, reviews that hold, the others), or nothing worked out. Only
    the live measures (_live) are tried; the others, left blank, can't change the status."""
    import itertools
    none = set(), [], None
    tried = [m for m in blank if m in live]
    status, memo = {}, {}

    def at(point):                           # the row's status at one setting (_BLANK: not stated), worked out once
        if point not in status:
            if (len(status) + 1) * len(combos) > MAX_ASK_TRIALS:
                raise _TooMany
            values = {**base, **{m: v for m, v in zip(tried, point) if v is not _BLANK}}
            answer = point[len(tried)] if len(point) > len(tried) else _BLANK
            status[point] = _status(rule, values, allowed, combos if answer is _BLANK else [combos[answer]], memo)
        return status[point]
    # the open question is a setting too: left open (every reading), or answered one way (that reading alone), so
    # a fact that decides the row once the question is answered is never hidden beside it (review round 2 of #348)
    live_ways = [ways[m] for m in tried] + ([tuple(range(len(combos)))] if len(combos) > 1 else [])
    if math.prod(len(w) for w in live_ways) * len(combos) > MAX_ASK_TRIALS:
        return none
    try:
        out = {m for m in blank if m not in live} | {m for i, m in enumerate(tried) if not _can_change(i, live_ways,
                                                                                                         at)}
    except _TooMany:
        return none
    held = []
    if rule.get("kind") == "flag":           # a flag: a person decides wherever it applies, its own card (FLAG_WORDS)
        # always shown, so its figures may all be left out; but a figure its check or a review condition reads is
        # what the person decides with (Maine's flags write the test out: 1016.1's travel distance), so it is asked
        decides = {n for t in [rule.get("check")] + [w.get("when") for w in rule.get("review_when") or []
                                                      if isinstance(w, dict)] if isinstance(t, str)
                   for n in formula.names(t)}
        out = {m for m in out if m not in decides}
        return out, held, [m for m in blank if m not in out]
    if len(out) == len(blank):               # nothing it reads changes it: the law's own review, if one holds at every
        from rule_format.rulebook import _condition   # setting, is its reason (else every fact is asked, as before)
        every = [ways[m] for m in blank]     # (a measure that can't be tried, or too many settings: none is said)
        tryable = all(w is not None for w in every) and math.prod(len(w) for w in every) * len(combos) <= MAX_ASK_TRIALS
        full = list(itertools.product(*every)) if tryable else []
        for w in (rule.get("review_when") or []) if tryable else []:
            try:
                if isinstance(w, dict) and all(_condition(w["when"], {**base, **dict(zip(blank, p)), **c}, kinds)
                                               and parts.part_outcome(rule, {**base, **dict(zip(blank, p)), **c},
                                                                      allowed) == "needs_review"
                                               for p in full for c in combos):   # (applying there: review round 4)
                    held.append(" ".join(str(w.get("reason") or REVIEW_WHEN_WORDS).split()))
            except Exception:
                continue
        # (`question`: the row's reason is its open question, its own card whatever the facts, where some answer
        # to it moves the row: review rounds 1 and 3; one no answer moves is no cause to act on)
        try:                                 # (the answer is the search's last setting: can it change the row?)
            moves = question and not held and len(combos) > 1 and _can_change(len(tried), live_ways, at)
        except _TooMany:
            return none
        if not held and not moves:
            return none
    return out, held, [m for m in blank if m not in out]


NOT_WORKED = (frozenset(), (), None)     # unasked's answer where nothing is worked out: every fact asked, as before
# what stands for the part's own name in a model fix's card key (same_fix), and the cause's field that carries that
# key for the pane's ask (ui_data._from_cause) where it isn't the cause's own: the cause's key, and so the older
# panel's cards ("Fix these first", grouping.cause_cards, named by one cause's words), stay one per part
PART = "{part}"
ASK_KEY = "ask_key"


# the words every measure of the stairs the model may leave out stops with (model_measurement/interior: stairs_left_out)
LEFT_OUT_WORDS = INTERIOR_STOPS["stairs_left_out"].split("{")[0]


def same_fix(why: str | None, part: dict | None) -> str:
    """A model fix's reason as its card's key: the part's own name, wherever the reason says it as a whole name (not
    inside a longer word or number), stands as PART, so the same fix asked of several parts is one card naming them
    all (the four-unit apartment's eight doors of one type whose type gives no Fire Rating: eight cards, one job;
    audit 2026-12-01). Only the pane's key (the ask's, ASK_KEY): the reason's words stay whole, each row's naming its
    own part, and the cause keeps its own key. Reasons that differ in anything but the part's name keep their own
    cards; a part with no name, or one of digits only or under 3 characters, keeps the reason as it is."""
    why = why or ""
    name = part.get("name") if isinstance(part, dict) else None
    if not isinstance(name, str) or len(name.strip()) < 3 or name.strip().isdigit():
        return why                     # (too likely another figure the reason says: a level "2" beside "2 exits")
    return re.sub(r"(?<![A-Za-z0-9])" + re.escape(name) + r"(?![A-Za-z0-9])", lambda _: PART, why)


def worked_out(rule: dict, row: dict, part: dict | None, building: dict, allowed: dict) -> tuple:
    """unasked's (left unasked, reviews that hold, the others) for one part's row in review, worked out once per row
    (each_part.check_parts) so its line, its grouped title and its cards name the same facts; NOT_WORKED where the row
    isn't worked out: not in review, the rule's "none" row, no part, nothing missing on the walk (`needed`; a flag:
    any figure it reads), or something besides the rule holding it in review (a part, or the part it sits in, that may
    not be of its kind; a reading to confirm or a has-none claim; readings that can't be combined: its reason says so
    and the walk's own facts are asked, as before: review round 3). Gordium's own gap (unsettled's not read or not
    measured) is the caller's to set aside."""
    if row.get("outcome") != "needs_review" or row.get("none") or not isinstance(part, dict):
        return NOT_WORKED
    kind = rule.get("for_each")
    own = set(parts.measure_kinds(kind))
    kinds = _kinds(allowed, parts.measure_kinds(kind))
    known = {**parts.building_values(building), **(row.get("values") or {})}
    said = " ".join(row["reason"].split()) if isinstance(row.get("reason"), str) else ""
    left = f"; {said}; "                          # the rule's own reviews, joined (parts._own_reviews), taken out
    for r in sorted({" ".join(str(w.get("reason") or "").split()) for w in rule.get("review_when") or []
                     if isinstance(w, dict)} - {""}, key=len, reverse=True):   # whole, though one holds "; "
        left = left.replace(f"; {r}; ", "; ")      # (review round 4)
    if said and not parts.is_reading_words(said) and left.strip("; ") != "":
        return NOT_WORKED
    from design_checker.each_part import _usable
    if rule.get("kind") == "flag":
        try:
            missing = [m for m in parts.formula_names(rule) if not _usable(known.get(m), kinds.get(m))]
        except (formula.FormulaError, AttributeError, TypeError):
            return NOT_WORKED
    else:
        readings = part.get("readings") if isinstance(part.get("readings"), dict) else {}
        missing = needed(rule, known, kinds, readings=readings)
        # the facts a row decided under an open question's readings waits on beside it (parts.WAITS_ON) are reached
        # too: the readings' own walk reaches them, past where `needed` stops, and the row's line names them (main's
        # card for every fact a readings row waits on; merge train 2, with #350's facts the walk never reached waiting)
        missing = list(dict.fromkeys([m for m in (row.get(parts.WAITS_ON) if isinstance(row.get(parts.WAITS_ON), list)
                                                  else []) if isinstance(m, str)] + list(missing)))
    if not missing:
        return NOT_WORKED
    got = unasked(rule, known, kinds, allowed, part, own, question=parts.is_reading_words(said))
    mute, held, kept = got
    if kept is None:
        return got
    # the facts the walk reaches first (it stops at the first a formula lacks): asked now. One that can change the row
    # but the walk never reached waits until they are answered (the pane asks it next: the row stays in review, never
    # passing early), unless the walk reaches none, when it is asked now: never a row waiting on a fact with none
    # asked (the coordinator's decision on #350, under Ben's standing autonomy: as few questions as possible)
    # (a measure listed in the part's readings has no card of its own in causes: never one that stands for the ask)
    listed = part.get("readings") if isinstance(part.get("readings"), dict) else {}
    reached = [m for m in kept if m in missing and m not in listed]
    if reached and len(reached) < len(kept):
        return set(mute) | {m for m in kept if m not in reached}, held, reached
    return got


def causes(rule: dict, row: dict, open_: dict | None, part: dict | None, more: dict | None, why_not: dict | None,
           building: dict, allowed: dict, gaps: tuple, worked: tuple | None = None) -> list[dict]:
    """A needs-review part row's causes, in the order to act on them (see the module's note); [] for any other.
    `worked`: worked_out's answer for the row, where the caller has it (else it is worked out here)."""
    if row.get("outcome") != "needs_review":
        return []
    out, keys = [], set()

    def add(c):
        if c["key"] not in keys:
            keys.add(c["key"])
            out.append(c)
    if isinstance(part, dict) and part.get("maybe") and (part.get("more") or {}).get("enclosed_areas"):
        # an enclosed area with no Room (or a story's, together): no measure settles its rows (it may be a room of any
        # kind), so the one fix is the area's, one card for every such area across the building (the enclosed-areas PR:
        # Europa's 111 areas asked 240 different things). The facts that could make a rule not applicable to it are
        # the building's, asked on the building's other rows
        return [{"kind": FIX_MODEL, "key": ENCLOSED_KEY, "words": ENCLOSED_WORDS, "elements": []}]
    own_id = [row["id"]] if isinstance(row.get("id"), str) else []
    if isinstance(part, dict) and isinstance(part.get("maybe"), str) and room_use.MARK_USE in part["maybe"]:
        # a room that may be a corridor, its use only read from its function (room_use.py): the room's own mark,
        # Gordium: Use, settles whether it is one, so that is the card, on the room (never a person's decision alone)
        rooms = (part.get("more") or {}).get(UNMARKED)
        add({"kind": MARK, "key": f"field:{USE_FIELD}", "words": part["maybe"], "field": USE_FIELD,
             "elements": list(rooms) if isinstance(rooms, list) and rooms else own_id})
    o = open_ or {}
    flag = rule.get("kind") == "flag"
    if o.get("gordium") == "not_read":
        add({"kind": BY_HAND, "key": "not_read:" + ",".join(o.get("kinds") or []),
             "words": "not read from the model yet: " + ", ".join(k.replace("_", " ") for k in o.get("kinds") or []),
             "elements": []})
    elif o.get("gordium") == "not_measured":
        add({"kind": BY_HAND, "key": f"not_measured:{o.get('kind')}:" + ",".join(o.get("measures") or []),
             "words": "not measured from the model yet: " + ", ".join(o.get("measures") or []), "elements": own_id})
    why_not = why_not or {}
    kind = rule.get("for_each")
    own = set(parts.measure_kinds(kind))
    kinds = _kinds(allowed, parts.measure_kinds(kind))
    known = {**parts.building_values(building), **(row.get("values") or {})}
    from design_checker.each_part import NOT_SENT, NOT_TAKEN, NOT_USED_SAID, _usable, _words
    from design_checker.occupant_load import BOUND_FACT_ONCE, BOUND_FACT_WHY
    for fact in row.get("bound_facts") or []:   # stated, these would settle it on the floor area alone: asked first
        if isinstance(fact, str) and fact in BOUND_FACT_ONCE:
            add({"kind": MARK, "key": f"fact:{fact}", "words": BOUND_FACT_WHY.format(what=_words(rule, fact),
                                                                                     once=BOUND_FACT_ONCE[fact]),
                 "elements": [], "measure": fact, "field": f"building.{fact}"})
    if flag:                      # a person decides with every figure the rule reads: each one missing is a cause
        try:
            missing = [m for m in sorted(parts.formula_names(rule)) if not _usable(known.get(m), kinds.get(m))]
        except formula.FormulaError:
            missing = []
    readings = (part or {}).get("readings") if isinstance((part or {}).get("readings"), dict) else {}
    if not flag:                   # a rule: only what its formulas reach on these values (needed), past its readings
        try:
            missing = needed(rule, known, kinds, readings=readings)
        except Exception:             # never a crash that loses the asks (_panel's one bare card): every figure, as a
            try:                      # flag's (review round 1)
                missing = [m for m in sorted(parts.formula_names(rule)) if not _usable(known.get(m), kinds.get(m))]
            except (formula.FormulaError, AttributeError, TypeError):
                missing = []
        # each fact the row's line names beside its open question (parts.WAITS_ON) first, in the line's order, even
        # past where `needed` stops looking (review rounds 3 and 4: four facts in the line, three cards; the cards in
        # another order than the line's), then any other `needed` finds; those no answer to can change are taken out
        # below, the waits too, as the line leaves them out (merge train 2: worked_out counts the question's answers
        # as settings, so a fact it leaves out moves the row under none of them)
        waits = [m for m in (row.get(parts.WAITS_ON) if isinstance(row.get(parts.WAITS_ON), list) else [])
                 if isinstance(m, str)]
        missing = list(dict.fromkeys(waits + missing))
    always = []
    if o.get("gordium") not in ("not_read", "not_measured"):   # (Gordium's gap: its own card says what isn't read)
        # and only what some answer to can change its status, where the row is worked out (worked_out)
        mute, always, kept = worked if worked is not None else worked_out(rule, row, part, building, allowed)
        always = list(always)
        if kept is not None:
            # and each that can change it which the walk didn't reach (it stops at a listed text, or 3 facts deep):
            # never a row left asking nothing while a fact would settle it (review round 1)
            missing = [m for m in missing if m not in mute] + [m for m in kept if m not in missing]
    rooms = {}
    for m in missing:
        found = ((more or {}).get(m) or {}).get("room_ids_not_measured") if isinstance((more or {}).get(m), dict) \
            else None
        if isinstance(found, dict) and found:
            rooms.update({k: v for k, v in found.items() if isinstance(v, dict)})
    if rooms:
        add(_rooms_cause(rooms))
    for m in missing:
        if m in readings or o.get("gordium") in ("not_read", "not_measured"):
            continue                                  # an open question's (below), or Gordium's gap (above)
        if isinstance(((more or {}).get(m) or {}), dict) and ((more or {}).get(m) or {}).get("room_ids_not_measured"):
            continue                                  # the rooms' (above)
        why = why_not.get(m)
        if why in gaps:
            add({"kind": BY_HAND, "key": f"gap:{kind}:{m}", "words": f"{_words(rule, m)}: Gordium doesn't measure "
                 "this yet: measure it by hand", "elements": own_id})
        elif (part or {}).get("id") == STAIRS_LEFT_OUT and isinstance(why, str) and why.startswith(LEFT_OUT_WORDS):
            # the stairs the model may leave out (the stairs found only): one card, never a card per stair measure
            # naming a part that is no element (review round 2 of the stairs found): the tick that says they are all
            # where it is a reason, else the model's own fix (the tick set, a blocker left: review round 3)
            if ((part or {}).get("more") or {}).get(TICK_ASKED):
                add({"kind": MARK, "key": "drawing:stairs_found", "words": why, "elements": [], "field": "stairs"})
            else:
                add({"kind": FIX_MODEL, "key": "drawing:stairs_found", "words": why, "elements": []})
        elif (part or {}).get("id") == OPENINGS_LEFT_OUT and why == OPENINGS_LEFT_OUT_WHY:
            # the escape openings the model may leave out (GOD-214): one card, never a card per measure naming a part
            # that is no element (as the stairs' above); nothing the model sends yet says its openings are all of
            # them, so it is a person's review
            add({"kind": DECIDE, "key": "drawing:openings_left_out", "words": why, "elements": []})
        elif str((part or {}).get("id") or "").startswith(f"{OPENINGS_LEFT_OUT} (") \
                and why == (part or {}).get(parts.LEFT_OUT):
            # those within one room sent none, under the house code (GOD-217): one card per room, in its words
            add({"kind": DECIDE, "key": f"drawing:openings_left_out:{part.get('within') or part.get('id')}", "words": why,
                 "elements": []})
        elif m == "sprinklered_903_3_1_2" and known.get("nfpa_13r_stated") is True:
            from design_checker import code_scope    # a stated 13R system whose count waits on 903.3.1.2's limits
            field = code_scope.field_of(m, known)
            if field:
                what = LIMIT_13R_WHAT.get(field, field)
                add({"kind": MARK, "key": f"fact:{m}", "words": code_scope.NFPA_13R_LIMIT_WORDS.format(what=what),
                     "elements": [], "measure": m, "field": field})
            else:
                add({"kind": DECIDE, "key": f"decide:{m}", "words": code_scope.NFPA_13R_BY_HAND, "elements": own_id})
        elif m == "stories_connected_most":          # 1023.2: worked out from the stated facts it waits on
            from design_checker import code_scope
            add({"kind": MARK, "key": f"fact:{m}", "words": STORIES_CONNECTED_WORDS, "elements": [], "measure": m,
                 "field": code_scope.field_of(m, known)})
        elif isinstance((more or {}).get(m), dict) and (more or {})[m].get(PERSON_CHECK_MARK):
            # no mark settles it (every room it rests on is marked, and they disagree: a dead end across the work
            # area's line, review round 2 of 804.8): a person's check, never a card to mark rooms already marked
            add({"kind": DECIDE, "key": f"decide:{kind}:{m}", "words": f"{_words(rule, m)}: {why}",
                 "elements": own_id})
        elif m in element_ratings.NAMES:
            # Table 601's ratings: the model's to fix (each type's Fire Rating, the walls' and floors' own elements),
            # never a project fact with no field (the Stack B eval's P2): the reason the measure gives, and the walls
            # or floors it names
            # each reason's own fix (review round 1 of the fixes: the Fire Rating's place only for a blank or unread
            # rating)
            def got(key):
                return (building.get(key) or {}).get(m) if isinstance(building, dict) and                     isinstance(building.get(key), dict) else None
            said, told, ids, fixes = (got(element_ratings.REASONS), got(element_ratings.NOT_READ),
                                      got(element_ratings.ELEMENTS), got(element_ratings.FIXES))
            # the add-in's own reasons carry their own hints: never a generic fix beside them (review round 2)
            fixes = [f for f in fixes if isinstance(f, str)] if said and isinstance(fixes, list) else []
            add({"kind": FIX_MODEL, "key": f"ratings:{m}",
                 "words": f"{_words(rule, m)}: {said or told or TABLE_601_NOT_SENT}"
                          + (f" ({'; '.join(fixes)})" if fixes else ""),
                 "elements": [i for i in ids if isinstance(i, str)] if isinstance(ids, list) else [], "measure": m})
        elif m not in own and not host_states(m):
            # the building's, but no host's mark or Setup question states it (R318.7.2's nosings under a floor
            # opening): a person reviews it, never a card for a field no pane has (Europa, #409)
            add({"kind": BY_HAND, "key": f"gap:{kind}:{m}", "words": f"{_words(rule, m)}: {NO_MARK_STATES}",
                 "elements": own_id, "measure": m})
        elif m not in own:                            # the building's: a fact the architect states for the project
            add({"kind": MARK, "key": f"fact:{m}", "words": f"{_words(rule, m)}: not stated for the project",
                 "elements": [], "measure": m, "field": f"facts.{m}"})
        elif why and ((asked := discharge_facts(why)) or discharge_level.LIMITS_13R in why):
            # a stair discharging through the level of exit discharge (BCNYS 1028.2) waits on a building fact the
            # architect states: that fact's own card (its field and headline, as other building facts ask), never
            # "mark the figure in the model"; any other mark the reason names still gets its card
            for fact in asked:
                add({"kind": MARK, "key": f"fact:{fact}", "words": DISCHARGE_FACT_WHY.format(what=_words(rule, fact)),
                     "elements": [], "measure": fact, "field": f"building.{fact}"})
            rest = why
            for fact in asked:
                rest = rest.replace(DISCHARGE_FACT_SAID[fact], "")
            if discharge_level.LIMITS_13R in why:       # (round 3, R3-9: a stated 13R system whose 903.3.1.2 limits
                from design_checker import code_scope   # aren't all stated: the first of them, as 903.3.1.2's rows ask)
                field = code_scope.field_of("sprinklered_903_3_1_2", {**known, "nfpa_13r_stated": True})
                if field:
                    what = LIMIT_13R_WHAT.get(field, field)
                    add({"kind": MARK, "key": "fact:sprinklered_903_3_1_2",
                         "words": code_scope.NFPA_13R_LIMIT_WORDS.format(what=what), "elements": [],
                         "measure": "sprinklered_903_3_1_2", "field": field})
                else:                                   # (round 4, R4-2: no fact settles it: a person's check)
                    add({"kind": DECIDE, "key": "decide:sprinklered_903_3_1_2", "words": code_scope.NFPA_13R_BY_HAND,
                         "elements": own_id})
                rest = rest.replace(discharge_level.LIMITS_13R, "")
            if MARK_WORD.search(rest):
                add({"kind": MARK, "key": f"mark:{kind}:{m}", "words": f"{_words(rule, m)}: {why}",
                     "elements": own_id, "measure": m})
        elif why and (_no_floor_at_seven() in why or _door_floor_unknown() in why):
            # a story with no outline whose 1004.5.1 increase isn't ruled out (GOD-197, review round 2 of #674): stating
            # the design doesn't take the increase settles it (the story's count), so that fact's own card, beside the
            # model's fix (its outline drawn) for a design that does
            said = INCREASE_WHY if _no_floor_at_seven() in why else DOOR_INCREASE_WHY
            add({"kind": MARK, "key": "fact:occupant_load_increased", "words": f"{_words(rule, m)}: {said}",
                 "elements": [], "measure": "occupant_load_increased", "field": "building.occupant_load_increased"})
            own_key = f"model:{kind}:{m}:{why}"
            add({"kind": FIX_MODEL, "key": own_key, "words": f"{_words(rule, m)} not measured: {why}",
                 "elements": own_id, "measure": m})
        elif why and (MARK_WORD.search(why) or "stated by the architect" in why or m in MEASURE_FIELDS
                      or field_of_why(m, why)):
            # a mark set on other elements than this row's (a story's occupant load waits on its rooms' function marks:
            # occupant_load.FUNCTION_ROOMS) names those elements, never the row's own (a level can't hold a room mark)
            held = (more or {}).get(m)
            got = held if isinstance(held, dict) else {}
            on = got.get("room_ids_without_function") or got.get("room_ids_unmarked")
            add({"kind": MARK, "key": f"mark:{kind}:{m}", "words": f"{_words(rule, m)}: {why}",
                 "elements": list(on) if on else own_id,
                 "measure": m, **({"field": field} if (field := field_of_why(m, why)) else {})})
        else:
            own_key = f"model:{kind}:{m}:{why or ''}"
            shared = f"model:{kind}:{m}:{same_fix(why, part)}"   # the pane's card: one for the same fix on several
            add({"kind": FIX_MODEL, "key": own_key,              # parts (same_fix)
                 "words": f"{_words(rule, m)} not measured" + (f": {why}" if why else " (or not usable)"),
                 "elements": own_id, "measure": m, **({ASK_KEY: shared} if shared != own_key else {})})
    for note in o.get("inputs") or []:
        if NOT_SENT in note or NOT_TAKEN in note:
            add({"kind": FIX_MODEL, "key": f"drawing:{note}", "words": note, "elements": []})
    if row.get("has_none"):
        add({"kind": DECIDE, "key": f"reading:{row['has_none']}", "words": row.get("reason") or "a reading to confirm",
             "elements": own_id})
    elif not flag and readings and parts.is_reading_words(row.get("reason")) and not always:
        # (a review holding at every setting under every reading: no answer to the question changes the row, so the
        # review is said, not the question: review round 3)
        # the questions the row's own measures' readings name (GOD-140: every measure its formula reads, not only
        # those still waiting, which left a reading's card keyed "question:" with no question, so different
        # questions shared one card)
        try:
            read = set(parts.formula_names(rule)) | set(missing)
        except Exception:                        # noqa: BLE001 (a formula that can't be read: the waiting ones)
            read = set(missing)
        tags = sorted({t for m in read if isinstance(readings.get(m), list) for r in readings[m]
                       if isinstance(r, dict) and isinstance(r.get("named"), dict) for t in r["named"]})
        if any(m not in readings for m in missing):
            # the row waits on a measure (its own card, above): a reading that is no question for the architects
            # (READING_QUESTIONS `asks: False`, its two ends said in the row's words) gives no card beside it (a
            # story's 508.2.3 row waiting on its accessory area, its net area's bounds: #596's review round 1, kept
            # beside GOD-140's every-measure tags in chain D)
            tags = [t for t in tags if parts.READING_QUESTIONS.get(t, {}).get("asks", True)]
        if tags:      # no question among its readings: nothing to decide
            add({"kind": DECIDE, "key": "question:" + ",".join(tags), "words": row["reason"], "elements": own_id,
                 "questions": tags})
    elif not flag and row.get("reason") and not out and " ".join(str(row["reason"]).split()) not in always and \
            not (always and parts.is_reading_words(row["reason"])):
        # (a reason that is a review holding whatever is stated is said below, as that review: review round 2)
        add({"kind": DECIDE, "key": f"reason:{row['reason']}", "words": row["reason"], "elements": own_id})
    if flag:                                          # (a stand-in for parts left out is no element: GOD-217 round 2)
        add({"kind": DECIDE, "key": "flag", "words": FLAG_WORDS,
             "elements": [] if isinstance((part or {}).get(parts.LEFT_OUT), str) else own_id})
    else:
        # a review condition that holds on what is known: the law's own reason, a person's check whatever the facts
        # still missing turn out to be, so it is shown beside their asks, never only once they are answered (one that
        # reads a missing fact can't hold yet: it isn't shown)
        def norm(text):
            return " ".join(str(text or "").split())

        def already(words):                           # the words, whole or as one "; " part of a card's (a joined
            return any(f"; {words}; " in f"; {norm(c.get('words'))}; " for c in out)   # reason: round 2 of #290)
        try:                                          # only where the rule applies on what is known: a fact still
            applies = "applies_when" not in rule or formula.evaluate(rule["applies_when"], known, kinds) is True
        except Exception:                             # missing may set it aside (review round 1 of #290)
            applies = False
        reason = f"; {norm(row.get('reason'))}; "     # the row's own reason: a review holding under every reading
        for w in rule.get("review_when") or []:      # (parts._own_reviews), shown even beside a fact the walk past
            if not isinstance(w, dict):               # the readings now asks (round 2 of #290), whether or not the
                continue                              # rule's applies_when can be read on the known values (round 3)
            try:
                holds = applies and formula.evaluate(w["when"], known, kinds) is True
            except Exception:
                holds = False
            words = norm(w.get("reason") or REVIEW_WHEN_WORDS)
            if (holds or words in always or f"; {words}; " in reason) and not already(words):
                add({"kind": DECIDE, "key": f"review_when:{words}", "words": words, "elements": own_id})
        # a reason no card carries yet (readings that can't be combined, a part that may not be of its kind, one
        # not within any part read): it stands whatever the facts asked turn out to be, so it is shown beside them,
        # readings or none (review rounds 4 and 5 of #290); Gordium's gap (above) already carries its own
        # (round 6: a "no X" row says what is there, not a cause; a kind not read yet whose list the drawing didn't
        # send is said by that card; a reason a measure's card already says in full isn't said again)
        said = row.get("reason")
        if (isinstance(said, str) and said.strip() and not row.get("has_none") and not row.get("none")
                and o.get("gordium") not in ("not_read", "not_measured")
                and not ((said.endswith("aren't read yet") or NOT_USED_SAID in said)    # (GOD-223: its card says it)
                         and any(c["key"].startswith("drawing:") for c in out))
                and not any(norm(said) in norm(c.get("words")) for c in out)
                and not parts.is_reading_words(said) and not all(already(p) for p in norm(said).split("; "))):
            add({"kind": DECIDE, "key": f"reason:{said}", "words": said, "elements": own_id})
    if not out:                                       # never a row in review without a cause to act on
        add({"kind": DECIDE, "key": f"reason:{row.get('reason') or rule.get('id')}",
             "words": row.get("reason") or "needs review", "elements": own_id})
    if row.get(parts.QUESTION_FIRST):                 # the open question decides it whatever the facts turn out to be
        out.sort(key=lambda c: not c["key"].startswith("question:"))   # (parts._waits): its card first, as the
    return out                                        # row's line says it (review round 1)


def sources(rule: dict) -> list[dict]:
    """Each of the rule's sources as data, in the order its quotes are shown (egress._decorated): the file, page and
    lines its words are on."""
    return [{"file": s.get("file"), "page": s.get("page"),
             "lines": s.get("lines") if isinstance(s.get("lines"), list) else None}
            for s in rule.get("sources") or [] if isinstance(s, dict)]
