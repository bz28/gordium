"""The building code export: one tab per chapter of each New York code Gordium checked (the Building Code, the
Residential Code: whichever the check ran), one row per clause, and a summary tab with which code governs and the
check's general lines about each code (Linear GOD-5). A line the code's contents list doesn't place (no chapter and
clause: the Existing Building Code's lines, until its contents are in Gordium) is on the summary tab, never left out.

Each row is one clause of the code (a piece of a section, as the law's contents list cuts it: "1006.2.1 Egress
based on occupant load and common path of egress travel distance"), over every rule Gordium ran on it and every part
of the building each was checked on:

- **Required:** each rule's requirement in Gordium's words, with its limit where the check worked one out.
- **Proposed:** what the design did, measured: each part's value where the check settled it (fails first). A value
  that needs review is never written as a number: the row counts those lines and says why under Non-conforming?.
- **Non-conforming?:** "Yes" only for a measured fail (each failing part named, with its value and the limit);
  "Needs review" with its short reason (what Gordium couldn't read, or that a person decides) when anything in the
  clause isn't settled; "No" only when every line complies; "Met as you stated" and "Not applicable" in words.
- **Notes:** the code's own words (each rule's first quote) and where they are (section, document, page).

Under each chapter's clauses, its sections and pieces Gordium doesn't check yet (the contents' "not brought in" and
"not checked yet"), so a chapter never reads as complete. Plain code over the check's own view: it decides nothing.
The full line of every part, with its whole reason, is on the report's Check tab."""

from __future__ import annotations

import re

from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.utils import get_column_letter

from excel_export import topics
from excel_export.worksheet import (COMPLIES, FAILS, MET, MET_WORDS, NEEDS_REVIEW, NOT_APPLICABLE, NOT_CHECKED,
                                    NOT_CHECKED_WORDS, _clean, _limit, _review_like, fail_rests_on, noted)

HEADERS = ["Clause", "Required", "Proposed", "Non-conforming?", "Notes"]
YES, NO = "Yes", "No"
NO_AS_NOTED = "No, as noted (confirm)"
SHOWN = 12                     # parts listed in one cell before "and N more"
REASONS = 3                    # distinct reasons listed before "and N more"
QUOTE = 600                    # characters of one quote before it is cut ("…")
SUMMARY = "Codes summary"
NOT_YET_TITLE = "Not checked by Gordium in this chapter (to review)"
MORE = "and {n} more (each on the Check tab)"


def _abbreviation(document: str) -> str:
    m = re.search(r"\(([A-Z]{3,})\)", document or "")
    return m.group(1) if m else (document or "Code")[:12]


def short_reason(item: dict) -> str:
    """Why a line needs review, short: what Gordium couldn't read (the measurements it lacks), else its reason with
    the part's own name taken off the front and cut at a sentence's length."""
    open_ = item.get("open") or {}
    if open_.get("measures"):
        return "not known yet: " + ", ".join(dict.fromkeys(_clean(m) for m in open_["measures"]))
    reason = _clean(item.get("reason"))
    element = _clean(item.get("element"))
    if element and reason.startswith(element + ": "):
        reason = reason[len(element) + 2:]
    if reason.startswith("A person checks this (Gordium doesn't decide it)"):
        return "a person checks this (Gordium doesn't decide it)"
    if len(reason) > 200:
        reason = reason[:200].rsplit(" ", 1)[0] + "…"
    return reason or "Gordium couldn't decide it"


def _not_applicable_why(item: dict) -> str:
    """Why a line doesn't apply, whole (never cut: its end may say it rests on the architect's statement, "as stated
    (…)"), without the part's name or a "Not applicable:" of its own."""
    reason = _clean(item.get("reason"))
    element = _clean(item.get("element"))
    if element and reason.startswith(element + ": "):
        reason = reason[len(element) + 2:]
    return re.sub(r"^not applicable:\s*", "", reason, flags=re.IGNORECASE) or "the rule doesn't apply here"


