"""Check the rules for each part (bedrooms, escape openings, stairs): one row per part, named, as panel items.

Plain code, no AI. Each part's result is rule_format.parts.rows' (the same outcome() as every zoning rule); this
module names each row for the architect ("Bedroom 2 › Window 5: net clear area 5.1 sq ft, needs ≥ 5.7 sq ft"), gives
each rule its one answer (parts.rule_result), and turns the rows into panel items whose overall answer is
present.state's, the same as the zoning rows'. Design: docs/decisions/2026-11-12_rules_for_each_part.md.
"""

import ast

from rule_format import figures, formula, parts
from rule_format import readings as shown_readings
from rule_format.formula import names as formula_names
from rule_format.parts import part_outcome
from rule_format.rulebook import MET, _kinds

from design_checker import code_scope, present
from model_measurement.interior import KINDS as INTERIOR_KINDS
from model_measurement.interior import has_none as has_none_words
from model_measurement.interior.stops import STOPS

STATUS = {"pass": present.COMPLIES, "fail": present.FAILS, "needs_review": present.REVIEW, MET: present.MET}
UNIT_WORDS = {"sf": "sq ft", "count": "", "yes_no": "", "text": ""}
SIGNS = {ast.GtE: "≥", ast.Gt: ">", ast.LtE: "≤", ast.Lt: "<"}
MIRROR = {ast.GtE: ast.LtE, ast.Gt: ast.Lt, ast.LtE: ast.GtE, ast.Lt: ast.Gt}
INTERIOR_NOT_STARTED = "interior.not_started"
INTERIOR_NOT_STARTED_WHY = "the interior isn't checked yet (bedrooms, escape openings, stairs, exit doors): " \
                           "start the interior to check them"


def part_rules(rules: list[dict]) -> list[dict]:
    """The rules for each part in a rulebook (for_each)."""
    return [r for r in rules if parts.is_part_rule(r)]


def check_parts(rules: list[dict], given, values: dict, allowed: dict, has_none: dict | None = None,
                refused: dict | None = None, section_of=None, unused: dict | None = None) -> dict:
    """Every per-part rule's rows, each rule's one answer, and the panel items.

    given: the parts read, {kind: [part, …]} (parts.rows), or None when the interior isn't being checked at all
    (the architect hasn't started it): then no part is checked and one counted item says so, so the design is never
    shown as complying with rules nobody checked (needs review: principle 4). values: the building's measures.
    has_none: what the interior description says the house has none of ({kind: {"source", "words", "parts"}},
    model_measurement.interior's): each row it makes not applicable says so, with its source, and `set_aside` lists
    them by claim ({kind: [rule key, …]}) for the panel to show (egress.py). refused: the kinds whose "none" the
    measuring refused ({kind: why}): their rows say so, never that the kind wasn't sent. unused: the part kinds whose
    "has none" statement isn't used ({part kind: why}, model_measurement.interior's `has_none_unused`: held back by
    the host, or refused by the measuring; GOD-223): a row of such a kind not read says so, and why. Words only: its
    status, and whose it is to settle (unsettled), are as without it. A held tick's why may be the architect's to
    fix (a link to load) or Gordium's limit (a ramp drawn, which Gordium doesn't read yet): which is the blockers'
    own (docs/decisions/2026-12-17_blockers.md), so it is never moved on the words alone."""
    # another rule's reading that an answer overrules, on the rows it decides (GOD-198; its own rule's rows: parts.rows)
    crossed = shown_readings.overruled_on(rules, section_of)
    rules = part_rules(rules)
    unused = unused if isinstance(unused, dict) else {}
    if given is None:
        items = [_item(INTERIOR_NOT_STARTED, None, "Interior", present.REVIEW, INTERIOR_NOT_STARTED_WHY)] \
            if rules else []
        return {"rows": [], "results": {_key(r, n): "needs_review" for n, r in enumerate(rules, 1)}, "items": items,
                "set_aside": {}}
    stated = _stated(given)
    more = _more(given)
    given, why_not = cautious(given)
    home = _homes(given)
    claims = has_none if isinstance(has_none, dict) else {}
    out, results, open_, set_aside = [], {}, {}, {k: [] for k in claims}
    panel = {}                   # what the results panel needs beyond the words (panel_data): words and data only
    for n, rule in enumerate(rules, 1):
        got = parts.rows(rule, given, values, allowed)
        _groups_reached(rule, got, given, values, allowed)
        for row in got:
            if not row.get("within") and row["id"] is not None:   # a window checked on its own: its room named too
                row["home"] = home.get((row["part"], row["id"]))
            if not row.get("overruled") and (why := shown_readings.overrules(
                    crossed.get(rule.get("id")), {**parts.building_values(values), **(row.get("values") or {})},
                    _kinds(allowed, parts.measure_kinds(rule.get("for_each"))))):     # the part's measures too
                row.update(outcome="needs_review", reason=why, overruled=True)
            if row.get("overruled"):     # an answer overrules a reading it rests on: its words, nothing to enter
                row["line"] = f"{label(row)}: {row['reason']}"
                open_[id(row)] = {"gordium": None, "measures": [], "gaps": [], "inputs": [], "notes": [row["reason"]],
                                  "decide": True}
                from design_checker import panel_data
                panel[id(row)] = {"sources": panel_data.sources(rule)}    # its law's quotes, as every row's
                continue
            claim = _claim_of(rule, row, given, claims, stated, values, allowed)
            if claim is None and row["outcome"] == "pass" and (doubt := _reading_read(rule, row, claims, stated)):
                # a pass that reads a measure resting on a reading still to confirm: never a pass on it
                row["outcome"] = "needs_review"
                row["reason"] = (f"complies only if this reading is confirmed: {claims[doubt]['words']} "
                                 f"({claims[doubt]['source']})")
                row["has_none"] = doubt
            elif claim is not None:
                row["reason"] = ("not applicable if confirmed: " if claims[claim].get("reading") is True else
                                 "not applicable: ") + f"{claims[claim]['words']} ({claims[claim]['source']})"
                row["has_none"] = claim
                if _key(rule, n) not in set_aside[claim]:
                    set_aside[claim].append(_key(rule, n))
            _met(rule, row, values, allowed)
            # what no answer can change the row by, worked out once, so its line, its grouped title and its cards
            # name the same facts (panel_data.worked_out); never a crash: a problem asks every fact, as before
            worked = _worked(rule, row, given, values, allowed)
            open_[id(row)] = unsettled(row, rule, given, values, allowed, why_not.get((row["part"], row["id"])),
                                       more.get((row["part"], row["id"])), refused, worked)
            if said := _unused_reason(row, rule, given, unused):
                row["reason"] = said         # words only: "the ramps aren't read yet; the "no ramps" statement ..."
            if (open_[id(row)] or {}).get("gordium") in (NOT_READ, NOT_MEASURED):
                worked = NOT_WORKED          # Gordium's gap: its card names every measure it doesn't read yet
            row["line"] = line(row, rule, values, allowed, why_not.get((row["part"], row["id"])), worked)
            panel[id(row)] = _panel(rule, row, open_[id(row)], given, values, allowed, more, why_not, worked)
            if row.get("groups_reached"):            # two or more groups: only what can take it out of review
                before = row["reason"]
                _only_whats_open(row, panel[id(row)], values, rule)
                if row["reason"] != before:
                    row["line"] = line(row, rule, values, allowed, why_not.get((row["part"], row["id"])), worked)
                    kept = [m for m in row.get("groups_waits") or []
                            if any(c.get("measure") == m for c in panel[id(row)].get("causes") or [])]
                    open_[id(row)] = {"gordium": None, "measures": [_words(rule, m) for m in kept], "gaps": [],
                                      "inputs": [], "notes": [row["reason"]], "decide": not kept}
            elif row.get("groups_fail"):             # its figures are each group's, said in its reason: none worked
                panel[id(row)] = {k: v for k, v in panel[id(row)].items() if k in ("sources", "causes")}
        out += got
        key = _key(rule, n)          # two rules with one id (never validated so): one answer from both, never kinder
        results[key] = parts.rule_result(got + [{"outcome": results[key]}] if key in results else got)
    items, ids = [], set()
    for r in out:
        if r["outcome"] in STATUS:
            items.append(_item(_row_id(r, ids), r["rule"], label(r), STATUS[r["outcome"]], r["line"], r))
            items[-1]["element"] = items[-1]["name"]     # the part, as named: its line in the grouped results
            if open_.get(id(r)):     # why it needs review, for grouping the panel's lines (words only: never a status)
                items[-1]["open"] = open_[id(r)]
            got = panel.get(id(r)) or {}
            items[-1].update({k: v for k, v in got.items() if k != "sources"})
            items[-1]["detail"]["sources"] = got.get("sources") or []
    return {"rows": out, "results": results, "items": items, "set_aside": set_aside}


