"""What the results panel needs beyond a row's words (docs/revit/ui_design_pass.md section 4, PR 5): each
needs-review row's causes as data, how far off as words, a ratio rule's limit as a length, and each quote's source.

Presentation only, plain code, no AI: nothing here reads or changes a status (a row's verdict is parts.rows' or the
checker's), and every figure is one the measuring or the rule gave, worked one way only and rounded so it is never
kinder than the figures (room to spare rounds down; a certain shortfall is never overstated as room).

New fields on an item (each optional; a host that doesn't know them ignores them):

  causes      [{kind, key, words, elements, rooms?, field?, fields?}] for a needs-review row, the first the one to act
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
  how_far     how far off, in words that always carry their direction ("2.5 ft short", "1.2 ft over",
              "116.16 ft to spare if confirmed", "at the limit"), never a bare signed number; over several readings,
              what is true whichever is right ("at least …", "up to …").
  (The rebuilt pane reads each row's `asks` instead: one per clause, each with its kind and a headline, the
  causes' words as its why; ui_data.py, docs/revit/checker_ui_data.md. These fields stay as they are.)
  limit_length  for a rule whose limit is a ratio of two lengths (IBC 1015.2.1's 1/3 of the diagonal): the two
              lengths and the limit as a length, {measure, measured, limit, of, unit, words}.
"""

import ast
import math
import re

from rule_format import formula, parts
from rule_format.rulebook import _kinds

from model_measurement.interior.openings import WELL_FIELDS
from model_measurement.routes.work_area import PERSON_CHECK_MARK

from design_checker import present

MARK, FIX_MODEL, BY_HAND, DECIDE, CONFIRM = "mark", "fix_model", "measure_by_hand", "decide", "confirm"
KINDS = (MARK, FIX_MODEL, BY_HAND, DECIDE, CONFIRM)
UNIT_WORDS = {"ft": "ft", "in": "in", "sf": "sq ft"}
# a ratio of two lengths the measuring gives beside the ratio (`more`): the measure, its numerator and denominator
# keys, and how the row says them. Only where the ratio is exactly their quotient (checked) is a length worked out.
RATIO_LENGTHS = {"exit_remoteness_ratio": ("nearest_edges", "diagonal", "exits {measured} apart",
                                           "of the {of} diagonal")}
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
STATED_FIELDS = {**{m: ("doors[].hardware", "a door's hardware mark")
                    for m in ("moe_door_latched", "moe_door_panic_hardware", "moe_door_electric_lock")},
                 **WELL_FIELDS}


# 1023.2's count (code_scope.stories_connected_most): the ask's words, whichever fact it waits on
STORIES_CONNECTED_WORDS = ("stories an exit stairway may connect: not worked out (1023.2 counts basements, a cellar "
                           "among them, and every story, a habitable attic too): the model's levels, each holding rooms "
                           "or marked Gordium: Not a story, settle it; or state the stories above grade plane and that "
                           "the building has no basement and no habitable attic")

def field_of_why(measure: str, why: str) -> str | None:
    """The description's field a host's mark answers for this measure's reason, or None (MEASURE_FIELDS always;
    STATED_FIELDS only where the reason names its mark)."""
    if measure in MEASURE_FIELDS:
        return MEASURE_FIELDS[measure]
    field, mark = STATED_FIELDS.get(measure, (None, None))
    return field if field and isinstance(why, str) and mark in why else None


# ---- how far off ------------------------------------------------------------------------------------------------


def _floor(x: float) -> float:
    return math.floor(x / STEP + 1e-9) * STEP


def _ceil(x: float) -> float:
    return math.ceil(x / STEP - 1e-9) * STEP


def _amount(x: float, unit: str) -> str:
    text = f"{x:,.2f}".rstrip("0").rstrip(".")
    return f"{text} {UNIT_WORDS.get(unit, unit)}".rstrip() if unit else text


