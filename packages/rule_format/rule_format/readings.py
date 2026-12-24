"""Gordium's readings on the rows they decide (GOD-184). Plain code, no AI.

A rule's `findings` of kind `reading` are Gordium's readings of the law: research settled them, the checker applies
them, and CLAUDE.md says each is "always shown to the architect as a reading to confirm". This is the one place
that says which readings go on which rule's rows, and how each is worded, for every product that shows a row (the
Revit and Rhino panes, the permit sheets, the project report) and for the measuring code's own `basis`
(model_measurement/interpretations.py), so the words are the same everywhere.

Which rows (`on_rules`):
- a reading is shown on every row of the rule that holds it, whatever the row's outcome (a reading can be what
  makes its rule not apply);
- and on every row of each rule its `also_decides` lists: a rule whose result the reading settles, though the rule
  doesn't hold it (1006.2.2.6's NFPA 13D reading settles Table 1017.2's row: a sprinklered R-3 takes 250 ft there).
  The ids are data, checked by `also_decides_problems`, never guessed from shared fact names. An entry may say
  `{rule, when}`: `when` is a condition on that rule's own row values, naming only facts the rule reads, for the
  rows the reading settles (Table 1017.2 covers A, E, F-1, M, R and S-1; the 13D reading settles an R-3's or R-4's
  row unless a 13D system is installed, unsprinklered included, as the literal reading caps every R-3 at 125 ft and
  every R-4 Condition 1 at 75 ft; and a building of two or more groups, which may hold one: a store's row never asks
  about it, review rounds 1 to 3). A row whose values can't answer it shows the reading (`decides`): shown once too
  often, never missed.

An answer from the architects or the City outranks a reading and replaces it: any answer to the reading's question
is shown in its place, with who gave it ("Answered: …"). An answer that picks something else is shown too, never
dropped (review round 3), and as the rule's formula is still written to the reading, the rows it decides need review,
naming the answer and the reading, never the formula's result (`overruled`, GOD-198, below).

The words (`reading_line`): "Gordium's reading · confirm with the City zoning office: <its first sentence>". The
reader of a pane is the architect, so a reading the architects confirm reads "Gordium's reading · yours to confirm:
…" (the coordinator, 2026-12-24). Another rule's reading names its section: "Gordium's reading (1006.2.2.6) · …".
"""

import re

from . import formula

ARCHITECTS = "the architects"
YOURS = "yours to confirm"


def confirm_words(confirm_with: str | None) -> str:
    """Who confirms a reading, as the architect reads it in their own pane: "yours to confirm" where it is the
    architects, else "confirm with <them>" (the City zoning office, the building department)."""
    who = " ".join(str(confirm_with or "").split())
    if not who or who.lower() == ARCHITECTS:      # exactly: "the architects and the City" names the City too
        return YOURS
    return f"confirm with {who}"


def prefix(confirm_with: str | None, section: str | None = None) -> str:
    """"Gordium's reading · yours to confirm" (with " (1006.2.2.6)" after "reading" for another rule's reading)."""
    where = f" ({section})" if section else ""
    return f"Gordium's reading{where} · {confirm_words(confirm_with)}"


SHORTEST = 4    # words: a first sentence shorter ("No.", "Yes, it is.") says nothing without its question


def first_sentence(answer: str) -> str:
    """A finding's answer up to its first sentence's end (a full stop followed by a space and a capital, or the end),
    without the full stop: "Only where the building is equipped with a 13D system". A first sentence of fewer than
    SHORTEST words keeps the next one too ("No. It is a drafting remark …"): a bare "No" on a row says nothing."""
    text = " ".join(str(answer or "").split())
    end = 0
    for m in re.finditer(r"\.\s+(?=[A-Z(\"“])", text):
        if len(text[:m.start()].split()) >= SHORTEST:
            end = m.start()
            break
    return (text[:end] if end else text).rstrip(".").strip()