def _groups_reached(rule: dict, got: list[dict], given, values: dict, allowed: dict) -> None:
    """In a building of two or more groups, a row not applicable only for want of its rule's group: needs review, a
    person's check naming the groups it reaches (set_aside.py), never "not applicable". Each stated group is tried
    as the building's one group (the same parts, so the same rows in the same order): a row not applicable as the
    building is ("mixed") that isn't for some stated group is reached by that group. A row set aside whatever the
    group (no parts of its kind, a part's own measure) stays as it is. Never a pass: a row moved is needs review."""
    from design_checker import set_aside
    groups = set_aside.stated_groups(values)
    when = rule.get("applies_when")
    if not groups or not isinstance(when, str) or not any(r["outcome"] == "not_applicable" for r in got):
        return
    try:
        if set_aside.GROUP not in formula.names(when):
            return
    except formula.FormulaError:
        return
    reached, alts, lined_up = {}, {}, True
    for g in groups:
        here = {**values, set_aside.GROUP: g}
        alt = parts.rows(rule, given, here, allowed)
        same = len(alt) == len(got) and all((a["part"], a["id"], a.get("within")) == (r["part"], r["id"], r.get("within"))
                                            for a, r in zip(alt, got))
        lined_up = lined_up and same
        for n, row in enumerate(got):
            if row["outcome"] == "not_applicable" and (not same or alt[n]["outcome"] != "not_applicable"):
                reached.setdefault(n, []).append(g)       # (rows that don't line up: every one reached, never kinder)
            if same:
                alts.setdefault(n, []).append((g, alt[n], here))
    for n, groups_here in reached.items():
        row = got[n]
        mine = alts.get(n) or []
        # a fail under every stated group, the rows lined up: certain (each portion follows its own group's
        # requirements, 508; a means of egress serving several occupancies the more stringent of all, 1004.4). Never
        # a pass: requirements can add up across groups, so a pass under each stays a person's check
        if lined_up and len(mine) == len(groups) and all(a["outcome"] == "fail" for _, a, _ in mine):
            g0, first, _ = mine[0]
            # each group's own line, as a building of that group alone says it; groups whose lines are the same said
            # together, once ("as Groups A-2 and B: …"), and all alike said once with no group named
            texts = {}
            for g, a, v in mine:
                texts.setdefault(_line(a, rule, v, allowed).removeprefix(label(a) + ": "), []).append(g)
            each = next(iter(texts)) if len(texts) == 1 else "; ".join(
                f"as {set_aside.groups_words(gs, 'and')}: {t}" for t, gs in texts.items())
            row.update(outcome="fail", values=first.get("values") or {}, unknown=first.get("unknown") or [],
                       reason=set_aside.FAILS_EVERY_GROUP.format(groups=set_aside._joined(groups), each=each),
                       groups_fail=list(groups), **_readings_of(a for _, a, _ in mine))
            continue
        row["outcome"] = "needs_review"
        row["reason"] = set_aside.reached_why(values, groups_here)
        row["groups_reached"] = groups_here
        # the reading its figures stand on, as the reaching groups' own rows say it (merge train 9, skeptic B)
        row.update(_readings_of(a for g, a, _ in mine if g in groups_here))
        waits = _applies_waits_on(rule, values, groups_here, allowed)
        if waits:
            row["groups_waits"] = waits


READINGS = ("confirm", "architect_stated", "rests_on")   # what a row's figures stand on, said beside its line (line)


def _readings_of(rows) -> dict:
    """The readings and statements the given per-group rows' figures stand on (parts.rows: `confirm`,
    `architect_stated`, `rests_on`), each said once, in order: a row moved by two or more groups keeps them, so a
    fail under every group that stands on a reading still says so beside its line, never reads as certain on its own
    (merge train 9, skeptic B: a room served through another room, Gordium's reading)."""
    out = {}
    rows = list(rows)
    for a in rows:
        for key in READINGS:
            for c in a.get(key) or []:
                if c not in out.setdefault(key, []):
                    out[key].append(c)
    # a group's pass that stands on a reading is needs review with its readings joined by "; " in its reason, not in
    # `confirm` (parts.rows): kept too (round 2, the cold review). A reading's own words may hold "; " too
    # (floor.READING, discharge_level.LOBBY_SHARED), so the joined text is taken apart only into readings already
    # said; what is left between them is kept whole, each piece once (round 4; round 5: a reading never said twice)
    for a in rows:
        reason = a.get("reason") if a.get("outcome") == "needs_review" else None
        lead = next((p for p in parts.READING_REASONS if isinstance(reason, str) and reason.startswith(p)), None)
        if lead is not None:
            said = out.setdefault("confirm", [])
            for c in parts.not_yet_said(reason[len(lead):], said):
                if c not in said:
                    said.append(c)
    return {k: v for k, v in out.items() if v}


ON_A_READING = parts.ON_A_READING                  # parts.rows' words for a pass on a reading


def _applies_waits_on(rule: dict, values: dict, groups: list, allowed: dict) -> list[str]:
    """The building facts not stated that a rule's applies_when waits on for one of the groups reaching it (Table
    1006.3.4(1)'s R-2 dwelling units row, Group R-2 beside A-2: whether the R-2 units are sleeping units): stating
    one may set the rule aside there, so its card stays on the moved row (_only_whats_open; review round 2)."""
    from design_checker import set_aside
    from rule_format.formula import EvaluationError, MissingMeasure
    from rule_format.rulebook import _kinds
    when = rule.get("applies_when")
    own = set(parts.measure_kinds(rule.get("for_each")))
    kinds = _kinds(allowed or {}, parts.measure_kinds(rule.get("for_each")))
    out = []
    for g in groups:
        here = {**parts.building_values(values), set_aside.GROUP: g}
        try:
            formula.evaluate(when, here, kinds)
            continue
        except MissingMeasure:
            pass
        except (EvaluationError, formula.FormulaError, ArithmeticError):
            continue
        out += [n for n in sorted(formula.names(when)) if n not in own and here.get(n) is None and n not in out]
    return out


# the cards a row moved to review by two or more groups drops where no answer to them can take it out of review (a
# stated group the rule isn't for: only the groups can); their words stay in its reason, after this
ALSO_NEEDS = ". Once that is decided, it also needs: {what}"
DROPPED_KINDS = ("mark", "fix_model", "measure_by_hand")


def _wait_card(rule: dict, m: str, values: dict) -> dict:
    """The card for a fact a rule's applies_when waits on for a reaching group (_only_whats_open): the fact the
    architect states for the project, but a stated NFPA 13R system's count (sprinklered_903_3_1_2), which waits on
    903.3.1.2's limits: their own fact's card, or a person's check where no fact settles it, as panel_data asks it
    on every other row (Table 506.2's S13R columns read it in applies_when: B3 part 2), never "not stated"."""
    if m == "sprinklered_903_3_1_2" and values.get("nfpa_13r_stated") is True:
        from design_checker import code_scope
        field = code_scope.field_of(m, values)
        if field:
            return {"kind": "mark", "key": f"fact:{m}", "elements": [], "measure": m, "field": field,
                    "words": _13r_words(values)}
        return {"kind": "decide", "key": f"decide:{m}", "words": _13r_words(values), "elements": []}
    return {"kind": "mark", "key": f"fact:{m}", "words": f"{_words(rule, m)}: not stated for the project",
            "elements": [], "measure": m, "field": f"facts.{m}"}


def _only_whats_open(row: dict, panel: dict, values: dict, rule: dict) -> None:
    """A row moved to review by two or more groups (_groups_reached) that some stated group isn't reached by: only the
    groups, or a fact the rule's applies_when waits on for a group reaching it (`groups_waits`: stated, it may set the
    rule aside there), can take it out of review. So its other cards for facts, the model or a figure by hand are
    dropped (panel_data.worked_out's rule: a card asks only what can change its row), their words kept in its reason,
    and its person's check card (the reason's) kept, its words the new reason. A row every stated group reaches keeps
    its cards: their answers may show it fails under each (a fail, _groups_reached)."""
    from design_checker import set_aside
    if not row.get("groups_reached") or set(row["groups_reached"]) == set(set_aside.stated_groups(values) or []):
        return
    causes = panel.get("causes") or []
    waits = list(row.get("groups_waits") or [])
    dropped = [c for c in causes if c.get("kind") in DROPPED_KINDS and c.get("measure") not in waits]
    # each fact the rule's applies_when waits on for a reaching group: its card, as that group alone would ask it (the
    # building's row, worked out on two or more groups, sets the rule aside whatever it is, so never asks it)
    asked = [_wait_card(rule, m, values) for m in waits if not any(c.get("measure") == m for c in causes)]
    causes = causes + asked
    if not dropped:
        panel["causes"] = causes
        return
    old = row["reason"]
    row["reason"] = old + ALSO_NEEDS.format(what="; ".join(dict.fromkeys(str(c.get("words") or "") for c in dropped)))
    kept = []
    for c in causes:
        if c in dropped:
            continue
        if c.get("words") == old:
            c = {**c, "key": f"reason:{row['reason']}", "words": row["reason"],
                 "elements": list(dict.fromkeys([*(c.get("elements") or []),
                                                 *(e for d in dropped for e in d.get("elements") or [])]))}
        kept.append(c)
    panel["causes"] = kept


def _met(rule: dict, row: dict, values: dict, allowed: dict) -> None:
    """A part's pass that rests only on what the architect states: met as stated, quoting the statement, never
    "complies" ("Complies" means Gordium checked it from the model; docs/decisions/2026-11-30_met_as_stated.md). It
    does where the rule's check holds on the stated facts alone (code_scope.STATED: the sprinkler system, a standpipe
    class, a voice/alarm system, the groups...), every measured value and every other fact left unknown (three-valued:
    true whatever they are). A pass that needs anything measured stays a pass, and so does one that holds without a
    provided fact (code_scope.PROVIDED: a system, a feature, a rating the architect says the building has): one the
    model proves on its own, or one a classification (what kind of building it is) settles. Only a pass is relabelled, and only with its
    statement: one that can't be quoted stays as it was, so nothing moves between needs review and settled."""
    if row["outcome"] != "pass" or rule.get("kind") != "rule" or not isinstance(rule.get("check"), str):
        return
    from rule_format.formula import EvaluationError, FormulaError, MissingMeasure, evaluate
    from rule_format.rulebook import _kinds
    building = parts.building_values(values or {})
    stated = {k: v for k, v in building.items() if k in code_scope.STATED}
    try:
        alone = evaluate(rule["check"], stated, _kinds(allowed or {}, parts.measure_kinds(rule.get("for_each"))))
    except (MissingMeasure, EvaluationError, FormulaError, ArithmeticError):
        return
    if alone is not True:
        return
    # a pass that holds without what the architect says is provided (the part's measured values, the facts not
    # stated, and what kind of building it is: its groups) is Gordium's own, "complies": the model proves it (review
    # round 2), or a classification settles it, which decides whether a rule reaches the building and never meets it
    # (1010.2.8's panic hardware isn't asked of Group R-2: the code's own words; the coordinator, 2026-11-30)
    measured = {**{k: v for k, v in building.items() if k not in code_scope.PROVIDED}, **(row.get("values") or {})}
    try:
        if evaluate(rule["check"], measured, _kinds(allowed or {}, parts.measure_kinds(rule.get("for_each")))) is True:
            return
    except (MissingMeasure, EvaluationError, FormulaError, ArithmeticError):
        pass
    said =code_scope.stated_words(formula_names(rule["check"]) & code_scope.STATED, building)
    if said:
        row["outcome"] = MET
        row["reason"] = present.MET_WHY.format(stated="; ".join(said))