def how_far_words(status: str, margins: list[float], unit: str, maximum: bool) -> str | None:
    """How far off, from the margin under each reading (room to spare positive), in words with their direction:
    `maximum`: the rule is a most (≤, <), so a shortfall is "over"; else "short". Never overstated: room rounds
    down (the least over the readings), "at least" short rounds down, "up to" and one reading's shortfall round up
    (as zoning's delta, present.delta_words). Never kinder than the status: room on a row in review says "if
    confirmed", on a row that fails another way "room here; see why"; a shortfall on a row not failing says "see
    why"."""
    if not margins or any(not isinstance(m, (int, float)) or m != m or abs(m) == math.inf for m in margins):
        return None
    gap = "over" if maximum else "short"
    low, high = min(margins), max(margins)
    one = low == high
    if low >= 0:
        room = _floor(low)
        if room <= 0:
            words = "at the limit" if one else "at the limit at worst"
        else:
            words = ("" if one else "at least ") + _amount(room, unit) + " to spare"
        if status == present.REVIEW:
            return words + " if confirmed"
        if status == present.FAILS:
            return words.replace(" to spare", "") + " room here; see why" if room > 0 else words + " here; see why"
        return words
    if high < 0:
        if one:
            words = _amount(max(_ceil(-high), STEP), unit) + " " + gap
        elif _floor(-high) <= 0:     # the least shortfall rounds to nothing, another may be far more: the
            words = f"{gap} under every reading"          # direction alone, never "less than 0.01 short"
        else:
            words = "at least " + _amount(_floor(-high), unit) + " " + gap
        return words if status == present.FAILS else words + "; see why"
    return f"up to {_amount(max(_ceil(-low), STEP), unit)} {gap} under some reading" + (
        "" if status == present.FAILS else "; see why")


def _one_compare(check: str, values: dict, kinds: dict):
    """The check's one numeric comparison with a measure on its left (`a <= 20`, or `ok and a <= 200` where every
    other term holds), as (measure, op, limit), or None: an `or`, two comparisons, or anything not worked out has no
    one margin, so no how-far (never a guess)."""
    try:
        body = formula.parse(check).body
    except formula.FormulaError:
        return None
    terms = body.values if isinstance(body, ast.BoolOp) and isinstance(body.op, ast.And) else [body]
    found = [t for t in terms if isinstance(t, ast.Compare) and len(t.ops) == 1 and isinstance(t.left, ast.Name)
             and type(t.ops[0]) in (ast.GtE, ast.Gt, ast.LtE, ast.Lt)]
    if len(found) != 1:
        return None
    node = found[0]
    for t in terms:
        if t is not node:
            try:
                if formula.evaluate(ast.unparse(t), values, kinds) is not True:
                    return None
            except Exception:
                return None
    try:
        limit = formula.evaluate(ast.unparse(node.comparators[0]), values, kinds)
    except Exception:
        return None
    if type(limit) not in (int, float):
        return None
    return node.left.id, type(node.ops[0]), float(limit)


def _margin(value: float, op, limit: float) -> float:
    return value - limit if op in (ast.GtE, ast.Gt) else limit - value


