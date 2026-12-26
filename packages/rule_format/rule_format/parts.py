"""Rules for each part: "for each sleeping room", "for each escape opening of each sleeping room", "for each stair".

A per-part rule names the part kind it repeats over (`for_each`), optionally the kind those parts sit in (`within`),
and what the law says when there is nothing to check (`when_none`). The kinds, and the measures each part carries,
are a fixed list engineers write (parts.yaml). The result is one row per part, each decided by the same outcome()
as every zoning rule, so missing values and three-valued logic mean exactly what they mean there. Plain code, no AI.
Why and what was rejected: docs/decisions/2026-11-12_rules_for_each_part.md.

Never a silent pass: parts not read, a malformed part, or nothing to check each give a row of their own.
"""

import ast
import itertools
import math
from pathlib import Path

import yaml

from . import formula
from .formula import EvaluationError, FormulaError, MissingMeasure

PARTS_FILE = Path(__file__).with_name("parts.yaml")
PART_FIELDS = ("for_each", "within", "when_none", "limit")   # a rule's fields for repeating over parts
# `limit` (section group 8d): the part's own requirement, apart from whether the law asks it of this part, so code can
# tell which parts comply (design_checker/escape_openings.py counts a sleeping room's compliant escape openings). On
# the parsed formulas: the check a top-level "(<limit>) or <set-aside>", every review_when a top-level "... and not
# (<limit>) and ...", no "if ... else", the limit's measures the part's own (never one marked `from`) and read nowhere
# else in the rule, and an applies_when whose part measures, if any, stand in conditions of their own beside the
# building's (applies_split: "<building's> and <the part's own>", GOD-214: 1031.4 asks only a door): the two can't drift
# apart (limit_problems), and code counting compliant parts holds a part to the limit only where the rule applies to it.
EXAMPLE_FIELDS = ("parts", "rows")                     # a per-part rule's worked example: the parts, the rows expected
PART_ENTRY_FIELDS = {"id", "name", "within", "measures"}
ROW_FIELDS = {"part", "within", "outcome"}             # an expected row: the part's id, the id of the part it sits in
OUTCOMES = ("pass", "fail", "needs_review", "not_applicable")
WHEN_NONE = ("fail", "needs_review", "not_applicable")  # never "pass": nothing checked never passes
UNITS = {"ft", "sf", "in", "count", "text", "yes_no"}
UNIT_KINDS = {"text": "text", "yes_no": "boolean"}       # every other unit is a number (as in measures.yaml)
KIND_FIELDS = {"meaning", "within", "measures"}
MEASURE_FIELDS = {"unit", "meaning", "from"}
# `from` (section group 8d, review round 1): a measure the checker copies onto a part from another part (an escape
# opening's room facts), never the part's own figure: a `limit` may not read one


def registry_problems(kinds, building_measures) -> list[str]:
    """Problems with a parts registry (parts.yaml's shape): every kind a meaning and its measures, each measure a
    known unit and a meaning, measure names unique across kinds and never a building measure's, `within` naming
    other known kinds."""
    if not isinstance(kinds, dict) or not kinds:
        return ["parts.yaml must be a non-empty mapping of part kinds"]
    p, seen = [], {}
    for name, k in kinds.items():
        if not (isinstance(name, str) and formula_name(name)):
            p.append(f"part kind {name!r}: a name is lowercase letters, digits and _")
            continue
        if not isinstance(k, dict):
            p.append(f"{name}: must be a mapping")
            continue
        p += [f"{name}: unknown field {f!r}" for f in k.keys() - KIND_FIELDS]
        if not (isinstance(k.get("meaning"), str) and k["meaning"].strip()):
            p.append(f"{name}: needs a 'meaning'")
        within = k.get("within", [])
        if not (isinstance(within, list) and all(isinstance(w, str) for w in within)):
            p.append(f"{name}: 'within' must be a list of part kinds")
        else:
            p += [f"{name}: within unknown part kind {w!r}" for w in within if w not in kinds or w == name]
        measures = k.get("measures")
        if not isinstance(measures, dict) or not measures:
            p.append(f"{name}: needs 'measures'")
            continue
        for m, d in measures.items():
            if not (isinstance(m, str) and formula_name(m)):
                p.append(f"{name}: measure {m!r}: a name is lowercase letters, digits and _")
                continue
            if not isinstance(d, dict) or d.keys() - MEASURE_FIELDS or d.get("unit") not in UNITS \
                    or not (isinstance(d.get("meaning"), str) and d["meaning"].strip()):
                p.append(f"{name}: measure {m!r} needs a unit from {sorted(UNITS)} and a meaning")
            if isinstance(d, dict) and "from" in d and (d["from"] not in kinds or d["from"] == name):
                p.append(f"{name}: measure {m!r}: 'from' must name another part kind, the one it is copied from")
            if m in building_measures:
                p.append(f"{name}: measure {m!r} is also a building measure (measures.yaml)")
            if m in seen:
                p.append(f"{name}: measure {m!r} is also a measure of {seen[m]}")
            seen.setdefault(m, name)
    return p


def formula_name(name: str) -> bool:
    return name.isidentifier() and name == name.lower() and not name.startswith("_")


def load_registry(path=PARTS_FILE, building_measures=None) -> dict:
    """parts.yaml, checked: a registry with problems is refused (ValueError), never half used."""
    if building_measures is None:
        from .rulebook import MEASURE_KINDS
        building_measures = MEASURE_KINDS
    kinds = yaml.safe_load(Path(path).read_text(encoding="utf-8"))
    if problems := registry_problems(kinds, building_measures):
        raise ValueError(f"{path}: " + "; ".join(problems))
    return kinds


_REGISTRY = None


def registry() -> dict:
    """The part kinds (parts.yaml), read once."""
    global _REGISTRY
    if _REGISTRY is None:
        _REGISTRY = load_registry()
    return _REGISTRY


def is_part_rule(rule: dict) -> bool:
    """A rule with any of the per-part fields: never answered as a whole-building rule."""
    return isinstance(rule, dict) and any(k in rule for k in PART_FIELDS)


def measure_kinds(kind: str) -> dict:
    """The measures a part of this kind carries, by their kind ("number", "boolean" or "text"); {} for an unknown
    kind."""
    k = registry().get(kind) if isinstance(kind, str) else None
    return {m: UNIT_KINDS.get(d["unit"], "number") for m, d in (k or {}).get("measures", {}).items()}


def all_measures() -> set[str]:
    """Every part measure of every kind: a building rule may use none of them."""
    return {m for k in registry().values() for m in k["measures"]}


def rule_problems(rule: dict) -> list[str]:
    """Problems with a rule's per-part fields (validation). A rule without them has none."""
    if not is_part_rule(rule):
        return []
    try:
        kinds, p = registry(), []
    except (ValueError, OSError) as e:
        return [f"rule_format/parts.yaml can't be read: {e}"]
    kind, within, none = rule.get("for_each"), rule.get("within"), rule.get("when_none")
    if "for_each" not in rule:
        return ["'within' and 'when_none' only go with 'for_each'"]
    if not isinstance(kind, str) or kind not in kinds:
        p.append(f"for_each: unknown part kind {kind!r} (rule_format/parts.yaml lists {sorted(kinds)})")
    elif "within" in rule and (not isinstance(within, str) or within not in kinds.get(kind, {}).get("within", [])):
        p.append(f"within: a {kind} can sit within {kinds[kind].get('within', [])}, not {within!r}")
    if isinstance(rule.get("applies_when"), str) and none != "not_applicable" and isinstance(kind, str):
        try:
            on_part = sorted(formula.names(rule["applies_when"]) & set(measure_kinds(kind)))
        except FormulaError:
            on_part = []                 # an applies_when that can't be read is refused by the rule's own checks
        if on_part:
            p.append(f"applies_when uses {on_part}, measures of the part: a rule that must find a {_words(kind)} "
                     f"(when_none: {none}) can't rule parts out, or a {_words(rule.get('within') or 'building')} "
                     f"whose every {_words(kind)} is ruled out has no row that fails; say how parts differ inside "
                     f"'check' (a if condition else b)")
    p += limit_problems(rule)
    if none not in WHEN_NONE:
        p.append(f"when_none: what the law says when there is nothing to check, one of {WHEN_NONE} "
                 f"(never pass), got {none!r}")
    return p


def never_fails(rule: dict) -> bool:
    """Whether a rule can never fail on a part (a "none" row still gives its when_none, `fail` too): one of its
    review_when is exactly `not (<its check>)` (the same formula, read
    whole), so wherever the check is false the row needs review, and where it can't be worked out it needs review too
    (rulebook.outcome). For a requirement whose every exception only loosens its limit and none of which the model can
    settle (BCNYS 1003.2's ceiling height): it passes, or a person checks. Read from the formulas themselves, never
    from a field a draft could set wrongly."""
    check = rule.get("check")
    try:
        body = ast.dump(formula.parse(check).body) if isinstance(check, str) else None
    except FormulaError:
        return False
    reviews = rule.get("review_when")
    for r in reviews if body is not None and isinstance(reviews, list) else []:
        when = r.get("when") if isinstance(r, dict) else None
        try:
            node = formula.parse(when).body if isinstance(when, str) else None
        except FormulaError:
            continue
        if isinstance(node, ast.UnaryOp) and isinstance(node.op, ast.Not) and ast.dump(node.operand) == body:
            return True
    return False


def _spaced(text: str) -> str:
    return " ".join(text.split())


def applies_split(rule: dict):
    """A rule's applies_when split into the building's conditions and the part's own (section group 8d, GOD-214):
    (the building's part, as an ast.dump of its formula, or None where it has none; [the part's own conditions, each its
    formula's text]). The applies_when is read as a top-level "and": each operand reads either no measure of the part
    kind or only its own figures (never one marked `from`, a fact copied from another part). None where it can't be
    split so (it can't be read, an operand reads both, or one reads a copied figure): never a guess."""
    import ast
    when, kind = rule.get("applies_when"), rule.get("for_each")
    if not isinstance(when, str):
        return (None, [])
    try:
        body = formula.parse(when).body
    except FormulaError:
        return None
    own = set(measure_kinds(kind)) if isinstance(kind, str) else set()
    copied = {m for m, d in (registry().get(kind, {}).get("measures") or {}).items()
              if isinstance(d, dict) and "from" in d} if isinstance(kind, str) else set()
    ops = body.values if isinstance(body, ast.BoolOp) and isinstance(body.op, ast.And) else [body]
    building, mine = [], []
    for op in ops:
        names = {n.id for n in ast.walk(op) if isinstance(n, ast.Name)}
        if not names & own:
            building.append(op)
        elif names <= own - copied:
            mine.append(ast.get_source_segment(when, op))
        else:
            return None
    if any(not isinstance(t, str) for t in mine):
        return None
    if not building:
        return (None, mine)
    whole = building[0] if len(building) == 1 else ast.BoolOp(op=ast.And(), values=building)
    return (ast.dump(whole), mine)