def _rests_on(item: dict) -> str:
    """What a noted pass rests on, without the part's own words: the reading the pane adds after "complies" ("Gordium's
    reading, to confirm: …"), so the same reading on many parts is said once and each different one is said."""
    said = noted(item)
    # (past the figures a pass under every reading says after "complies": each_part._span_said, GOD-134's round 1, F2;
    # never past a sentence or a clause, so a sentence after the figures is never cut at its first "(": round 2, F4)
    m = re.search(r":\s*complies(?: under every reading: (?:(?!\. |: )[^()])*?)?\s*\((.+)\)", said)
    return m.group(1) + said[m.end():] if m else said


def _part(item: dict) -> str:
    return _clean(item.get("element")) or _clean(item.get("name"))


def _listed(lines: list[str]) -> list[str]:
    return lines[:SHOWN] + ([MORE.format(n=len(lines) - SHOWN)] if len(lines) > SHOWN else [])


def clause_row(clause: str, items: list[dict]) -> dict:
    """One clause's row over all its lines (every rule, every part)."""
    rules = list(dict.fromkeys(i.get("rule") for i in items))
    required = []
    for rule in rules:
        mine = [i for i in items if i.get("rule") == rule]
        name = _clean(mine[0].get("rule_name")) or _clean(mine[0].get("name"))
        limits = list(dict.fromkeys(_limit(i) for i in mine if _limit(i)))
        required.append(f"{name}: {limits[0]}" if len(limits) == 1 else name)
    fails = [i for i in items if i.get("status") == FAILS]
    settled = fails + [i for i in items if i.get("status") == COMPLIES]
    # a settled line's value as measured; one the check gives no value for (its reason says it: "sill height 48 in,
    # needs ≤ 44 in") is said by its reason, a pass as "complies"
    proposed = _listed([f"{_part(i)}: {_clean(i.get('proposed'))}" if _clean(i.get("proposed")) else
                        f"{_part(i)}: {short_reason(i) if i.get('status') == FAILS else 'complies'}" for i in settled])
    reviews = [i for i in items if _review_like(i.get("status"))]
    met = [i for i in items if i.get("status") == MET]
    if reviews:
        proposed.append(f"{len(reviews)} line{'s' if len(reviews) > 1 else ''} not settled: no value written "
                        f"(see Non-conforming?)")
    if met:
        proposed.append(f"{len(met)} met as you stated")
    words = []
    if fails:
        words = [YES] + _listed([(f"{_part(i)}: {_clean(i.get('proposed'))} ({_limit(i)} required)"
                                  if _clean(i.get("proposed")) and _limit(i) else f"{_part(i)}: {short_reason(i)}")
                                 + (f" (rests on: {fail_rests_on(i)})" if fail_rests_on(i) else "")
                                 for i in fails])
    if reviews:
        reasons = list(dict.fromkeys(short_reason(i) for i in reviews))
        head = NOT_CHECKED_WORDS if all(i.get("status") == NOT_CHECKED for i in reviews) else NEEDS_REVIEW
        said = f"{head}: " + "; ".join(reasons[:REASONS])
        if len(reasons) > REASONS:
            said += f"; and {len(reasons) - REASONS} more reasons (each on the Check tab)"
        words.append(("Also " + head[0].lower() + head[1:] + said[len(head):]) if fails else said)
    if not words:            # settled: met as stated and a pass that rests on a reading are each said
        rests = list(dict.fromkeys(_rests_on(i) for i in items if noted(i)))
        more = f"; and {len(rests) - REASONS} more (each on the Check tab)" if len(rests) > REASONS else ""
        words = ([MET_WORDS] if met else []) + ([f"{NO_AS_NOTED}: " + "; ".join(rests[:REASONS]) + more] if rests else [])
        if not words and any(i.get("status") == COMPLIES for i in items):
            words = [NO]
    if not words:                    # every line not applicable: each reason whole, once (one may rest on a statement)
        whys = list(dict.fromkeys(_not_applicable_why(i) for i in items))
        more = f"; and {len(whys) - REASONS} more (each on the Check tab)" if len(whys) > REASONS else ""
        words = ["Not applicable: " + "; ".join(whys[:REASONS]) + more]
    notes, seen = [], set()
    for i in items:
        q = next(iter((i.get("detail") or {}).get("quotes") or []), None)
        if q and (_clean(q.get("text")), _clean(q.get("where"))) not in seen:
            seen.add((_clean(q.get("text")), _clean(q.get("where"))))
            text = _clean(q.get("text"))
            text = text if len(text) <= QUOTE else text[:QUOTE].rsplit(" ", 1)[0] + " …"
            notes.append(f"“{text}” ({_clean(q.get('where'))})")
    return {"clause": clause, "required": "\n".join(required), "proposed": "\n".join(proposed),
            "non_conforming": "\n".join(words), "notes": "\n".join(notes), "items": [i.get("id") for i in items]}


