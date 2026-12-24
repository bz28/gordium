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
  The ids are data, checked by `also_decides_problems`, never guessed from shared fact names.

An answer from the architects or the City outranks a reading and replaces it (as interpretations.finding does): one
that picks the reading (`reading: <its id>`) is shown as the answer, with who gave it; one to the same question that
picks anything else drops the reading's line.

The words (`reading_line`): "Gordium's reading · confirm with the City zoning office: <its first sentence>". The
reader of a pane is the architect, so a reading the architects confirm reads "Gordium's reading · yours to confirm:
…" (the coordinator, 2026-12-24). Another rule's reading names its section: "Gordium's reading (1006.2.2.6) · …".
"""

import re

ARCHITECTS = "the architects"
YOURS = "yours to confirm"


def confirm_words(confirm_with: str | None) -> str:
    """Who confirms a reading, as the architect reads it in their own pane: "yours to confirm" where it is the
    architects, else "confirm with <them>" (the City zoning office, the building department)."""
    who = " ".join(str(confirm_with or "").split())
    if not who or who.lower() == ARCHITECTS or who.lower().startswith(ARCHITECTS + " "):
        return YOURS
    return f"confirm with {who}"


def prefix(confirm_with: str | None, section: str | None = None) -> str:
    """"Gordium's reading · yours to confirm" (with " (1006.2.2.6)" after "reading" for another rule's reading)."""
    where = f" ({section})" if section else ""
    return f"Gordium's reading{where} · {confirm_words(confirm_with)}"


def first_sentence(answer: str) -> str:
    """A finding's answer up to its first sentence's end (a full stop followed by a space and a capital, or the end),
    without the full stop: "Only where the building is equipped with a 13D system"."""
    text = " ".join(str(answer or "").split())
    m = re.search(r"\.\s+(?=[A-Z(\"“])", text)
    return (text[:m.start()] if m else text).rstrip(".").strip()


def reading_line(finding: dict, section: str | None = None) -> str:
    """The one line a row shows for a reading."""
    return f"{prefix(finding.get('confirm_with'), section)}: {first_sentence(finding.get('answer'))}"


def _who(a: dict) -> str:
    return f"answered by {a.get('answered_by')}, {a.get('answered_on')}"


def _as_shown(rule: dict, f: dict) -> dict | None:
    """A reading as it is shown, or None where an answer replaces it with another reading."""
    for a in rule.get("answers") or []:
        if not isinstance(a, dict) or a.get("question") != f.get("question"):
            continue
        if a.get("reading") == f.get("id"):
            return {"kind": "answer", "text": f"{' '.join(str(a.get('answer')).split())} ({_who(a)})"}
        return None
    return {"kind": "reading"}


def _first_source(f: dict) -> dict:
    return next((s for s in f.get("sources") or [] if isinstance(s, dict) and s.get("file")), {})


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
        for f in holder.get("findings") or []:
            if not isinstance(f, dict) or f.get("kind") != "reading":
                continue
            shown = _as_shown(holder, f)
            if shown is None:
                continue
            for target in [holder.get("id")] + [t for t in f.get("also_decides") or [] if t in by_id]:
                own = target == holder.get("id")
                section = None if own or section_of is None else section_of(holder)
                text = shown["text"] if shown["kind"] == "answer" else reading_line(f, section)
                out.setdefault(target, []).append({"id": f.get("id"), "holder": holder.get("id"),
                                                   "kind": shown["kind"], "confirm_with": f.get("confirm_with"),
                                                   "text": text, "source": _first_source(f)})
    for rid, got in out.items():
        own = [g for g in got if g["holder"] == rid]
        out[rid] = own + [g for g in got if g["holder"] != rid]
    return out


def also_decides_problems(rules: list) -> list[str]:
    """Each reading's `also_decides`: a list of the ids of other rules in the same rulebook (not the finding's own,
    not a flag), each once."""
    kinds = {r["id"]: r.get("kind") for r in rules if isinstance(r, dict) and isinstance(r.get("id"), str)}
    p = []
    for r in rules:
        if not isinstance(r, dict):
            continue
        for f in r.get("findings") or []:
            if not isinstance(f, dict) or "also_decides" not in f:
                continue
            where = f"{r.get('id')}: finding {f.get('id')!r}"
            ids = f["also_decides"]
            if f.get("kind") != "reading":
                p.append(f"{where}: only a reading has 'also_decides' (the rules whose result it settles)")
            if not (isinstance(ids, list) and ids and all(isinstance(i, str) for i in ids)):
                p.append(f"{where}: 'also_decides' must be a non-empty list of rule ids")
                continue
            if len(set(ids)) != len(ids):
                p.append(f"{where}: 'also_decides' lists a rule twice")
            for i in ids:
                if i == r.get("id"):
                    p.append(f"{where}: 'also_decides' names its own rule (its own rows show it already)")
                elif i not in kinds:
                    p.append(f"{where}: 'also_decides' names {i!r}, which isn't a rule in this rulebook")
                elif kinds[i] != "rule":
                    p.append(f"{where}: 'also_decides' names {i!r}, a {kinds[i]}, not a rule")
    return p
