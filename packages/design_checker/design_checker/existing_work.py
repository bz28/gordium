"""Work on an existing building: what the Building Code of New York State's answers mean when the work is a
renovation, a change of use or an addition (docs/decisions/2026-11-29_ny_existing_building_code.md, part b).

The 2025 Existing Building Code of New York State (EBCNYS, 19 NYCRR Part 1227) governs work on an existing building,
by one of three methods the applicant selects (301.3): prescriptive (Chapter 5: the BCNYS for new construction),
work area (Chapters 6 to 12: its own egress limits, some stricter than the BCNYS's) or performance (Chapter 13: a
scored evaluation). Gordium checks the BCNYS's rules; until the EBCNYS's own are drafted (parts c to g), a BCNYS answer
is the EBCNYS's only where it can't be wrong for a renovation. This module is that guard, plain code over the
architect's statements (the building block's `existing_building_work` and `existing_building_method`), never AI:

- **New building** (`existing_building_work` stated No): the BCNYS's answers stand, unchanged.
- **Not stated** (missing data, principle 4): one needs-review line asks the question; fails stand (a fail is never
  a false pass); every pass needs review, since the project may be work on an existing building, where no pass of
  the BCNYS's alone is the EBCNYS's answer (below). The Revit add-in's Setup asks the question of every project, so
  a check without it is one sent with "Check now anyway", or from a host that doesn't ask yet.
- **Work on an existing building** (stated Yes): one line says the EBCNYS governs. Every pass needs review: on the
  rules the EBCNYS can make stricter (TIGHTENED, the walk in the law's records) a renovation could pass the BCNYS and
  fail the EBCNYS; on every other, a repair keeps the level of protection the existing means of egress has (401.2,
  404.1, under any method: 301.2) and an alteration the building's existing safety (701.2, 703.1, 704.1), which the
  model can't show (part b's review round, skeptic 2); under the performance method the building is scored, not held
  to these limits. A fail needs review too: the existing building may keep what it has (101.4.2) or the EBCNYS may set
  its own limit, which a later part checks. Passes come back as the EBCNYS's own rules are drafted (parts c to g) and
  a fact says what the work is.

Only the Building Code's law is guarded (state.yaml scope building_code); a house's code is a later plan."""

from __future__ import annotations

import functools
from pathlib import Path

from rule_format.rulebook import REPO, load

from . import present

EXISTING = "existing_building_work"
METHOD = "existing_building_method"
METHODS = ("prescriptive", "work_area", "performance")
SCOPE = "building_code"                     # the law the guard applies to (state.yaml scope)
# the BCNYS's rules the EBCNYS can make stricter, each with the EBCNYS's words (part b's walk; a law's records)
RECORDS = (REPO / "regulations/jurisdictions/new_york/new_york_state_existing_building/records/"
           "bcnys_rules_the_ebcnys_can_tighten.yaml")

QUESTION_ID = "existing_building.question"
QUESTION_NAME = "New building, or work on an existing building?"
QUESTION_WHY = ("Not stated (Gordium: Project work). Work on an existing building (an alteration, a change of use or an "
                "addition) is governed by the 2025 Existing Building Code of New York State (19 NYCRR Part 1227), so "
                "until it is stated no row passes on the Building Code alone: {rows}. Stated a new building, the "
                "Building Code's passes stand")
GOVERNS_ID = "existing_building.governs"
GOVERNS_NAME = "Work on an existing building: the Existing Building Code governs"
GOVERNS_WHY = ("Stated work on an existing building, so the 2025 Existing Building Code of New York State governs (19 "
               "NYCRR Part 1227), by the method the applicant selects ({method}; 301.3). Gordium checks the Building "
               "Code's limits, which aren't the Existing Building Code's answer yet: every pass and fail needs review "
               "(repairs and alterations keep the existing level of protection, 401.2, 404.1, 701.2, 704.1; the "
               "existing building may keep what it has, 101.4.2; the Existing Building Code sets limits of its own). "
               "The Fire Code of New York State's Chapter 11 also binds work on an existing building (101.2.2): a "
               "person's check")
TIGHTENED_WHY = ("The Building Code's limit is met, but for work on an existing building the Existing Building Code "
                 "can be stricter here ({sections}){unstated}: a person checks")
UNSTATED = ", and whether this is a new building isn't stated"
LEVEL_WHY = ("The Building Code's limit is met, but for work on an existing building a repair keeps the level of "
             "protection the existing means of egress has (Existing Building Code 401.2, 404.1) and an alteration the "
             "building's existing safety (701.2, 704.1), which the model can't show{unstated}: a person checks")
PERFORMANCE_WHY = ("The Building Code's limit is met, but under the performance method (Existing Building Code Chapter "
                   "13) the building is scored, not held to these limits: a person checks")