def code_tabs(view: dict, which_code: dict | None = None) -> dict:
    """The code export's content from a check's view: for each code checked, its chapters (in the book's order), each
    with one row per clause in number order (_clause_order) and what in it Gordium doesn't check yet; and the general
    lines."""
    items = [i for i in view.get("items") or [] if i.get("law")]
    contents = {c.get("key"): c for c in view.get("contents") or []}
    laws, general = {}, []
    for i in items:
        where = i.get("in_code") or {}
        if not where.get("piece"):
            general.append(i)
            continue
        law = laws.setdefault(i.get("law_key"), {"key": i.get("law_key"), "document": where.get("document") or "",
                                                 "law": i.get("law"), "chapters": {}})
        chapter = law["chapters"].setdefault(str(where.get("chapter")), {"number": str(where.get("chapter")),
                                                                        "title": where.get("chapter_title") or "",
                                                                        "pieces": {}})
        chapter["pieces"].setdefault(where["piece"], {"title": where.get("piece_title") or "", "items": []})["items"].append(i)
    out = []
    for key, law in laws.items():
        book = contents.get(key) or {}
        kinds, not_yet = {}, {}
        for ch in book.get("chapters") or []:
            kinds[str(ch.get("number"))] = ch.get("kind") or "chapter"
            missing = not_yet.setdefault(str(ch.get("number")), [])
            for s in ch.get("sections") or []:
                if s.get("coverage") == "not_brought_in":
                    missing.append(f"{s.get('number')} {_clean(s.get('title'))}")
                for p in s.get("pieces") or []:
                    if p.get("coverage") == "not_checked_yet":
                        missing.append(f"{p.get('id')} {_clean(p.get('title'))}")
                # a section not known to be brought in whole: the rest of it, if any, is a person's check too, as the
                # pane says it (ResultViews.Unchecked); a missing "whole" reads as partly (merge train 5: R302.3
                # brought in by #383 left the rest of R302, the fire-resistant construction, off this list). A section
                # brought in part by part to its end is whole (contents._read_to_its_end: 1020's 1020.1 to 1020.7); "if
                # any" because one whose start or end wasn't on the pages read is said partly read, never whole. In the
                # pane's words: "not checked by Gordium yet", never Gordium's own "brought in"
                if s.get("coverage") != "not_brought_in" and s.get("whole") is not True:
                    missing.append(f"The rest of {s.get('number')} {_clean(s.get('title'))}, if any: "
                                   "not checked by Gordium yet")
        chapters = []
        for number, ch in sorted(law["chapters"].items(), key=lambda kv: _book_order(kv[0], book)):
            pieces = sorted(ch["pieces"].items(), key=lambda kv: _clause_order(kv[0]))
            chapters.append({"number": number, "title": _clean(ch["title"]), "kind": kinds.get(number, "chapter"),
                             "rows": [clause_row(f"{piece} {_clean(p['title'])}".strip(), p["items"])
                                      for piece, p in pieces],
                             "not_checked": not_yet.get(number, [])})
        out.append({"key": key, "document": law["document"], "short": _abbreviation(law["document"]),
                    "law": law["law"], "chapters": chapters})
    # each book by its own title, as the pane's code menu names it (excel_export.topics), never its law's results
    # heading ("Egress (NY State Building Code 2025)" over smoke alarms and sprinklers); its counts as they are
    books = topics.book_titles(view)
    sections = [{**s, "title": topics.book(s.get("key"), books, s.get("title"))}
                for s in view.get("sections") or [] if s.get("key") != "zoning"]
    return {"laws": out, "general": [_general(i, books) for i in general], "sections": sections,
            "which_code": which_code or None}


