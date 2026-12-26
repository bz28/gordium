"""The three egress sheets laid out on 11 x 17 in (ANSI B, landscape), US permit-set style: a title block down the
right edge, the drawing or table in the rest. Plain code, no AI; every word and number comes from source.gather and
tables (the check's), placed here.

    pages = sheets(got, project)                # [(sheet number, sheet title, draw.Page)], in set order
"""

import math
import re

from design_checker import egress, grouping, present

from . import building
from . import plan as plan_mod
from .draw import PT, Page, width, wrap
from .tables import READINGS_HEADER, READINGS_JOIN, COLUMNS, _natural, code_rows, law_lines, schedule_rows
from .words import WAITING, result_words

W_IN, H_IN = 17.0, 11.0
LEFT, EDGE = 0.75 * PT, 0.3 * PT                # binding margin on the left, as on a bound permit set
TB_W = 2.7 * PT                                 # the title block's strip
INK, GRID, HEAD, MUTED = "#1a1a1a", "#8c8c8c", "#e6e6e6", "#5a5a5a"
LOOK = {present.FAILS: ("#b3261e", "#fbe3e1"), present.REVIEW: ("#8a5300", "#fff1d6"),
        present.NOT_CHECKED: ("#4a4a4a", "#ececec"), present.COMPLIES: ("#1e6b34", "#e3f2e6"),
        present.NOT_APPLICABLE: ("#4a4a4a", "#ececec"), present.MET: ("#4a4a4a", "#ececec"), None: (INK, None)}
DISCLAIMER = "Prepared with Gordium: draft rules, verify before submission"
SCALES = [(1 / 2, '1/2" = 1\'-0"'), (3 / 8, '3/8" = 1\'-0"'), (1 / 4, '1/4" = 1\'-0"'), (3 / 16, '3/16" = 1\'-0"'),
          (1 / 8, '1/8" = 1\'-0"'), (3 / 32, '3/32" = 1\'-0"'), (1 / 16, '1/16" = 1\'-0"')]


def _status_of_words(words: str) -> str:
    return next((s for s, w in [(present.FAILS, "DOES NOT COMPLY"), (present.REVIEW, "NEEDS REVIEW"),
                                (present.COMPLIES, "COMPLIES"), (present.NOT_APPLICABLE, "NOT APPLICABLE"),
                                (present.MET, "MET (STATED BY THE ARCHITECT)")]
                 if words == w),
                present.NOT_CHECKED if words.startswith(WAITING) else None)


# ---- the frame and title block --------------------------------------------------------------------------------------

def _frame(page: Page, info: dict, number: str, title: str, n: int, of: int) -> None:
    w, h = page.w, page.h
    page.rect(LEFT, EDGE, w - LEFT - EDGE, h - 2 * EDGE, stroke=INK, lw=1.2)
    x0 = w - EDGE - TB_W
    page.line(x0, EDGE, x0, h - EDGE, stroke=INK, lw=1.2)
    pad, x, y = 8, x0 + 8, EDGE + 8
    room = TB_W - 2 * pad
    # the warning first, boxed: the rules are drafts (approval deferred, CLAUDE.md principle 2)
    lines = wrap(DISCLAIMER, 9, room - 8, bold=True)
    box_h = 12 + 11 * len(lines)
    page.rect(x, y, room, box_h, stroke="#b3261e", fill="#fbe3e1", lw=1.0)
    for i, ln in enumerate(lines):
        page.text(x + 4, y + 14 + 11 * i, ln, size=9, bold=True, fill="#b3261e")
    y += box_h + 12

    def field(label, value, size=7.5, bold=False, mono_wrap=False):
        nonlocal y
        page.text(x, y, label.upper(), size=5.5, fill=MUTED)
        y += 9
        for ln in wrap(value, size, room, bold):
            page.text(x, y, ln, size=size, bold=bold, fill=INK)
            y += size + 2.5
        y += 4
        page.line(x0, y - 2, w - EDGE, y - 2, stroke=GRID, lw=0.3)
        y += 6

    field("Project", info["project"], size=9, bold=True)
    if info.get("address"):
        field("Address", info["address"])
    field("Code checked", info["laws"])
    field("Egress result (Gordium's check)", info["headline"], size=8, bold=True)
    field("Date", info["date"])
    field("Rulebook", f"{info['rulebook']} · status: draft · sha256 {info['rulebook_sha256']}", size=5.5)
    field("Rules fingerprint at check", info["fingerprints"], size=5.5)
    field("Gordium code fingerprint at check", info["worker"], size=5.5)
    field("Interior drawing checked", info["interior"], size=5.5)
    # the architect's stamp: left blank for them
    stamp_top, stamp_h = y, 1.35 * PT
    page.rect(x, stamp_top, room, stamp_h, stroke=GRID, lw=0.5, dash=(2, 2))
    page.text(x + room / 2, stamp_top + stamp_h / 2 + 2, "ARCHITECT'S STAMP AND SIGNATURE", size=5.5,
              anchor="middle", fill=MUTED)
    # sheet title and number at the foot, where a reviewer looks for them
    yb = h - EDGE - 1.15 * PT
    page.line(x0, yb, w - EDGE, yb, stroke=INK, lw=1.0)
    for i, ln in enumerate(wrap(title.upper(), 8.5, room, bold=True)[:3]):
        page.text(x, yb + 14 + 11 * i, ln, size=8.5, bold=True)
    page.text(x, h - EDGE - 10, f"SHEET {n} OF {of}", size=6, fill=MUTED)
    page.text(w - EDGE - pad, h - EDGE - 10, number, size=22, bold=True, anchor="end")


def _info(got: dict, project: dict, headline: str) -> dict:
    laws = got["laws"]
    fps = {k: v for law in laws for k, v in law["fingerprints"].items()}
    return {"project": project["title"], "address": project.get("address") or "", "date": project["date"],
            "laws": "; ".join(law["title"] for law in laws), "headline": headline,
            "rulebook": "; ".join(law["rulebook"] for law in laws),
            "rulebook_sha256": "; ".join(law["rulebook_sha256"] for law in laws),
            "fingerprints": "; ".join(f"{k} {v}" for k, v in sorted(fps.items())) or "none",
            "worker": got.get("worker_fingerprint") or "not given",
            "interior": (f"fingerprint {got['interior_sha256']} (sha256 of the description as sorted-key JSON, "
                         "the check's own)") if got["interior_sha256"] else "none drawn yet"}


def _heading(page: Page, title: str, lines: list[tuple[str, str | None]]) -> float:
    """The sheet's own heading, top left, and its lines (text, status for colour); the y below it."""
    x, y = LEFT + 14, EDGE + 26
    page.text(x, y, title, size=14, bold=True)
    y += 16
    for text, status in lines:
        for ln in wrap(text, 7.5, page.w - LEFT - EDGE - TB_W - 28, bold=status is not None):
            page.text(x, y, ln, size=7.5, bold=status is not None, fill=LOOK[status][0])
            y += 10
    return y + 6


# ---- tables -----------------------------------------------------------------------------------------------------------