def limit_problems(rule: dict) -> list[str]:
    """A rule's `limit` (section group 8d), in its one fixed shape, checked on the parsed formulas (review round 1 of
    8d: a text match let drift through):

    - the limit reads only the part's own figures: none of its names is read anywhere else in the rule (the check's
      set-aside, a band's other conditions, applies_when), so it never carries a fact copied from elsewhere;
    - the check is a top-level "or" whose first operand is the limit (as parsed), the rest the set-aside;
    - every review_when is a top-level "and" with "not (<limit>)" (as parsed) one of its operands, so no band fires
      where the limit holds;
    - no "if ... else" anywhere in the check or a band (it binds looser than "or").

    A check or band that drifts from its limit could pass what the limit fails, or count as compliant a part its own
    rule doesn't pass: refused."""
    import ast
    if "limit" not in rule:
        return []
    limit, check, kind = rule.get("limit"), rule.get("check"), rule.get("for_each")
    if not isinstance(limit, str) or not limit.strip():
        return ["limit: the part's own requirement, a formula"]
    try:
        reads = formula.names(limit)
        lim = ast.dump(formula.parse(limit).body)
    except FormulaError as e:
        return [f"limit can't be read: {e}"]
    own = set(measure_kinds(kind)) if isinstance(kind, str) else set()
    copied = {m for m, d in (registry().get(kind, {}).get("measures") or {}).items()
              if isinstance(d, dict) and "from" in d} if isinstance(kind, str) else set()
    if reads - (own - copied):
        return [f"limit reads {sorted(reads - (own - copied))}, not the {_words(kind or 'part')}'s own figures (a fact "
                f"copied from another part, or another kind's): a limit is the part's own requirement"]

    def parsed(text, where):
        try:
            body = formula.parse(text).body
        except FormulaError as e:
            raise ValueError(f"{where} can't be read: {e}")
        if any(isinstance(n, ast.IfExp) for n in ast.walk(body)):
            raise ValueError(f"{where} has an 'if ... else', which binds looser than its limit: refused with a limit")
        return body

    if not isinstance(check, str):
        return ["check must be \"(<limit>) or <the condition setting it aside>\""]
    p = []
    try:
        body = parsed(check, "check")
        if not (isinstance(body, ast.BoolOp) and isinstance(body.op, ast.Or) and ast.dump(body.values[0]) == lim):
            return [f"check must be exactly \"({_spaced(limit)}) or <the condition setting it aside>\", its limit first"]
        elsewhere = set()
        for v in body.values[1:]:
            elsewhere |= {n.id for n in ast.walk(v) if isinstance(n, ast.Name)}
        for n, r in enumerate(rule.get("review_when") or [], 1):
            when = r.get("when") if isinstance(r, dict) else None
            if not isinstance(when, str):
                continue
            band = parsed(when, f"review_when {n}")
            gate = [v for v in (band.values if isinstance(band, ast.BoolOp) and isinstance(band.op, ast.And) else [])
                    if isinstance(v, ast.UnaryOp) and isinstance(v.op, ast.Not) and ast.dump(v.operand) == lim]
            if not gate:
                p.append(f"review_when {n} must be \"... and not ({_spaced(limit)}) and ...\": every band of a rule with a "
                         f"limit fires only where the limit fails")
                continue
            for v in band.values:
                if v is not gate[0]:
                    elsewhere |= {x.id for x in ast.walk(v) if isinstance(x, ast.Name)}
        if isinstance(rule.get("applies_when"), str):
            elsewhere |= formula.names(rule["applies_when"])
            split = applies_split(rule) if formula.names(rule["applies_when"]) & own else None
            if formula.names(rule["applies_when"]) & own and (split is None or split[0] is None):
                p.append("applies_when reads the part's measures: with a limit, whether the rule applies must be "
                         "the building's, and the part's own figures only in conditions of their own beside it "
                         "(\"<building's> and <part's>\"), so a part is held to its limit only where the rule applies "
                         "(review round 2 of 8d; GOD-214)")
    except ValueError as e:
        return [str(e)]
    if reads & elsewhere:
        p.append(f"the limit reads {sorted(reads & elsewhere)}, which the rule reads outside its limit too: a limit is the "
                 f"part's own figures only")
    return p


def _name(part: dict) -> str:
    n = part.get("name")
    return n.strip() if isinstance(n, str) and n.strip() else part["id"]


def _words(kind: str) -> str:
    return kind.replace("_", " ")


def _plural(kind: str) -> str:
    return _words(kind) + "s"


ANYWHERE = object()      # an unreadable part that doesn't say where it is: it could be in any of them
# a part the measuring knows is there, or may be, but couldn't read at all ({"id", "name", "unread": why}: the rooms of
# a story, or of the whole model, not read; a room on no story read): every rule over its kind needs review with its
# words, whatever the rule's applies_when, as any part that can't be read does, and its kind is never "none"
UNREAD = "unread"


# a part standing for the parts of its kind the model may leave out ({"id", "name", "measures": {}, "left_out": why}:
# the escape openings of a model that doesn't say its openings are all of them, GOD-214): within none of the parts its
# rules sit in (it may be any one's), or, under the house code, `within` the one room sent none (GOD-217), it gives each
# rule one row, in its own words, that needs review unless the rule doesn't apply to it wherever it is (so no rule
# passes on the parts sent alone). The parts it may be within are as they are: its one row already keeps the rule from
# passing, and a room's own row says what is sent of it. A rule that asks each part it sits in for one gives it no row
# (rows: it can only add one), its "none" saying the model sent none (NONE_SENT)
LEFT_OUT = "left_out"
# where the model may leave some out (LEFT_OUT), what a part's "none" of them says (GOD-217)
NONE_SENT = "in the model sent (one on a closed workset or in an unloaded link isn't sent)"
# on a row (and its panel item's part) about such a part: it names no element of the model, so there is nothing to show
NO_ELEMENT = "no_element"


def _left_out_words(part) -> str | None:
    """A left-out part's words (LEFT_OUT), tidied, or None."""
    why = part.get(LEFT_OUT) if isinstance(part, dict) else None
    return " ".join(why.split()) if isinstance(why, str) and why.strip() else None


def _unread_words(part: dict, kind: str) -> str:
    """Why an unread part's rows need review: its own words, else that it wasn't read (never an empty reason)."""
    why = part.get(UNREAD)
    return " ".join(why.split()) if isinstance(why, str) and why.strip() else \
        f"{_words(kind)} {_name(part)} isn't read"


def _read(parts, kind: str, everywhere: dict) -> tuple[list[dict] | None, list[str], set]:
    """The well-formed parts of one kind, a problem for each that isn't, and the ids the parts that aren't say they
    are within (such a part is there, just unreadable: never "none"). None if the kind wasn't read."""
    given = parts.get(kind) if isinstance(parts, dict) else None
    if not isinstance(given, list):
        return None, [], set()
    good, problems, doubtful = [], [], set()
    for n, part in enumerate(given, 1):
        if not isinstance(part, dict):
            problems.append(f"{_words(kind)} #{n} isn't a part (a mapping)")
        elif not (isinstance(part.get("id"), str) and part["id"].strip()):
            problems.append(f"{_words(kind)} #{n} has no id")
        elif everywhere.get(part["id"], 0) > 1:
            problems.append(f"two parts have the id {part['id']!r}")
        elif UNREAD in part:             # known to be there (or maybe there), never read: its own words, never "none"
            problems.append(_unread_words(part, kind))
        elif "within" in part and not isinstance(part["within"], str):
            problems.append(f"{_words(kind)} {_name(part)}: what it is within isn't an id")
        elif "measures" in part and not isinstance(part["measures"], dict):
            problems.append(f"{_words(kind)} {_name(part)}: its measures aren't a mapping")
        else:
            good.append(part)
            continue
        # where the unreadable part is: the id it names, or (none it can name) any part it could be within
        doubtful.add(part["within"] if isinstance(part, dict) and isinstance(part.get("within"), str) else ANYWHERE)
    # one problem per duplicated id, however many parts share it
    return good, list(dict.fromkeys(problems)), doubtful


def _ids(parts) -> dict:
    """How many parts carry each id, over every kind given (ids are unique across the whole building)."""
    count = {}
    for given in (parts.values() if isinstance(parts, dict) else []):
        for part in given if isinstance(given, list) else []:
            if isinstance(part, dict) and isinstance(part.get("id"), str):
                count[part["id"]] = count.get(part["id"], 0) + 1
    return count


def _maybe(part) -> str | None:
    """Why a part may not be of its kind at all (`maybe`: an enclosed space whose use isn't known may or may not be
    a sleeping room), or None. Every row about such a part, or about a part sitting in it, needs review with this
    reason, unless the rule doesn't apply to it whatever it is (not applicable): never a pass, never a fail, and its
    kind's rules are never "none" while it may be one. A `maybe` that isn't text still counts (said, never dropped)."""
    if not isinstance(part, dict) or "maybe" not in part:
        return None
    why = part["maybe"]
    return why.strip() if isinstance(why, str) and why.strip() else "it may not be a part of this kind"


def _ref(part: dict, kind: str) -> dict:
    return {"kind": kind, "id": part["id"], "name": _name(part)}


ON_A_READING = "complies only if this reading is confirmed: "     # a pass on a reading: its row's reason (rows)
# a rule set aside only by a measure standing on a reading to confirm (an opening read as not below grade, GOD-215):
# its row's reason (rows); needs review, never a silent not applicable, as a has-none reading is (design_checker.egress)
NA_ON_A_READING = "not applicable if this reading is confirmed: "
READING_REASONS = (ON_A_READING, NA_ON_A_READING)


