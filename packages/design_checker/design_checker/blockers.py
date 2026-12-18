"""Whose fix a blocker is (GOD-18): "Your fix" (the model to fix, or a fact to state) or "Gordium can't measure this yet"
(a limit of Gordium's own), for each ask a row in review makes, from one reviewed table (blockers.yaml). Plain code, no AI.

An ask whose words carry a reason the route measuring gives (model_measurement/routes/stops.py) is that reason's (its
key found by matching the reason's own words: the measuring passes words, never keys); any other by its kind. A
decision, a check against the code's words or an open question about the law is no blocker: it gets no owner. A
Gordium limit is never said as "Fix the model": its headline says Gordium can't measure it yet (headline). Display only:
no status, verdict or count reads it. Why: docs/decisions/2026-12-17_blockers.md.
"""

import functools
import re
from pathlib import Path

import yaml

TABLE_FILE = Path(__file__).with_name("blockers.yaml")
YOU, GORDIUM = "you", "gordium"
OWNERS = (YOU, GORDIUM)
HEADLINE_MAX = 100                       # a headline is a line (ui_data's asks: at most 100 characters)
_TABLE = None
_PATTERNS = None


def table() -> dict:
    """The reviewed table: {kinds: {kind: owner}, gordium: set of route reasons, you: set of route reasons}, read once."""
    global _TABLE
    if _TABLE is None:
        raw = yaml.safe_load(TABLE_FILE.read_text(encoding="utf-8"))
        _TABLE = {"kinds": dict(raw.get("kinds") or {}), GORDIUM: frozenset(raw.get(GORDIUM) or []),
                  YOU: frozenset(raw.get(YOU) or [])}
    return _TABLE


def _patterns() -> list[tuple[str, list[str], int, re.Pattern]]:
    """Each route reason as a pattern of its words (each blank any words), with its non-empty fixed pieces in order (a
    plain search before the pattern) and how many fixed characters it has (the most specific reason wins), most specific first."""
    global _PATTERNS
    if _PATTERNS is None:
        from model_measurement.routes.stops import STOPS
        out = []
        for key, words in STOPS.items():
            pieces = re.split(r"\{[^{}]*\}", words)
            pattern = re.compile("(?:.+?)".join(re.escape(p) for p in pieces), re.DOTALL)
            fixed = sum(len(p) for p in pieces)
            out.append((key, [p for p in pieces if p], fixed, pattern))
        _PATTERNS = sorted(out, key=lambda t: -t[2])
    return _PATTERNS


@functools.lru_cache(maxsize=4096)
def stop_of(words: str) -> str | None:
    """The route reason an ask's words carry (its key in routes/stops.py STOPS), the most specific one matching, or None.
    Many asks share one why (a door's reason on each of its rules), so each is worked out once; a reason's fixed pieces
    are found in order first, by plain search, the pattern only run on the few that hold them all."""
    if not isinstance(words, str) or not words:
        return None
    for key, pieces, fixed, pattern in _patterns():
        if fixed < 12 or not _in_order(words, pieces):
            continue
        if pattern.search(words):
            return key
    return None


def _in_order(words: str, pieces: list[str]) -> bool:
    at = 0
    for p in pieces:
        at = words.find(p, at)
        if at < 0:
            return False
        at += len(p)
    return True


def owner(ask: dict) -> tuple[str | None, str | None]:
    """An ask's (owner, route reason key): the route reason's owner where its words carry one, else its kind's; (None,
    None) for an ask that is no blocker (a decision, a check against the code's words, an open question)."""
    t = table()
    kind = ask.get("kind")
    if kind not in t["kinds"]:
        return None, None
    # a fact or mark the architect states (a mark naming its field) settles the row: theirs, whatever route reason its
    # words also name as the other way to settle it (review round 1: "say on the building that none do, or ...")
    if kind == "mark" and (ask.get("field") or ask.get("fields")):
        return YOU, stop_of(str(ask.get("why") or ""))
    stop = stop_of(str(ask.get("why") or ""))
    if stop is not None and stop in t[GORDIUM]:
        return GORDIUM, stop
    if stop is not None and stop in t[YOU]:
        return t["kinds"][kind] if kind == "measure" else YOU, stop
    return t["kinds"][kind], stop


def headline(ask: dict, measure_name: str | None) -> str:
    """A Gordium limit's headline, never "Fix the model" or "Mark … in the model": Gordium can't measure it yet, and a
    person checks it by hand. The measure named in brackets, as its plain name is (a noun or not: "holds stairs"), so the
    sentence reads whatever the name; left out where the line would run past HEADLINE_MAX."""
    for name in (measure_name, (measure_name or "").split(" (")[0]):    # its whole name, else without its gloss
        said = f"Gordium can't measure this yet ({name}): check it by hand"
        if name and len(said) <= HEADLINE_MAX:
            return said
    return "Gordium can't measure this yet: check it by hand"


def label(ask: dict, measure_name: str | None = None) -> dict:
    """The ask with its owner (and the route reason it carries), its headline a Gordium limit's where it is one and it
    would otherwise tell the architect to fix or mark the model."""
    who, stop = owner(ask)
    if who is None:
        return ask
    out = {**ask, "owner": who}
    if stop is not None:
        out["stop"] = stop
    if who == GORDIUM and ask.get("kind") in ("fix_model", "mark"):
        out["headline"] = headline(ask, measure_name)
    return out