FAIL_WHY = ("The Building Code's limit isn't met, but for work on an existing building the existing building may keep "
            "what it has (101.4.2) or the Existing Building Code may set its own limit (its Chapters 5, 8 to 10 and "
            "12): a person checks")
# what the guard records on a row it turns (panel_data.causes reads it): not stated, the Setup question settles it (a
# fact the architect states); stated existing, a person checks it against the Existing Building Code
ROW_KEY = "existing_work"
UNSTATED_ROW, EXISTING_ROW = "unstated", "existing"
ASK_WORDS = ("New building, or work on an existing building? Not stated (Gordium: Project work): stated a new "
             "building, this row's Building Code answer stands")
DECIDE_WORDS = ("Work on an existing building: the Existing Building Code governs this row, which Gordium doesn't "
                "check yet: a person checks it")
METHOD_WORDS = {"prescriptive": "prescriptive, Chapter 5", "work_area": "work area, Chapters 6 to 12",
                "performance": "performance, Chapter 13", None: "the method not stated"}


@functools.lru_cache(maxsize=1)
def tightened() -> dict[str, list[str]]:
    """The BCNYS rule ids the EBCNYS can make stricter, each with the EBCNYS sections that can (the records' walk)."""
    data = load(RECORDS) or {}
    return {r["id"]: list(r.get("ebcnys") or []) for r in data.get("rules") or [] if r.get("verdict") == "stricter"}


def facts(given: dict) -> tuple[bool | None, str | None]:
    """(work on an existing building: True, False or None when not stated; the method or None)."""
    existing = given.get(EXISTING)
    method = given.get(METHOD)
    return (existing if isinstance(existing, bool) else None), (method if method in METHODS else None)


def _review(i: dict, why: str) -> dict:
    """An item turned to needs review, its reason first, the Building Code's own words kept after it."""
    reason = f"{why}. {i.get('reason') or ''}".strip()
    detail = dict(i.get("detail") or {})
    detail["line"] = reason
    return {**i, "status": present.REVIEW, "mark": present.MARK[present.REVIEW], "reason": reason, "detail": detail}


def apply(law: dict, items: list[dict], rows: list[dict], results: dict, given: dict, own_item) -> list[dict]:
    """The law's items with the guard applied (rows and results changed in place to match); `own_item(id, name,
    status, reason)` makes the law's own line. A law other than the Building Code's is returned as it is."""
    if law.get("scope") != SCOPE:
        return items
    existing, method = facts(given)
    if existing is False:
        return items
    stricter = tightened()
    names = {r["id"]: r for r in law.get("rules") or [] if isinstance(r, dict)}

    def why_pass(rule_id: str) -> str | None:
        if existing and method == "performance":
            return PERFORMANCE_WHY
        unstated = UNSTATED if existing is None else ""
        if rule_id in stricter:
            return TIGHTENED_WHY.format(sections=", ".join(stricter[rule_id]) or "its Chapters 5, 8 to 10 and 12",
                                        unstated=unstated)
        return LEVEL_WHY.format(unstated=unstated)

    def why(rule_id: str | None, outcome: str) -> str | None:
        if not rule_id or (names.get(rule_id) or {}).get("kind") != "rule":
            return None
        if outcome == "pass":
            return why_pass(rule_id)
        if outcome == "fail" and existing:
            return FAIL_WHY
        return None

    out = []
    for i in items:
        outcome = {present.COMPLIES: "pass", present.FAILS: "fail"}.get(i.get("status"))
        w = why(i.get("rule"), outcome) if outcome else None
        out.append(_review(i, w) if w else i)
    for r in rows:
        w = why(r.get("rule"), r.get("outcome"))
        if w:
            r["outcome"] = "needs_review"
            r[ROW_KEY] = EXISTING_ROW if existing else UNSTATED_ROW
            r["reason"] = f"{w}. {r.get('reason') or ''}".strip()
            r["line"] = f"{w}. {r.get('line') or ''}".strip()
    for key, outcome in list(results.items()):
        if why(key, outcome):
            results[key] = "needs_review"
    if existing is None:
        changed = sorted({i["rule"] for i, before in zip(out, items) if i is not before and i.get("rule")})
        out.insert(0, own_item(QUESTION_ID, QUESTION_NAME, present.REVIEW, QUESTION_WHY.format(
            rows=(f"{len(changed)} row{'s' if len(changed) != 1 else ''} turned to needs review ("
                  + ", ".join(names[c].get("title") or c for c in changed) + ")") if changed
            else "no row passed in this check")))
    else:
        out.insert(0, own_item(GOVERNS_ID, GOVERNS_NAME, present.REVIEW,
                               GOVERNS_WHY.format(method=METHOD_WORDS[method])))
    return out
