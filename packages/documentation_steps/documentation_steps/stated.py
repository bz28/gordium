"""What the architect stated, as the marks keep it: "accessory=Yes; seats=120" on a Room or on Project Information.
Readable in Revit's own Properties, and read back strictly: a fact or an answer the tables don't have is left out (so it
is asked again), never taken for another."""
from . import tables


def read(text: str | None, scope: str) -> dict:
    out, twice = {}, set()
    for part in (text or "").split(";"):
        key, eq, value = part.partition("=")
        fact = tables.facts().get(key.strip())
        if not eq or fact is None or fact["scope"] != scope:
            continue
        if (v := value_of(fact, value.strip())) is not None:
            if out.setdefault(key.strip(), v) != v:
                twice.add(key.strip())                # two answers to one question: neither
    return {k: v for k, v in out.items() if k not in twice}


def value_of(fact: dict, text):
    """The fact's value from its words, or None when it isn't one of them."""
    text = str(text).strip()
    if "number" in fact:
        return int(text) if text.isascii() and text.isdecimal() and len(text) <= 9 and int(text) >= fact["number"]["min"] else None
    if fact.get("groups"):
        return text if text in tables.all_groups() and text != "none" else None
    return text if text in fact["answers"] else None


def write(facts: dict) -> str:
    return "; ".join(f"{k}={facts[k]}" for k in tables.facts() if facts.get(k) is not None)
