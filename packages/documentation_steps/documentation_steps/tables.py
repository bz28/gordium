"""The rule tables (rules/*.yaml), read once and checked as they are read."""
from dataclasses import dataclass, field
from functools import cache
from pathlib import Path

import yaml

RULES = Path(__file__).parent / "rules"


@cache
def _read(name: str):
    return yaml.safe_load((RULES / f"{name}.yaml").read_text(encoding="utf-8"))


@dataclass(frozen=True)
class Use:
    id: str
    label: str
    list: str
    table: str
    load: str | None = None
    assembly: bool = False
    hazard: bool = False
    main: object = True            # False: takes the group it serves; "accessory": only when it isn't accessory
    names: tuple = field(default=())


@cache
def uses() -> dict[str, Use]:
    out = {}
    for u in _read("uses")["uses"]:
        use = Use(**{**u, "names": tuple(u["names"])})
        if use.id in out or use.table not in _read("decisions")["tables"]:
            raise ValueError(f"uses.yaml: {use.id} is given twice or names no table")
        out[use.id] = use
    return out


@cache
def by_label() -> dict[str, Use]:
    return {u.label.casefold(): u for u in uses().values()}


def ignored() -> frozenset:
    return frozenset(_read("uses")["ignore"])


def weak() -> frozenset:
    return frozenset(_read("uses")["weak"])


@cache
def groups() -> dict[str, dict]:
    """The 26 groups of Section 302.1, in the code's order."""
    return _read("groups")["groups"]


@cache
def all_groups() -> dict[str, dict]:
    """The groups, then the answer that isn't one: none."""
    return {**groups(), **_read("groups")["other"]}


def group_label(g: str) -> str:
    """"A-2 Assembly"; "No group needed" as it is."""
    name = all_groups()[g]["name"]
    return f"{g} {name}" if g in groups() else name


def facts() -> dict[str, dict]:
    return _read("facts")["facts"]


def stages() -> list[dict]:
    return _read("steps")["stages"]


# Table 1004.5's factors are the Building Code rulebook's own record (one copy in the repository, checked there against the
# code's second reading), read from the regulations folder rather than copied here.
LOAD_FACTORS = (Path(__file__).resolve().parents[3] / "regulations/jurisdictions/new_york/new_york_state_building"
                / "5_building_code_rules/drafted/records/occupant_load_factors.yaml")


@cache
def load_factors() -> dict[str, dict]:
    return yaml.safe_load(LOAD_FACTORS.read_text(encoding="utf-8"))["functions"]


@cache
def rows(use: Use) -> tuple:
    """The rows that give this use its group, in order: hazardous materials first, then the small-assembly rows, then
    its own table."""
    d = _read("decisions")
    got = (d["hazard"] if use.hazard else []) + (d["assembly"] if use.assembly else []) + d["tables"][use.table]
    return tuple(got)
