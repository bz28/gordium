"""A change of occupancy (2025 Existing Building Code of New York State, Chapter 10): Table 1011.5's means of egress
hazard categories, and which way a stated change goes (docs/decisions/2026-11-29_ny_existing_building_code.md, part d2).

The table's categories are read from its printed rows (TABLE_1011_5: each row's words as the book prints them, p.75
lines 35 to 39, quoted again in the rulebook's 1011.5.1 rule, which `python -m rule_format` checks word for word against
the book), never typed: "A" is every Group A, "H" every Group H, and "R-4, Condition 2" and "R-4, Condition 1" put Group
R-4 in two categories, since the groups Gordium is told (Gordium: Occupancy groups) don't say an R-4's condition.

Which way a change goes, from the groups stated before it (`previous_occupancy_groups`, Gordium: Previous occupancy
groups) and after it (`occupancy_groups`): plain code, never AI. Without knowing which part of the building had which
group, only what holds for every pairing of a group before with a group after is said:

- `higher`: every group after is in a higher hazard category (a lower number) than every group before: 1011.5.1.
- `equal_or_lower`: every group after is in the same or a lower hazard category (a higher number) than every group
  before: 1011.5.2.
- `mixed`: some pairing is each.

And `whole`: the two lists share no group, so no part of the building kept its group (a part that didn't change would
have the same group before and after): every part changed its classification, and Section 1011 reaches the whole
building's means of egress (1005.1: "Means of egress in portions of buildings undergoing a change of occupancy
classification shall comply with Section 1011"). A shared group may be a part that didn't change, whose egress
Chapter 10 doesn't reach."""

from __future__ import annotations

import re

from . import code_scope

PREVIOUS = "previous_occupancy_groups"
GROUPS = "occupancy_groups"
# Table 1011.5's rows, as printed (p.75 lines 35-39; the rulebook's general.ebc_1011_5_1_means_egress_higher_hazard
# quotes them, so they are checked against the book)
TABLE_1011_5 = (
    "1 (Highest Hazard) H",
    "2 I-2; I-3; I-4",
    "3 A; E; I-1; M; R-1; R-2; R-4, Condition 2",
    "4 B; F-1; R-3; R-4, Condition 1; S-1",
    "5 (Lowest Hazard) F-2; S-2; U",
)
TABLE_PAGE, TABLE_LINES = 75, (35, 39)
HIGHER, EQUAL_OR_LOWER, MIXED = "higher", "equal_or_lower", "mixed"


def _groups_of(name: str) -> tuple[str, ...]:
    """The Building Code's groups a table cell names: "A" every Group A, "H" every Group H, "R-4, Condition 2" R-4."""
    name = re.sub(r",\s*Condition \d$", "", name.strip())
    if name in code_scope.GROUPS:
        return (name,)
    found = tuple(g for g in code_scope.GROUPS if g.split("-")[0] == name)
    if not found:
        raise ValueError(f"Table 1011.5 names {name!r}, which is no group Gordium knows")
    return found


def categories() -> dict[str, frozenset[int]]:
    """Each group's hazard categories by Table 1011.5 (Group R-4's two: its condition isn't stated)."""
    out: dict[str, set[int]] = {}
    for row in TABLE_1011_5:
        m = re.match(r"(\d) (?:\((?:Highest|Lowest) Hazard\) )?(.+)$", row)
        number, cells = int(m.group(1)), m.group(2)
        for cell in cells.split("; "):
            for g in _groups_of(cell):
                out.setdefault(g, set()).add(number)
    missing = set(code_scope.GROUPS) - set(out)
    if missing:
        raise ValueError(f"Table 1011.5 doesn't place {sorted(missing)}")
    return {g: frozenset(v) for g, v in out.items()}


CATEGORIES = categories()


def direction(before, after) -> str | None:
    """higher, equal_or_lower or mixed (module docstring), or None where either list isn't a list of groups."""
    if not (_is_groups(before) and _is_groups(after)):
        return None
    pairs = [(a, b) for a in after for b in before]
    higher = [max(CATEGORIES[a]) < min(CATEGORIES[b]) for a, b in pairs]
    lower = [min(CATEGORIES[a]) >= max(CATEGORIES[b]) for a, b in pairs]
    if all(higher):
        return HIGHER
    if all(lower):
        return EQUAL_OR_LOWER
    return MIXED


def whole(before, after) -> bool:
    """Every part of the building changed its classification: the two lists share no group (module docstring)."""
    return _is_groups(before) and _is_groups(after) and not set(before) & set(after)


def _is_groups(v) -> bool:
    return isinstance(v, list) and bool(v) and all(g in CATEGORIES for g in v)


def words(groups) -> str:
    """"B (category 4), R-4 (category 3 or 4)": each group with its Table 1011.5 category."""
    def one(g):
        c = sorted(CATEGORIES[g])
        return f"{g} (category {' or '.join(str(n) for n in c)})"
    return ", ".join(one(g) for g in groups)