NOT_WORKED = (frozenset(), (), None)     # panel_data.NOT_WORKED: nothing worked out, every fact asked


def _worked(rule, row, given, values, allowed) -> tuple:
    """panel_data.worked_out for a row, or NOT_WORKED (never a crash: a problem working it out asks every fact the
    row reads, as before, never fewer)."""
    from design_checker import panel_data
    try:
        part = _part(given, row["part"], row["id"]) if isinstance(given, dict) else None
        got = panel_data.worked_out(rule, row, part, values, allowed)
        return got if isinstance(got, tuple) and len(got) == 3 else NOT_WORKED
    except Exception:
        return NOT_WORKED


def _hidden(worked) -> tuple:
    """(the measures left unasked, the reviews that hold whatever they are) of a worked_out answer: none where
    nothing was worked out."""
    if not worked or worked[2] is None:
        return frozenset(), ()
    return frozenset(worked[0]), tuple(worked[1])


def _panel(rule, row, open_, given, values, allowed, more, why_not, worked=None) -> dict:
    """A row's causes, how far off and limit as a length, and its rule's sources (panel_data): never a status, never
    a crash (a problem here leaves the row as it was, its words whole)."""
    from design_checker import panel_data
    key = (row["part"], row["id"])
    part = _part(given, row["part"], row["id"]) if isinstance(given, dict) else None
    out = {"sources": panel_data.sources(rule)}
    try:
        cs = panel_data.causes(rule, row, open_, part, more.get(key), why_not.get(key), values, allowed, GORDIUM_GAPS,
                               worked)
        if cs:
            out["causes"] = cs
    except Exception:
        if row.get("outcome") == "needs_review":
            out["causes"] = [{"kind": panel_data.DECIDE, "key": f"reason:{row.get('reason') or rule.get('id')}",
                              "words": row.get("reason") or "needs review", "elements": []}]
    try:
        out.update(panel_data.figures(rule, row, part, values, allowed, more.get(key)))
    except Exception:
        pass
    return out


def _stated(given) -> dict:
    """{(kind, part id): {measure: the claim that gave it}}: the measures a part has from what the description says
    the house has none of (model_measurement.interior gives them in the part's `stated`)."""
    out = {}
    for kind, listed in (given.items() if isinstance(given, dict) else []):
        for part in listed if isinstance(listed, list) else []:
            if isinstance(part, dict) and isinstance(part.get("stated"), dict) and isinstance(part.get("id"), str):
                out[(kind, part["id"])] = part["stated"]
    return out


def _reading_read(rule: dict, row: dict, claims: dict, stated: dict) -> str | None:
    """The reading claim (one marked `reading: true`) that gave a measure this rule reads anywhere (applies_when,
    check, review_when) on this row's part, or None."""
    gave = stated.get((rule.get("for_each"), row["id"])) or {}
    try:
        names = parts.formula_names(rule)
    except formula.FormulaError:
        return None
    hit = [gave[m] for m in sorted(names) if m in gave and claims.get(gave[m], {}).get("reading") is True]
    return hit[0] if hit else None


def _part(given: dict, kind, part_id):
    return next((p for p in given.get(kind) or [] if isinstance(p, dict) and p.get("id") == part_id), None)


def _claim_of(rule: dict, row: dict, given: dict, claims: dict, stated: dict, values: dict | None = None,
              allowed: dict | None = None) -> str | None:
    """The claim ("the house has no ramps") that makes this row not applicable, or None. Only a row that is not
    applicable, and only for the reason the claim gives: the rule's "none" row for a kind the claim empties (a
    ramp rule, no ramps; the row for no part a rule's parts sit within: no habitable attics), or a part whose
    applies_when reads a measure the claim gave it (no patio covers, so no window opens into one)."""
    if row["outcome"] != "not_applicable" or not claims:
        return None
    emptied = {k: c for c, claim in claims.items() for k in claim.get("parts") or []}
    kind, parent = rule.get("for_each"), rule.get("within")
    if row.get("none") and kind in emptied and given.get(kind) == []:
        return emptied[kind]
    if row["id"] is None and not row.get("within") and parent in emptied and given.get(parent) == []:
        return emptied[parent]
    gave = stated.get((kind, row["id"])) or {}
    if gave and isinstance(rule.get("applies_when"), str):
        try:
            names = formula.names(rule["applies_when"])
        except formula.FormulaError:
            return None
        hit = [m for m in sorted(names) if m in gave and gave[m] in claims]
        part = _part(given, kind, row["id"])
        if not hit or part is None:
            return None
        # only where the claim decides it: without the claim's measures, the row would not be not applicable (a
        # spiral stair is not applicable to R318.7.1 whatever a loft claim says)
        own = set(parts.measure_kinds(kind))
        mine = {m: v for m, v in (part.get("measures") or {}).items() if m in own and m not in hit}
        without = part_outcome(rule, {**parts.building_values(values or {}), **mine}, allowed or {})
        return gave[hit[0]] if without != "not_applicable" else None
    return None


# the measuring's own words for a measure Gordium doesn't give the rules yet (model_measurement.interior.stops):
# a measure stopped with one of these is Gordium's gap, never something the architect left out
GORDIUM_GAPS = (STOPS["not_measured_yet"], STOPS["in_more_not_rules"])
# the measuring's words for a measure that isn't asked of this part at all (a window is no door: whether it is a
# side-hinged or sliding door is asked only of a door): neither Gordium's gap nor a fact found about the part, so it
# never keeps the part's other rules with the architect (unsettled's `found`)
NOT_ASKED = (STOPS["not_a_door"],)
# the part kinds the interior description can give, and its list for each (model_measurement.interior.KINDS): one
# left out is the drawing's to give; any other kind (handrails, ramps…) Gordium has no way to read yet
READ_KINDS = {kind: spec[0] for kind, spec in INTERIOR_KINDS.items()}
NOT_READ, NOT_MEASURED = "not_read", "not_measured"


def _unread(rule: dict, given) -> list[str]:
    """The part kinds this rule needs that weren't read at all (a list left out of the description): parts.rows'
    own test (`_read` gives None)."""
    kinds = [rule.get("for_each"), rule.get("within")]
    return [k for k in kinds if isinstance(k, str) and
            not isinstance(given.get(k) if isinstance(given, dict) else None, list)]


# a part kind the rules name that the measuring measures under another kind: the rules' open sides are the
# description's guards (model_measurement.interior measures each guard's height and openings)
STAND_INS = {"open_side": "guard"}
# a stand-in's measures the measuring says it doesn't measure yet (a stair guard's openings): Gordium's to measure,
# listed as "not read yet", never as something the architect can fix (the row stays to review: words only)
STAND_IN_GAPS = GORDIUM_GAPS + (STOPS["stair_guard_openings"], STOPS["guard_opening_shape"])


def _stand_ins(rule: dict, unread: list, given, allowed: dict) -> dict | None:
    """When a kind this rule needs isn't read but the measuring read its stand-in (a guard for an open side): every
    value measured on each stand-in (any of them can show a problem: a 31 in gap in a guard is shown on the sphere
    rules too, though they don't read it yet), each reason the measuring gave about one ("its members don't reach its
    stated top"), and a concern if the check fails on the values it reads ("guard height 30 in, needs ≥ 36 in", said
    with the rule it is from when the rule may not apply to that part). Words only, the row's status is unchanged;
    None when nothing stands in, or no stand-in has a value or a reason (review round 5 on #111)."""
    if not isinstance(given, dict):
        return None
    names = parts.formula_names(rule)
    worked, found, gaps, concerns = [], [], [], []
    for k in unread:
        for p in given.get(STAND_INS.get(k)) or []:
            if not isinstance(p, dict):
                continue
            who = p.get("name") or p.get("id")
            # only what the measuring gives (text names, numbers): anything else a host sends is no value
            got = {m: v for m, v in (p.get("measures") if isinstance(p.get("measures"), dict) else {}).items()
                   if isinstance(m, str) and isinstance(v, (int, float)) and not isinstance(v, bool)}
            worked += [f"{who}: {m.replace('_', ' ')} {_n(v)}{_unit(rule, m)}" for m, v in got.items()]
            why = {}           # {reason: the measures it stopped}: one reason said once, with every measure it stops
            for m, w in (p.get("not_measured") if isinstance(p.get("not_measured"), dict) else {}).items():
                why.setdefault(str(w), []).append(str(m).replace("_", " "))
            found += [f"{who}: {' and '.join(ms)} not measured ({w})" for w, ms in why.items()
                      if w not in STAND_IN_GAPS]
            gaps += [f"{who}: {m}" for w, ms in why.items() if w in STAND_IN_GAPS for m in ms]
            read = {m: v for m, v in got.items() if m in names}
            try:
                c = _first_failing(rule, read, allowed, if_it_applies=True) \
                    if read and isinstance(rule.get("check"), str) else None
            except Exception:
                c = None
            if c:      # the rule's applies_when was left aside (which open side the guard is on isn't given yet)
                concerns.append(f"{who}: {c}" + (f", if {_title(rule)} applies to it" if rule.get("applies_when")
                                                 else ""))
    if not worked and not found:
        return None
    # the measuring's other reasons are shown as it gave them (the drawing's to give or fix)
    out = {"gordium": None, "measures": [], "gaps": list(dict.fromkeys(gaps)), "worked": [],
           "notes": (["measured as guards, not yet given to these rules: " + ", ".join(dict.fromkeys(worked))]
                     if worked else []) + list(dict.fromkeys(found)),
           "inputs": [], "decide": False}
    if concerns:
        out["concern"] = "; ".join(concerns)
    return out