def reading_line(finding: dict, section: str | None = None) -> str:
    """The one line a row shows for a reading."""
    return f"{prefix(finding.get('confirm_with'), section)}: {first_sentence(finding.get('answer'))}"


def _who(a: dict) -> str:
    return f"answered by {a.get('answered_by')}, {a.get('answered_on')}"


def _list(x) -> list:
    """A field that should be a list, or [] (a malformed rulebook is validate's to report, never a crash here)."""
    return x if isinstance(x, list) else []


ANSWERED = "Answered"


def answer_line(text: str, section: str | None = None) -> str:
    """An answer's line, in place of the reading it picks: "Answered: <answer> (answered by …)", with the section
    that holds it on another rule's row ("Answered (1006.2.2.6): …"), as a reading's line names it (review round 1)."""
    return f"{ANSWERED}{f' ({section})' if section else ''}: {text}"


def _as_shown(rule: dict, f: dict) -> dict | None:
    """A reading as it is shown: an answer to its question in its place (whichever reading it picks), else itself."""
    for a in _list(rule.get("answers")):
        if not isinstance(a, dict) or a.get("question") != f.get("question"):
            continue
        return {"kind": "answer", "text": f"{' '.join(str(a.get('answer')).split())} ({_who(a)})"}
    return {"kind": "reading"}


def _first_source(f: dict) -> dict:
    return next((s for s in _list(f.get("sources")) if isinstance(s, dict) and s.get("file")), {})


def on_rules(rules: list, section_of=None) -> dict[str, list[dict]]:
    """{rule id: the readings shown on its rows}: each {"id", "holder" (the rule that holds it), "kind" (reading |
    answer), "confirm_with", "text" (the line), "source" (its first source with a file, for its link)}. A rule's own
    readings first, in their order, then those other rules' `also_decides` give it, in rule order. `section_of(rule)`
    names another rule's section for its line (none: the line names none)."""
    by_id = {r["id"]: r for r in rules if isinstance(r, dict) and isinstance(r.get("id"), str)}
    out: dict[str, list[dict]] = {}
    for holder in rules:
        if not isinstance(holder, dict) or not isinstance(holder.get("id"), str):
            continue
        for f in _list(holder.get("findings")):
            if not isinstance(f, dict) or f.get("kind") != "reading":
                continue
            shown = _as_shown(holder, f)
            if shown is None:
                continue
            for target, when in [(holder.get("id"), None)] + [e for e in map(_entry, _list(f.get("also_decides")))
                                                                  if e and e[0] in by_id]:
                own = target == holder.get("id")
                section = None if own or section_of is None else section_of(holder)
                text = answer_line(shown["text"], section) if shown["kind"] == "answer" else reading_line(f, section)
                out.setdefault(target, []).append({"id": f.get("id"), "holder": holder.get("id"),
                                                   "kind": shown["kind"], "confirm_with": f.get("confirm_with"),
                                                   "text": text, "source": _first_source(f), "when": when})
    for rid, got in out.items():
        own = [g for g in got if g["holder"] == rid]
        out[rid] = own + [g for g in got if g["holder"] != rid]
    return out


def _entry(x) -> tuple[str, str | None] | None:
    """An `also_decides` entry as (rule id, its condition or None): a rule id, or {rule, when}; None if neither."""
    if isinstance(x, str):
        return x, None
    if isinstance(x, dict) and isinstance(x.get("rule"), str) and isinstance(x.get("when", ""), str):
        return x["rule"], x.get("when") or None
    return None


def decides(shown: dict, values, kinds) -> bool:
    """Whether a reading on a rule's rows (one of on_rules') is shown on a row with these values: always, but for
    another rule's reading with a `when` the row's values answer False (unknown, unreadable or no values: shown)."""
    when = shown.get("when")
    if not when or not isinstance(values, dict) or not isinstance(kinds, dict):
        return True
    try:
        return formula.evaluate(when, values, kinds) is not False
    except Exception:          # MissingMeasure, EvaluationError: the row can't answer it, so the reading is shown
        return True