def readings_in(joined: str, known: list[str]) -> list[str]:
    """`joined` (readings joined by "; ", as model_measurement.routes._say_confirm and this module's rows join them)
    taken apart, in order: the text is cut at "; " into pieces; from each piece the longest run of pieces that joins
    back into a reading in `known` is one reading, and each stretch between such runs is kept whole, joined back as it
    was written (so a reading holding "; " in its own words, floor.READING or discharge_level.LOBBY_SHARED, is never
    cut up)."""
    if not joined:
        return []
    pieces, out, left, i = joined.split("; "), [], [], 0
    while i < len(pieces):
        run = next((j for j in range(len(pieces), i, -1) if "; ".join(pieces[i:j]) in known), None)
        if run is None:
            left.append(pieces[i])
            i += 1
            continue
        if left:
            out.append("; ".join(left))
            left = []
        out.append("; ".join(pieces[i:run]))
        i = run
    if left:
        out.append("; ".join(left))
    return out


def not_yet_said(joined: str, said: list[str]) -> list[str]:
    """What of `joined` (readings joined by "; ") isn't in `said` yet (readings_in): the runs already said passed
    over, each stretch between them kept whole (design_checker.each_part: a row moved by two or more groups)."""
    return [r for r in readings_in(joined, said) if r not in said]


def said_once(values) -> list[str]:
    """The words a part gives for the figures a row reads (`confirm` or `rests_on`: {measure: words}, in measure
    order), each reading said once. A figure's words may be several readings joined by "; " (a space served through
    another room, then a change in level on its story: "S; L") beside another figure's that holds one of them alone
    ("L"): taken apart into the readings each value says, fewest pieces first, so "S; L" and "L" are said "S", "L",
    never "S; L; L" (review round 4 of the quarter-inch PR). Values that share no reading are said as given, in
    order."""
    given = list(dict.fromkeys(str(v) for v in values))
    known: list[str] = []
    for v in sorted(given, key=lambda v: v.count("; ")):
        known += [r for r in readings_in(v, known) if r not in known]
    out: list[str] = []
    for v in given:
        out += [r for r in readings_in(v, known) if r not in out]
    return out


def _confirm(part, mine, shown) -> list[str]:
    """The words a part gives (`confirm`: {measure: words}) for the measures this row reads that it has a value for:
    each stands on a reading to confirm (Gordium's reading), shown with the row, never hidden. Words that aren't
    text are said as given. A measure given as named readings (`readings`, no value) counts as one it has a value
    for: a pass under every reading is never a plain pass on it (the quarter-inch PR's round 2: a dead end's two
    readings passing dropped the level change's confirm), nor is a story's storage area standing on room uses read
    from their functions (model_measurement/routes/room_use.py)."""
    given = part.get("confirm")
    if not isinstance(given, dict):
        return []
    read = part.get("readings") if isinstance(part.get("readings"), dict) else {}
    return [str(given[m]) for m in sorted(shown) if (m in mine or m in read) and m in given]


def _architect_stated(part, mine, shown) -> list[str]:
    """The words a part gives (`architect_stated`: {measure: words}) for the measures this row reads that it has a
    value for: what the architect stated that the figure stands on (the rooms marked not occupied that a travel
    figure leaves out: route note decision 1b). Shown with the row, never hidden; unlike `confirm` it is the
    architect's own statement, not a reading of Gordium's, so it never holds a pass."""
    given = part.get("architect_stated")
    if not isinstance(given, dict):
        return []
    return [str(given[m]) for m in sorted(shown) if m in mine and m in given]


def _rests_on(part, mine, shown) -> list[str]:
    """The words a part gives (`rests_on`: {measure: words}) for the measures this row reads that it has a value for:
    Gordium's reading the figure stands on and the requirement that must hold for it (the dwelling units counted on a
    story stand on 1016.2.1, a person's check shown in the same answer). Shown with the row, never hidden; it never
    holds a pass (the requirement it rests on is checked, or flagged, on its own). A measure given as named readings
    counts as one it has a value for, as in _confirm (review round 6 of #602: a story's two readings both failing, or
    both passing, dropped its count's reading, to confirm)."""
    given = part.get("rests_on")
    if not isinstance(given, dict):
        return []
    read = part.get("readings") if isinstance(part.get("readings"), dict) else {}
    return [str(given[m]) for m in sorted(shown) if (m in mine or m in read) and m in given]


def _row(rule, result, part=None, within=None, reason=None, values=None, none=False, unknown=None) -> dict:
    """One row. `none`: the row is the rule's when_none answer (nothing to check). `unknown`: the part's measures
    that weren't given, for a part that fails whatever they are (the 2026-10-21 proof)."""
    return {"rule": rule.get("id"), "part": rule["for_each"], "id": part["id"] if part else None,
            "name": _name(part) if part else None, "within": within, "outcome": result, "reason": reason,
            "values": values or {}, "none": none, "unknown": unknown or []}


def part_outcome(rule: dict, values: dict, allowed: dict) -> str:
    """One part's result: outcome() of the rule (its per-part fields set aside) over the building's values and the
    part's own, with the part's measures described by parts.yaml."""
    from .rulebook import _outcome
    plain = {k: v for k, v in rule.items() if k not in PART_FIELDS}
    return _outcome(plain, values, allowed, measure_kinds(rule.get("for_each")))


def _none_outcome(rule: dict, values: dict, allowed: dict) -> str:
    """The result when there is nothing to check: the rule's when_none, if the rule applies to this building.
    Its applies_when is worked out over the building's values with every part measure unknown (three-valued: one
    that could go either way, when when_none isn't "not applicable", needs review). A review_when over the
    building's values alone that holds, or might, needs review; one about a part has no part to look at."""
    from .rulebook import _condition, _kinds
    answer = rule["when_none"]
    kinds = _kinds(allowed, measure_kinds(rule["for_each"]))
    part = set(measure_kinds(rule["for_each"]))
    try:
        if "applies_when" in rule and not _condition(rule["applies_when"], values, kinds):
            return "not_applicable"
    except (MissingMeasure, EvaluationError, FormulaError, ArithmeticError):
        return "not_applicable" if answer == "not_applicable" else "needs_review"
    if answer == "not_applicable":
        return answer
    for r in rule.get("review_when", []):
        if formula.names(r["when"]) & part:
            continue
        try:
            if _condition(r["when"], values, kinds):
                return "needs_review"
        except (MissingMeasure, EvaluationError, FormulaError, ArithmeticError):
            return "needs_review"
    return answer


