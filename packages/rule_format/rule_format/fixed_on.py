"""How a per-part rule's result is fixed in the model: on the element's type, or on its placement (GOD-17).

A rule's `fixed_on:` (rule data) is `type` or `placement`; the results pane groups a rule's repeated results by cause
and splits a group by Revit type (`type`) or by level (`placement`). It is display only: no check, verdict or approval
reads it (it is not in the approval fingerprint, rulebook.APPROVED_FIELDS). Each rule's tag is the reviewed table's
(fixed_on.yaml) reading of the part measures its `check` and `met_when` read, or the table's per-rule override where
it gives one (derive), held there by
tests/test_fixed_on.py. Why: docs/decisions/2026-12-17_group_repeated_results.md.
"""

from pathlib import Path

import yaml

from . import formula, parts
from .formula import FormulaError

TABLE_FILE = Path(__file__).with_name("fixed_on.yaml")
VALUES = ("type", "placement")
FIELD = "fixed_on"
_TABLE = None


def table() -> dict:
    """The reviewed table (fixed_on.yaml): {kinds, type, qualifiers, neither} (sets) and overrides ({rule id: type,
    placement or none}), read once."""
    global _TABLE
    if _TABLE is None:
        raw = yaml.safe_load(TABLE_FILE.read_text(encoding="utf-8"))
        _TABLE = {k: frozenset(raw.get(k) or []) for k in ("kinds", "type", "qualifiers", "neither")}
        _TABLE["overrides"] = dict(raw.get("overrides") or {})
    return _TABLE


def part_measures(rule: dict) -> set[str]:
    """The part measures a rule's `check` and `met_when` read (its limit; never applies_when or review_when, which say
    where it applies or why a person checks)."""
    kind = rule.get("for_each")
    names: set[str] = set()
    for field in ("check", "met_when"):
        if isinstance(rule.get(field), str):
            try:
                names |= formula.names(rule[field])
            except FormulaError:
                pass
    return names & set(parts.measure_kinds(kind)) if isinstance(kind, str) else set()


def derive(rule: dict) -> str | None:
    """The table's tag for a rule: `type` when every part measure it limits is a type's, `placement` when none is,
    None when they mix, it limits none (but qualifiers) or a room's rating its walls set (neither), or its parts aren't
    drawn elements (fixed_on.yaml kinds); a rule the table overrides by hand, its override (none: no tag)."""
    t = table()
    if rule.get("id") in t["overrides"]:                     # read by hand (the table's overrides, each with why)
        said = t["overrides"][rule["id"]]
        return said if said in VALUES else None
    if rule.get("for_each") not in t["kinds"]:
        return None
    limited = part_measures(rule) - t["qualifiers"]
    if not limited or limited & t["neither"]:
        return None
    if limited <= t["type"]:
        return "type"
    return "placement" if not limited & t["type"] else None


def problems(rule: dict) -> list[str]:
    """A rule's `fixed_on` well-formed: one of VALUES, on a rule for each part only."""
    if FIELD not in rule:
        return []
    value = rule[FIELD]
    if value not in VALUES:
        return [f"fixed_on: one of {VALUES} (how a result is fixed in the model), got {value!r}"]
    if "for_each" not in rule:
        return ["fixed_on only goes with 'for_each' (a rule for each part)"]
    return []