def _reads(rule: dict) -> set[str]:
    """The facts a rule's own formulas read (its applies_when, check and each review_when's when)."""
    texts = [rule.get(k) for k in ("applies_when", "check")] + [w.get("when") for w in _list(rule.get("review_when"))
                                                               if isinstance(w, dict)]
    got = set()
    for t in texts:
        if isinstance(t, str):
            try:
                got |= formula.names(t)
            except Exception:  # an unreadable formula is the rule's own checks' to refuse
                pass
    return got


def also_decides_problems(rules: list, measure_kinds: dict | None = None) -> list[str]:
    """Each reading's `also_decides`: a list of the ids of other rules in the same rulebook (not the finding's own,
    not a flag), each once."""
    kinds = {r["id"]: r.get("kind") for r in rules if isinstance(r, dict) and isinstance(r.get("id"), str)}
    by_id = {r["id"]: r for r in rules if isinstance(r, dict) and isinstance(r.get("id"), str)}
    p = []
    for r in rules:
        if not isinstance(r, dict):
            continue
        for f in _list(r.get("findings")):           # not a list: validate says so already
            if not isinstance(f, dict) or "also_decides" not in f:
                continue
            where = f"{r.get('id')}: finding {f.get('id')!r}"
            ids = f["also_decides"]
            if f.get("kind") != "reading":
                p.append(f"{where}: only a reading has 'also_decides' (the rules whose result it settles)")
            entries = [_entry(x) for x in ids] if isinstance(ids, list) else []
            if not entries or None in entries or any(isinstance(x, dict) and set(x) - {"rule", "when"} for x in ids):
                p.append(f"{where}: 'also_decides' must be a non-empty list of rule ids, each a rule id or "
                         f"{{rule, when}}")
                continue
            if len({i for i, _ in entries}) != len(entries):
                p.append(f"{where}: 'also_decides' lists a rule twice")
            for i, when in entries:
                if when is not None and i in by_id:
                    try:
                        named = formula.names(when)
                        formula.parse(when)
                    except Exception as e:
                        p.append(f"{where}: 'also_decides' {i!r}: its 'when' can't be read ({e})")
                        named = set()
                    bare = named and formula.bare_name(when)
                    if named and (not formula.is_condition(when) or bare and measure_kinds is not None
                                  and measure_kinds.get(bare) != "boolean"):
                        p.append(f"{where}: 'also_decides' {i!r}: its 'when' must be a condition (true or false)")
                    if named - _reads(by_id[i]):
                        p.append(f"{where}: 'also_decides' {i!r}: its 'when' reads {sorted(named - _reads(by_id[i]))}, "
                                 f"which that rule doesn't (its row's values can't answer it)")
                if i == r.get("id"):
                    p.append(f"{where}: 'also_decides' names its own rule (its own rows show it already)")
                elif i not in kinds:
                    p.append(f"{where}: 'also_decides' names {i!r}, which isn't a rule in this rulebook")
                elif kinds[i] != "rule":
                    p.append(f"{where}: 'also_decides' names {i!r}, a {kinds[i]}, not a rule")
    return p


# ---- an answer that overrules a reading (GOD-198) ------------------------------------------------------------
#
# A rule's formula is written to Gordium's reading. An answer (the architects' or the City's) to the reading's
# question that doesn't pick that very reading (`reading: <the finding's id>`) may say something else, and the
# formula can't know: the rule's rows need review, naming the answer and the reading, never the formula's result,
# until Gordium's rule is updated to the answer. An answer with no `reading` overrules too: code can't tell it agrees
# (never a false pass). Only an exact pick keeps the formula's result.

OVERRULED = ("{who} answered the question Gordium's reading{where} settles, on {date}: \"{answer}\" Gordium's "
             "rule is still written to its reading (\"{reading}\"), so its result isn't taken until Gordium's rule "
             "is updated to your answer.")