def _table_pages(columns, rows, make_page, size=7.0, start=None):
    """Lay `rows` (each a list of cells: text, or (text, status) for a result) under a header, page after page;
    `make_page()` gives a fresh page and the y its table starts at; `start` (page, y), the place on a page already
    begun (a building's G-001 flows its tables one under another). A "__note__" row is a whole-width line of small
    text (in its result's colour where it has one)."""
    lead = size + 2
    x_left = LEFT + 14
    total = sum(wd for _, wd in columns)
    scale = (W_IN * PT - LEFT - EDGE - TB_W - 28) / total
    widths = [wd * scale for _, wd in columns]

    def header(page, y):
        cells = [wrap(name, size, wd - 6, bold=True) for (name, _), wd in zip(columns, widths)]
        hh = 6 + lead * max(len(c) for c in cells)
        page.rect(x_left, y, sum(widths), hh, stroke=INK, fill=HEAD, lw=0.6)
        cx = x_left
        for c, wd in zip(cells, widths):
            for i, ln in enumerate(c):
                page.text(cx + 3, y + 3 + lead * (i + 1) - 2, ln, size=size, bold=True)
            cx += wd
        return y + hh

    pages = []
    page, y = start if start is not None else make_page()
    y = header(page, y)
    bottom = page.h - EDGE - 14
    for row in rows:
        if row and row[0] == "__note__":              # a whole-width line of small text, wrapped inside the table
            lines = wrap(row[1], size - 0.5, sum(widths) - 8, bold=bool(row[3]) if len(row) > 3 else False)
            status = row[2] if len(row) > 2 else None
            for ln in lines:
                if y + lead + 2 > bottom:
                    page.line(x_left, y, x_left + sum(widths), y, stroke=INK, lw=0.6)
                    pages.append(page)
                    page, y = make_page()
                    y = header(page, y)
                page.line(x_left, y, x_left, y + lead + 1, stroke=INK, lw=0.6)
                page.line(x_left + sum(widths), y, x_left + sum(widths), y + lead + 1, stroke=INK, lw=0.6)
                page.text(x_left + 4, y + lead - 1, ln, size=size - 0.5, fill=LOOK[status][0],
                          bold=bool(row[3]) if len(row) > 3 else False)
                y += lead + 1
            page.line(x_left, y + 1, x_left + sum(widths), y + 1, stroke=GRID, lw=0.3)
            y += 2
            continue
        if row and row[0] == "__banner__":            # a whole-width line in its result's colours (waiting…)
            text, status = row[1], row[2]
            lines = wrap(text, size + 3, sum(widths) - 16, bold=True)
            hh = (size + 6) * len(lines) + 12
            if y + hh > bottom:
                pages.append(page)
                page, y = make_page()
                y = header(page, y)
            page.rect(x_left, y, sum(widths), hh, stroke=INK, fill=LOOK[status][1], lw=0.6)
            for i, ln in enumerate(lines):
                page.text(x_left + sum(widths) / 2, y + 8 + (size + 6) * (i + 1) - 3, ln, size=size + 3, bold=True,
                          anchor="middle", fill=LOOK[status][0])
            y += hh
            continue
        if row and row[0] == "__group__":
            glines = wrap(row[1], size + 0.5, sum(widths) - 6, bold=True)    # a long heading wraps, never runs out
            hh = lead * len(glines) + 6
            if y + hh + lead * 2 > bottom:
                pages.append(page)
                page, y = make_page()
                y = header(page, y)
            page.rect(x_left, y, sum(widths), hh, stroke=INK, fill="#f5f5f5", lw=0.4)
            for i, ln in enumerate(glines):
                page.text(x_left + 3, y + lead * (i + 1) + 1, ln, size=size + 0.5, bold=True)
            y += hh
            continue
        cells = []
        for cell, wd in zip(row, widths):
            text, status, small = (tuple(cell) + (None,) * (3 - len(cell))) if isinstance(cell, tuple) \
                else (cell, None, None)
            lines = wrap(text, size, wd - 6, bold=status is not None)
            sm = wrap(small, size - 1.5, wd - 6) if small else []
            cells.append((lines, status, sm))
        hh = 4 + max(lead * len(ln) + (size + 0.5) * len(sm) for ln, _, sm in cells)
        if y + hh > bottom:
            pages.append(page)
            page, y = make_page()
            y = header(page, y)
        cx = x_left
        for (lines, status, sm), wd in zip(cells, widths):
            if status is not None:
                page.rect(cx, y, wd, hh, stroke=None, fill=LOOK[status][1])
            for i, ln in enumerate(lines):
                page.text(cx + 3, y + 2 + lead * (i + 1) - 2, ln, size=size, bold=status is not None,
                          fill=LOOK[status][0])
            for j, ln in enumerate(sm):
                page.text(cx + 3, y + 2 + lead * len(lines) + (size + 0.5) * (j + 1) - 1, ln, size=size - 1.5,
                          fill=MUTED)
            cx += wd
        page.line(x_left, y + hh, x_left + sum(widths), y + hh, stroke=GRID, lw=0.3)
        cx = x_left
        for wd in widths[:-1]:
            cx += wd
            page.line(cx, y, cx, y + hh, stroke=GRID, lw=0.3)
        page.line(x_left, y, x_left, y + hh, stroke=INK, lw=0.6)
        page.line(x_left + sum(widths), y, x_left + sum(widths), y + hh, stroke=INK, lw=0.6)
        y += hh
    page.line(x_left, y, x_left + sum(widths), y, stroke=INK, lw=0.6)
    pages.append(page)
    return pages, y


CODE_COLUMNS = [("#", 0.35), ("Item", 1.7), ("Requirement (rule id below)", 2.9), ("Required", 1.45),
                ("Proposed (as measured)", 1.45), ("Result", 1.2), ("Code section", 0.85),
                ("Why / what to change", 3.7)]


NOT_YET_ITEM = "Not checked yet by Gordium"
NOT_YET_WHY = "{n} code sections Gordium doesn't check yet: review each (listed below; by name in the CSV)"
NOT_YET_BANNER = "{result}: not checked yet by Gordium, review these {n} code sections: {sections}"
WAITING_WHY_SHORT = "{why}. Not checked yet by Gordium, even once the rooms are drawn: {n} code sections (listed below)"
UNKNOWN_BANNER = "{result}: Gordium can't tell which code sections it doesn't check yet: review the whole law"
NOT_YET_LINE = "Not checked yet by Gordium: {n} code sections, review them (code_analysis.csv line {line})"
UNKNOWN_LINE = ("Not checked yet by Gordium: it can't tell which code sections, so review the whole law "
                "(code_analysis.csv line {line})")
UNKNOWN = egress.NO_COVERAGE.split("{")[0]          # "Gordium can't tell which sections of the ": the check's words


def not_checked_yet(r: dict) -> list[str] | None:
    """The code sections a row says Gordium doesn't check yet: the egress not-checked-yet line's, or the waiting
    row's (design_checker/egress.py, each item's detail citation); None when the row says it can't tell which (its
    list can't be read: the whole law is to be reviewed); [] for any other row, or a waiting row with none."""
    own = r["Item id"].partition("#")[0]          # an id made unique across laws keeps its own name before "#"
    mine, waiting = own.endswith("." + egress.NOT_YET_ID), own.endswith(".waiting")
    if not (mine or waiting):
        return []
    sections = [s for s in r["Citation"].split(", ") if s]
    if not sections and (mine or UNKNOWN in (r["Why / what to change"] or "")):
        return None
    return sections


def _spans(lines: list[int]) -> str:
    """CSV line numbers, runs joined: "7–10, 12"."""
    out, run = [], []
    for n in sorted(set(lines)):
        if run and n == run[-1] + 1:
            run.append(n)
            continue
        if run:
            out.append(f"{run[0]}–{run[-1]}" if len(run) > 1 else str(run[0]))
        run = [n]
    if run:
        out.append(f"{run[0]}–{run[-1]}" if len(run) > 1 else str(run[0]))
    return ", ".join(out)