def rows(rule: dict, parts, values: dict, allowed: dict) -> list[dict]:
    """The rule's rows: one per part (with `within`: per part, grouped under the part it sits in; a part it sits in
    with none of them gets one row, the rule's when_none), never none at all.

    parts: {kind: [{"id", "name"?, "within"?: <id of the part it sits in>, "measures"?: {measure: value},
    "maybe"?: <why it may not be of this kind at all: its rows, and those of the parts in it, need review>,
    "unread"?: <why a part known (or maybe) there wasn't read at all: one needs-review row in its words, whatever the
    rule's applies_when, and never "none">}]}. A kind the rule needs that isn't a list wasn't read: one needs-review
    row. values: the building's measures. Only the
    part kind's own measures are taken from a part (a part can't change a building value)."""
    if rule_problems(rule):
        return [_row(rule if isinstance(rule.get("for_each"), str) else dict(rule, for_each=None), "needs_review",
                     reason="the rule's per-part fields aren't valid")]
    try:
        formula_names(rule)
        shaped = all(isinstance(r, dict) and isinstance(r.get("when"), str) for r in rule.get("review_when", [])) \
            and (isinstance(rule.get("check"), str) or rule.get("kind") == "flag") \
            and isinstance(rule.get("applies_when", ""), str)
    except (FormulaError, AttributeError, TypeError):
        shaped = False
    if not shaped:                                       # never frozen so (validation refuses it); never a crash
        return [_row(rule, "needs_review", reason="the rule's formulas can't be read")]
    kind, parent = rule["for_each"], rule.get("within")
    own = set(measure_kinds(kind))
    everywhere = _ids(parts)
    children, problems, doubtful = _read(parts, kind, everywhere)
    parents, parent_problems, _ = _read(parts, parent, everywhere) if parent else ([], [], set())
    # a rule that asks each part it sits in for one (its when_none isn't "not applicable": R319.1's "every sleeping
    # room shall have not less than one operable emergency escape and rescue opening"): a part the model may leave out
    # can only add one to a room, never take its pass away, so it gives no row; a room with none says the model sent
    # it none in the model sent (GOD-217: the count of zero, Ben's flat-ticks decision of 2026-12-20 kept: it fails):
    # the parts it sits in that one stands within (one within none: every one)
    hidden = set()
    if parent and rule.get("when_none") in ("fail", "needs_review") and isinstance(children, list):
        hidden = {c.get("within") for c in children if isinstance(c, dict) and _left_out_words(c)}
        children = [c for c in children if not (isinstance(c, dict) and _left_out_words(c))]
    unread = [k for k, got in ((kind, children), (parent, parents)) if k and got is None]
    if unread:
        return [_row(rule, "needs_review", reason=f"the {' and the '.join(_plural(k) for k in unread)} aren't read yet")]
    # each problem once, even when a part of each kind shares one id
    out = [_row(rule, "needs_review", reason=p) for p in dict.fromkeys(parent_problems + problems)]
    values = building_values(values)

    def checked(part, within=None, maybe=None):
        mine = {m: v for m, v in (part.get("measures") or {}).items() if m in own}
        known = {**values, **mine}
        result, unknown, reason = part_outcome(rule, known, allowed), None, None
        combos = _combinations(rule, part, own, mine)
        hoped, waits, question_first = None, [], False
        if combos is not None:                   # measures given as named readings: every combination decides
            result, reason, waits, question_first = _under_readings(rule, known, allowed, combos)
        elif result == "needs_review" and (unknown := fails_whatever(rule, known, allowed)):
            result = "fail"                      # fails whatever the measures not given are (2026-10-21)
        elif result == "needs_review" and (got := under_bounds(rule, part, own, known, allowed)) is not None:
            if got[0] == "proven":               # the same answer for every value up to the measure's ceiling
                result, reason = got[1], got[2]
            else:                                # stating these facts would prove it: asked for (words only)
                hoped = got[1]
        shown = {m: mine.get(m) for m in sorted(formula_names(rule) & own)}
        if result == "needs_review" and reason is None and _left_out_words(part):
            reason = _left_out_words(part)       # the parts the model may leave out: one line in their words
        why = _maybe(part) or maybe
        if why and result != "not_applicable":   # it, or the part it sits in, may not be of its kind at all
            return _row(rule, "needs_review", part, within, reason=why, values=shown)
        row = _row(rule, result, part, within, reason=reason, values=shown, unknown=unknown)
        if hoped:
            row["bound_facts"] = hoped
        if waits:                                # what it waits on beside its open question (words only: WAITS_ON)
            row[WAITS_ON] = waits
            if question_first:
                row[QUESTION_FIRST] = True
        doubt = _confirm(part, mine, shown) if result in ("pass", "not_applicable") else []
        if doubt and combos is None:
            # a pass or a setting aside that holds whatever the measures standing on readings are (left out, as not
            # given) doesn't stand on them: said as it is (GOD-215: an R-2 room reaching two exits passes 1031.5
            # whether its window is below grade or not)
            sure = {m: v for m, v in mine.items() if m not in part["confirm"]}
            if part_outcome(rule, {**values, **sure}, allowed) == result:
                doubt = []
        if result == "not_applicable" and doubt:
            # set aside only on the reading: needs review, naming it (never a silent not applicable, as a has-none
            # reading is: design_checker.egress)
            return _row(rule, "needs_review", part, within, reason=NA_ON_A_READING + "; ".join(said_once(doubt)),
                        values=shown)
        confirm = said_once(_confirm(part, mine, shown)) if result not in ("not_applicable", "pass") else said_once(doubt)
        if confirm and result == "pass":         # a pass that stands on a reading to confirm: never a pass on it
            row["outcome"] = "needs_review"      # (principle 4; as each_part.check_parts does for a has-none reading)
            row["reason"] = ON_A_READING + "; ".join(confirm)
        elif confirm:                            # a fail (or a needs review) keeps its own reason and comparison,
            row["confirm"] = confirm             # the reading said beside it
        said = list(dict.fromkeys(_architect_stated(part, mine, shown))) if result != "not_applicable" else []
        if said:                                 # the architect's statement the figure stands on, said beside it
            row["architect_stated"] = said
        rests = list(dict.fromkeys(_rests_on(part, mine, shown))) if result != "not_applicable" else []
        if rests:                                # the reading and the requirement the figure stands on, said beside it
            row["rests_on"] = rests
        return row

    def left_out(part, row):
        """A left-out part's row (LEFT_OUT): as checked where it is not applicable, else a review in its words (it
        stands for parts nobody measured: never a pass or a fail on it, wherever its rule's parts sit)."""
        if row["outcome"] == "not_applicable":
            return row
        got = _row(rule, "needs_review", part, row.get("within"), reason=_left_out_words(part), values=row["values"])
        got[NO_ELEMENT] = True               # it names no element of the model: nothing to show or zoom to (live eval)
        return got

    if not parent:
        out += [left_out(p, row) if _left_out_words(p) else row for p, row in ((p, checked(p)) for p in children)]
        if not children and not problems:
            out.append(_row(rule, _none_outcome(rule, values, allowed), reason=f"no {_plural(kind)}", none=True))
        return out
    by_parent = {p["id"]: [] for p in parents}
    # every part id given, and its kind: a part within a kind this rule isn't about (a basement) isn't its business
    kind_of = {p["id"]: k for k, given in (parts.items() if isinstance(parts, dict) else [])
               if isinstance(given, list) for p in given if isinstance(p, dict) and isinstance(p.get("id"), str)}
    for c in children:
        where = c.get("within")
        if where in by_parent:
            by_parent[where].append(c)
        elif kind_of.get(where) in registry()[kind].get("within", []) and kind_of.get(where) != parent \
                and everywhere.get(where) == 1:
            continue
        elif _left_out_words(c) and where is None:   # the parts the model may leave out (LEFT_OUT): one row
            out.append(left_out(c, checked(c)))
        else:                            # nowhere, or an id two parts share: never dropped
            doubtful.add(ANYWHERE)           # it could be any room's (a mistyped id): no room is "none"
            out.append(_row(rule, "needs_review", c,
                            reason=f"{_words(kind)} {_name(c)} isn't within any {_words(parent)} that was read"))
    for p in parents:
        within = _ref(p, parent)
        mine = by_parent[p["id"]]
        # (a left-out part within it as anywhere: never a pass on it, whatever its claimed measures)
        out += [left_out(c, checked(c, within, _maybe(p))) if _left_out_words(c) else checked(c, within, _maybe(p))
                for c in mine]
        none = _none_outcome(rule, values, allowed) if not mine else None
        if not mine and (p["id"] in doubtful or ANYWHERE in doubtful):          # it has one we can't read: not "none"
            out.append(_row(rule, "needs_review", within=within, reason=f"an {_words(kind)} that may be in it can't be read"))
        elif not mine and _maybe(p) and none != "not_applicable":   # what "none" means hangs on what it is
            out.append(_row(rule, "needs_review", within=within, reason=_maybe(p)))
        elif not mine:
            out.append(_row(rule, none, within=within, none=True,
                            reason=f"no {_words(kind)}" + (f" {NONE_SENT}" if {p["id"], None} & hidden else "")))
    if not parents and not parent_problems:
        out.append(_row(rule, "not_applicable", reason=f"no {_plural(parent)}"))
    return out


MAX_READING_COMBINATIONS = 200      # more than this: not worked out (the row stays needs review)


def reading_combinations(rule: dict, part: dict, own: set, mine: dict):
    """The combinations of the named readings a part gives for the measures this rule reads and the part has no
    value for (`readings`: {measure: [{"value", "named": {question: answer}}]}, the shape the checker's zoning
    readings take: design_checker/check.py readings_of). Readings are combined question by question, as there: one
    answer to an open question holds for the whole part, so a measure takes, under each answer, the value of its
    reading named so. [(answer key, {measure: value}), ...], the key "question = answer, ..." (an engineer's key,
    never shown: an architect reads reading_words); None when the rule reads no such measure (nothing changes for
    it); [] when the readings can't be read or are too many (the row needs review)."""
    got = _combinations(rule, part, own, mine)
    if not got:
        return got
    return [(", ".join(f"{t} = {v}" for t, v in answer.items()), combo) for answer, combo in got]


def _combinations(rule: dict, part: dict, own: set, mine: dict):
    """reading_combinations with each combination's answers as {question: answer}."""
    given = part.get("readings")
    if not isinstance(given, dict):
        return None
    try:
        names = formula_names(rule)
    except FormulaError:
        return None
    open_ = sorted(n for n in names & own if n not in mine and n in given)
    if not open_:
        return None
    readings = {}
    for n in open_:
        got = given[n]
        if not (isinstance(got, list) and got and all(
                isinstance(r, dict) and isinstance(r.get("named"), dict) and r["named"]
                and all(isinstance(k, str) and isinstance(v, str) for k, v in r["named"].items())
                and type(r.get("value")) in (int, float) for r in got)):
            return []
        readings[n] = got
    tags = sorted({t for n in open_ for r in readings[n] for t in r["named"]})
    answers = [sorted({r["named"][t] for n in open_ for r in readings[n] if t in r["named"]}) for t in tags]
    out = []
    for picked in itertools.product(*answers):
        answer = dict(zip(tags, picked))
        combo = {}
        for n in open_:
            fits = {r["value"] for r in readings[n] if all(answer.get(t) == v for t, v in r["named"].items())}
            if len(fits) != 1:
                return []                        # no reading, or two values, under one answer: not worked out
            combo[n] = fits.pop()
        out.append((answer, combo))
        if len(out) > MAX_READING_COMBINATIONS:
            return []
    return out


# The open questions a part's named readings answer (the tags the route measuring names them by:
# model_measurement/model_measurement/routes/dead_ends.py QUESTION and GAPS_QUESTION, routes/areas.py STORY_AREA_QUESTION and
# ACCESSORY_AREA_QUESTION), in an architect's words: the question as its own list names it (the open questions of
# docs/decisions/2026-11-20_route_measurement.md, by number) and what each answer means. A test checks every tag the
# measuring gives is here; a tag that isn't is still said in words, never as "tag = answer".
# `asks: False`: no question for the architects, only the two ends the measuring gives, said in the row's words (a
# door's occupants, a story's net area): where the row also waits on a measure, that measure's card is the one to act
# on and these give none (design_checker/panel_data.py causes; #596's review round 1, kept beside GOD-140 in chain D)
# what a door's, a passed room's or a room's own most takes while averaging is open (GOD-201, #677 rounds 1, 2)
AVERAGED_MOST = ("still open, so Gordium takes the most either reading gives: the rooms this serves (a room alone: "
                 "itself), each at the larger of its Table 1004.5 load and one occupant per 7 sq ft (a door's, or a "
                 "room others pass through, with the story's floor outside every room at 7 sq ft too); or the "
                 "story's whole floor at 7 sq ft less the rooms it doesn't serve at their Table 1004.5 loads")