def _general(item: dict, books: dict | None = None) -> dict:
    status = item.get("status")
    if status == FAILS:
        said = YES
    elif status == COMPLIES:
        said = f"{NO_AS_NOTED}: {noted(item)}" if noted(item) else NO
    elif status == NOT_APPLICABLE:
        said = "Not applicable"
    elif status == MET:
        said = MET_WORDS
    else:
        said = NOT_CHECKED_WORDS if status == NOT_CHECKED else NEEDS_REVIEW
    return {"law": _clean(topics.book(item.get("law_key"), books or {}, item.get("law"))),
            "line": _clean(topics.item_name(item)), "non_conforming": said,
            "why": _clean(item.get("reason")), "id": item.get("id")}


def _book_order(number: str, book: dict) -> tuple:
    numbers = [str(c.get("number")) for c in book.get("chapters") or []]
    return (numbers.index(number), "") if number in numbers else (len(numbers), number)


def _clause_order(piece: str) -> tuple:
    """A clause's place in its chapter: by its number (1003.3 before 1003.3.2 before 1003.4), a table right after the
    clause of its number. Not the contents' order, which lists a section's own pieces after its sub-pieces."""
    return _natural(piece.removeprefix("Table ")), piece.startswith("Table ")


def _natural(text: str) -> list:
    return [int(t) if t.isdigit() else t for t in re.split(r"(\d+)", text)]


# ---- the tabs --------------------------------------------------------------------------------------------------------

FONT = "Arial"
THIN = Side(style="thin")
GREY = PatternFill("solid", fgColor="FFD9D9D9")
RED, AMBER = "FFC00000", "FF9A6400"
WIDTHS = [34, 40, 34, 44, 70]
HEADER_LEFT = ["Address:", "Applicant:", "Application Type:"]
HEADER_RIGHT = ["Date:", "Owner:", "Code:"]


def tab_name(short: str, chapter: dict) -> str:
    kind = "App" if chapter["kind"] == "appendix" else "Ch"
    return re.sub(r"[\[\]:*?/\\]", "", f"{short} {kind} {chapter['number']}")[:31]


def _write(ws, row, col, value, bold=False, size=10, fill=None, color=None, wrap=True):
    c = ws.cell(row=row, column=col, value=value if value != "" else None)
    c.font = Font(name=FONT, size=size, bold=bold, color=color)
    c.alignment = Alignment(wrap_text=wrap, vertical="top")
    if fill:
        c.fill = fill
    return c


def _ink(text: str) -> str | None:
    if (text or "").startswith(YES):
        return RED
    if any(w in (text or "") for w in (NEEDS_REVIEW, "needs review", NOT_CHECKED_WORDS, NO_AS_NOTED)):
        return AMBER
    return None


def _header(ws, title: str, address: str, code: str, lines: list[str]) -> int:
    _write(ws, 1, 1, title, bold=True, size=14, wrap=False)
    values = {"Address:": address, "Code:": code}
    for r, label in enumerate(HEADER_LEFT, start=3):
        _write(ws, r, 1, label, bold=True)
        _write(ws, r, 2, values.get(label, ""))
    for r, label in enumerate(HEADER_RIGHT, start=3):
        _write(ws, r, 3, label, bold=True)
        _write(ws, r, 4, values.get(label, ""))
    r = 3 + max(len(HEADER_LEFT), len(HEADER_RIGHT)) + 1
    for text in lines:
        if text:
            ws.merge_cells(start_row=r, start_column=1, end_row=r, end_column=len(WIDTHS))
            _write(ws, r, 1, text, size=9)
            ws.row_dimensions[r].height = 26
            r += 1
    return r + 1


