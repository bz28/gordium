"""Which of the Setup form's building facts can still settle a row of this check (the needs-review audit,
docs/audits/2026-11-29_needs_review_audit.md: for the four-unit apartment, many Setup yes/nos settle nothing, yet
the form asks every one). Plain code, no AI: the check's own formulas, evaluated again.

    settling(law, measured, values, allowed, block, interior, decide) -> set of facts

A building fact (code_scope.FACTS) the architect hasn't stated can settle a row where some rule of the law, its
`applies_when`, `met_when`, `check` or a `review_when`, evaluated with everything else the check knows (the building measures,
and each part's own measures for a rule over parts), comes out differently with the fact stated some way than with it
left unknown (three-valued: an unknown fact that no stating can change leaves the formula as it is), so that a row's
answer can change: a flag is a person's check whatever applies, so only its applies_when coming out false counts
(the row then doesn't apply), or its met_when coming out true (met as stated: PR #331's 907.2.9.1, whose manual fire
alarm system moved from its applies_when to its met_when); a rule's row counts where its answer, needs review with the fact blank, is another
with it stated (rule_format's own outcome). Every value of
the fact is tried (yes and no; each standpipe class, compliance method, alteration level; the core facts, groups,
stories and sprinkler system, are always asked and never tried), so a fact is never dropped because one answer
settles nothing.

Each fact is tried with the other blank facts left blank, and with every other blank yes/no answered no (the usual
answer, and the one a fact often needs beside it: assembly spaces settle Section 1030's flags only once fixed seating
is answered too).

A rule over parts is tried on each part drawn, with each part measure's kind as the check gives it
(rule_format.parts.measure_kinds): a fact only such a rule reads beside a part's measure (corridors within dwelling
units beside a corridor's width) is found as the check finds it. A fact the routes' own measuring reads
(MEASURED_FROM) is always asked.

A fact read by more than formulas is tried there too, and kept wherever that reading moves: the code choice
(code_scope.decide: which book governs), and the occupant loads (occupant_load.apply: the floor-area ceiling's facts,
the 1004.5.1 increase, the corridors other levels reach), measured again on a copy with the fact stated each way,
beside the facts as stated. The greatest story load (1007.1.2's flag) is measured only where the building states
occupant_load.GREATEST_FACTS no and not fixed seating yes, so its facts (GREATEST_FACTS here) are tried beside
the other blank facts answered no as well. So a fact is left out only where no answer to it changes a row's answer
(alone or beside the other blank facts answered no), the governing code or any occupant load (beside the facts as
stated), or the greatest story load (either way, for its own facts), and it shares no formula of a rule in review
with another blank fact (facts a row needs answered together are all asked).

Words only: what the Setup form asks. A fact left out is never read as answered; once stated, the form shows it
(a stated fact is never hidden), and the check reads it as before."""

import copy

from design_checker import code_scope, occupant_load
from rule_format import readings

# asked of every project whatever this check settles (the coordinator's core: who the building is, how high, how it
# is sprinklered, whether it is work on an existing building)
CORE = ("occupancy_groups", "stories_above_grade_plane", "sprinkler_system", "existing_building_work")
NOT_ASKED = ("facts_not_sent", "groups_confirmed")   # the host's own record, and the groups' confirmation (a stamp
                                                     # Setup writes on its own card): never a question
# each kind's answers, every one tried (code_scope._given's kinds)
ANSWERS = {
    "yes_no": (True, False),
    "sprinkler": code_scope.SPRINKLERS,
    "standpipe": code_scope.STANDPIPES,
    "smokeproof": (True, False),             # all or none (some but not all works into no measure: settles nothing)
    "construction_type": code_scope.CONSTRUCTION_TYPES,       # Chapters 5 and 6's B2: tried once a rule reads it
    "method": code_scope.METHODS,
    "level": code_scope.LEVELS,
    "count": (1, 2, 3, 4, 5, 6, 8, 12, 40),
}
# facts the occupant loads read beside the formulas (occupant_load.py: the ceiling's three, the increase, the corridors)
LOAD_FACTS = tuple(dict.fromkeys((*occupant_load.NO_FACTS, "occupant_load_increased", occupant_load.OTHER_LEVELS,
                                   "assembly_spaces",
                                   # and the greatest story load's (occupant_load.greatest_story_load, 1007.1.2's flag:
                                   # measured only where the building states these no and fixed seating isn't yes)
                                   *occupant_load.GREATEST_FACTS, "assembly_fixed_seating")))