READING_QUESTIONS = {
    "space_ratio_area_served": {
        "question": "whether the area a room's exit access doorways serve takes in the rooms whose way out may pass "
                    "through it (BCNYS 1007.1.1's diagonal)",
        "answers": {"room_alone": "the room's own area only", "with_rooms_passing_through":
                    "the room with the rooms whose way out may pass through it"}},
    "door_ends_dead_end": {
        "question": "whether a door into a room with another way out ends a dead end", "number": 7,
        "answers": {"with_door": "the door ends the dead end", "without_door": "the door doesn't end it"}},
    "dead_end_gaps_width": {
        "question": "whether a dead end's least width, where something stands off its walls with a gap on each side, "
                    "is the gaps added or the narrowest gap", "number": 13,
        "answers": {"gaps_added": "the gaps across the dead end are added",
                    "narrower_gap": "the narrowest gap across the dead end counts"}},
    # researched 2026-12-21 (docs/research/2026-12-21_floor_area_readings.md §2): the inside face, Gordium's reading
    # (`reading`), shown to confirm with its source, the other answer's figure beside it (`shows`)
    "story_area_face": {
        "question": "whether a story's area is measured inside its exterior walls or to their outer faces",
        "number": 3,
        "reading": "inside",
        "source": "ICC's commentary on 202 AREA, BUILDING, within the inside surface of the exterior walls, and "
                  "Oregon's interpretation 05-02",
        "shows": {"measure": "story_building_area", "words": "{v} sq ft"},
        "answers": {"inside": "the story's area is measured inside its walls",
                    "outer_faces": "the story's area is measured to the walls' outer faces"}},
    # a room's own occupant load under a gross factor (design_checker/occupant_load.py QUESTION): its own area,
    # Gordium's reading (research note §1b), or grossed up by its share of the story's corridors, stairs and walls
    # (or 1004.5.1's increase where the building doesn't rule it out)
    "occupant_load_area": {
        "question": "whether a room's occupant load is counted on its own area or grossed up by a share of the "
                    "story's corridors, stairs and walls",
        "reading": "room_area",
        "source": "1004.5's floor area under consideration is the room's, 1004.2 adds to it only those who leave "
                  "through it, and practice counts each room or apartment at its own area",
        "shows": {"measure": "space_occupant_load", "words": "{v} occupants"},
        "answers": {"room_area": "the room's own area",
                    "grossed_up_or_increased": "its area grossed up by its share of the story's corridors, stairs and "
                                               "walls"}},
    # a story's occupant load with net-factor rooms beside a gross use (occupant_load._give_story, research note §1a,
    # class B): 1004.3 doesn't say who gets the net rooms' walls or a shared corridor, so Gordium counts them at the
    # gross factor, never fewer people than the law's: a reading to confirm, one answer (it holds no pass)
    "story_occupant_load_count": {
        "question": "how a story's occupants are counted where rooms with a net factor sit beside a gross use",
        "reading": "rest_at_gross",
        "source": "docs/research/2026-12-21_floor_area_readings.md §1a: 1004.3 doesn't say who gets the net rooms' "
                  "walls or a shared corridor; counted at the gross factor, never fewer people than the law's",
        "shows": {"measure": "story_occupant_load", "words": "{v} occupants"},
        "answers": {"rest_at_gross": "each net-factor room at its own area, everything else on the story (their walls "
                                     "and the corridors included) at the gross factor"}},
    # a story's occupant load with two gross factors sharing its corridors (occupant_load._give_story, research note
    # §1c, class C with a safe default): how they share it isn't said, so the denser factor takes it all
    "story_occupant_load_two_gross": {
        "question": "how a story's corridors, stairs and walls are shared between two gross uses at different factors",
        "reading": "denser_factor",
        "source": "docs/research/2026-12-21_floor_area_readings.md §1c: how two gross factors share the area outside "
                  "the rooms isn't said; counted at the denser factor, never fewer people than any split gives",
        "shows": {"measure": "story_occupant_load", "words": "{v} occupants"},
        "answers": {"denser_factor": "every room at its own area, the area outside them at the denser of the gross "
                                     "factors"}},
    # the floor 1004.5.1's increase is counted over (occupant_load: a story's most, and a door's or a passed-through
    # room's, GOD-201): occupiable space is the rooms people use (class B), and whether the 7 sq ft limit may be
    # averaged over a story is open (class C), so the whole floor at 7 is taken as an upper bound, to confirm
    "occupant_load_increase_floor": {
        "question": "the floor 1004.5.1's limit of one occupant per 7 sq ft is counted over",
        "reading": "whole_floor",
        "source": "docs/research/2026-12-24_increased_occupant_load_floor.md: 202 OCCUPIABLE SPACE, 1004.8's "
                  "\"gross occupiable floor space\", NYC BC 1029.18",
        "shows": {"measure": ("story_occupant_load", "moe_door_occupant_load", "space_occupant_load"),
                  "words": "{v} occupants"},
        "answers": {"whole_floor": "1004.5.1 counts occupiable space (rooms, not corridors or stairs); whether the "
                                   "7 sq ft limit can be averaged over the story is still open, so Gordium takes the "
                                   "whole floor at 7 sq ft as an upper bound"}},
    # a door's (or a passed-through room's, or a room's own) most where the increase isn't ruled out
    # (occupant_load._door_bounds, GOD-201, review rounds 1 and 2 of #677): whether the 7 sq ft limit may be averaged
    # over a story is open (class C), so the most either reading gives: never a pass from less; the building's fact
    # clears it (the "taken" form: the building states it takes the increase, so its card isn't asked again)
    "occupant_load_increase_averaged": {
        "question": "whether 1004.5.1's limit of one occupant per 7 sq ft may be averaged over the story",
        "reading": "averaged",
        "source": "docs/research/2026-12-24_increased_occupant_load_floor.md: 1004.5.1 (\"any building, or portion "
                  "thereof\"), the ICC commentary's denser \"portion of a larger area\"",
        "shows": {"measure": ("moe_door_occupant_load", "space_occupant_load"), "words": "{v} occupants"},
        "answers": {"averaged": AVERAGED_MOST + ". If the design doesn't take 1004.5.1's increase, say so (Gordium: "
                                "Occupant load increased) and this is the ordinary count"}},
    "occupant_load_increase_averaged_taken": {
        "question": "whether 1004.5.1's limit of one occupant per 7 sq ft may be averaged over the story",
        "reading": "averaged",
        "source": "docs/research/2026-12-24_increased_occupant_load_floor.md: 1004.5.1 (\"any building, or portion "
                  "thereof\"), the ICC commentary's denser \"portion of a larger area\"",
        "shows": {"measure": ("moe_door_occupant_load", "space_occupant_load"), "words": "{v} occupants"},
        "answers": {"averaged": AVERAGED_MOST}},
    # a story's occupant load (occupant_load._give_story): the law's count, or 1004.5.1's increase, which the building
    # doesn't state it doesn't take (Gordium: Occupant load increased): a fact to state, not a reading of the law
    "occupant_load_increase": {
        "question": "whether the design takes 1004.5.1's increased occupant load (up to one occupant per 7 sq ft)",
        "unstated": True,
        "fact": "occupant_load_increased",      # the building fact that answers it (Gordium: Occupant load increased)
        "shows": {"measure": ("story_occupant_load", "space_occupant_load"), "words": "{v} occupants"},
        "answers": {"as_table": "the occupants as Table 1004.5 counts them",
                    "increased": "1004.5.1's increase taken"}},
    # the same two readings where the building states the design takes the increase: its own load, at most one per
    # 7 sq ft, isn't given (a person's review, never the fact asked again: review round 2 of #602)
    "occupant_load_increase_taken": {
        "question": "the design's occupant load under 1004.5.1's increase, which the building states it takes",
        "taken": True,
        "shows": {"measure": ("story_occupant_load", "space_occupant_load"), "words": "{v} occupants"},
        "answers": {"as_table": "the occupants as Table 1004.5 counts them",
                    "increased": "at most one occupant per 7 sq ft"}},
    # a door's occupant load (design_checker/occupant_load.py _door_value): no question for the architects, the two
    # ends of what the rooms (and other stories) may bring, said in words, never as tags (GOD-19, the live eval)
    "door_occupants_served": {
        "asks": False,
        "question": "how many of the rooms whose way out may pass the door use it",
        "shows": {"measure": "moe_door_occupant_load", "words": "{v} occupants",
                  "down": ("rooms_that_must_pass",)},
        "answers": {"rooms_that_must_pass": "only the rooms whose every way out passes the door use it, at their least",
                    "rooms_that_may_pass": "every room whose way out may pass the door uses it, at their most"}},
    "door_occupants_with_other_stories": {
        "asks": False,
        "question": "how many people, of the door's own story and of the stories above or below that may come down "
                    "or up to it, use the door",
        "shows": {"measure": "moe_door_occupant_load", "words": "{v} occupants",
                  "down": ("own_story_least",)},
        "answers": {"own_story_least": "only the rooms of its own story whose every way out passes it use it, at "
                                       "their least, and no one from another story",
                    "with_other_stories_most": "every room of its story that may pass it uses it, at their most, with "
                                               "the people of the other stories that may come to it"}},
    # a story's net floor area (model_measurement/routes/areas.py net_floor_area, GOD-129): no question for the
    # architects, the least (none) and the most its rooms give, said in words
    "net_area_rooms": {
        "asks": False,
        "question": "which of the story's rooms are its net floor area (202 FLOOR AREA, NET: the actual occupied area)",
        "shows": {"measure": "story_net_floor_area", "words": "{v} sf net", "down": ("none_proved",)},
        "answers": {"none_proved": "none of the story's area is proved occupied (a room may hold a closet, a toilet or "
                                   "a mechanical space), at the least",
                    "every_area_that_may_be_occupied": "every area that may be occupied counts, at the most"}},
    # a room others pass through (design_checker/occupant_load.py _passed_loads, GOD-130): its cumulative load's two
    # ends, said in words, no question for the architects
    "room_occupants_passing": {
        "asks": False,
        "question": "how many of the rooms whose way out may pass through the room use it",
        "shows": {"measure": "space_occupant_load", "words": "{v} occupants", "down": ("rooms_that_must_pass",)},
        "answers": {"rooms_that_must_pass": "itself and the rooms whose every way out passes through it, at their least",
                    "rooms_that_may_pass": "itself and every room whose way out may pass through it, at their most"}},
    # the same where the same rooms pass through it at either end and one of them brings someone (_passed_loads: `who`
    # False, `loaded` not empty; with none loaded, the room's own readings' names, GOD-190): the two ends differ only by
    # 1004.5.1's increase not ruled out or a gross factor's share of the story, never by who passes
    "room_occupants_passing_same_rooms": {
        "question": "how many occupants the room and the same rooms passing through it hold",
        "shows": {"measure": "space_occupant_load", "words": "{v} occupants", "down": ("at_their_least",)},
        "answers": {"at_their_least": "itself and the rooms passing through it, each at its function's factor, at "
                                      "their least",
                    "at_their_most": "the same rooms at their most: where 1004.5.1's increase isn't ruled out, at one "
                                     "occupant per 7 sq ft (or a room's own factor where denser) with the story's "
                                     "area outside every room at 7, or, where "
                                     "higher, the story's whole floor at 7 less the rooms they don't include at their "
                                     "Table 1004.5 loads; where it is ruled out, at their own factors with the story's "
                                     "area outside every room where a gross factor counts it"}},
    "accessory_area_face": {
        "question": "whether a storage room's area is measured inside its walls or to their outer faces",
        "number": 3,
        "answers": {"inside": "the storage rooms' area is measured inside their walls",
                    "outer_faces": "the storage rooms' area is measured to the walls' outer faces"}},
}
# what follows the open questions in every reason _under_readings gives for a mixed result (is_reading_words)
_UNDER = (": under one reading it complies (", ": under either reading it ", ": under every reading it ",
          ": it complies if ")