def _csv_lines(rows: list[dict]) -> str:
    n = [r["Line"] for r in rows]
    return f"code_analysis.csv line{'s' if len(n) != 1 else ''} {_spans(n)}"


def _sections(rows: list[dict]) -> str:
    return ", ".join(sorted({r["Code section"] for r in rows if r["Code section"]}, key=_natural))


def _rule_row(n: int, r: dict) -> list:
    """One rule's own row, as the full table has it (the failing rules, the sections line, a waiting law's row)."""
    item, requirement, why = r["Item"], r["Requirement"] or r["Item"], r["Why / what to change"]
    missing = not_checked_yet(r)
    if missing and r["Item id"].partition("#")[0].endswith("." + egress.NOT_YET_ID):    # one line; a banner
        item, why = NOT_YET_ITEM, NOT_YET_WHY.format(n=len(missing))
    elif missing:                                                         # waiting: its own words, then them
        why = WAITING_WHY_SHORT.format(why=egress.WAITING_WHY, n=len(missing))
    small = " · ".join(x for x in (r["Rule id"], _csv_lines([r])) if x)
    out = [[str(n), item, (requirement, None, small), r["Required"], r["Proposed"], (r["Result"], r["status"]),
            r["Code section"], _with_readings(why, [r])]]
    if missing:
        out.append(["__banner__", NOT_YET_BANNER.format(result=r["Result"], n=len(missing),
                                                        sections=", ".join(missing)), r["status"]])
    elif missing is None:
        out.append(["__banner__", UNKNOWN_BANNER.format(result=r["Result"]), r["status"]])
    return out


def _line_row(n: int, item: str, requirement: str, rows: list[dict], status: str, why: str) -> list:
    """One grouped line's row: its part or cause, its rules, its result (the most cautious of its rules: the
    line's own status), every code section its rules cite, and the CSV lines of each rule's own row."""
    words_ = rows[0]["Result"] if all(r["status"] == status for r in rows) else None
    if words_ is None:                                     # never kinder than its worst rule (grouping's line status)
        from .words import result_words as _rw
        words_ = _rw(status)
    return [str(n), item, (requirement, None, _csv_lines(rows)), "", "", (words_, status), _sections(rows),
            _with_readings(why, rows)]


def _with_readings(why: str, rows: list[dict]) -> str:
    """The why, then each of Gordium's readings that decide its rules (each once): every reading the check rests on
    is said on the sheet as one to confirm (GOD-184), never in the result."""
    said = list(dict.fromkeys(t for r in rows for t in (r.get(READINGS_HEADER) or "").split(READINGS_JOIN) if t))
    return " · ".join(x for x in [why] + said if x)


def _titles(rows: list[dict]) -> str:
    t = list(dict.fromkeys(r["Requirement"] or r["Item"] for r in rows))
    return "; ".join(t[:3]) + (f"; and {len(t) - 3} more" if len(t) > 3 else "")


def code_table(got: dict) -> list[list]:
    """G-001's rows, grouped as the panel groups them (design_checker/grouping.py): per law, what does not comply
    (each failing rule on its own row, with Required and Proposed), what needs review that the architect can act on
    (a row per part), what to review because Gordium can't read it yet (a row per cause, and the sections
    line with its banner listing every section), and what complies (a row per part). Each row gives the CSV lines
    of its rules' own rows (code_analysis.csv and permit_sheets.xlsx: every rule, in the check's order). A law still
    waiting for rooms prints its waiting row and banner as before."""
    rows, n = [], 0
    every = code_rows(got)
    by_id = {r["Item id"]: r for r in every}
    for law in got["laws"]:
        rows.append(["__group__", law["title"]])
        lines = law_lines(law)
        if lines is None:
            for x in law["items"]:
                n += 1
                rows += _rule_row(n, by_id[x["item"]["id"]])
            continue
        for t in grouping.TIERS:
            if not lines[t]:
                continue
            rows.append(["__group__", grouping.tier_title(t, (by_id[i]["status"] for ln in lines[t]
                                                              for i in ln["items"]))])
            for ln in lines[t]:
                mine = [by_id[i] for i in ln["items"]]
                if t == grouping.FAILS_T:
                    for r in mine:
                        n += 1
                        rows += _rule_row(n, r)
                elif ln.get("causes"):
                    head = ln["title"].split(": ")[0]                     # "Not read from the model yet"
                    for c in ln["causes"]:
                        n += 1
                        rows.append(_line_row(n, c["what"][:1].upper() + c["what"][1:], c["rules"],
                                              [by_id[i] for i in c["items"]], ln["status"], f"{head}: review these"))
                elif len(mine) == 1 and not_checked_yet(mine[0]) != []:    # the sections line: as it was, banner
                    n += 1
                    rows += _rule_row(n, mine[0])
                else:
                    element = next((by_id[i]["Item"] for i in ln["items"] if by_id[i]["Requirement"]), None)
                    if element and ln["title"].startswith(element + ": "):
                        head, rest = ln["title"].split(": ", 1)
                        count, _, why = rest.partition(": ") if t != grouping.COMPLIES_T else (rest, "", "")
                        requirement = f"{_plural_rules(len(mine))}: {_titles(mine)}"
                        n += 1
                        rows.append(_line_row(n, head, requirement, mine, ln["status"], why))
                    else:                                  # an item that is no part's: its own name and words
                        for r in mine:
                            n += 1
                            rows.append(_line_row(n, r["Item"], r["Requirement"], [r], r["status"],
                                                  r["Why / what to change"]))
    return rows


def _plural_rules(k: int) -> str:
    return f"{k} rule{'s' if k != 1 else ''}"


def code_analysis(got: dict, headline_lines) -> list[tuple[str, Page]]:
    rows = code_table(got)
    made = []

    def page():
        p = Page(W_IN, H_IN)
        y = _heading(p, "CODE ANALYSIS: EGRESS" + (" (CONTINUED)" if made else ""), headline_lines if not made
                     else [])
        made.append(p)
        return p, y
    pages, y = _table_pages(CODE_COLUMNS, rows, page)
    note = ("Grouped as Gordium's panel groups the check: what does not comply (each rule, with Required and "
            "Proposed), what needs review, what to review because Gordium can't read it yet, and what "
            "complies. A row's result is the most cautious of its rules (the check's own results). Every rule's own "
            "row, with its rule id, part, measured values, citation and the code's words, is in code_analysis.csv "
            "and permit_sheets.xlsx at the lines given. Required and Proposed are for reading: never rounded toward "
            "compliance; they never decide a result. Rules that don't apply are not listed.")
    last_page = pages[-1]
    for i, ln in enumerate(wrap(note, 6, last_page.w - LEFT - EDGE - TB_W - 28)):
        if y + 14 + 8 * i < last_page.h - EDGE - 6:
            last_page.text(LEFT + 14, y + 14 + 8 * i, ln, size=6, fill=MUTED)
    return pages


SCHEDULE_COLUMNS = [("Mark", 0.5), ("Opening", 1.55), ("Room", 1.15), ("Type", 0.95), ("Net clear width", 1.15),
                    ("Net clear height", 1.15), ("Net clear area", 1.15), ("Sill height (above floor)", 1.15),
                    ("Grade floor", 0.6), ("Result (all its rules)", 1.25), ("Code sections", 1.2), ("Why", 2.0)]