def _more(given) -> dict:
    """{(kind, part id): the values the measuring worked out but doesn't give the rules yet (its `more`)}."""
    if not isinstance(given, dict):
        return {}
    return {(k, p["id"]): p["more"] for k, listed in given.items() if isinstance(listed, list) for p in listed
            if isinstance(p, dict) and isinstance(p.get("id"), str) and isinstance(p.get("more"), dict)}


NOT_SENT = "weren't sent from the model"
NOT_TAKEN = "isn't taken: the interior drawing says why"


def not_taken_words(kind: str) -> str:
    """A part kind the description says it has none of, refused beside what it shows (model_measurement.interior's
    `refused`: "no stairs" beside rooms on two floors), in an architect's words: never "weren't sent"."""
    return f"the model's \"no {parts._plural(kind).replace('_', ' ')}\" {NOT_TAKEN}"


def not_sent_words(kind: str) -> str:
    """A part kind the interior description can give but left out (its list missing), in an architect's words:
    "the stairs weren't sent from the model"."""
    return f"the {parts._plural(kind).replace('_', ' ')} {NOT_SENT}"


# how unused_words marks its words (panel_data never makes a second card of a reason carrying them)
NOT_USED_SAID = f'" statement {has_none_words.NOT_USED}: '


def unused_words(kind: str, why: str) -> str:
    """A part kind whose "has none" statement isn't used (has_none.unused, GOD-223), in an architect's words, with why:
    'the "no ramps" statement isn't used: <why>'."""
    return f'the "no {has_none_words.statement_words(kind)}{NOT_USED_SAID}{why}'


def _unused_reason(row: dict, rule: dict, given, unused: dict) -> str | None:
    """A row of kinds not read ("the ramps aren't read yet"), one of whose "has none" statements isn't used: its
    reason with why each isn't (GOD-223); None for any other row. Words only."""
    unread = _unread(rule, given)
    if not unused or not unread or row.get("outcome") != "needs_review" \
            or row.get("reason") != f"the {' and the '.join(parts._plural(k) for k in unread)} aren't read yet":
        return None
    said = [unused_words(k, unused[k]) for k in unread if isinstance(unused.get(k), str)]
    return "; ".join([row["reason"], *said]) if said else None


def unsettled(row: dict, rule: dict, given, values: dict, allowed: dict, why_not: dict | None,
              more: dict | None = None, refused: dict | None = None, asks: tuple | None = None) -> dict | None:
    """Why a needs-review row isn't settled, for grouping the results (docs/decisions/2026-11-16_results_grouping.md);
    None for any other row. Words only: the row's status is parts.rows', never changed here.

      {"gordium": NOT_READ, "kinds": [...]}      the part kinds aren't read at all (parts.rows' "aren't read yet")
      {"gordium": NOT_MEASURED, "kind", "measures"}  every measure missing is one Gordium doesn't measure yet, and
                                                 the rule reads nothing of this part that was measured
      {"gordium": None, "concern"?, "measures", "gaps", "inputs", "decide"}   anything else: the architect's to
                                                 look at. `concern`: the check fails on what was measured ("riser
                                                 height 9 in, needs ≤ 8.25 in"), so it may not comply
    A row with a concern, or one reading anything measured, is never Gordium's gap: what was measured can show a
    problem, so it is shown to the architect, never folded away (principle 4). `more`: the part's values the
    measuring works out but doesn't give the rules yet (a stair's riser variation): they count as measured here,
    and a check that fails on them is a concern too (words only: the rules never read them). `asks`: the row's
    panel_data.worked_out answer: a measure no answer to which can change the row isn't listed (to give, not read
    yet), as its cards don't ask it; whether the row is Gordium's gap is told from every measure missing, as before."""
    if row.get("outcome") != "needs_review":
        return None
    unread = _unread(rule, given)
    # a row decided under an open question's readings, waiting on facts beside it (parts._under_readings): the facts
    # are what it waits on, never the measure given as readings nor a fact its formulas never reach; the question, if
    # it may still decide it, is said too (review round 1: the grouped title said only the question, or asked for the
    # readings' measure)
    waits = [m for m in (row.get(parts.WAITS_ON) if isinstance(row.get(parts.WAITS_ON), list) else [])
             if isinstance(m, str)]
    question = row["reason"] if waits and parts.is_reading_words(row.get("reason")) else None
    # the facts decide it whatever the question's answers, so the question isn't said (parts._under_readings, main's
    # 2026-11-30 fix): worked out (panel_data.worked_out), it names what its cards ask, as a question's row does
    # below, and where none can change it, the review that holds whatever they are (merge train 2: else the readings'
    # own measure was named as not measured)
    facts_decide = bool(waits) and not row.get("reason") and bool(asks) and asks[2] is not None
    if (row.get("reason") and not question) or facts_decide:
        if unread and row["reason"] == f"the {' and the '.join(parts._plural(k) for k in unread)} aren't read yet":
            drawn = [k for k in unread if k in READ_KINDS]
            stood = _stand_ins(rule, unread, given, allowed)
            if stood is not None:    # measured under another kind (a guard for an open side): never a gap
                return stood
            if not drawn:            # kinds Gordium has no way to read yet: its gap
                return {"gordium": NOT_READ, "kinds": unread}
            # a kind the description can give but left out (no `stairs` list): the drawing's to give, never a gap
            return {"gordium": None, "measures": [], "gaps": [], "notes": [],
                    "inputs": [not_taken_words(k) if k in (refused if isinstance(refused, dict) else {})
                               else not_sent_words(k) for k in drawn], "decide": False}
        # a row worked out (panel_data.worked_out: an open question's readings, or the rule's own reviews) names what
        # its cards ask: each fact that can change it, to give; and where the rule's own review holds whatever is
        # stated and no answer to the question moves it, that review, as its card says, in place of the question
        hidden, held = _hidden(asks)
        kept = list(asks[2]) if asks and asks[2] is not None else []
        kept = [m for m in waits if m in kept] + [m for m in kept if m not in waits]   # in the line's order (main)
        said ="; ".join(dict.fromkeys(held)) if held and (facts_decide or parts.is_reading_words(row["reason"])) \
            else row["reason"]
        why = why_not or {}
        gone = [m for m in kept if why.get(m) in GORDIUM_GAPS]
        return {"gordium": None, "measures": [_words(rule, m) for m in kept], "gaps": [_words(rule, m) for m in gone],
                "inputs": [why[m] if m in why else f"{_words(rule, m)} not measured (or not usable)" for m in kept
                           if m not in gone], "notes": [said] if said else [], "decide": False}
    why_not = why_not or {}
    try:
        from rule_format.rulebook import _kinds
        kinds = _kinds(allowed, parts.measure_kinds(rule.get("for_each")))
        known = {**parts.building_values(values), **(row.get("values") or {})}
        missing = [m for m in sorted(parts.formula_names(rule)) if not _usable(known.get(m), kinds.get(m))]
        if waits:
            missing = [m for m in waits if m in missing]
        worked = {m: v for m, v in (more or {}).items() if m in missing and _usable(v, kinds.get(m))}
        concern = _first_failing(rule, {**known, **worked}, allowed, if_it_applies=True) \
            if isinstance(rule.get("check"), str) else None
    except Exception:            # never a crash, never a fold: shown to the architect as it is
        return {"gordium": None, "measures": [], "gaps": [], "inputs": [], "decide": True,
                **({"notes": [question]} if question else {})}
    own = row.get("values") or {}
    gaps = [m for m in missing if m in own and why_not.get(m) in GORDIUM_GAPS]
    measured = [m for m, v in own.items() if _usable(v, kinds.get(m))] + list(worked)
    # a reason the measuring gave about this part that is not Gordium's gap ("this door is sliding") is a fact found
    # about it: its rules stay with the architect, never folded as unread (review round 1 on #111)
    found = [r for r in why_not.values() if r not in GORDIUM_GAPS + NOT_ASKED]
    if missing and len(gaps) == len(missing) and not measured and not concern and not found and not waits:
        return {"gordium": NOT_MEASURED, "kind": rule.get("for_each"), "measures": [_words(rule, m) for m in gaps]}
    hidden = _hidden(asks)[0]
    shown = [m for m in missing if m not in hidden]
    out = {"gordium": None, "measures": [_words(rule, m) for m in shown],
           "gaps": [_words(rule, m) for m in gaps if m not in worked and m not in hidden],
           "worked": [f"{_words(rule, m)} {_n(v)}{_unit(rule, m)}" for m, v in worked.items()],
           "inputs": [why_not[m] if m in why_not else f"{_words(rule, m)} not measured (or not usable)"
                      for m in shown if m not in gaps],
           # every measure that can change it known, still needs review: a person's judgment (review_when, a flag)
           "decide": not shown}
    if concern:
        out["concern"] = concern
    if question:
        out["notes"] = [question]
    return out


def cautious(given) -> tuple:
    """(the parts as the rules read them, {(kind, part id): {measure: why it has no value}}). A part's measure that
    its measuring also gives a reason for (`not_measured`) is taken out of its measures: the measuring doubts it,
    so a rule reading it needs review, never a pass on it (model_measurement.interior gives one or the other; this
    holds whatever a host sends). Nothing else changes: anything not a part is left for parts.rows to name."""
    if not isinstance(given, dict):
        return given, {}
    out, why = {}, {}
    for kind, listed in given.items():
        if not isinstance(listed, list):
            out[kind] = listed
            continue
        out[kind] = []
        for part in listed:
            stopped = part.get("not_measured") if isinstance(part, dict) else None
            if isinstance(stopped, dict) and isinstance(part.get("measures"), dict):
                part = dict(part, measures={m: v for m, v in part["measures"].items() if m not in stopped})
            if isinstance(stopped, dict) and isinstance(part.get("id"), str):
                why[(kind, part["id"])] = {m: str(w) for m, w in stopped.items()}
            out[kind].append(part)
    return out, why