def _setup(ws):
    for n, w in enumerate(WIDTHS, start=1):
        ws.column_dimensions[get_column_letter(n)].width = w
    ws.page_setup.orientation = "landscape"
    ws.page_setup.fitToWidth, ws.page_setup.fitToHeight = 1, 0
    ws.sheet_properties.pageSetUpPr.fitToPage = True


def write(wb, data: dict, address: str, draft: str, index: int, notes: list[str] | None = None) -> list[str]:
    """The summary tab, then each chapter's tab, from `index` on; gives the tabs' names. `notes`: lines the summary
    carries under its header (why there is no zoning worksheet)."""
    names = []
    governs = data.get("which_code") or {}
    governs_line = (f"Which code governs: {governs.get('title')}: {governs.get('why')}" if governs.get("title") else "")
    ws = wb.create_sheet(SUMMARY, index)
    names.append(ws.title)
    _setup(ws)
    r = _header(ws, "Building codes: summary of Gordium's check", address, "", [governs_line, draft, *(notes or [])])
    for s in data.get("sections") or []:
        _write(ws, r, 1, _clean(s.get("title")), bold=True)
        ws.merge_cells(start_row=r, start_column=2, end_row=r, end_column=len(WIDTHS))
        _write(ws, r, 2, _clean(s.get("summary")))
        r += 1
    if data["general"]:
        r += 1
        for c, head in enumerate(["Code", "Line", "Non-conforming?", "Why"], start=1):
            _write(ws, r, c, head, bold=True, fill=GREY)
        for g in data["general"]:
            r += 1
            for c, key in enumerate(["law", "line", "non_conforming", "why"], start=1):
                _write(ws, r, c, g[key], color=_ink(g[key]) if key == "non_conforming" else None)
    r += 2
    _write(ws, r, 1, "Chapters checked (one tab each)", bold=True)
    for law in data["laws"]:
        for ch in law["chapters"]:
            r += 1
            _write(ws, r, 1, tab_name(law["short"], ch))
            ws.merge_cells(start_row=r, start_column=2, end_row=r, end_column=len(WIDTHS))
            _write(ws, r, 2, f"{law['document']}, {ch['kind']} {ch['number']}: {ch['title']} "
                             f"({len(ch['rows'])} clause{'s' if len(ch['rows']) != 1 else ''})")
    for law in data["laws"]:
        for ch in law["chapters"]:
            index += 1
            ws = wb.create_sheet(tab_name(law["short"], ch), index)
            names.append(ws.title)
            _setup(ws)
            r = _header(ws, f"{law['document']}: {ch['kind'].capitalize()} {ch['number']} {ch['title']}", address,
                        law["document"], [governs_line, draft])
            for c, head in enumerate(HEADERS, start=1):
                _write(ws, r, c, head, bold=True, fill=GREY)
            top = r
            for row in ch["rows"]:
                r += 1
                for c, key in enumerate(["clause", "required", "proposed", "non_conforming", "notes"], start=1):
                    _write(ws, r, c, row[key], color=_ink(row[key]) if key == "non_conforming" else None)
                tall = max(str(row[k]).count("\n") + 1 + len(str(row[k])) // 60 for k in
                           ("required", "proposed", "non_conforming", "notes"))
                ws.row_dimensions[r].height = min(400, 13 * max(2, tall))
            for rr in range(top, r + 1):
                for c in range(1, len(HEADERS) + 1):
                    ws.cell(row=rr, column=c).border = Border(left=THIN, right=THIN, top=THIN, bottom=THIN)
            ws.freeze_panes = ws.cell(row=top + 1, column=2)
            if ch["not_checked"]:
                r += 2
                _write(ws, r, 1, NOT_YET_TITLE, bold=True, wrap=False)
                for text in ch["not_checked"]:
                    r += 1
                    _write(ws, r, 1, text, wrap=False)
    return names