def schedule(got: dict, headline_lines) -> list[Page]:
    rows_, _ = schedule_rows(got)
    rows = []
    for r in rows_:
        if r.get("statement"):          # what wasn't read, or nothing to schedule: a whole-width line, never blank
            rows.append(["__banner__", f"{r['Result']}: {r['Why']}", r["status"]])
            continue
        cells = []
        for m, h, s in COLUMNS:
            st = r["cell_status"][h]
            req = r.get(f"Required {s.lower()}") or ""
            cells.append((r[h], None, f"{req + ' · ' if req else ''}{result_words(st)}"))
        rows.append([r["Mark"], r["Opening"], r["Room"], r["Type"], *cells, r["Grade floor"],
                     (r["Result"], r["status"]), r["Code sections"], r["Why"]])
    lines = list(headline_lines)
    made = []

    def page():
        p = Page(W_IN, H_IN)
        y = _heading(p, "ESCAPE-WINDOW SCHEDULE" + (" (CONTINUED)" if made else ""), lines if not made else [])
        made.append(p)
        return p, y
    pages, y = _table_pages(SCHEDULE_COLUMNS, rows, page)
    note = ("Each measured cell shows the opening's value, the code's limit and that rule's result; the opening's "
            "Result is the most cautious of every rule Gordium checked for it (see the code analysis for each). An "
            "opening the check gave no row for, or marked but not checked, is NEEDS REVIEW, never complies. Net clear "
            "sizes are with the sash fully open by its normal operation; values never rounded toward compliance.")
    for i, ln in enumerate(wrap(note, 6, pages[-1].w - LEFT - EDGE - TB_W - 28)):
        pages[-1].text(LEFT + 14, y + 14 + 8 * i, ln, size=6, fill=MUTED)
    return pages


# ---- the life-safety plan ---------------------------------------------------------------------------------------------

def _legend_box(page, x, y, wd, title, items):
    page.text(x, y, title, size=7, bold=True)
    y += 10
    for text, status in items:
        for ln in wrap(text, 6.5, wd, bold=status is not None):
            page.text(x, y, ln, size=6.5, bold=status is not None, fill=LOOK[status][0])
            y += 8.5
        y += 2
    return y + 6


def _tag(page, x, y, text, status, blank=None):
    """A boxed tag; `blank`: the fill of a tag with no result's colour (a building plan's: white, so no wall or line
    runs through its words)."""
    wd = width(text, 6, True) + 8
    page.rect(x, y - 7.5, wd, 10, stroke=LOOK[status][0], fill=LOOK[status][1] or blank, lw=0.7)
    page.text(x + 4, y, text, size=6, bold=True, fill=LOOK[status][0])
    return wd


def life_safety(got: dict, headline_lines) -> list[Page]:
    sched, _ = schedule_rows(got)
    lv = plan_mod.levels(got, sched) if not got["waiting"] else {"levels": [], "undrawn": [], "notes": [],
                                                                 "doors": [], "rooms_read": True}
    side_w = 3.3 * PT
    area_x0, area_x1 = LEFT + 14, W_IN * PT - EDGE - TB_W - side_w - 18
    pages = []
    levels = lv["levels"] or [None]
    for n, level in enumerate(levels):
        p = Page(W_IN, H_IN)
        name = "LIFE-SAFETY PLAN" + (f": FLOOR AT {_elev(level['elevation'])}" if level else "")
        y0 = _heading(p, name, headline_lines)
        sx = area_x1 + 14
        y = y0
        if got["waiting"]:              # no interior checked: the check's own answer for it (waiting, or why not)
            from .source import overall
            status, waiting = overall(got)
            words = result_words(status, waiting) + ("" if waiting else ": no interior was checked")
            p.text((area_x0 + area_x1) / 2, (y0 + p.h) / 2, words, size=16, bold=True, anchor="middle",
                   fill=LOOK[status][0])
        elif level:
            _draw_level(p, level, area_x0, y0 + 10, area_x1, p.h - EDGE - 40)
        elif not lv["undrawn"]:
            words, st = ("No rooms drawn", None) if lv["rooms_read"] else \
                ("Rooms not read from the drawing: " + result_words(present.REVIEW), present.REVIEW)
            p.text((area_x0 + area_x1) / 2, (y0 + p.h) / 2, words, size=14, bold=True, anchor="middle",
                   fill=LOOK[st][0])
        # the right column: legend, exits, notes, the schematic way out
        y = _legend_box(p, sx, y, side_w, "LEGEND", [
            ("Heavy outline, tinted: sleeping room (each needs an escape opening, R319.1)", None),
            ("Tag: escape opening marked by the architect, with Gordium's result for it", None),
            ("Stair: treads from the nosings drawn; arrow UP or DN from this floor", None),
            ("Results: COMPLIES · DOES NOT COMPLY · NEEDS REVIEW · WAITING (word always printed)", None)])
        y = _legend_box(p, sx, y, side_w, "EXITS", [(f"{d['text']}: {result_words(d['status'])}", d["status"])
                                                    for d in lv["doors"]] or [("-", None)])
        notes = [(x["text"] if x.get("tag") else x["text"] + (f": {result_words(x['status'])}" if x["status"] else ""),
                  x["status"]) for x in lv["notes"]]
        if level and level["apart"]:
            notes.append(("Rooms are drawn apart: the drawing gives each room from its own corner, not its place in "
                          "the house. Each room is to scale; their positions are not.", None))
        notes.append(("Windows and doors have no position in the plan in the interior drawing: escape openings are "
                      "tagged inside their room, the exit door is named above.", None))
        if level is None or n == len(levels) - 1:
            for r in lv["undrawn"]:
                tags = "; ".join(plan_mod.tag_words(t) for t in r["tags"]) or "no escape opening marked"
                notes.append((f"{r['name']}: not drawn (no outline or floor level in the drawing): {tags}",
                              present.REVIEW if r["tags"] or r["sleeping"] else None))
        y = _legend_box(p, sx, y, side_w, "NOTES", notes)
        y = _route(p, sx, y, side_w, got, lv, level)
        pages.append(p)
    return pages


def _elev(inches: float) -> str:
    from .words import length
    return ("-" if inches < 0 else "") + length(abs(inches)) if inches else "0'-0\""


def _route(p, x, y, wd, got, lv, level):
    """The way out, as a schematic: each sleeping room on this floor → stair → exit door → outside. No rule checks
    it, so it has no result, and says so."""
    p.text(x, y, "WAY OUT (SCHEMATIC, NOT CHECKED BY GORDIUM)", size=7, bold=True)
    y += 12
    if level is None:
        return y
    rooms = [r["name"] for r in level["rooms"] if r["sleeping"]]
    steps = [", ".join(rooms) or "Rooms on this floor"]
    if level["stairs"]:
        steps.append(" / ".join(f"{s['name']} ({s['way']})" for s in level["stairs"]))
    elif any("Stairs: not read" in n["text"] for n in lv["notes"]):
        steps.append("stairs not read")
    steps.append(lv["doors"][0]["text"].split(" (")[0] if lv["doors"] else "exit door")
    steps.append("Outside")
    for i, s in enumerate(steps):
        ln = wrap(s, 6, wd - 10)[:2]
        h = 6 + 8 * len(ln)
        p.rect(x, y, wd, h, stroke=INK, lw=0.5)
        for j, t in enumerate(ln):
            p.text(x + 5, y + 9 + 8 * j, t, size=6)
        y += h
        if i < len(steps) - 1:
            p.line(x + 14, y, x + 14, y + 8, stroke=INK, lw=0.6)
            p.shape([(x + 11, y + 5), (x + 17, y + 5), (x + 14, y + 9)], stroke=None, fill=INK)
            y += 9
    return y + 6