def _homes(given) -> dict:
    """{(kind, part id): the name of the part it sits in}, for each part that says, by an id given once, which
    part it is in (an escape opening's room): words only, so "Bedroom 2 › Window 5" names a window whose rule isn't
    grouped by room."""
    if not isinstance(given, dict):
        return {}
    every = [(k, p) for k, listed in given.items() if isinstance(listed, list) for p in listed
             if isinstance(p, dict) and isinstance(p.get("id"), str)]
    ids = [p["id"] for _, p in every]
    names = {p["id"]: parts._name(p) for _, p in every if ids.count(p["id"]) == 1}
    return {(k, p["id"]): names[p["within"]] for k, p in every
            if isinstance(p.get("within"), str) and p["within"] in names}


def _row_id(row: dict, taken: set) -> str:
    """A row's item id, the same at every check of the same parts: the rule, the part it sits in and the part
    ("general.r319_2_3@br2/w5"), so a re-check's notice and the panel's selection follow the same part. Two rows
    alike (two problems of one rule) get #2, #3."""
    base = f"{row['rule']}@{(row.get('within') or {}).get('id') or '-'}/{row.get('id') or '-'}"
    got, n = base, 1
    while got in taken:
        n += 1
        got = f"{base}#{n}"
    taken.add(got)
    return got


def _key(rule: dict, n: int) -> str:
    """A rule's key among the results: its id, or (a rule without one, never validated so) its place in the list,
    so two such rules never share one answer."""
    return rule["id"] if isinstance(rule.get("id"), str) else f"rule #{n}"


def _title(rule: dict) -> str:
    return rule.get("title") if isinstance(rule.get("title"), str) else rule.get("id") or "the rule"


def _item(item_id, rule_id, name, status, reason, row=None) -> dict:
    """A panel item, with every field the panel and the report read on any item (present.view's)."""
    return {"id": item_id, "rule": rule_id, "name": name, "group": "interior", "status": status,
            "mark": present.MARK[status], "proposed": "", "required": "", "margin": "", "sign": "", "zoom": None,
            "measure": None, "objects": [], "points": None, "hint": None, "reason": reason, "use_detail": False,
            "part": ({**{k: row[k] for k in ("part", "id", "name", "within")},
                      **({parts.NO_ELEMENT: True} if row.get(parts.NO_ELEMENT) else {})} if row else None),
            "detail": {"line": reason or "", "quotes": [], "citation": "", "links": [], "calc": None, "scope": "",
                       "precision": "", "at_limit": None}}


def label(row: dict) -> str:
    """The part a row is about, as the architect names it: "Bedroom 2 › Window 5", "Bedroom 2", "Stair 1"; for a
    row about no one part, the rule's part kind ("Stairs")."""
    names = [row["within"]["name"]] if row.get("within") else [row["home"]] if row.get("home") else []
    names += [row["name"]] if row.get("name") else []
    if names:
        return " › ".join(names)
    return (row["part"].replace("_", " ").capitalize() + "s") if isinstance(row.get("part"), str) else "Parts"


def line(row: dict, rule: dict, values: dict, allowed: dict, why_not: dict | None = None,
         asks: tuple | None = None) -> str:
    """One line naming the part and why: "Bedroom 2 › Window 5: net clear area 5.1 sq ft, needs ≥ 5.7 sq ft".
    `why_not`: the part's measuring's reason for each measure it has no value for (its `not_measured`), said
    wherever the line names that measure as not measured. A row whose measures stand on a reading to confirm
    (`confirm`, parts.rows) says it after the line, never in place of its comparison; so does one whose figure stands
    on the architect's statement (`architect_stated`: the rooms marked not occupied a travel figure leaves out), and
    one whose figure rests on a reading and another requirement (`rests_on`: the dwelling units on a story, 1016.2.1).
    `asks`: the row's panel_data.worked_out answer: a row in review names only the measures that can change it, as
    its cards ask them; where none can, the rule's own review that holds whatever they are."""
    text = _line(row, rule, values, allowed, why_not, asks)
    said = [str(c) for key in ("confirm", "architect_stated", "rests_on") for c in row.get(key) or []]
    return f"{text} ({'; '.join(said)})" if said else text


def _line(row: dict, rule: dict, values: dict, allowed: dict, why_not: dict | None = None,
          asks: tuple | None = None) -> str:
    head = label(row)
    why_not = why_not or {}
    told = _told(values)

    def gone(m: str) -> str:
        return f"{_words(rule, m)} (not measured: {why_not[m]})" if m in why_not else _words(rule, m)
    # what a row decided under an open question's readings waits on beside the question (parts._under_readings), in
    # the order to act on: the facts first, then the question, unless the question decides it whatever they are; only
    # those some answer to can change the row (the others its cards don't ask: panel_data.worked_out; merge train 2)
    hidden, held = _hidden(asks)
    waits_on = [m for m in (row.get(parts.WAITS_ON) if isinstance(row.get(parts.WAITS_ON), list) else [])
                if isinstance(m, str)]
    waits = [m for m in waits_on if m not in hidden]
    if waits and parts.is_reading_words(row["reason"]):
        if row.get(parts.QUESTION_FIRST):
            return f"{head}: {row['reason']}; and {_missing_words(rule, waits, why_not, told)}"
        return f"{head}: {_missing_words(rule, waits, why_not, told)}; then {row['reason']}"
    if row["reason"]:                    # (an open question no answer to which moves the row, beside the rule's own
        # review holding whatever is stated: that review, as its card says)
        return f"{head}: " + ("; ".join(dict.fromkeys(held)) if held and parts.is_reading_words(row["reason"])
                              else row["reason"])
    if row["outcome"] == "needs_review" and waits_on:  # they decide it whatever the answer: only they are said, those
        # its cards ask (worked out: each some answer to can change it, in the line's order), else the ones it waits on;
        # where none can, the review that holds whatever they are, as its card says; never the readings' own measure
        # as not measured (merge train 2, round 1)
        kept = list(asks[2]) if asks and asks[2] is not None else None
        named = waits if kept is None else [m for m in waits_on if m in kept] + [m for m in kept if m not in waits_on]
        if named:
            return f"{head}: {_missing_words(rule, named, why_not, told)}"
        if held:
            return f"{head}: " + "; ".join(dict.fromkeys(held))
        return f"{head}: {_missing_words(rule, waits_on, why_not, told)}"
    if row["outcome"] == "fail":
        known = {**parts.building_values(values), **row["values"]}
        if row.get("unknown"):           # proven (parts.fails_whatever): it fails whatever the measures not given are
            if any(m in why_not for m in row["unknown"]):
                return f"{head}: {_title(rule)}: does not comply whatever the " + \
                    " and the ".join(gone(m) for m in row["unknown"])
            names = " and the ".join(_words(rule, m) for m in row["unknown"])
            return f"{head}: {_title(rule)}: does not comply whatever the {names} (not measured)"
        said = (_not_permitted(rule, known, allowed) or _first_failing(rule, known, allowed)
                or _choice_failing(rule, known, allowed) or _settled_failing(rule, known, allowed)
                or _title(rule))
        return f"{head}: {said}"
    if row["outcome"] == "needs_review":
        from rule_format.rulebook import _kinds
        kinds = _kinds(allowed, parts.measure_kinds(rule.get("for_each")))
        known = {**parts.building_values(values), **row["values"]}
        # the part's measures and the building's the rule reads (stories, use…): each one missing or unusable that
        # some answer to can change the row (the others its cards don't ask: panel_data.worked_out)
        missing = [m for m in sorted(parts.formula_names(rule)) if not _usable(known.get(m), kinds.get(m))
                   and m not in hidden]
        if missing:
            return f"{head}: {_missing_words(rule, missing, {**_measures_why(values), **why_not}, told)}"
        if held:                         # the law's own review, holding whatever the measures not asked are
            return f"{head}: " + "; ".join(dict.fromkeys(held))
        return f"{head}: {_title(rule)}: needs review"
    return f"{head}: {_title(rule)}" + (": complies" + _set_aside_said(rule, row) + _height_said(rule, values)
                                        + _ratings_said(rule, values, allowed)
                                        if row["outcome"] == "pass" else ": not applicable")


# why a part passes where its check holds by a set-aside of its own, a yes/no measure the law leaves out of the
# requirement, never its figures: said in brackets after "complies", as a pass's other notes are, so a pass with no
# figure beside it says why (the live eval of the combined chain D build: the four-unit's stair rooms read a bare
# "complies" on 1007.1.1, no doorways apart). In brackets, the existing-building guard still takes "complies" off a
# turned row (existing_work.COMPLIES_END) and the workbook says it once as what the pass rests on (review of #633's fix)
SET_ASIDE_WORDS = {"space_is_exit": "it is itself an exit, an exit stair's or ramp's enclosure or an exit passageway, "
                                    "as a door into it is marked: not a room, area or space within a story that exits "
                                    "serve"}


def _set_aside_said(rule: dict, row: dict) -> str:
    """The words for the set-aside a passing row's check holds by: the first of its check's top-level "or" arms that
    holds, where that arm is a yes/no measure of the part that is true (SET_ASIDE_WORDS); "" where an arm before it,
    or the requirement itself, is what holds, or the check is no "or"."""
    try:
        body = formula.parse(rule["check"]).body
    except (formula.FormulaError, KeyError, TypeError):
        return ""
    if not (isinstance(body, ast.BoolOp) and isinstance(body.op, ast.Or)):
        return ""
    values = row.get("values") or {}
    for arm in body.values:
        if not isinstance(arm, ast.Name) or values.get(arm.id) is not False:
            # the first arm that isn't the part's own yes/no known false: its words where it is a set-aside that holds,
            # never past an arm that may be what holds (a building fact the row's values don't carry, a comparison:
            # review round 4 of #633's fix)
            return (f" ({SET_ASIDE_WORDS[arm.id]})" if isinstance(arm, ast.Name) and values.get(arm.id) is True
                    and arm.id in SET_ASIDE_WORDS else "")
    return ""