# what a reading that doesn't pass gives, in words (reading_words): never "doesn't comply" where no reading fails
NOT_PASS_WORDS = {"fail": "doesn't comply", "needs_review": "can't be told", "not_applicable": "doesn't apply"}


def _plain(name: str) -> str:
    return name.replace("_", " ")


def _answer_words_of(answer: dict, values: dict | None = None) -> str:
    """One combination of answers in words: "the door ends the dead end" (and, for two questions, both). A question
    that `shows` its figure (a door's occupant load, GOD-19's live eval: the pane named the readings but never their
    numbers) says it after the answer, from `values` (the reading's measures): the least rounded down, the most up,
    so a figure never reads kinder than it is."""
    said, figures = [], []
    for tag, value in answer.items():
        q = READING_QUESTIONS.get(tag, {})
        words = q.get("answers", {}).get(value) or f"the answer to “{_plain(tag)}” is “{_plain(value)}”"
        shows = q.get("shows")
        got, measure = None, None
        for m in ((shows["measure"],) if shows and isinstance(shows["measure"], str) else
                  (shows["measure"] if shows else ())):
            if got is None and (values or {}).get(m) is not None:
                got, measure = values[m], m
        figure = None
        if isinstance(got, (int, float)) and not isinstance(got, bool):
            down = value in shows.get("down", ())
            v = math.floor(got * 10 + 1e-9) / 10 if down else math.ceil(got * 10 - 1e-9) / 10
            figure = (measure, ": " + shows["words"].format(v=f"{v:,.1f}"))
        said.append(words)
        figures.append(figure)
    shown = [f for f in figures if f is not None]
    if len(shown) > 1 and len({m for m, _ in shown}) == 1:
        # two questions naming one figure (a gross room's own area and the increase, GOD-140): the figure is the
        # pair's, said once after both answers, never after each (review round 4 of #602: it read as the own area's)
        return " and ".join(said) + shown[0][1]
    return " and ".join(w + (f[1] if f else "") for w, f in zip(said, figures))


# What a question researched to Gordium's reading (READING_QUESTIONS `reading`) is said as, in place of "is an open
# question", and a fact the building doesn't state (`unstated`): is_reading_words knows each
TO_CONFIRM = "Gordium's reading, to confirm"
NOT_STATED = "isn't stated"
NOT_GIVEN = "isn't given"           # a stated design choice whose figure the building doesn't give (`taken`)


def question_words(tags) -> str:
    """The open questions named by these tags, in words with their numbers: "whether a door into a room with another
    way out ends a dead end is an open question (question 7)". A question researched to Gordium's reading says that
    reading, to confirm, with its source (docs/research/2026-12-21_floor_area_readings.md), and a fact the building
    doesn't state says so: neither is an open question of the law."""
    tags = list(dict.fromkeys(tags))
    q = lambda t: READING_QUESTIONS.get(t, {})   # noqa: E731
    out = []
    read = [t for t in tags if q(t).get("reading") in (q(t).get("answers") or {})]
    unstated = [t for t in tags if t not in read and q(t).get("unstated")]
    taken = [t for t in tags if t not in read and t not in unstated and q(t).get("taken")]
    open_ = [t for t in tags if t not in read and t not in unstated and t not in taken]
    if open_:                                    # the law's open questions first, as before
        asked = [q(t).get("question") or f"“{_plain(t)}”" for t in open_]
        numbers = list(dict.fromkeys(str(q(t)["number"]) for t in open_ if "number" in q(t)))
        which = " and ".join(asked) + (" is an open question" if len(asked) == 1 else " are open questions")
        if numbers:
            which += f" (question{'s' if len(numbers) > 1 else ''} {' and '.join(numbers)})"
        out.append(which)
    for t in read:
        out.append(f"{q(t)['question']}: {TO_CONFIRM}, {q(t)['answers'][q(t)['reading']]} ({q(t)['source']})")
    for t in unstated:
        out.append(f"{q(t)['question']} {NOT_STATED}")
    for t in taken:
        out.append(f"{q(t)['question']}, {NOT_GIVEN}")
    return "; ".join(out)


def reading_words(answers: list[dict], good: list[dict], bad: list[dict], shown: dict | None = None,
                  outcomes: list | None = None) -> str:
    """A mixed result under the readings, in words: which open question it turns on and what it gives under each
    answer, never a tag or "tag = answer". `shown`: {id(answer): its reading's measures}, for a question that shows
    its figure (_answer_words). `outcomes`: each of `bad`'s results, so the words say what they give ("can't be told"
    where none fails: the 2026-12-21 correctness audit, a story complying under every type read "doesn't comply or
    can't be told"); without them, "doesn't comply or can't be told"."""
    shown = shown or {}
    said = [NOT_PASS_WORDS.get(o) for o in outcomes or []]
    nope = (" or ".join(dict.fromkeys(said)) if outcomes and len(outcomes) == len(bad) and None not in said
            else "doesn't comply or can't be told")
    _answer_words = lambda a: _answer_words_of(a, shown.get(id(a)))   # noqa: E731 (the figures, where shown)
    tags = [t for a in answers for t in a]
    first = question_words(tags)
    if len(answers) == 2 and len(good) == 1 and len(bad) == 1:
        return (f"{first}: under one reading it complies ({_answer_words(good[0])}), under the other it {nope} "
                f"({_answer_words(bad[0])})")
    if not good:
        return (f"{first}: under {'either reading' if len(answers) == 2 else 'every reading'} it {nope} "
                f"({'; '.join(map(_answer_words, bad))})")
    return (f"{first}: it complies if {' or if '.join(map(_answer_words, good))}; it {nope} if "
            f"{' or if '.join(map(_answer_words, bad))}")


def is_reading_words(text) -> bool:
    """Whether a row's reason is reading_words' (a mixed result under an open question's readings)."""
    return isinstance(text, str) and any(w in text for w in ("open question", TO_CONFIRM, NOT_STATED, NOT_GIVEN)) and \
        any(u in text for u in _UNDER)


def _under_readings(rule: dict, known: dict, allowed: dict, combos: list) -> tuple:
    """The rule under every combination of readings: pass only if it passes under every one, fail only if it fails
    under every one, else needs review naming, in words, what decides it. (result, reason, waits, question_first):
    `waits` the measures with no value it waits on beside the open question (_waits), said first, before the
    question, unless `question_first` (the question decides it whatever they are). Where the question changes
    nothing once they are given, it isn't said at all: the reason is None, as for any row waiting on a missing value,
    and `waits` names them (the 2026-11-30 fix: a story's rows said only their occupant load question though a
    building fact not stated decided them under either answer). Words only: the result is the same in every case."""
    if not combos:
        return "needs_review", "its measures' readings can't be combined", [], False
    got = [(answer, part_outcome(rule, {**known, **values}, allowed)) for answer, values in combos]
    results = {r for _, r in got}
    if results in ({"pass"}, {"fail"}, {"not_applicable"}):
        return results.pop(), None, [], False
    if results == {"needs_review"} and (own := _own_reviews(rule, known, allowed, combos)):
        return "needs_review", "; ".join(own), [], False   # the rule's own review holds whatever the answers: its
    #                                     reason, never the question (check.py's _why does the same for a site's rows)
    waits, matters, first, each = _waits(rule, known, allowed, combos)
    if waits and not matters:                    # the facts decide it, whatever the answers: the question isn't said
        return "needs_review", None, waits, False
    if each is not None:                         # the question alone decides it, whatever the facts: they aren't said,
        waits = []                               # and each answer's result is the one every setting of them gives
        got = [(answer, r) for (answer, _), r in zip(got, each)]   # (review round 2: never "can't be told" for it)
    bad = [a for a, r in got if r != "pass"]
    good = [a for a, r in got if r == "pass"]
    shown = {id(answer): values for answer, values in combos}
    # what each reading that doesn't pass gives on what is known, said as such: "can't be told" where none fails
    outcomes = [r for _, r in got if r != "pass"]
    return ("needs_review", reading_words([a for a, _ in got], good, bad, shown, outcomes), waits,
            bool(waits) and first)


# A row's field naming the measures (the building's facts or the part's own) with no value that a row decided under
# an open question's readings waits on beside the question, in the order they are reached (parts._waits); with
# QUESTION_FIRST where the question decides it whatever they turn out to be. Words only (design_checker/each_part.line
# says them, before the question or after it): never a result.
WAITS_ON, QUESTION_FIRST = "waits_on", "question_first"
MAX_WAIT_TRIALS = 512    # more evaluations than this trying the facts' settings: not all tried (the question is said)
MAX_TEXT_SETTINGS = 12   # a text fact with more allowed values than this isn't tried value by value


UNREADABLE = "<unreadable>"   # _stop: a formula that can't be worked out on these values (never a measure's name)


def _stop(rule: dict, values: dict, kinds: dict) -> tuple:
    """(the measure outcome() stops at for want of a value, UNREADABLE where a formula can't be worked out, or None;
    the outcome), in part_outcome's own order: applies_when, a flag, each review_when until one holds, the check."""
    from .rulebook import _condition
    try:
        if "applies_when" in rule and not _condition(rule["applies_when"], values, kinds):
            return None, "not_applicable"
        if rule.get("kind") == "flag":
            return None, "needs_review"
        if any(_condition(r["when"], values, kinds) for r in rule.get("review_when", [])):
            return None, "needs_review"
        return None, "pass" if _condition(rule["check"], values, kinds) else "fail"
    except MissingMeasure as e:
        return e.name, "needs_review"
    except (EvaluationError, FormulaError, ArithmeticError):
        return UNREADABLE, "needs_review"