def _grid(rooms, aspect: float, gap: float = 60.0) -> list:
    """Rooms that have no place in the house laid out in rows, the number of columns that best fills a drawing area
    of this width/height: [(room, dx, dy)], dy putting the first row at the top (the model's y runs up)."""
    best = None
    for cols in range(1, len(rooms) + 1):
        rows = [rooms[i:i + cols] for i in range(0, len(rooms), cols)]
        widths = [sum(r["poly"].bounds[2] - r["poly"].bounds[0] for r in row) + gap * (len(row) - 1) for row in rows]
        heights = [max(r["poly"].bounds[3] - r["poly"].bounds[1] for r in row) for row in rows]
        w, h = max(widths), sum(heights) + gap * (len(rows) - 1)
        fit = min(1 / w, 1 / (h * aspect))            # the larger, the bigger the plan can be drawn
        if best is None or fit > best[0] + 1e-12:
            best = (fit, rows, heights)
    _, rows, heights = best
    out, top = [], 0.0
    for row, h in zip(rows, heights):
        x = 0.0
        for r in row:
            minx, miny, maxx, maxy = r["poly"].bounds
            out.append((r, x - minx, -top - maxy))
            x += (maxx - minx) + gap
        top += h + gap
    return out


def _place(p, text, spots, boxes, x0, x1, status, y0=None, y1=None):
    """A tag at the first of `spots` (each kept inside the plan, left to right and top to bottom) that covers no label,
    tag or symbol already drawn, else further out from the first (up to 6 steps each way), else the first; drawn on
    white, and the box it takes is recorded."""
    tw = width(text, 6, True) + 8
    (fx, fy) = spots[0]
    tries = list(spots) + [(fx, fy + 12 * i * s) for i in range(1, 7) for s in (1, -1)]
    tries = [(sx, sy) for sx, sy in tries if (y0 is None or sy - 7.5 >= y0) and (y1 is None or sy + 2.5 <= y1)]
    first = (spots[0][0], min(max(spots[0][1], (y0 if y0 is not None else -1e9) + 7.5),
                              (y1 if y1 is not None else 1e9) - 2.5))
    for sx, sy in tries + [first]:
        sx = _inside(sx, text, x0, x1)
        if not any(sx < bx + bw and bx < sx + tw and sy - 7.5 < by + bh and by < sy + 2.5 for bx, by, bw, bh in boxes):
            break
    _tag(p, sx, sy, text, status, blank="#ffffff")
    boxes.append((sx, sy - 7.5, tw, 10))


def _inside(x, text, x0, x1):
    """A tag's left edge kept inside the drawing area [x0, x1] (never over the legend column or the frame)."""
    return max(x0, min(x, x1 - (width(text, 6, True) + 8)))


def _draw_level(p, level, x0, y0, x1, y1):
    rooms = level["rooms"]
    if level["apart"]:              # each room from its own corner: laid out in rows, each to scale
        placed = _grid(rooms, (x1 - x0) / (y1 - y0 - 20))
        stairs = []
    else:
        placed = [(r, 0.0, 0.0) for r in rooms]
        stairs = level["stairs"]
    xs, ys = [], []
    for r, dx, dy in placed:
        for px, py in r["poly"].exterior.coords:
            xs.append(px + dx)
            ys.append(py + dy)
    for s in stairs:
        for a, b in s["nosings"]:
            xs += [a[0], b[0]]
            ys += [a[1], b[1]]
    for u in level.get("unknown") or []:            # a building's floor: its enclosed areas with no Room too
        for px, py in u["poly"].exterior.coords:
            xs.append(px)
            ys.append(py)
    for e in (level.get("exits") or []) + (level.get("markers") or []):
        if e.get("at"):
            xs.append(e["at"][0])
            ys.append(e["at"][1])
    if not xs:
        return
    minx, maxx, miny, maxy = min(xs), max(xs), min(ys), max(ys)
    span_x, span_y = max(maxx - minx, 1.0), max(maxy - miny, 1.0)       # inches
    room_w, room_h = (x1 - x0) / PT, (y1 - y0 - 20) / PT                 # paper inches
    scale, label = SCALES[-1]
    for s, lab in SCALES:
        if span_x / 12 * s <= room_w and span_y / 12 * s <= room_h:
            scale, label = s, lab
            break
    k = scale / 12 * PT                                                   # points per model inch
    left = x0 + ((x1 - x0) - span_x * k) / 2
    top = y0 + 10

    def at(px, py):                     # the model's y runs up (north), the paper's down
        return left + (px - minx) * k, top + (maxy - py) * k

    boxes = []                                      # what is drawn on the plan: a tag is placed clear of all of it
    for u in level.get("unknown") or []:           # an enclosed area with no Room: grey, dashed, never a room
        pts = [at(px, py) for px, py in u["poly"].exterior.coords[:-1]]
        p.shape(pts, stroke=GRID, fill="#f2f2f2", lw=0.5, dash=(2, 2))
        if (u.get("area") or 0) >= 40:
            c = u["poly"].representative_point()
            ux, uy = at(c.x, c.y)
            p.text(ux, uy, "NO ROOM ?", size=5.5, anchor="middle", fill=LOOK[present.REVIEW][0])
            boxes.append((ux - width("NO ROOM ?", 5.5) / 2, uy - 5.5, width("NO ROOM ?", 5.5), 7))
    for r, dx, dy in placed:
        pts = [at(px + dx, py + dy) for px, py in r["poly"].exterior.coords[:-1]]
        p.shape(pts, stroke=INK, fill="#eef3fb" if r["sleeping"] else None, lw=1.6 if r["sleeping"] else 0.8,
                dash=(4, 2) if r.get("dashed") else None)
        c = r["poly"].representative_point()
        cx, cy = at(c.x + dx, c.y + dy)
        size, name, sub, small = 7, r["name"].upper(), r.get("sub"), False
        if sub:                                     # a building's room: its name sized to its room (never under 4.5 pt)
            rw = max(xx for xx, _ in pts) - min(xx for xx, _ in pts)
            size = max(4.5, min(7.0, 7.0 * (rw - 4) / max(width(name, 7, True), 1)))
            number = re.search(r"\((\w+)\)\s*$", r["name"])
            if number and (width(name, size, True) > rw - 2 or width(sub, min(6, size), True) > rw - 2
                           or (r["sleeping"] and width("SLEEPING ROOM", 5.5) > rw - 2)):
                # too small for its name, its load or SLEEPING ROOM: its number, all of them keyed in a note
                name, size = number.group(1), max(4.5, min(6.0, size))
                level.setdefault("key", []).append((f"{name}: {r['name']}" + (", sleeping room" if r["sleeping"]
                                                                               else "") + f", {sub}",
                                                    r.get("sub_status")))
                sub, small = None, True
            # the label's whole box (name, SLEEPING ROOM, load), so no tag is placed over any of it
            lines = ([(name, size, cy - 4)]
                     + ([("SLEEPING ROOM", 5.5, cy + 5)] if r["sleeping"] and not small else [])
                     + ([(sub, min(6, size), cy + (14 if r["sleeping"] else 5))] if sub else []))
            wmax = max(width(s_, z, True) for s_, z, _ in lines)
            boxes.append((cx - wmax / 2 - 1, cy - 4 - size - 1, wmax + 2, lines[-1][2] - (cy - 4 - size) + 3))
        p.text(cx, cy - 4, name, size=size, bold=True, anchor="middle")
        if r["sleeping"] and not small:
            p.text(cx, cy + 5, "SLEEPING ROOM", size=5.5, anchor="middle", fill=MUTED)
        if sub:                                     # a building's room: its occupant load, or why it isn't known
            p.text(cx, cy + (14 if r["sleeping"] else 5), sub, size=min(6, size), bold=True, anchor="middle",
                   fill=LOOK[r.get("sub_status")][0])
        ty = cy + 16
        for t in r["tags"]:
            words = plan_mod.tag_words(t, short=True)
            tw = width(words, 6, True) + 8
            _tag(p, cx - tw / 2, ty, words, t["status"])
            ty += 12
    for s in stairs:
        nos = s["nosings"]
        a0, b0 = nos[0]
        an, bn = nos[-1]
        p.shape([at(a0[0], a0[1]), at(b0[0], b0[1]), at(bn[0], bn[1]), at(an[0], an[1])], stroke=INK,
                fill="#ffffff", lw=0.9)
        for a, b in nos[1:-1]:
            p.line(*at(a[0], a[1]), *at(b[0], b[1]), stroke=INK, lw=0.4)
        m0 = at((a0[0] + b0[0]) / 2, (a0[1] + b0[1]) / 2)
        m1 = at((an[0] + bn[0]) / 2, (an[1] + bn[1]) / 2)
        start, end = (m0, m1) if s["way"] == "UP" else (m1, m0)
        p.line(*start, *end, stroke=INK, lw=0.8)
        ang = math.atan2(end[1] - start[1], end[0] - start[0])
        head = [end, (end[0] - 6 * math.cos(ang - 0.4), end[1] - 6 * math.sin(ang - 0.4)),
                (end[0] - 6 * math.cos(ang + 0.4), end[1] - 6 * math.sin(ang + 0.4))]
        p.shape(head, stroke=None, fill=INK)
        p.text(start[0], start[1] + 9, s["way"], size=6, bold=True, anchor="middle")
        words = f"{s['name']}: {result_words(s['status'])}"
        sx_ = (m0[0] + m1[0]) / 2 - (width(words, 6, True) + 8) / 2
        _tag(p, sx_, (m0[1] + m1[1]) / 2 - 8, words, s["status"])
        boxes += [(sx_, (m0[1] + m1[1]) / 2 - 15.5, width(words, 6, True) + 8, 10), (start[0] - 6, start[1] + 3, 12, 8)]
    tags = []                                       # the symbols first (each one's box kept), then every tag
    for e in level.get("exits") or []:             # an exit door at its place: a filled triangle, EXIT and its name
        if not e.get("at"):
            continue
        ex, ey = at(*e["at"])
        p.shape([(ex, ey - 6), (ex - 5, ey + 3), (ex + 5, ey + 3)], stroke=None, fill="#1e6b34")
        boxes.append((ex - 5, ey - 6, 10, 9))
        words_ = f"EXIT {e['name']}"             # its width is in the side list: a short tag over less of the plan
        tw = width(words_, 6, True) + 8
        tags.append((words_, [(ex - tw / 2, ey + 14), (ex - tw / 2, ey - 9), (ex + 8, ey + 3), (ex - 8 - tw, ey + 3)],
                     None))
    for mk in level.get("markers") or []:          # a route's figure where measured: at its point, with its length
        mx, my = at(*mk["at"])
        ring = [(mx + 4 * math.cos(a * math.pi / 4), my + 4 * math.sin(a * math.pi / 4)) for a in range(8)]
        if mk["kind"] == "travel":
            p.shape(ring, stroke=INK, fill=INK, lw=0.6)
        else:
            p.shape([(mx, my - 5), (mx + 5, my), (mx, my + 5), (mx - 5, my)], stroke=INK, fill="#ffffff", lw=0.8)
        boxes.append((mx - 5, my - 5, 10, 10))
        tw = width(mk["text"], 6, True) + 8
        tags.append((mk["text"], [(mx + 8, my + 14), (mx - 8 - tw, my + 14), (mx + 8, my - 8), (mx - 8 - tw, my - 8)],
                     mk.get("status")))
    for text, spots, status in tags:
        _place(p, text, spots, boxes, x0, x1, status, y0, y1)
    p.text(x0, y1 + 16, f"SCALE: {label}" + ("  (each room; positions not to scale)" if level["apart"] else ""),
           size=7, bold=True)
    # a north-less scale bar: 0, 4, 8 ft
    bx, by = x0 + 200, y1 + 13
    for i in range(2):
        p.rect(bx + i * 48 * k, by, 48 * k, 3, stroke=INK, fill=INK if i == 0 else "#ffffff", lw=0.5)
    for i, t in enumerate(("0", "4'", "8'")):
        p.text(bx + i * 48 * k, by + 11, t, size=5.5, anchor="middle")