def _quoted(text) -> str:
    """Text to quote on one line: its spaces closed up, its own double quotes made single (never quotes in quotes)."""
    return " ".join(str(text or "").split()).replace('"', "'")


def _overruling(rule: dict, f: dict) -> dict | None:
    """The first answer to reading `f`'s question that doesn't pick `f` by its id, or None."""
    for a in _list(rule.get("answers")):
        if isinstance(a, dict) and a.get("question") == f.get("question"):
            if f.get("id") is None or a.get("reading") != f.get("id"):
                return a
    return None


def overruled_words(holder: dict, f: dict, a: dict, section: str | None = None) -> str:
    """The row's reason: who answered, when, the answer, and the reading the rule is still written to."""
    said = _quoted(a.get("answer"))
    said += "" if said.rstrip("'’”)").endswith((".", "?", "!")) else "."   # its own full stop (inside its quotes)
    return OVERRULED.format(who=" ".join(str(a.get("answered_by") or "someone").split()),
                            date=a.get("answered_on"), answer=said, reading=_quoted(first_sentence(f.get("answer"))),
                            where=f" ({section})" if section else "")


def _readings_of_rule(rule: dict) -> list[dict]:
    return [f for f in _list(rule.get("findings")) if isinstance(f, dict) and f.get("kind") == "reading"]


def overruled(rule) -> str | None:
    """Why a rule's own rows need review because an answer overrules one of its own readings, or None. Read by
    rulebook._outcome (every result goes through it) and parts.rows (each part's row, and its "none" row)."""
    if not isinstance(rule, dict):
        return None
    for f in _readings_of_rule(rule):
        if (a := _overruling(rule, f)) is not None:
            return overruled_words(rule, f, a)
    return None


def formula_only(rule: dict) -> dict:
    """The rule without its answers: what its worked examples test (the formula as written), so an answer never
    makes a rulebook's examples fail (its rows say so instead)."""
    return {k: v for k, v in rule.items() if k != "answers"} if isinstance(rule, dict) else rule


def overruled_on(rules: list, section_of=None) -> dict[str, list[dict]]:
    """{rule id: [{"when", "why"}]}: another rule's reading, listed in its `also_decides`, that an answer overrules,
    for the rows of each rule it decides (`overrules` picks those its `when` doesn't rule out)."""
    by_id = {r["id"]: r for r in rules if isinstance(r, dict) and isinstance(r.get("id"), str)}
    out: dict[str, list[dict]] = {}
    for holder in rules:
        if not isinstance(holder, dict) or not isinstance(holder.get("id"), str):
            continue
        for f in _readings_of_rule(holder):
            a = _overruling(holder, f)
            if a is None:
                continue
            for e in map(_entry, _list(f.get("also_decides"))):
                if e and e[0] in by_id and e[0] != holder["id"]:
                    section = section_of(holder) if section_of else None
                    out.setdefault(e[0], []).append({"when": e[1], "why": overruled_words(holder, f, a, section)})
    return out


def overrules(entries: list, values, kinds) -> str | None:
    """The first of a rule's overruled_on entries whose `when` this row's values don't rule out (decides: a row
    without values, or one they can't answer, is overruled), or None."""
    return next((e["why"] for e in entries or [] if decides(e, values, kinds)), None)


def overruled_ids(rules: list) -> set[str]:
    """The ids of every rule an overruled reading decides: its own rule's, and each its `also_decides` names
    (whatever its `when`: code that reads a rule's formula for a value of its own, not a row, can't say which rows the
    reading settles, so it takes none of them; GOD-198 review round 2)."""
    rules = [r for r in rules or [] if isinstance(r, dict)]
    return ({r["id"] for r in rules if isinstance(r.get("id"), str) and overruled(r)} | set(overruled_on(rules)))