# _stop's answers kept by everything they are worked from (docs/decisions/2026-12-06_check_speed.md, kind 1): the
# rule's formula texts and whether it is a flag, and of each measure those texts name (and of no other), its value,
# its type and its kind. formula.evaluate reads a measure only by a name in the text (`_measure`, `_fixed`'s names,
# `_typed`'s kinds), so two calls equal on this key work every formula on the same numbers and give the same answer.
# _waits asks the same rule of the same facts many times (each reading of an open question the rule doesn't read,
# each part with the same measures): the twelve-unit's re-check asked it 16,770 times, 24 s of 30.
STOPS_KEPT = 1 << 16          # answers kept (each a few hundred bytes): more, and all are let go
_STOPS: dict = {}
_ABSENT = object()            # a field the rule doesn't have (never equal to any text)


def _stop_key(rule: dict, values: dict, kinds: dict):
    """_stop's key (above), or None where one can't be made (a formula that isn't text or can't be read, a value or
    a kind that can't be a key): then _stop is worked afresh."""
    reviews = rule.get("review_when", [])
    texts = (rule["applies_when"] if "applies_when" in rule else _ABSENT,
             tuple(r["when"] if isinstance(r, dict) else _ABSENT for r in reviews) if isinstance(reviews, list)
             else _ABSENT,
             rule["check"] if "check" in rule else _ABSENT)
    if not all(isinstance(t, str) or t is _ABSENT for t in (texts[0], texts[2], *(texts[1] if isinstance(
            texts[1], tuple) else (None,)))):
        return None
    try:
        names = set()
        for t in (texts[0], texts[2], *texts[1]):
            if t is not _ABSENT:
                names |= set(formula._fixed(t)[2])     # every name evaluate reads (formula.names leaves out one
                #                                        written as a measure and called as a function too: min, max)
        read = tuple((n, type(v), repr(v) if type(v) is float else v, kinds.get(n))
                     for n in sorted(names) for v in (values.get(n),))
        key = (texts, rule.get("kind") == "flag", read)
        hash(key)
    except (FormulaError, TypeError):
        return None
    return key


def _stop_kept(rule: dict, values: dict, kinds: dict) -> tuple:
    """_stop(rule, values, kinds), worked once per key (_stop_key) and kept: the very same answer."""
    key = _stop_key(rule, values, kinds)
    if key is None:
        return _stop(rule, values, kinds)
    got = _STOPS.get(key)
    if got is None:
        got = _stop(rule, values, kinds)
        if len(_STOPS) >= STOPS_KEPT:
            _STOPS.clear()
        _STOPS[key] = got
    return got


def _settings(kind):
    """Every value a missing fact of this kind can be stated as, or None where they can't all be tried (a number)."""
    if kind == "boolean":
        return (False, True)
    if isinstance(kind, frozenset) and 0 < len(kind) <= MAX_TEXT_SETTINGS and all(isinstance(v, str) for v in kind):
        return tuple(sorted(kind))
    return None


def _samples(rule: dict) -> tuple:
    """Values to try a number fact at only to find the facts the rule reads past it (never to settle anything): 0,
    and each number the rule's formulas hold and one more."""
    import ast
    found = {0}
    for text in [rule.get("applies_when"), rule.get("check")] + [r.get("when") for r in rule.get("review_when") or []
                                                                 if isinstance(r, dict)]:
        try:
            tree = ast.parse(text, mode="eval") if isinstance(text, str) else None
        except SyntaxError:
            continue
        for node in ast.walk(tree) if tree else ():
            if isinstance(node, ast.Constant) and type(node.value) in (int, float) and node.value >= 0:
                found |= {node.value, node.value + 1}
    return tuple(sorted(found))


def _waits(rule: dict, known: dict, allowed: dict, combos: list) -> tuple:
    """What a row needing review under an open question's readings waits on besides the question: (the measures with
    no value outcome() stops at under some combination, each then tried at every value it can be stated as to find
    the next, in the order reached; whether the question may still change the result; whether it decides it whatever
    they are; each combination's result where they change nothing, else None).

    The walk is complete where every fact reached is yes/no or a listed text, under MAX_WAIT_TRIALS evaluations, and
    every formula could be worked out (an if-else is worked out both ways while its test is unknown, so a branch a
    fact would set aside can fail to be worked out until that fact is stated). Its settings with every combination
    settled decide: the question changes nothing only where, complete, every combination gives the same result in
    each; it decides it whatever the facts where combinations differ already with no fact set, or, complete, in every
    one; the facts change nothing where, complete, each combination gives one result in all of them. A walk not
    complete leaves the question said and the facts named (a number fact is tried at a few values, _samples, only to
    find the facts past it)."""
    from .rulebook import _kinds
    kinds = _kinds(allowed, measure_kinds(rule.get("for_each")))
    facts, settled, queue, tried = [], [], [{}], 0
    complete, first, samples = True, False, None
    while queue:
        if tried + len(combos) > MAX_WAIT_TRIALS:
            complete = False
            break
        given = queue.pop(0)
        tried += len(combos)
        got = [_stop_kept(rule, {**known, **values, **given}, kinds) for _, values in combos]
        unreadable = any(n == UNREADABLE for n, _ in got)
        complete = complete and not unreadable
        if not given and not unreadable and len({o for n, o in got if n is None}) > 1:
            first = True                         # two combinations differ already: no setting changes that
        stopped = [n for n, _ in got if n not in (None, UNREADABLE)]
        facts += [n for n in dict.fromkeys(stopped) if n not in facts]
        if not stopped:
            if not unreadable:                   # (read only where the walk ends complete: every one then is)
                settled.append([o for _, o in got])
            continue
        ways = _settings(kinds.get(stopped[0]))
        if ways is None:                         # not every value can be tried: some, only to find the facts past it
            complete = False
            samples = _samples(rule) if samples is None else samples
            ways = samples if kinds.get(stopped[0]) == "number" else ()
        queue += [{**given, stopped[0]: v} for v in ways]
    differ = [len(set(s)) > 1 for s in settled]
    matters = not complete or first or any(differ)
    first = first or (complete and bool(settled) and all(differ))
    changes = not complete or not settled or any(len({s[i] for s in settled}) > 1 for i in range(len(combos)))
    return facts, matters, first, None if changes else settled[0]


def _own_reviews(rule: dict, known: dict, allowed: dict, combos: list) -> list:
    """The reasons of the rule's review_when entries that hold (true, not merely possible) under every combination of
    the readings, in the rule's order: the needs-review the rule itself asks for, which no answer to the open
    questions changes (the story facts' merge, 2026-11-28: a one-exit R-2 story resting on NFPA 13R said only its
    occupant load question)."""
    from .rulebook import _condition, _kinds
    kinds = _kinds(allowed, measure_kinds(rule.get("for_each")))
    held = []
    for r in rule.get("review_when") or []:
        try:
            if all(_condition(r["when"], {**known, **values}, kinds) for _, values in combos):
                held.append(r.get("reason"))
        except (MissingMeasure, EvaluationError, FormulaError, ArithmeticError):
            continue
    return [r for r in dict.fromkeys(held) if isinstance(r, str) and r]


# A part's ceilings on measures it has no value for (`bounds`: {measure: {"at_most": n, "why": words, "if_stated"?:
# {"at_most": n, "why", "facts": [the building facts that, stated, prove it]}}}): the most the measure can be, proven
# by the measuring (design_checker/occupant_load.py: a story's area at the densest occupant load factor). A rule is
# decided on them only where every formula it has is provably monotone in each such measure (formula.truth_direction:
# its truth moves one way as the measure grows) and gives the same truth at none and at the ceiling: then it gives
# that truth for every value between, so no value the measure can really take decides it otherwise.
BOUNDS = "bounds"
CEILING, IF_STATED = "at_most", "if_stated"
MAX_BOUNDED = 3                     # more ceilings on one row than this: not tried (2 ** n corners)
SETTLED_WORDS = {"pass": "complies", "fail": "does not comply", "not_applicable": "does not apply"}


def _ceiling(v) -> bool:
    return type(v) in (int, float) and v == v and v != float("inf") and v >= 0


def under_bounds(rule: dict, part: dict, own: set, known: dict, allowed: dict):
    """The rule on a part whose open measures have ceilings (BOUNDS): ("proven", outcome, reason) where it gives
    one answer for every value from none up to the proven ceilings; ("hoped", facts) where it would at the ceilings
    stating those facts gives (words only: the row keeps its own result); None otherwise. Only ever an answer the
    law's words give at every value the measure can take (principle 4)."""
    given = part.get(BOUNDS)
    if not isinstance(given, dict):
        return None
    try:
        names = formula_names(rule)
    except FormulaError:
        return None
    open_ = sorted(n for n in names & own if known.get(n) is None and isinstance(given.get(n), dict))
    if not open_ or len(open_) > MAX_BOUNDED:
        return None
    texts = [t for t in [rule.get("applies_when"), rule.get("check")] + [r.get("when") for r in
                                                                        rule.get("review_when", [])]
             if isinstance(t, str)]
    try:
        if any(n in formula.names(t) and formula.truth_direction(t, n) is None for t in texts for n in open_):
            return None
    except FormulaError:
        return None
    from .rulebook import _condition, _kinds
    kinds = _kinds(allowed, measure_kinds(rule.get("for_each")))

    def settles(tops: dict):
        corners = [dict(zip(open_, c)) for c in itertools.product(*[(0, tops[n]) for n in open_])]
        for t in texts:
            if not formula.names(t) & set(open_):
                continue
            seen = set()
            for c in corners:
                try:
                    seen.add(_condition(t, {**known, **c}, kinds))
                except (MissingMeasure, EvaluationError, FormulaError, ArithmeticError):
                    return None
            if len(seen) != 1:
                return None
        got = {part_outcome(rule, {**known, **c}, allowed) for c in corners}
        return got.pop() if len(got) == 1 and got != {"needs_review"} else None

    tops = {n: given[n].get(CEILING) for n in open_}
    if all(_ceiling(v) for v in tops.values()) and (out := settles(tops)):
        kind = rule.get("for_each")
        said = "; ".join(f"its {_plain(n.removeprefix(f'{kind}_'))} can be at most {tops[n]:g}" + (
            f": {given[n]['why']}" if isinstance(given[n].get("why"), str) else "") for n in open_)
        return "proven", out, f"{SETTLED_WORDS[out]} at any value up to the most it can be ({said})"
    hoped, facts = {}, []
    for n in open_:
        stated = given[n].get(IF_STATED) if isinstance(given[n].get(IF_STATED), dict) else {}
        hoped[n] = stated.get(CEILING, tops[n])
        facts += [f for f in stated.get("facts") or [] if isinstance(f, str) and f not in facts]
    if facts and all(_ceiling(v) for v in hoped.values()) and settles(hoped):
        return "hoped", facts
    return None


