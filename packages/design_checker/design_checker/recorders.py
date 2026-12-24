"""What every recorder of the checker's answers checks before it writes (GOD-185).

A check drops a whole law when its rules can't be used: its frozen copy (the law certificate, rule_format/published.py)
missing or no longer matching the files, no rulebook, or one that can't be read. The answer then holds one needs-review
item for that law ("None of the Egress ... rules was used"), never a pass, but it is short of a whole law: recorded, it
would be kept as the checker's answer (a builder's permit-model replay once gave about 140 egress rows instead of
about 1000). So the answer lists each law dropped, with why (`dropped_laws`, egress.dropped_laws), and no recorder
writes while that list isn't empty: `refuse_dropped` stops it, saying which law and why. `publish_first` republishes
every stale certificate first (published.ensure), as goldens does, and stops where one can't be.

Kept light (no checker import), so a tool can call it before anything heavy is loaded. Plain code, no AI.
"""

from __future__ import annotations

DROPPED = "dropped_laws"          # the answer's list: [{law, title, why: [..], certificate}] (egress.dropped_laws)

NOT_WRITTEN = ("Stopped, nothing written: {what} is short of a whole law, so recording it would keep a check without "
               "that law's rules as if it were the checker's answer. {each}")
ONE = "The rules of {title} ({law}) weren't used: {why}."
HOW = (" Publish the law certificates (python -m rule_format publish) and run this again; if a law still can't be "
       "published, fix what it says first.")
UNPUBLISHED = "Stopped, nothing written: a law can't be published, so its rows would be recorded as needs review: {notes}"


def dropped(value) -> list[dict]:
    """Every law listed as dropped anywhere in `value` (an answer, a worker reply wrapping one, or a list of them),
    in order, each once."""
    out, seen, todo = [], set(), [value]
    while todo:
        v = todo.pop()
        if isinstance(v, dict):
            listed = v.get(DROPPED)
            if listed and not isinstance(listed, list):        # an unreadable list counts, never a clean answer
                listed = [{"law": "?", "title": "a law", "why": [f"its {DROPPED} can't be read: {listed!r}"[:300]]}]
            for law in listed or []:
                key = (str(law.get("law")) if isinstance(law, dict) else str(law),
                       tuple(law.get("why") or []) if isinstance(law, dict) else ())
                if key not in seen:
                    seen.add(key)
                    out.append(law if isinstance(law, dict) else {"law": str(law), "title": str(law), "why": []})
            todo += reversed([x for k, x in v.items() if k != DROPPED])
        elif isinstance(v, (list, tuple)):
            todo += reversed(list(v))
    return out


def words(laws: list[dict]) -> str:
    """Each dropped law in plain words: its name, its key and every reason."""
    return " ".join(ONE.format(title=law.get("title") or law.get("law"), law=law.get("law"),
                               why="; ".join(str(w) for w in law.get("why") or []) or "no reason given")
                    for law in laws)


def refusal(answer, what: str = "the checker's answer") -> str | None:
    """Why `answer` mustn't be recorded (each law it lists dropped, by name, with why), or None when it may be."""
    laws = dropped(answer)
    return NOT_WRITTEN.format(what=what, each=words(laws)) + HOW if laws else None


def refuse_dropped(answer, what: str = "the checker's answer") -> None:
    """Stops the recorder (SystemExit, the reasons on stderr) when `answer` lists a law dropped; else does nothing."""
    why = refusal(answer, what)
    if why:
        raise SystemExit(why)


def publish_first(ensure=None) -> None:
    """Every law certificate missing or stale published again (rule_format.published.ensure), or the recorder stops
    saying which couldn't be: a law that can't be published would be dropped from every answer it records."""
    if ensure is None:
        from rule_format.published import ensure
    notes = ensure()
    if notes:
        raise SystemExit(UNPUBLISHED.format(notes="; ".join(str(n) for n in notes)))