# the greatest story load's own facts: it is measured only where occupant_load's are each stated no and fixed seating
# isn't stated yes, so one of them moves it only beside the others answered (tried in both worlds, as the formulas
# are: review of the merge train 2026-11-30)
GREATEST_FACTS = (*occupant_load.GREATEST_FACTS, "assembly_fixed_seating")
# facts the routes' own measuring reads (model_measurement/routes: which corridors are shared, which spaces exit
# straight outside), measured once per check: never left out (measuring the routes again per answer is too slow)
MEASURED_FROM = ("corridors_within_dwelling_units",)


def answers(kind: str) -> list:
    """Every answer a fact of `kind` takes (occupancy groups: each group alone, and two groups together)."""
    if kind == "groups":
        return [[g] for g in code_scope.GROUPS] + [["B", "R-2"], ["A-3", "B"], ["M", "R-2"], ["I-4", "B"]]
    return list(ANSWERS.get(kind, ()))


def candidates(stated: dict) -> list:
    """The facts the form may leave out: every building fact but the core, the host's own record and those stated."""
    return [f for f in code_scope.FACTS if f not in CORE and f not in NOT_ASKED and stated.get(f) is None]


def _formulas(rules) -> list:
    """(rule, formula text, its names) for every applies_when, met_when, check and review_when of the law's rules."""
    from rule_format.formula import FormulaError, names
    out = []
    for r in rules or []:
        if not isinstance(r, dict):
            continue
        texts = [r.get("applies_when"), r.get("met_when"), r.get("check")] + [w.get("when") for w in r.get("review_when") or []
                                                           if isinstance(w, dict)]
        for t in texts:
            if isinstance(t, str) and t.strip():
                try:
                    out.append((r, t, set(names(t))))
                except FormulaError:
                    continue
    return out


# the answers _value and _moves have worked out in this settling_detail (cleared at its start): a formula's value, or a
# rule's outcome, on the values of the names it reads alone, so the same rows over the same answers aren't worked out
# again for every fact and answer (Tables 504.3, 504.4 and 506.2's long formulas over every story: the check's time,
# B3's CI). Keys hold the formula's own text (or the rule's id, texts and part kind) with its names' values and kinds,
# never an object's id; the law's allowed values are the same through one settling_detail.
_SEEN: dict = {}


def _key(head, names, values) -> tuple | None:
    """A key for a worked answer: `head` and the value of each of `names` in `values`; None where a value can't be one."""
    try:
        # each value with its type: True == 1 == 1.0 as keys, never as answers (a yes/no and a count apart)
        got = (head, tuple((n, type(v).__name__, v) for n in sorted(names) for v in (values.get(n, _ABSENT),)))
        hash(got)
        return got
    except TypeError:
        return None


_ABSENT = ("absent",)


def _hashable(v):
    """A measure's kind as a key: a set of allowed words as a frozenset, anything else as it is."""
    return frozenset(v) if isinstance(v, (set, frozenset, list, tuple)) else v


def _value(text, values, kinds):
    used = _names_of(text)
    key = _key(("value", text, tuple((n, _hashable(kinds.get(n))) for n in sorted(used))), used, values)
    if key is not None and key in _SEEN:
        return _SEEN[key]
    got = _value_worked(text, values, kinds)
    if key is not None:
        _SEEN[key] = got
    return got


def _names_of(text) -> frozenset:
    from rule_format.formula import FormulaError, names
    try:
        return frozenset(names(text))
    except FormulaError:
        return frozenset()


def _value_worked(text, values, kinds):
    from rule_format.formula import EvaluationError, FormulaError, MissingMeasure, evaluate
    try:
        return bool(evaluate(text, values, kinds))
    except MissingMeasure:
        return None
    except (EvaluationError, FormulaError, ArithmeticError, TypeError, ValueError):
        return "unreadable"


def settling(law: dict, measured: dict | None, values: dict, allowed: dict, stated: dict, interior,
             decide=None) -> set:
    """The facts among candidates(stated) that can settle a row of `law` (the module's words). `values`: the law's
    values as the check reads them (egress._law_values); `stated`: the building facts as stated (the check's values
    under the description's building block); `decide`: (values, block) -> the governing code, or None."""
    return set(settling_where(law, measured, values, allowed, stated, interior, decide))


# where a fact can move more than one rule's row: the governing code, the occupant loads, the routes' own measuring
# (rows of any topic may move); a fact settling there is asked whatever topics are on
ANY = "*"