TABLE_601 = "bc_table_601_"
TABLE_705_5_NOTE = "; Table 705.5's rating by fire separation distance is its own row"


def _ratings_said(rule: dict, values, allowed) -> str:
    """A Table 601 row's pass says the hours its column asks for the building's type, and the least rating read where
    it asks more than none; an exterior wall's, that Table 705.5's rating by fire separation distance is its own row
    (the Stack B eval's P3); "" for any other rule, or where the hours can't be worked out."""
    from design_checker import element_ratings
    rid = str(rule.get("id") or "")
    if TABLE_601 not in rid or not isinstance(rule.get("check"), str) or not isinstance(values, dict):
        return ""
    try:
        names = parts.formula_names(rule)
    except formula.FormulaError:
        return ""
    measure = next((n for n in element_ratings.NAMES if n in names), None)
    kind = values.get("construction_type")
    if measure is None or not isinstance(kind, str):
        return ""
    from rule_format.rulebook import _kinds
    kinds = _kinds(allowed, parts.measure_kinds(rule.get("for_each")))
    need = None
    for hours in (0, 0.5, 1, 1.5, 2, 2.5, 3, 4):         # the least the column's formula passes
        try:
            if formula.evaluate(rule["check"], {**values, measure: hours}, kinds) is True:
                need = hours
                break
        except Exception:
            return ""
    if need is None:
        return ""
    element = rid.split(TABLE_601, 1)[1].replace("_", " ")
    least = values.get(measure)
    said = f": {_n(need)} h required for Type {kind}, {element}"
    if need > 0 and isinstance(least, (int, float)) and not isinstance(least, bool):
        said += f" (the least rating read is {_n(least)} h)"
    return said + (TABLE_705_5_NOTE if element.startswith("exterior") else "")


def _height_said(rule: dict, values) -> str:
    """A pass that rests on the building's height bounds (Table 504.3, B3 part 3) says the height it read and, on spot
    grades, Gordium's reading of them, for the architect to confirm (review round 4); "" for any other rule."""
    from design_checker import code_scope
    bounds = values.get(code_scope.HEIGHT_BOUNDS) if isinstance(values, dict) else None
    most = ((bounds or {}).get("measures") or {}).get("building_height_most_ft")
    if most is None or "building_height_most_ft" not in parts.formula_names(rule):
        return ""
    reading = ((bounds or {}).get("more") or {}).get("reading")
    return f" (the building is at most {_n(most)} ft above the grade plane" + (f"; {reading}" if reading else "") + ")"


def _measures_why(values) -> dict:
    """{building measure: why the check couldn't measure it}, for a row's words only (the height's bounds, review round
    4 of B3 part 3: code_scope.HEIGHT_BOUNDS's not_measured; Table 601's ratings, element_ratings.NOT_READ), never a part's own reason: a row that needs review says
    the measure's reason, never only "not measured"."""
    from design_checker import code_scope
    from design_checker import element_ratings
    if not isinstance(values, dict):
        return {}
    held = (values.get(code_scope.HEIGHT_BOUNDS) or {}).get("not_measured")
    out = {m: str(w) for m, w in held.items()} if isinstance(held, dict) else {}
    # Table 601's: the add-in's reasons the ratings weren't sent (a link, a closed workset: review round 2 of B4), and
    # why each measure the ratings it sent leave out isn't measured (the Stack B eval's P2)
    for key in (element_ratings.REASONS, element_ratings.NOT_READ):
        ratings = values.get(key)
        out.update({m: str(w) for m, w in ratings.items()} if isinstance(ratings, dict) else {})
    return out


def _missing_words(rule: dict, missing: list, why_not: dict, told: dict | None = None) -> str:
    """The measures a row has no value for, in words, with the measuring's reason for each it gives one for; a
    measure `told` gives words for (_told) said in them, as its card says it."""
    told = told or {}
    if any(m in why_not or m in told for m in missing):
        return "; ".join(told[m] if m in told else f"{_words(rule, m)} not measured: {why_not[m]}" if m in why_not
                         else f"{_words(rule, m)} not measured (or not usable)" for m in missing)
    return f"{', '.join(_words(rule, m) for m in missing)} not measured (or not usable)"


def _told(values: dict) -> dict:
    """{measure: its words} for a building measure the architect stated whose value waits on something else, said in
    a row's line as its card says it (the #495 eval: a stated NFPA 13R system with the stories not stated read
    "sprinkler system (NFPA 13R) not measured (or not usable)" while its card said which fact it waits on): a stated
    NFPA 13R system's count (sprinklered_903_3_1_2), which waits on 903.3.1.2's limits (_13r_words)."""
    m = "sprinklered_903_3_1_2"
    if not isinstance(values, dict) or values.get("nfpa_13r_stated") is not True or values.get(m) is not None:
        return {}
    return {m: _13r_words(values)}


def _13r_words(values: dict) -> str:
    """A stated NFPA 13R system's count in words, as its card asks it (panel_data's): the first of 903.3.1.2's limits
    not stated yet, or a person's check where no fact settles it."""
    from design_checker import code_scope, panel_data
    field = code_scope.field_of("sprinklered_903_3_1_2", values)
    if field:
        return code_scope.NFPA_13R_LIMIT_WORDS.format(what=panel_data.LIMIT_13R_WHAT.get(field, field))
    return code_scope.NFPA_13R_BY_HAND


def _usable(v, kind) -> bool:
    """A value a formula can use for a measure of this kind (formula._measure's test): yes/no for "boolean", text for
    "text", a finite number ≥ 0 (never true/false) for a number."""
    if kind == "boolean":
        return type(v) is bool
    if kind == "text":
        return type(v) is str
    if isinstance(kind, (set, frozenset)):          # a text measure with its allowed values (the city's uses)
        return type(v) is str and v in kind
    return type(v) in (int, float) and v == v and abs(v) != float("inf") and v >= 0


def _unit(rule: dict, measure: str) -> str:
    d = parts.registry().get(rule["for_each"], {}).get("measures", {}).get(measure) or {}
    u = UNIT_WORDS.get(d.get("unit"), d.get("unit") or "")
    return f" {u}" if u else ""