# ---- a Building Code building's sheets (building.py's content) -------------------------------------------------------

def _section_title(page, y, text):
    page.text(LEFT + 14, y + 10, text, size=9, bold=True)
    return y + 16


class _Flow:
    """Sections one under another, page after page: each a title and a table (G-001 of a building)."""

    def __init__(self, make_page):
        self.make_page = make_page
        self.page, self.y = make_page()
        self.pages = [self.page]

    def _new(self):
        page, y = self.make_page()
        self.pages.append(page)
        return page, y

    def section(self, title, columns, rows, size=6.5, keep=60):
        if self.y + keep > self.page.h - EDGE - 14:          # a title never sits alone at a page's foot
            self.page, self.y = self._new()
        y = _section_title(self.page, self.y + 4, title)
        made = []

        def more():
            page, y0 = self._new()
            made.append(page)
            return page, y0
        pages, self.y = _table_pages(columns, rows, more, size=size, start=(self.page, y))
        self.page = pages[-1]
        self.y += 6


PROJECT_COLUMNS = [("Item", 1.0), ("As the check has it", 4.0), ("Item", 1.0), ("As the check has it", 4.0)]
LOAD_COLUMNS = [("Room", 1.5), ("Area (as measured)", 0.7), ("Function (Table 1004.5)", 1.9),
                ("Factor (sq ft per occupant)", 0.65), ("Occupant load (persons, rounded up)", 1.0), ("Note", 4.35)]
EXIT_COLUMNS = [("Story", 0.9), ("Occupant load", 0.8), ("Exits (provided; required)", 1.6),
                ("Exit access travel distance (measured; limit)", 1.7), ("Common path of travel (measured; limit)", 1.7),
                ("Exit doors' clear width (measured; capacity)", 2.2)]
SUMMARY_COLUMNS = [("Code section", 0.85), ("Requirement", 2.7), ("Where", 2.5), ("Result", 0.9),
                   ("Why, in one line (a failing rule: required and proposed first; the whole reason is in the "
                    "workbook)", 4.1), ("Workbook line", 0.75)]
FOOT = "({n})"
BUILDING_NOTE = ("How to read this sheet: every figure is one Gordium measured, one the architect stated (\"stated\"), "
                 "or the check's own row; nothing is worked out on the sheet but rounding, never toward compliance "
                 "(occupant loads up to whole persons, lengths to 1/8 in, a travel distance up). Where a figure isn't "
                 "known it says \"not measured\" or NEEDS REVIEW, never a number. A limit is worked out from the "
                 "rule's own formula with the measured values, for reading only: the result is the check's. Every "
                 "rule's own row, with its whole reason, the measured values and the code's words, is in "
                 "code_analysis.csv and permit_sheets.xlsx (Code analysis tab) at the line given.")