def settling_where(law: dict, measured: dict | None, values: dict, allowed: dict, stated: dict, interior,
                   decide=None) -> dict:
    """settling's facts, each with where it can settle a row: {fact: {rule id, ...}}, or ANY among them where it moves
    the governing code, an occupant load or the routes' own measuring (every rule may then move). The same facts as
    settling, found the same way; only, where settling stops at the first row a fact settles, this goes on through
    every rule, so the Revit pane can ask a fact under the topics (check sets) of the rows it settles
    (docs/decisions/2026-12-04_check_first_topics.md). Words only, as settling: a fact is never read as answered."""
    return {fact: d["alone"] | set(d["together"]) | ({ANY} if d["any"] else set())
            for fact, d in settling_detail(law, measured, values, allowed, stated, interior, decide).items()}


def settling_detail(law: dict, measured: dict | None, values: dict, allowed: dict, stated: dict, interior,
                    decide=None) -> dict:
    """settling_where's facts, each with how its rows settle: {fact: {"alone": {rule id, ...}, "together": {rule id:
    {other fact, ...}}, "any": bool}}. "alone": the rules an answer to the fact settles with every other blank fact
    left blank; "together": the rules it settles only beside other blank facts' answers (every other blank yes/no
    answered no, or facts sitting in one formula: _together), each with the other blank facts that rule reads (the
    ones its answer waits on beside this one; empty where none is named); "any": it moves the governing code, an
    occupant load or the routes' own measuring (every rule may move: never counted as a number of rules). The Revit
    Setup checklist counts a line by its "alone" rules and says the rest with the facts they wait on (eval
    2026-12-15, C6: Elevators said 22 rules where its answer alone settles 9). Words only: an order, never a verdict."""
    from rule_format.rulebook import _kinds
    kinds = _kinds(allowed)
    formulas = _formulas(law.get("rules"))
    parts = (measured or {}).get("parts") or {}
    base_code = decide(stated) if decide else None
    _SEEN.clear()                                         # one check's worked answers, never another's
    # a where-provided fact the lot's own facts show (a hotel use: a special use) is read as Yes, and one the model may
    # show, though it can't be read, settles nothing either way: neither is asked (review round 1)
    shown = set(code_scope.lot_shows(values)) | set(values.get(code_scope.FEATURE_UNREAD) or {})   # sure or may
    blank = [f for f in candidates(stated) if f not in shown]
    reads = _reads(formulas, blank)
    out = {}

    def entry(fact):
        return out.setdefault(fact, {"alone": set(), "together": {}, "any": False})

    def together(fact, rule):
        if rule == ANY:
            entry(fact)["any"] = True
        else:
            entry(fact)["together"].setdefault(rule, set()).update(reads.get(rule, set()) - {fact})
    for fact in blank:
        if fact in MEASURED_FROM:
            entry(fact)["any"] = True
            continue
        # two worlds for the other blank facts: left blank (what its answer settles alone), and every blank yes/no
        # answered no (a fact that settles a row only beside another's answer: assembly spaces beside fixed seating,
        # 1030's flags: settled together); where it settles is gathered from both
        others_no = {f: False for f in blank if f != fact and code_scope.FACTS[f] in ("yes_no", "smokeproof")}
        alone = _settles(fact, stated, True, law, measured, values, allowed, interior, decide, base_code,
                         formulas, parts, kinds)
        if ANY in alone:
            entry(fact)["any"] = True
            continue
        if alone:
            entry(fact)["alone"] |= alone
        for rule in _settles(fact, {**stated, **others_no}, False, law, measured, values, allowed, interior, decide,
                             base_code, formulas, parts, kinds) - alone:
            together(fact, rule)
    for fact, rules in _together(formulas, blank, values, allowed, parts, stated, interior).items():
        for rule in rules:
            if rule not in out.get(fact, {}).get("alone", ()):
                together(fact, rule)
    # a rule whose reading an answer overrules (its own, or another rule's that decides it) needs review whatever is
    # stated: no fact settles it (GOD-198 review round 4). Every such rule, whatever a `when` says: only ever a fact
    # fewer said to settle it
    over = readings.overruled_ids(law.get("rules") or [])
    for e in out.values():
        e["alone"] -= over
        for rule in over & set(e["together"]):
            del e["together"][rule]
    return out