# A measure in an architect's words where its key isn't (C4, the UI polish design 2026-11-23): the building facts
# the BCNYS rulebook reads (its drafted/records/proposed_measures.yaml), each by the question it answers, and the
# few part measures whose key says it badly. Each name stays distinct from every other measure a rule may read with
# it (test_plain_measure_names), so two causes never read as one.
MEASURE_NAMES = {
    "occupancy_group_i4": "occupancy group (whether Group I-4)",
    "other_occupancy_present": "occupancy group (whether any group besides I-4)",
    "sprinklered_903_3_1_1": "sprinkler system (NFPA 13)",
    "sprinklered_903_3_1_2": "sprinkler system (NFPA 13R)",
    "egress_balcony_increase_taken": "egress balcony travel increase (whether the design takes it)",
    "building_has_atrium": "atrium (whether the building has one)",
    "occupancy_group": "occupancy group (the building's one group, or mixed)",
    "unwalled_covered_areas": "covered areas without walls (202 AREA, BUILDING: under the roof or floor above, counted in a story's area)",
    "special_height_area_provisions": "special height and area provisions (an exception Chapters 4 and 5 give beyond the tables: 402, 406.5.4, 406.5.5, 412.2.1.1, 426.1.1, 503.1.1, 504.1, 507, 510, Appendix C)",
    "construction_type": "construction type (602: IA to VB, or more than one type, as the drawings state it)",
    "table_601_exterior_walls_least_hours": "exterior walls' fire ratings (every one's Revit type Fire Rating, in hours)",
    "table_601_exterior_bearing_walls_least_hours": "exterior bearing walls' fire ratings (the walls marked bearing, in hours)",
    "table_601_interior_walls_least_hours": "walls' fire ratings (every wall's Revit type Fire Rating, either side, in hours)",
    "table_601_interior_bearing_walls_least_hours": "interior bearing walls' fire ratings (the walls marked bearing, but those both their type and the building's outline make exterior, in hours)",
    "table_601_floors_least_hours": "floors' fire ratings (every floor's Revit type Fire Rating, in hours)",
    "table_601_upper_floors_least_hours": "upper floors' fire ratings (the floors above the lowest story, in hours)",
    "building_height_most_ft": "building height, the most the model shows (its highest point above the grade plane: needs finished spot grades placed around the building 6 ft out, and the roof drawn)",
    "building_height_least_ft": "building height, the least the model shows (its lowest roof above the grade plane)",
    "sprinklered_903_3_1_3": "sprinkler system (NFPA 13D)",
    "assembly_fixed_seating": "fixed assembly seating (whether any room has it)",
    "special_egress_spaces": "special egress spaces (whether the building has any with their own egress sections)",
    "merchandise_pads": "merchandise pads (whether a store has any)",
    "r2_sleeping_units": "R-2 sleeping units (whether every Group R-2 unit is a sleeping unit, not a dwelling unit)",
    "emergency_escape_openings_1031": "emergency escape openings (whether every sleeping room has one, per 1031)",
    "occupied_outdoor_areas": "occupied outdoor areas (whether the occupants use yards, patios or roofs, per 1004.7)",
    "ambulatory_care_facility": "ambulatory care facility (whether the building is or holds one, per Section 422 and Tables 1020.2 and 1020.3)",
    "corridors_within_dwelling_units": "corridors within dwelling units (whether any corridor is inside a dwelling or sleeping unit)",
    "emergency_voice_alarm_system": "emergency voice/alarm system (whether the whole building has one per 907.5.2.2)",
    "nfpa_13r_stated": "sprinkler system (whether NFPA 13R is stated, counted or not)",
    "group_r_present": "occupancy group (whether any group is R-1 to R-4)",
    "group_h_present": "occupancy group (whether any group is H-1 to H-5)",
    "group_i1_i2_i3_present": "occupancy group (whether any group is I-1, I-2 or I-3)",
    "stories_above_grade_plane": "stories above grade plane (the building's, as the architect counts them)",
    "stories_connected_most": "stories an exit stairway may connect (basements, a cellar and a habitable attic counted)",
    "townhouse_units": "townhouse units (whether every unit is a townhouse unit)",
    "separate_means_of_egress": "separate means of egress (whether every unit has its own)",
    "assembly_spaces": "assembly spaces (whether any room or space is used for assembly purposes, whatever its group)",
    "mezzanines": "mezzanines (whether the building has any, per 505.2)",
    "loads_not_by_area": "loads not by area (whether any area is counted by its seats, lanes or actual load)",
    "high_rise_building": "high-rise (whether the building is one, or more than 420 ft high, per 403)",
    "care_facility": "care facility (whether people other than the household receive care or day care here, per 308.5)",
    "underground_building": "underground building (whether a floor used for human occupancy is more than 30 ft below the lowest level of exit discharge, per 405.1)",
    "nfpa_13r_heights_within": "NFPA 13R heights (whether the building is within 903.3.1.2's heights of fire department access)",
    "discharge_level_separated_below": "discharge level separated from below (whether the level of exit discharge is, at the exit stairway's rating, per 1028.2)",
    "discharge_vestibule_fire_partition": "discharge vestibule fire partition (whether a stair's discharge vestibule is separated by a fire partition, per 1028.2)",
    "group_r_alone": "occupancy group (whether every group is a Group R)",
    # the Existing Building Code's part c2: the work's facts its flags read (design_checker/existing_work.py)
    "work_area_method": "work area method (whether the work follows the Existing Building Code's work area method, 301.3.2)",
    "alteration_level_2_or_3": "alteration level 2 or 3 (whether the work is a Level 2 or Level 3 alteration, 603 and 604)",
    "alteration_level_3": "alteration level 3 (whether the work is a Level 3 alteration, 604)",
    "change_of_occupancy": "change of occupancy (whether the work is or includes a change of occupancy, 605)",
    "shared_exits_or_corridors": "shared exits or corridors (whether the work area includes exits or corridors more than one tenant shares, 804.1)",
    # part d2: which way a change of occupancy goes by Table 1011.5, from the groups before and after it
    "egress_hazard_higher_possible": "hazard category (whether some part of the change of occupancy may go to a higher means of egress hazard category, Table 1011.5)",
    "egress_hazard_equal_or_lower_possible": "hazard category (whether some part of the change of occupancy may go to an equal or lower means of egress hazard category, Table 1011.5)",
    "stages_or_platforms": "stages or platforms (whether the building has a stage, a platform or a technical production area, per 410)",
    "aircraft_related_occupancy": "aircraft-related occupancy (whether the building is or holds one, per 412)",
    "service_corridors": "service corridors (whether the building has a passage for transporting HPM, per 415.11.3)",
    "manual_fire_alarm_system": "manual fire alarm system (whether the whole building has one per 907.2 and 907.5)",
    "smokeproof_enclosures": "smokeproof enclosures (whether all of the interior exit stairways and ramps are, or none is, per 909.20)",
    "standpipe_any_class": "standpipe system (whether the building has one of any class)",
    "standpipe_class_i_connections": "standpipe system (whether it has Class I hose connections: Class I or III)",
    "standpipe_class_iii": "standpipe system (whether it is Class III)",
    "standpipe_class_i": "standpipe system (whether it is Class I)",
    # the where-provided features (code_scope.WHERE_PROVIDED), each by the mark that answers it
    "fire_rated_glazing": "fire-rated glazing (whether the building has a fire window, or any glass in a fire door, per 716)",
    "special_fire_protectives": "fire shutters or special fire doors (whether the building has one, per 716)",
    "smoke_barriers": "smoke barriers (whether the building has one, per 709)",
    "smoke_partitions": "smoke partitions (whether the building has one, per 710)",
    "elevators": "elevators or lifts (whether the building has an elevator, escalator, moving walk or platform lift)",
    "areas_of_refuge": "areas of refuge (whether the building has one, or an exterior area for assisted rescue)",
    "shafts_or_floor_openings": "shafts or floor openings (whether the building has one, its interior exit stairways' enclosures aside)",
    "exit_passageways": "exit passageways (whether the building has one, per 1024)",
    "horizontal_exits": "horizontal exits (whether the building has one, per 1026)",
    "egress_balconies": "egress balconies (whether the building has one, per 1021)",
    "exterior_exit_stairways": "exterior exit stairways (whether the building has an exterior exit stairway or ramp)",
    "smoke_control_system": "smoke control system or pressurization (whether the building has one, or a pressurized stair, vestibule or hoistway)",
    "special_rooms_or_uses": "special rooms or uses (whether the building has any its mark lists)",
    "special_interior_finishes": "special interior finishes (whether the building uses any its mark lists)",
    "special_door_hardware": "special door hardware (whether any door has hardware its mark lists)",
    "alternative_systems": "alternative systems or exit signs (whether the building uses any its mark lists)",
    "accessory_occupancies": "accessory occupancies (whether the building has one, per 508.2)",
    "building_has_ramps": "ramps (whether the building has one: the tick \"Gordium: This house has no ramps\")",
    # the model's levels (model_measurement/routes/story_place.py building): measured, never stated
    "stories_above_lowest_at_most": "stories above the lowest (the most any story can stand above another, as every level of the model shows)",
    "no_intermediate_level": "no level with stories both above and below it (as the model's levels show)",
    "story_occupant_loads_at_most": "most occupants any story can hold (from its rooms' functions, or its floor area)",
    "dwelling_units_at_most": "most dwelling and sleeping units the building contains (from the rooms' unit marks on every story)",
    "no_level_below_exit_discharge": "nothing below the level of exit discharge (as the model's levels show it)",
    "space_is_exit": "exit status (whether the space is itself an exit)",
    "story_assembly_seating_possible": "assembly seating on the story (whether a room on it may seat people served by aisles)",
    "space_assembly_seating_possible": "assembly seating on the space's story (whether a room on it may seat people served by aisles)",
    "space_occupant_load": "occupant load",
    "story_first_above_or_below_grade": "whether the story is the first above or below grade",
    "story_second_above_grade_plane": "story's place (whether it is the second story above grade plane)",
    "story_fourth_or_higher_above_grade_plane": "story's place (whether it is the fourth story above grade plane or higher)",
    "story_dwelling_units": "dwelling units on the story",
    "space_exit_remoteness_ratio": "exit remoteness (the exits' distance apart over the diagonal)",
    "exit_remoteness_ratio": "exit remoteness (the exits' distance apart over the diagonal)",
    # section group 7c: the Building Code's own values of a flight of stairs
    "stair_in_exit_enclosure": "flight's room (whether it is an exit stair enclosure)",
    "stair_headroom_past_bottom": "headroom past the bottom riser",
    "stair_handrail_each_side": "handrail on each side",
}
# a key's leading word for its part kind, in words ("moe_door_latched": "door latched", never "moe latched")
PREFIX_WORDS = (("moe_door_", "door "), ("atd_", "alternating tread device "), ("ladder_", "ship's ladder "),
                ("opening_", ""), ("stair_", ""), ("door_", ""))


def _words(rule: dict, measure: str) -> str:
    """A measure in words: its plain name (MEASURE_NAMES), else its key without the part kind's own leading word
    ("space_egress_through_locked_room" on a space: "egress through locked room")."""
    if measure in MEASURE_NAMES:
        return MEASURE_NAMES[measure]
    kind = rule.get("for_each") if isinstance(rule, dict) else None
    text = measure
    if isinstance(kind, str) and kind in ("space", "story") and text.startswith(kind + "_"):
        text = text[len(kind) + 1:]
    for prefix, said in PREFIX_WORDS:
        if text.startswith(prefix):
            text = said + text[len(prefix):]
            break
    return text.replace("opening_", "").replace("stair_", "").replace("door_", "").replace("_", " ")


# the measure a Table 504.4 or 506.2 rule compares with its cell (the stories above grade plane, a story's area): an NP
# cell fails at none of it
NP_MEASURES = ("stories_above_grade_plane", "story_building_area")


def _not_permitted(rule: dict, values: dict, allowed: dict) -> str | None:
    """A fail on a Table 504.4 or 506.2 NP cell, in plain words: "Type of construction VB: not permitted (NP) in Group
    H-1", never the stories limit of another type's cell (#494's eval: H-1 Type VB said "needs ≤ 1"), never the title
    alone (#495's eval: I-2 Type VB's area said only its title). Said only where the stated type fails at no stories
    (or no area) at all under every sprinkler column the check names (and under none), so the type itself, not the
    count, the area or the system, is what fails it; decided by outcome() itself (part_outcome). None otherwise, or
    for a rule not reading the type and one of NP_MEASURES."""
    check = rule.get("check")
    kind = values.get("construction_type")
    if not isinstance(check, str) or not isinstance(kind, str):
        return None
    names = formula_names(check)
    measure = next((m for m in NP_MEASURES if m in names), None)
    if "construction_type" not in names or measure is None:
        return None
    columns = sorted(n for n in names if n.startswith("sprinklered_903_3_1_"))
    none = {n: False for n in columns}
    plain = {**rule, "review_when": []}
    for trial in [none] + [{**none, c: True} for c in columns]:
        if part_outcome(plain, {**values, **trial, measure: 0}, allowed) != "fail":
            return None
    group = values.get("occupancy_group")
    where = f"in Group {group}" if isinstance(group, str) else "for the stated group"
    return f"Type of construction {kind}: not permitted (NP) {where}"


