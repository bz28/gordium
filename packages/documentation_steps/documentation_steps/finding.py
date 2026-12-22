"""What the pane shows: one item per thing checked, in the shape of Gordium's own answer (design_checker/ui_data.py):
`view.items[]`, each with its status, the code it stands on and, in review, its `asks[]`."""

FAILS, REVIEW, PASSES = "does_not_comply", "needs_review", "complies"
# an ask's kind (checker_ui_data.md, C1): the architect states a fact or a mark; changes the model; decides; confirms
MARK, FIX, DECIDE, CONFIRM = "mark", "fix_model", "decide", "confirm"
FAIL, NEEDS, ARCHITECT, PASS = "fail", "needs_input", "architect_review", "pass"
FILTERS = [(FAIL, "Fail"), (NEEDS, "Needs input"), (ARCHITECT, "Architect review"), (PASS, "Pass")]


def ask(kind: str, key: str, headline: str, elements=(), **more) -> dict:
    return {"kind": kind, "key": key, "headline": headline, "elements": list(elements), **more}


def item(id: str, step: int, rule: str, name: str, status: str, section: str, quote: str, *, asks=(), level=None,
         elements=(), reason=None, **more) -> dict:
    """One item. A row in review always asks something, and a row that asks is never a pass."""
    asks = list(asks)
    if (status == REVIEW) != bool(asks):
        raise ValueError(f"{id}: {status} with {len(asks)} asks")
    if not section:
        raise ValueError(f"{id}: no code section")
    return {"id": id, "step": step, "group": f"step {step:02}", "rule": rule, "name": name, "status": status, "filter": filter_of(status, asks),
            "level": list(level or []), "elements": list(elements), "code": {"document": "2025 BCNYS", "section": section, "quote": quote},
            "reason": reason, "asks": asks, **more}


def filter_of(status: str, asks: list) -> str:
    """The pane's filter. Anything not known to pass or fail is input or review, never a pass."""
    if status == FAILS:
        return FAIL
    if status == PASSES and not asks:
        return PASS
    return NEEDS if any(a["kind"] in (MARK, FIX) for a in asks) else ARCHITECT


def counts(items: list[dict]) -> list[dict]:
    """The filters, each counting tasks: one question asked of many rooms is one task (one `key`)."""
    out = []
    for key, label in FILTERS:
        mine = [i for i in items if i["filter"] == key]
        tasks = {a["key"] for i in mine for a in i["asks"][:1]} if key in (NEEDS, ARCHITECT) else {i["id"] for i in mine}
        out.append({"key": key, "label": label, "count": len(tasks)})
    return out


def view(items: list[dict]) -> dict:
    """The answer as Gordium's own pane takes one (Answers.cs, CheckResult.Parse): its worst status, and that in words."""
    worst = next(s for s in (FAILS, REVIEW, PASSES) if s == PASSES or any(i["status"] == s for i in items))
    return {"items": items, "state": worst, "summary": ", ".join(f"{c['label']} {c['count']}" for c in counts(items))}