def _reads(formulas, blank) -> dict:
    """{rule id: the blank facts its formulas read}, a derived measure read as its fact (code_scope.DERIVED)."""
    fact_of = {m: f for m, (f, _) in code_scope.DERIVED.items()}
    out = {}
    for rule, _, used in formulas:
        out.setdefault(_rule_id(rule), set()).update({fact_of.get(n, n) for n in used} & set(blank))
    return out


def _rule_id(rule) -> str:
    """A rule's id, or ANY for a rule with none (never placed under one topic: asked whatever is on)."""
    return rule.get("id") if isinstance(rule.get("id"), str) and rule.get("id") else ANY


def _together(formulas, blank, values, allowed, parts, stated=None, interior=None) -> dict:
    """The blank facts that sit together in a formula of a rule whose row is in review: two or more facts a row may
    need answered together (905.3's Group R-2 townhouses, every unit with its own means of egress; the Existing
    Building Code's work area method beside an alteration level or a change of occupancy), where some answers to them
    together settle it (every combination tried, up to 64), each asked, never one hidden because no single answer
    settles it. {fact: {the ids of the rules it settles together}}."""
    import itertools
    from rule_format.rulebook import _outcome
    fact_of = {m: f for m, (f, _) in code_scope.DERIVED.items()}
    mine = set(blank)
    out, seen = {}, set()

    def add(facts, rule):
        for f in facts:
            out.setdefault(f, set()).add(_rule_id(rule))
    for rule, _, used in formulas:
        if id(rule) in seen:
            continue
        seen.add(id(rule))
        names = set().union(*(u for r, _, u in formulas if r is rule))
        facts = {fact_of.get(n, n) for n in names} & mine
        if len(facts) < 2:
            continue
        kind = rule.get("for_each")
        whole = {k: v for k, v in rule.items() if k not in ("for_each", "within", "when_none")}
        try:                                         # each part measure's kind, as the check's part_outcome gives it
            from rule_format.parts import measure_kinds
            extra = measure_kinds(kind) if isinstance(kind, str) else None
        except (KeyError, ValueError, OSError):
            extra = None
        contexts = [{}] if not isinstance(kind, str) else \
            [p["measures"] for p in parts.get(kind) or [] if isinstance(p, dict) and isinstance(p.get("measures"), dict)]
        here = [own for own in contexts if _outcome(whole, {**values, **own}, allowed or {}, extra) == "needs_review"]
        if not here:
            continue
        order = sorted(facts)
        combos = list(itertools.product(*[answers(code_scope.FACTS[f]) for f in order]))
        if len(combos) > 64:
            add(facts, rule)                             # too many to try: asked, never hidden
            continue
        base = {k: v for k, v in values.items() if k not in code_scope.DERIVED}
        for combo in combos:
            alt = {**base, **code_scope.building_measures({**(stated or {}), **dict(zip(order, combo))}, interior)}
            if any(_outcome(whole, {**alt, **own}, allowed or {}, extra) != "needs_review" for own in here):
                add(facts, rule)
                break
    return out


def _settles(fact, world, as_stated, law, measured, values, allowed, interior, decide, base_code, formulas, parts,
             kinds) -> set:
    """Where some answer to `fact` settles a row in `world` (the stated facts, or them with other blank facts
    answered): ANY where the code choice or the occupant loads move (only where the world is what is stated; the
    greatest story load in either world, for its own facts), else the ids of the rules whose row in review some answer
    settles (_moves); empty where none does."""
    stated_measures = code_scope.building_measures(world, interior)
    here = dict(values)
    if not as_stated:                                    # the law's values with the world's answers worked in
        here = {k: v for k, v in values.items() if k not in code_scope.DERIVED}
        here.update(stated_measures)
    found = set()
    for answer in answers(code_scope.FACTS[fact]):
        alt_facts = {**world, fact: answer}
        alt = code_scope.building_measures(alt_facts, interior)
        changed = {k for k in set(stated_measures) | set(alt) if stated_measures.get(k) != alt.get(k)}
        if as_stated and decide and decide(alt_facts) != base_code:
            return {ANY}
        if as_stated and fact in LOAD_FACTS and _loads_move(measured, interior, world, alt_facts):
            return {ANY}
        if not as_stated and fact in GREATEST_FACTS and _loads_move(measured, interior, world, alt_facts,
                                                                     greatest_only=True):
            return {ANY}
        if not changed:
            continue
        alt_values = {k: v for k, v in here.items() if k not in changed}
        alt_values.update({k: alt[k] for k in changed if k in alt})
        found |= _moves(formulas, changed, here, alt_values, parts, kinds, allowed)
    return found