def _settled_failing(rule: dict, values: dict, allowed: dict) -> str | None:
    """A failing count limit picked by the building's stated classification, Table 504.4's (the type of construction
    and the sprinkler column), in plain words: "stories above grade plane 4, needs ≤ 3" (#494's eval: the check is an
    `or` over the sprinkler columns, so neither the first comparison nor one choice of limit could be said). The limit
    said is the largest whole count below the stated one that the rule itself, its reviews included, doesn't fail
    (outcome() itself: part_outcome, so the words never disagree with the result): the stated column's cell where the
    stated system settles the column, and where it doesn't (an NFPA 13R 903.3.1.2 doesn't count, 13D in a row without
    S13D, Group I-1 between its two conditions) the most stories that are a person's check rather than a fail, never a
    stricter limit the building may not be held to. Only for a rule whose check reads the type of construction and
    compares one whole count with `<=`; None otherwise, or where no count below fails less (an NP type:
    _not_permitted)."""
    check = rule.get("check")
    if not isinstance(check, str) or "construction_type" not in formula_names(check):
        return None
    compared = {(c.left.id, type(c.ops[0])) for c in ast.walk(formula.parse(check).body)
                if isinstance(c, ast.Compare) and len(c.ops) == 1 and type(c.ops[0]) in SIGNS
                and isinstance(c.left, ast.Name)}
    if len(compared) != 1:
        return None
    [(name, op)] = compared
    got = values.get(name)
    if op is not ast.LtE or type(got) is not int or got < 1:
        return None
    # where every limit the count is compared with (in the check, applies_when and the reviews) is a number written
    # out, or an if/else choosing among such numbers, every count above the largest of them gives the same outcome,
    # so the walk starts no higher (review round 1: a typed 100000 stories walked 100000 outcomes); a limit worked out
    # (2 * 3, a measure) has no such bound, so the line keeps the title (round 2: never a wrong "needs ≤")
    texts = [t for t in [check, rule.get("applies_when")] + [r.get("when") for r in rule.get("review_when") or []
                                                             if isinstance(r, dict)] if isinstance(t, str)]

    def written(node) -> bool:
        if isinstance(node, ast.IfExp):
            return written(node.body) and written(node.orelse)
        return isinstance(node, ast.Constant) and type(node.value) in (int, float)

    # every place the count appears must be a bare side of a comparison whose other sides are written out: the count
    # inside arithmetic (stories / 2 <= 3), a call or another comparison's limit keeps the title (round 3)
    for text in texts:
        tree = formula.parse(text).body
        bare = {id(x) for c in ast.walk(tree) if isinstance(c, ast.Compare)
                for x in [c.left, *c.comparators] if isinstance(x, ast.Name) and x.id == name
                and all(written(y) for y in [c.left, *c.comparators] if y is not x)}
        if any(isinstance(x, ast.Name) and x.id == name and id(x) not in bare for x in ast.walk(tree)):
            return None
    top = int(max((n for t in texts for n in formula.numbers(t)), default=0)) + 1
    for n in range(min(got - 1, top), -1, -1):
        if part_outcome(rule, {**values, name: n}, allowed) != "fail":
            return f"{_words(rule, name)} {got}{_unit(rule, name)}, needs ≤ {n}{_unit(rule, name)}"
    return None


def _first_failing(rule: dict, values: dict, allowed: dict, if_it_applies: bool = False) -> str | None:
    """The first comparison of the check that fails, in plain words: "net clear area 5.1 sq ft, needs ≥ 5.7 sq ft".
    Each comparison is decided by outcome() itself (part_outcome), so the words never disagree with the result.
    `if_it_applies`: whether the rule applies left aside (its applies_when not known yet): the check fails on what
    was measured if it does apply (unsettled's "may not comply"; words only, never a result)."""
    if if_it_applies:
        rule = {k: v for k, v in rule.items() if k != "applies_when"}
    for node in _all_of(formula.parse(rule["check"]).body):
        if not (isinstance(node, ast.Compare) and len(node.ops) == 1 and type(node.ops[0]) in SIGNS):
            continue
        left, op, right = node.left, type(node.ops[0]), node.comparators[0]
        if not isinstance(left, ast.Name) and isinstance(right, ast.Name):    # "5.7 <= area": read as "area >= 5.7"
            left, op, right = right, MIRROR[op], left
        if not isinstance(left, ast.Name):
            continue
        if part_outcome({**rule, "check": ast.unparse(node), "review_when": []}, values, allowed) != "fail":
            continue
        name, need = left.id, _value(ast.unparse(right), values, rule, allowed)
        if need is None:
            continue
        got, limit = figures.failing(values.get(name), need, SIGNS[op],   # never "7 in, needs ≤ 7 in" for 7.004 in
                                     figures.law_written(right, _chooser(values, rule, allowed)))
        return f"{_words(rule, name)} {got}{_unit(rule, name)}, needs {SIGNS[op]} {limit}{_unit(rule, name)}"
    return None


# The facts about the building an `or`'s alternative can be closed by (never a design choice of the part).
CLOSING_FACTS = {"occupancy_group"}


def _choice_failing(rule: dict, values: dict, allowed: dict) -> str | None:
    """A failing check whose limit is a choice ("riser height ≤ 7 in, or ≤ 7 3/4 in in Group R-3"), in plain words:
    "riser height 7.5 in, needs ≤ 7 in", the limit that holds for this part. Of the `or`'s alternatives, those whose
    every other condition holds (so the one comparison on a measure is all that fails them) are the limits open to it;
    the most lenient of them is said (Group R-3's 7 3/4 in where the group is R-3). None when that can't be said
    exactly: no such alternative, or two on different measures or in opposite directions. Words only, for a row that
    already fails (never a result, and never a concern's words: _first_failing alone decides those); every comparison
    is decided by outcome() itself (part_outcome), so the words never disagree with the result (2026-12-02: a riser
    fail said only the rule's title, while a door fail said its width and the limit)."""
    def outcome(node) -> str:
        return part_outcome({**rule, "check": ast.unparse(node), "review_when": []}, values, allowed)
    for node in _all_of(formula.parse(rule["check"]).body):
        # only a choice that definitely fails (one only undecided, a measure missing, is never said as the cause:
        # review round 1, a door's missing outside drop said as "None in" when its inside landing failed it)
        if not (isinstance(node, ast.BoolOp) and isinstance(node.op, ast.Or)) or outcome(node) != "fail":
            continue
        best = None                                   # (measure, sign, limit, the limit's node)
        for alt in node.values:
            parts_of = [(c, outcome(c)) for c in _all_of(alt)]
            if any(o not in ("pass", "fail") for _, o in parts_of):
                return None                           # undecided somewhere: which limit holds isn't known
            failing = [c for c, o in parts_of if o == "fail"]
            # closed to the part only by a fact about the building (Group R-3's 7 3/4 in where the group is R-2)
            if any(isinstance(c, ast.Compare) and formula_names(ast.unparse(c)) <= CLOSING_FACTS for c in failing):
                continue
            # anything else failing it is something the design can change (a top landing, sprinklers and a rated
            # corridor, a fall-prevention device): a way to comply, so no one limit holds and the line keeps the
            # title, never an exception's threshold (review rounds 2 and 3: "riser count 4, needs ≤ 2" where the cure
            # is a landing; "corridor occupant load 24, needs ≤ 10" where it is sprinklers and a rated corridor)
            if len(failing) != 1 or not (isinstance(failing[0], ast.Compare) and len(failing[0].ops) == 1
                                         and type(failing[0].ops[0]) in SIGNS):
                return None
            c = failing[0]
            left, op, right = c.left, type(c.ops[0]), c.comparators[0]
            if not isinstance(left, ast.Name) and isinstance(right, ast.Name):
                left, op, right = right, MIRROR[op], left
            if not formula_names(ast.unparse(right)) <= CLOSING_FACTS:
                return None                           # its limit moves with the design (2.5 x the dead end's width,
                # 50 ft with sprinklers): no one limit holds (review round 4)
            need = _value(ast.unparse(right), values, rule, allowed) if isinstance(left, ast.Name) else None
            if need is None or type(values.get(left.id)) not in (int, float):
                return None
            upper = op in (ast.LtE, ast.Lt)
            if best is None:
                best = (left.id, op, need, right)
            elif best[0] != left.id or (best[1] in (ast.LtE, ast.Lt)) != upper:
                return None
            elif (need > best[2]) if upper else (need < best[2]):
                best = (left.id, op, need, right)
        if best is not None:
            name, op, need, right = best
            got, limit = figures.failing(values.get(name), need, SIGNS[op],
                                         figures.law_written(right, _chooser(values, rule, allowed)))
            return f"{_words(rule, name)} {got}{_unit(rule, name)}, needs {SIGNS[op]} {limit}{_unit(rule, name)}"
    return None


def _all_of(node) -> list:
    """The comparisons the check needs every one of: the check itself, or the parts of an `and` (nested `and`s
    too). A comparison inside `or`, `not` or if-else isn't on its own the reason a part fails, so it is never named."""
    if isinstance(node, ast.BoolOp) and isinstance(node.op, ast.And):
        return [n for v in node.values for n in _all_of(v)]
    return [node]


def _chooser(values: dict, rule: dict, allowed: dict):
    """formula.chooser with this rule's part's kinds, for figures.law_written."""
    from rule_format.rulebook import _kinds
    return formula.chooser(values, _kinds(allowed, parts.measure_kinds(rule["for_each"])))


def _value(text: str, values: dict, rule: dict, allowed: dict):
    from rule_format.rulebook import _kinds
    try:
        got = formula.evaluate(text, values, _kinds(allowed, parts.measure_kinds(rule["for_each"])))
    except (formula.EvaluationError, formula.MissingMeasure, ArithmeticError):
        return None
    return got if type(got) in (int, float) else None


def _n(x) -> str:
    return figures.number(x)