def workbook_lines(got, loads):
    """Each story's and room's workbook line where the whole reason for its load is: its first row reading the load
    (story_occupant_load, space_occupant_load); none where no row reads it (never an unrelated row)."""
    every = code_rows(got)
    for e in loads:
        e["line"] = next((r["Line"] for r in every if r["Part id"] == e["story"]["id"]
                          and "story_occupant_load" in r["Measures (as checked)"]), None)
        for row in e["rows"]:
            row["line"] = next((r["Line"] for r in every if r["Part id"] == row["id"]
                                and "space_occupant_load" in r["Measures (as checked)"]), None)
    return loads


def _project_rows(data):
    cells = [[(label, None), (value, status) if status else value] for label, value, status in data]
    rows = []
    for i in range(0, len(cells), 2):
        pair = cells[i] + (cells[i + 1] if i + 1 < len(cells) else ["", ""])
        rows.append([c if isinstance(c, str) else (c[0], c[1]) if c[1] else c[0] for c in pair])
    return rows


def _load_rows(loads):
    """Table B: a heading line per story with its total, then each room (the footnotes after the table)."""
    rows, notes = [], []
    for e in loads:
        name = e["story"].get("name") or e["story"]["id"]
        why = ("" if e["total"] is not None and "its rooms' loads" in e["total_words"] else
               ": the check's own story figure" if e["total"] is not None else
               ": the check doesn't work the story's load out" + (f" (why: workbook line {e['line']})" if e.get("line")
                                                                  else ""))
        rows.append(["__group__", f"{name} · story occupant load {e['total_words']}{why}"])
        for r in e["rows"]:
            mark = ""
            if r["footnote"]:
                if r["footnote"] not in notes:       # the same footnote once, its number on every room it is about
                    notes.append(r["footnote"])
                mark = " " + FOOT.format(n=notes.index(r["footnote"]) + 1)
            load = (building.load_words(r) + mark, r["status"]) if r["status"] else building.load_words(r) + mark
            note = r["note"] + (f" (why: workbook line {r['line']})" if r.get("cut") and r.get("line") else "")
            rows.append([r["name"], r["area"], r["function"], r["factor"], load, note])
    for i, n in enumerate(notes, 1):
        rows.append(["__note__", f"{FOOT.format(n=i)} {n}", None])
    if not loads:
        rows.append(["__note__", "No story read from the drawing: occupant loads NEEDS REVIEW", present.REVIEW])
    return rows


def _exit_rows(ex):
    rows = []
    for r in ex:
        cells = [r["story"], (r["load"], r["load_status"]) if r["load_status"] else r["load"]]
        for col in ("exits", "travel", "common", "width"):
            c = r[col]
            text = "; ".join(x for x in (c["have"], c["limit"]) if x)
            cells.append((text, c["status"], f"{c['result']}: {c['deciding'] or c['sections']}"))
        rows.append(cells)
    return rows


def _summary_rows(got):
    rows = []
    for law_part in building.summary(got):
        law = law_part["law"]
        short = "BCNYS" if law["key"] == building.BC_KEY else "EBCNYS" if "existing" in law["key"] else law["title"]
        for ch in law_part["chapters"]:
            c = ch["counts"]
            counts = [f"{c[s]} {present.WORDS[s][0] if c[s] == 1 else present.WORDS[s][1]}"
                      for s in (present.FAILS, present.REVIEW) if c[s]]
            if ch["person_count"]:
                counts.append(f"of them {ch['person_count']} a person's check")
            for s, w in ((present.MET, "met as stated"), (present.COMPLIES, "comply")):
                if c[s]:
                    counts.append(f"{c[s]} {w}")
            label = ch["number"] if not ch["number"][0].isdigit() else f"Chapter {ch['number']}"
            rows.append(["__group__", f"{short} {label}" + (f" · {ch['title']}" if ch["title"] else "")
                         + " · " + " · ".join(counts)])
            for x, r in ch["fails"]:
                figures = ("" if not r["Required"] or r["Required"].startswith("per formula") else
                           f"required {r['Required']}; proposed {r['Proposed'] or 'not measured'}. ")
                rows.append([r["Code section"], r["Requirement"] or r["Item"], r["Item"], (r["Result"], r["status"]),
                             figures + building.one_line(x), str(r["Line"])])
            for v in ch["review"]:
                where = v["parts"][0] + (f"; and {len(v['parts']) - 1} more" if len(v["parts"]) > 1 else "")
                req = v["rules"][0] + (f"; and {len(v['rules']) - 1} more" if len(v["rules"]) > 1 else "")
                res = result_words(present.REVIEW) if v["status"] == present.REVIEW else "WAITING"
                rows.append([", ".join(v["sections"]), req, where + (f" ({v['count']} rows)" if v["count"] > 1 else ""),
                             (res, v["status"]), v["why"], v["lines"]])
            if ch["person"]:
                rows.append(["__note__", f"A person checks these (Gordium doesn't decide them): "
                                         f"{', '.join(ch['person'])} (workbook lines {_spans(ch['person_lines'])})",
                             present.REVIEW])
    return rows


def _not_yet_rows(got):
    rows = []
    for r in code_rows(got):
        missing = not_checked_yet(r)
        if missing:
            rows.append(["__note__", NOT_YET_BANNER.format(result=r["Result"], n=len(missing),
                                                           sections=", ".join(missing))
                         + f" (code_analysis.csv line {r['Line']})", r["status"]])
        elif missing is None:
            rows.append(["__note__", UNKNOWN_BANNER.format(result=r["Result"]), r["status"]])
    return rows


def building_code_analysis(got, project, headline_lines, schedule) -> list[Page]:
    """G-001 (G-002, G-003 where it runs on) of a Building Code building: A project data, B occupant loads, C exits
    per story, D the fails and needs-review items by chapter (one line a section; the whole reasons in the
    workbook), and the sections Gordium doesn't check yet."""
    made = []

    def page():
        p = Page(W_IN, H_IN)
        y = _heading(p, "CODE ANALYSIS" + (" (CONTINUED)" if made else ""), headline_lines if not made else [])
        made.append(p)
        return p, y
    loads = workbook_lines(got, building.occupant_loads(got))
    flow = _Flow(page)
    flow.section("A  PROJECT DATA", PROJECT_COLUMNS, _project_rows(building.project_data(got, project, schedule)))
    flow.section("B  OCCUPANT LOAD BY ROOM (BCNYS 1004.5, TABLE 1004.5)", LOAD_COLUMNS, _load_rows(loads), size=6)
    flow.section("C  EXITS BY STORY (BCNYS 1005, 1006, 1017)", EXIT_COLUMNS,
                 _exit_rows(building.exits(got, loads)) or [["__note__", "No story read: NEEDS REVIEW",
                                                              present.REVIEW]], size=6)
    flow.section("D  DOES NOT COMPLY AND NEEDS REVIEW, BY CHAPTER", SUMMARY_COLUMNS,
                 _summary_rows(got) + _not_yet_rows(got) + [["__note__", BUILDING_NOTE, None]], size=6, keep=80)
    return flow.pages