def _moves(formulas, changed, values, alt_values, parts, kinds, allowed=None) -> set:
    """The ids of the rules reading any of `changed` a row of which alt_values settle where values leave it in
    review: the rule's answer for the building, or for any part of its rule's kind (its own measures beside the
    building's), needs review with the fact unknown and is another answer with it stated (doesn't apply, complies,
    doesn't comply: rule_format.rulebook._outcome, as the check works it out). A part whose measure the rule reads is
    given as readings (decided over every combination of them) is taken as settled wherever a formula of the rule
    comes out otherwise: never left out for want of the combinations. Empty where none is."""
    from rule_format.parts import measure_kinds
    from rule_format.rulebook import _kinds, _outcome
    seen, out = set(), set()
    for rule, _, used in formulas:
        if id(rule) in seen or not used & changed:
            continue
        seen.add(id(rule))
        names = set().union(*(u for r, _, u in formulas if r is rule))
        texts = [t for r, t, _ in formulas if r is rule]
        kind = rule.get("for_each")
        whole = {k: v for k, v in rule.items() if k not in ("for_each", "within", "when_none")}
        parts_here = [{}] if not isinstance(kind, str) else [p for p in parts.get(kind) or [] if isinstance(p, dict)]
        try:                                         # each part measure's kind, as the check's part_outcome gives it
            extra = measure_kinds(kind) if isinstance(kind, str) else None
        except (KeyError, ValueError, OSError):
            extra = None
        here_kinds = _kinds(allowed or {}, extra) if extra else kinds
        for part in parts_here:
            own = part.get("measures") if isinstance(part.get("measures"), dict) else {}
            if names & set(part.get("readings") or {}):
                if any(_value(t, {**values, **own}, here_kinds) != _value(t, {**alt_values, **own}, here_kinds)
                       for t in texts):
                    out.add(_rule_id(rule))
                    break
                continue
            if _worked_outcome(whole, names, {**values, **own}, allowed or {}, extra) == "needs_review" and \
                    _worked_outcome(whole, names, {**alt_values, **own}, allowed or {}, extra) != "needs_review":
                out.add(_rule_id(rule))
                break
    return out


def _worked_outcome(rule, names, values, allowed, extra):
    """rulebook._outcome(rule, values, allowed, extra), worked out once per this check for the same rule (its id and
    formulas) and the same values of the names its formulas read (_SEEN)."""
    from rule_format.rulebook import _outcome
    texts = tuple(str(rule.get(k)) for k in ("applies_when", "check", "met_when")) + \
        tuple(str(w.get("when")) for w in rule.get("review_when") or [] if isinstance(w, dict))
    key = _key(("outcome", rule.get("id"), texts, rule.get("kind"), rule.get("for_each")), names, values)
    if key is not None and key in _SEEN:
        return _SEEN[key]
    got = _outcome(rule, values, allowed, extra)
    if key is not None:
        _SEEN[key] = got
    return got


def _loads_move(measured, interior, stated, alt_facts, greatest_only=False) -> bool:
    """Whether the occupant loads come out otherwise with the fact stated (occupant_load.apply on copies of the routes'
    parts, as the check runs it: the description's block, and every stated fact), or the most occupants any story can
    hold (occupant_load.greatest_story_load over the routes' level facts, as egress._measured works it out);
    `greatest_only`: that measure alone (the world with the other blank facts answered no)."""
    raw = (measured or {}).get("routes_parts")
    factors = (measured or {}).get("load_factors")
    if raw is None or factors is None or not isinstance(interior, dict):
        return True                                  # not known: never left out on it
    block = interior.get("building") if isinstance(interior.get("building"), dict) else {}
    from model_measurement.routes import outdoor
    rooms = outdoor.indoors(interior)[0]         # as the check runs the loads: an outdoor room holds none (PR #340)

    def run(facts):
        parts = copy.deepcopy(raw)
        mine = {**block, **{k: v for k, v in facts.items() if k in occupant_load.NO_FACTS + LOAD_FACTS}}
        occupant_load.apply(parts, rooms, factors, mine, facts)
        most = occupant_load.greatest_story_load(parts, (measured or {}).get("building"), facts)
        if greatest_only:
            return most["measures"]
        return {k: [(p.get("id"), p.get("measures"), p.get("readings"), p.get("bounds"))
                    for p in parts.get(k) or []] for k in ("story", "space", "corridor")} | {
            "greatest": most["measures"]}

    return run(stated) != run(alt_facts)