def figures(rule: dict, row: dict, part: dict | None, building: dict, allowed: dict,
            more: dict | None) -> dict:
    """{how_far?, limit_length?} for a part's row: from its own measured values (each reading's, where the measure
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
    unit = (parts.registry().get(kind, {}).get("measures", {}).get(name) or {}).get("unit") or ""
    maximum = op in (ast.LtE, ast.Lt)
    out = {}
    lengths = _ratio_lengths(name, values, [g[2] for g in got], (more or {}).get(name))
    if lengths is not None:
        margins = [_margin(lengths["measured"], op, lim) for lim in lengths["_limits"]]
        unit = "ft"
        out["limit_length"] = {k: v for k, v in lengths.items() if not k.startswith("_")}
    elif unit in UNIT_WORDS or (unit == "count" and not name.endswith("_ratio")):
        margins = [_margin(v, op, g[2]) for v, g in zip(values, got)]
        unit = "" if unit == "count" else unit
    else:                                            # a ratio with no lengths beside it, yes/no, text: no how-far
        return out
    words = how_far_words(OUTCOME_STATUS[row["outcome"]], margins, unit, maximum)
    if words:
        out["how_far"] = words
    return out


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


def _status(rule: dict, values: dict, allowed: dict, combos: list) -> str:
    """The row's status on these values under its readings' combinations, as parts.rows combines them: pass, fail or
    not applicable only where every combination gives it, else needs review. Its rule's own outcome only: the proofs
    rows adds where a measure is missing (fails whatever it is; bounds) aren't tried, so a fact is never hidden for
    them; one may be hidden whose answer only settles early what answering the asked facts settles anyway."""
    got = {parts.part_outcome(rule, {**values, **c}, allowed) for c in combos}
    return got.pop() if len(got) == 1 and not got & {"needs_review"} else "needs_review"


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
    together changes nothing either (each, blanked in turn, keeps every status). Where any is a number or open text
    (it can't be tried at every value), the readings can't be combined, or the settings are more than
    MAX_ASK_TRIALS, every one is asked, as before: never a question hidden on a guess. Words and data only: the
    row's status is parts.rows', never changed here.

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
    ways = []
    for m in blank:
        k = kinds.get(m)
        if k == "boolean":
            ways.append((False, True))
        elif isinstance(k, frozenset) and k and all(isinstance(v, str) for v in k):   # (MAX_ASK_TRIALS caps them)
            ways.append(tuple(sorted(k)))
        else:
            return none
    # the open question is a setting too: left open (every reading), or answered one way (that reading alone), so
    # a fact that decides the row once the question is answered is never hidden beside it (review round 2)
    answers = (_BLANK,) + tuple(range(len(combos))) if len(combos) > 1 else (_BLANK,)
    if not blank or math.prod(len(w) + 1 for w in ways) * len(combos) * (2 if len(answers) > 1 else 1)             > MAX_ASK_TRIALS:
        return none
    import itertools
    base = {m: v for m, v in known.items() if m not in blank}
    status = {}
    for point in itertools.product(*[(_BLANK,) + w for w in ways], answers):
        values = {**base, **{m: v for m, v in zip(blank, point) if v is not _BLANK}}
        status[point] = _status(rule, values, allowed, combos if point[-1] is _BLANK else [combos[point[-1]]])
    full = [p[:-1] for p in status if _BLANK not in p[:-1] and p[-1] is _BLANK]
    out = set()
    for i, m in enumerate(blank):
        if all(status[p[:i] + (_BLANK,) + p[i + 1:]] == status[p] for p in status):
            out.add(m)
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
        for w in rule.get("review_when") or []:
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
        moves = len(answers) > 1 and any(status[p] != status[p[:-1] + (_BLANK,)] for p in status)
        if not held and not (question and moves):
            return none
    return out, held, [m for m in blank if m not in out]


NOT_WORKED = (frozenset(), (), None)     # unasked's answer where nothing is worked out: every fact asked, as before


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
    if not missing:
        return NOT_WORKED
    return unasked(rule, known, kinds, allowed, part, own, question=parts.is_reading_words(said))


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
    own_id = [row["id"]] if isinstance(row.get("id"), str) else []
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
    from design_checker.each_part import NOT_SENT, NOT_TAKEN, _usable, _words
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
        elif m == "sprinklered_903_3_1_2" and known.get("nfpa_13r_stated") is True:
            from design_checker import code_scope    # a stated 13R system whose count waits on 903.3.1.2's limits
            field = code_scope.field_of(m, known)
            if field:
                what = {"building.occupancy_groups": "the occupancy groups", "building.stories_above_grade_plane":
                        "the stories above grade plane", "building.nfpa_13r_heights_within":
                        "whether its heights are within 903.3.1.2's (Gordium: 13R heights within limits)"}.get(
                field, field)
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
        elif m not in own:                            # the building's: a fact the architect states for the project
            add({"kind": MARK, "key": f"fact:{m}", "words": f"{_words(rule, m)}: not stated for the project",
                 "elements": [], "measure": m, "field": f"facts.{m}"})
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
            add({"kind": FIX_MODEL, "key": f"model:{kind}:{m}:{why or ''}",
                 "words": f"{_words(rule, m)} not measured" + (f": {why}" if why else " (or not usable)"),
                 "elements": own_id, "measure": m})
    for note in o.get("inputs") or []:
        if NOT_SENT in note or NOT_TAKEN in note:
            add({"kind": FIX_MODEL, "key": f"drawing:{note}", "words": note, "elements": []})
    if row.get("has_none"):
        add({"kind": DECIDE, "key": f"reading:{row['has_none']}", "words": row.get("reason") or "a reading to confirm",
             "elements": own_id})
    elif not flag and readings and parts.is_reading_words(row.get("reason")) and not always:
        # (a review holding at every setting under every reading: no answer to the question changes the row, so the
        # review is said, not the question: review round 3)
        tags = sorted({t for m in missing if isinstance(readings.get(m), list) for r in readings[m]
                       if isinstance(r, dict) and isinstance(r.get("named"), dict) for t in r["named"]})
        add({"kind": DECIDE, "key": "question:" + ",".join(tags), "words": row["reason"], "elements": own_id,
             "questions": tags})
    elif not flag and row.get("reason") and not out and " ".join(str(row["reason"]).split()) not in always and \
            not (always and parts.is_reading_words(row["reason"])):
        # (a reason that is a review holding whatever is stated is said below, as that review: review round 2)
        add({"kind": DECIDE, "key": f"reason:{row['reason']}", "words": row["reason"], "elements": own_id})
    if flag:
        add({"kind": DECIDE, "key": "flag", "words": FLAG_WORDS, "elements": own_id})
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
                and not (said.endswith("aren't read yet") and any(c["key"].startswith("drawing:") for c in out))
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