def _legend_fit(page, x, y, wd, title, items, bottom):
    """A legend box that stops at `bottom`: (the y below it, the items that didn't fit), never past the frame. No
    items: nothing, not even its heading."""
    if not items:
        return y, []
    if y + 20 > bottom:
        return y, items
    page.text(x, y, title, size=7, bold=True)
    y += 10
    for n, (text, status) in enumerate(items):
        lines = wrap(text, 6.5, wd, bold=status is not None)
        if y + 8.5 * len(lines) > bottom:
            room = int((bottom - y) // 8.5)
            if room < 1 or (n and room < 3):           # the next column or sheet takes it whole where it can
                return y + 6, items[n:]
            for ln in lines[:room]:                     # a note longer than a column: as much as fits, the rest after
                page.text(x, y, ln, size=6.5, bold=status is not None, fill=LOOK[status][0])
                y += 8.5
            lead = " ".join(text.split()[:5])          # the tail names the note it continues (its story, its list)
            return y + 6, [(f"(continued from \"{lead}\") " + " ".join(lines[room:]), status)] + list(items[n + 1:])
        for ln in lines:
            page.text(x, y, ln, size=6.5, bold=status is not None, fill=LOOK[status][0])
            y += 8.5
        y += 2
    return y + 6, []


BUILDING_LEGEND = [
    ("Room: its name and occupant load (OL, persons, rounded up; G-001 table B); OL ? where it isn't worked out; "
     "OL n own ? where it is the room's own load only (others passing through not added); OL n at 1 per 7 sq ft ? "
     "where it is 1004.5.1's increased load, which the building doesn't rule out (table B's footnote, on the code analysis, gives the reading by Table 1004.5)", None),
    ("Solid outline: the room's floor as read; dashed: the room's own Revit outline, its floor not read", None),
    ("Grey, dashed: an enclosed area with no Room (NEEDS REVIEW: a room the check can't read)", None),
    ("Green triangle: an exit door the check read (Gordium: Exit), at its place in the plan (its clear width is "
     "under EXITS AND ROUTES)", None),
    ("Black dot: the most remote point measured, with its travel distance to an exit; diamond: the common path's "
     "(each figure's result, and the rule deciding it, under EXITS AND ROUTES)", None),
    ("Travel distance shown is to the most remote point measured; routes are drawn only where measured.", None),
    ("Results: COMPLIES · DOES NOT COMPLY · NEEDS REVIEW (word always printed)", None)]


def building_life_safety(got, headline_lines, loads, ex) -> list[Page]:
    """LS-101… of a Building Code building: one sheet per story, its rooms with their loads, its exits, the routes'
    figures where measured; the notes wrap inside the frame and carry onto a notes sheet when they run long."""
    lv = plan_mod.building_levels(got, loads, ex)
    side_w = 3.3 * PT
    area_x0, area_x1 = LEFT + 14, W_IN * PT - EDGE - TB_W - side_w - 18
    by_story = {r["story"]: r for r in ex}
    pages, carry = [], []
    levels = lv["levels"] or [None]
    for n, level in enumerate(levels):
        p = Page(W_IN, H_IN)
        name = "LIFE-SAFETY PLAN" + (f": {level['name'].upper()}" if level else "")
        y0 = _heading(p, name, headline_lines)
        sx, bottom = area_x1 + 14, p.h - EDGE - 14
        if level and (level["rooms"] or level["unknown"]):
            _draw_level(p, level, area_x0, y0 + 10, area_x1, p.h - EDGE - 40)
        else:
            p.text((area_x0 + area_x1) / 2, (y0 + p.h) / 2, "No room drawn on this story: " + result_words(
                present.REVIEW) if level else "No story read from the drawing: " + result_words(present.REVIEW),
                size=12, bold=True, anchor="middle", fill=LOOK[present.REVIEW][0])
        legend = [x for x in BUILDING_LEGEND if "sleeping" not in x[0].lower()]
        if level and any(r["sleeping"] for r in level["rooms"]):
            legend.insert(0, ("Heavy outline, tinted: sleeping room", None))
        y, rest = _legend_fit(p, sx, y0, side_w, "LEGEND", legend, bottom)
        items = []
        if level:
            row = by_story.get(level["name"]) or {}
            items.append(level["routes"])
            for col, label in (("exits", "Exits"), ("travel", "Travel distance"), ("common", "Common path")):
                c = row.get(col)
                if c:
                    items.append((f"{label}: {'; '.join(x for x in (c['have'], c['limit']) if x)} "
                                  f"({c['result']}: {c['deciding'] or c['sections']})", c["status"]))
            for e in level["exits"]:
                items.append((f"Exit {e['name']}: {e['full']}, {e['width']}"
                              + ("" if e["at"] else " (no place in the plan given)"), None))
            if not level["exits"]:
                items.append(("No door on this story is read as an exit (Gordium: Exit)", present.REVIEW))
        y, rest2 = _legend_fit(p, sx, y, side_w, "EXITS AND ROUTES", items, bottom)
        rest2 = [(f"{level['name']}: {t}", s) for t, s in rest2]     # carried on: each line says its story
        keyed = [(f"{level['name']}: rooms shown by number (too small for their name or load): "
                  + "; ".join(k for k, _ in level["key"]),
                  present.REVIEW if any(s for _, s in level["key"]) else None)] if level and level.get("key") else []
        notes = keyed + rest + rest2 + ([(x["text"], x["status"]) for x in lv["notes"]] if n == len(levels) - 1
                                        else [])
        y, left = _legend_fit(p, sx, y, side_w, "NOTES", notes, bottom)
        carry += left
        pages.append(p)
    while carry:                                   # notes that didn't fit: on a notes sheet, never past the frame
        p = Page(W_IN, H_IN)
        y0 = _heading(p, "LIFE-SAFETY PLAN: NOTES (CONTINUED)", [])
        cols = [(LEFT + 14 + i * 3.6 * PT, 3.4 * PT) for i in range(3)]
        for x, wd in cols:
            _, carry = _legend_fit(p, x, y0, wd, "NOTES", carry, p.h - EDGE - 14)
            if not carry:
                break
        pages.append(p)
    return pages


# ---- the set ----------------------------------------------------------------------------------------------------------

def sheets(got: dict, project: dict) -> list[tuple[str, str, Page]]:
    """Every page of the set, numbered: G-001…, LS-101…, A-601…; each with its title block."""
    from .source import overall
    status, waiting = overall(got)
    headline = result_words(status, waiting)
    lines = [(f"Egress result: {headline}", status)] + [
        (f"{law['title']}: {law['summary']} (the check's own count)", None) for law in got["laws"]]
    # never a set that reads as complete: the sections Gordium doesn't check yet, said under the result
    for r in code_rows(got):
        missing = not_checked_yet(r)
        if missing or missing is None:
            words_ = (NOT_YET_LINE.format(n=len(missing), line=r["Line"]) if missing
                      else UNKNOWN_LINE.format(line=r["Line"]))
            lines.append((words_, present.REVIEW if r["status"] != present.NOT_CHECKED else None))
    if building.is_building(got) and not got["waiting"]:   # a Building Code building's set (building.py)
        wanted = building.schedule_wanted(got)
        loads = workbook_lines(got, building.occupant_loads(got))
        groups = [("G", "Code analysis", building_code_analysis(got, project, lines, wanted)),
                  ("LS", "Life-safety plan", building_life_safety(got, lines, loads, building.exits(got, loads)))]
        if wanted[0]:
            groups.append(("A", "Escape-window schedule", schedule(got, lines)))
    else:
        groups = [("G", "Code analysis: egress", code_analysis(got, lines)),
                  ("LS", "Life-safety plan", life_safety(got, lines)),
                  ("A", "Escape-window schedule", schedule(got, lines))]
    start = {"G": 1, "LS": 101, "A": 601}
    out = []
    for prefix, title, pages in groups:
        for i, pg in enumerate(pages):
            out.append((f"{prefix}-{start[prefix] + i:03d}", title + (f" ({i + 1} of {len(pages)})" if len(pages) > 1
                                                                      else ""), pg))
    info = _info(got, project, headline)
    for n, (number, title, pg) in enumerate(out, 1):
        _frame(pg, info, number, title, n, len(out))
    return out