def building_values(values: dict) -> dict:
    """The building's values without any part measure's name: a part's measure comes from the part, never from a
    building value that happens to share its name (a part missing it is then missing it)."""
    every = all_measures()
    return {k: v for k, v in (values or {}).items() if k not in every}


def formula_names(rule: dict) -> set[str]:
    """Every measure name in the rule's applies_when, check and review_when (FormulaError if one can't be read)."""
    return set().union(*(formula.names(t) for t in [rule.get("applies_when"), rule.get("check")]
                         + [r.get("when") for r in rule.get("review_when", [])] if isinstance(t, str)))


def rule_result(rule_rows: list[dict]) -> str:
    """A per-part rule's one answer from its rows (or one rule's answers in two laws): fail if any row fails; else
    needs review if any does; else met as stated if any is (a flag's met_when: the architect's word, never kinder than
    what Gordium checked); else pass if any row passes; else (only not-applicable rows) not applicable. No rows, or an
    answer this doesn't know, is needs review: nothing checked never passes."""
    got = {r["outcome"] for r in rule_rows}
    for o in ("fail", "needs_review", "met_as_stated", "pass"):
        if o in got:
            return o
    return "not_applicable" if got == {"not_applicable"} else "needs_review"


def fails_whatever(rule: dict, values: dict, allowed: dict) -> list[str] | None:
    """The "fails whatever the missing number is" proof (decided 2026-10-21; rulebook.unknown_settings, the same
    proof the checker's zoning rows use) for one part: the measures the rule reads that weren't given (absent or
    None), if the part fails under every setting the proof tries; else None. A value given but unusable (NaN, below
    0, the wrong kind) isn't unknown: the row stays needs review. Only ever turns needs review into fail, never into
    pass (principle 4)."""
    from .rulebook import MEASURE_KINDS, unknown_settings
    unknown = sorted(n for n in formula_names(rule) if values.get(n) is None)
    settings = unknown_settings(rule, unknown, MEASURE_KINDS | measure_kinds(rule.get("for_each")))
    if settings and all(part_outcome(rule, {**values, **s}, allowed) == "fail" for s in settings):
        return unknown
    return None


# --- worked examples ------------------------------------------------------------------------------------------------
# A per-part rule's worked example is a small design: the building's measures (`given`), its parts (`parts`, as the
# checker is given them) and every row the rule must give (`rows`: {part: id, within: id, outcome}, a key left out
# where the row has none, as for a room's "no escape opening" row), with the rule's one answer (`expect`). Checked
# by parts.rows itself, so the examples prove the rows the checker will show. At least one example must show the
# rule's when_none: a row for nothing to check, whose answer is the rule's when_none.

def _fits(kind, value) -> bool:
    if kind == "boolean":
        return type(value) is bool
    if kind == "text":
        return type(value) is str
    return type(value) in (int, float) and value == value and abs(value) != float("inf") and value >= 0


def _example_shape(rule: dict, ex: dict) -> list[str]:
    """What is wrong with the shape of one per-part worked example (its `given` is checked by the rulebook)."""
    p, kinds = [], [k for k in (rule.get("for_each"), rule.get("within")) if isinstance(k, str)]
    given, want = ex.get("parts"), ex.get("rows")
    if not isinstance(given, dict):
        p.append("a rule for each part needs 'parts': the parts by kind, {kind: [{id, name, within, measures}]}")
    else:
        ids = []
        for kind, listed in given.items():
            if kind not in kinds:
                p.append(f"'parts' has {kind!r}, not a kind this rule reads ({kinds})")
                continue
            if not isinstance(listed, list):
                p.append(f"parts {kind}: must be a list")
                continue
            own = measure_kinds(kind)
            for n, part in enumerate(listed, 1):
                where = f"{_words(kind)} #{n}"
                if not isinstance(part, dict) or part.keys() - PART_ENTRY_FIELDS:
                    p.append(f"{where}: a part is a mapping of {sorted(PART_ENTRY_FIELDS)}")
                    continue
                if not (isinstance(part.get("id"), str) and part["id"].strip()):
                    p.append(f"{where}: needs an id")
                else:
                    ids.append(part["id"])
                p += [f"{where}: {k} must be text" for k in ("name", "within") if k in part and not isinstance(part[k], str)]
                measures = part.get("measures", {})
                if not isinstance(measures, dict):
                    p.append(f"{where}: measures must be a mapping")
                    continue
                p += [f"{where}: {m!r} isn't a measure of a {_words(kind)} (rule_format/parts.yaml)"
                      for m in sorted(measures.keys() - set(own), key=str)]
                p += [f"{where}: wrong kind of value for {m!r} (rule_format/parts.yaml units)"
                      for m in sorted(measures.keys() & set(own)) if not _fits(own[m], measures[m])]
        p += [f"two parts have the id {i!r}" for i in sorted({i for i in ids if ids.count(i) > 1})]
    if not (isinstance(want, list) and want):
        p.append("a rule for each part needs 'rows': every row it gives, [{part: id, within: id, outcome}]")
    else:
        for n, row in enumerate(want, 1):
            if not isinstance(row, dict) or row.keys() - ROW_FIELDS or row.get("outcome") not in OUTCOMES \
                    or any(k in row and not isinstance(row[k], str) for k in ("part", "within")):
                p.append(f"row {n}: {{part: id, within: id, outcome: one of {list(OUTCOMES)}}} (part and within "
                         "left out where the row has none)")
    return p


def _row_key(row: dict) -> tuple:
    return row["id"], (row.get("within") or {}).get("id"), row["outcome"]


def _shown(keys) -> str:
    return "; ".join(f"{o}" + (f" for {i}" if i else "") + (f" in {w}" if w else "") for i, w, o in keys) or "none"


def worked_example(rule: dict, ex: dict, allowed: dict):
    """What a worked example comes out as: a whole-building rule's outcome(); a per-part rule's one answer and its
    rows (each part's id, the id of the part it sits in, and its result). Two versions of a rule decide an example
    the same way only if these are equal (the drafter's test of whether a number decides anything)."""
    from .rulebook import outcome
    if not is_part_rule(rule):
        return outcome(rule, ex.get("given") or {}, allowed)
    got = rows(rule, ex.get("parts"), ex.get("given") or {}, allowed)
    return rule_result(got), tuple(sorted((_row_key(r) for r in got), key=repr))


def examples_problems(rule: dict, examples: list, allowed: dict, run: bool = True) -> list[str]:
    """Problems with a per-part rule's worked examples: each one's shape, then (run: the rule has no other problem)
    each one's rows and answer as parts.rows gives them, and at least one example showing the rule's when_none.
    With parts.yaml unreadable, nothing (validation already says so: the rule is refused, never a crash)."""
    try:
        registry()
    except (ValueError, OSError):
        return []
    p, shown_none, part_rows, measured_review = [], False, set(), False
    never = never_fails(rule)
    bare = {k: v for k, v in rule.items() if k != "review_when"}     # the check alone
    for n, ex in enumerate(examples, 1):
        shape = _example_shape(rule, ex) if isinstance(ex, dict) else ["must be a mapping"]
        p += [f"example {n}: {x}" for x in shape]
        if shape or not run or not isinstance(ex.get("given"), dict):
            continue
        got = rows(rule, ex["parts"], ex["given"], allowed)
        have = sorted((_row_key(r) for r in got), key=repr)
        want = sorted(((r.get("part"), r.get("within"), r["outcome"]) for r in ex["rows"]), key=repr)
        if have != want:
            p.append(f"example {n}: expected rows {_shown(want)}; got {_shown(have)}")
        elif (result := rule_result(got)) != ex.get("expect"):
            p.append(f"example {n}: expected {ex.get('expect')}, got {result}")
        else:
            shown_none |= any(r["none"] and r["outcome"] == rule.get("when_none") for r in got)
            part_rows |= {r["outcome"] for r in got if r["id"] is not None}
            # a never-failing rule's check is exercised only by a part that needs review because its check fails:
            # the check alone (no review_when) worked out false on the part's measures, never a review from a measure
            # missing or from another review_when while the check holds (review round 1)
            if never:
                given = {q.get("id"): q.get("measures") or {} for kind in (ex.get("parts") or {}).values()
                         for q in kind or [] if isinstance(q, dict)}
                measured_review |= any(r["outcome"] == "needs_review" and r["id"] in given and part_outcome(
                    bare, {**ex["given"], **given[r["id"]]}, allowed) == "fail" for r in got)
    # the check itself exercised: a part that passes it and a part that fails it (a "none" row fails whatever the
    # check says, so it can't stand in for a failing part: an always-true check would pass every real part)
    if run and not p and rule.get("kind") == "rule" and never:
        if not ("pass" in part_rows and measured_review):
            p.append("a rule for each part that never fails needs worked examples with a part that passes its check "
                     "and a part whose measures fail its check, and so needs review")
    elif run and not p and rule.get("kind") == "rule" and not {"pass", "fail"} <= part_rows:
        p.append("a rule for each part needs worked examples with a part that passes its check and a part that fails "
                 "it (a row for nothing to check doesn't exercise the check)")
    if run and not p and not shown_none:
        where = _words(rule["within"]) if rule.get("within") else "building"
        p.append(f"no worked example shows when_none ({rule.get('when_none')}): give one with a {where} that has no "
                 f"{_words(rule.get('for_each') or 'part')}, whose row is {rule.get('when_none')}")
    return p
