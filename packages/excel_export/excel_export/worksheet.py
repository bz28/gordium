"""The City of Ithaca Board of Zoning Appeals worksheet, filled in from Gordium's check (Linear GOD-5).

The form is the City's own (regulations/jurisdictions/new_york/ithaca_city/forms/, the 2017 worksheet): the same
header, the same column numbers and titles (2 to 16, the columns of the District Regulations Chart, §325-8A) and the
same row labels, word for word. What Gordium writes in it:

- **Header:** Address and Use District from the check (the lot facts); every other field (Appeal Number after
  "BZA-", Date, Applicant, Owner, Application Type) is left blank for the architect.
- **District Regulation for Proposed:** the chart's own cell for the district, quoted exactly as the rules Gordium ran
  cite it ("Minimum Lot Size · Multiple family dwelling, new construction · R-3A: 6,000 sf [fn7]" is written
  "Multiple family dwelling, new construction: 6,000 sf [fn7]"), with the footnote's words when the rule quotes it,
  and Gordium's own limit for this lot when the check worked one out ("This lot: ≥ 30'-0\"").
- **Proposed Condition and/or Use:** the model's measured value, as the panel shows it. A value that needs review is
  never written as a number: the cell says "Needs review: <why>".
- **Note Non-Conforming Condition(s):** "Non-conforming" only where the check measured a fail. Needs review, not
  applicable, met as stated and not checked by Gordium each say so in words; a blank cell means Gordium measured it
  and it conforms. A column Gordium has no rule for says "Not checked by Gordium: review it", never blank.
- **The existing condition** (the first three rows, on Gordium's reading of the form: both blocks are labelled
  "Proposed", and only the second's last row says "for Proposal"; a reading to confirm): Gordium
  doesn't measure the existing building for zoning, so its Proposed and Non-Conforming rows are left blank for the
  architect; its District Regulation row has the chart's words, as on the City's form, without Gordium's limit for
  this lot (worked out for the proposed design, so not the existing building's).
- **Every other zoning line** of the check (a rule that is no column of the form, such as the stream setback or the
  eaves, and every "not checked yet" line) is listed under the form, so nothing the check said is left out of the
  sheet, a non-conforming condition least of all.

Plain code over the check's own view (design_checker.present): it decides nothing and never reads a rule again. The
district form-based table of the City's form (MU-1's) is not written: no district Gordium has rules for is a form
district yet (MU-1 and the Southside form districts have no rulebook)."""

from __future__ import annotations

import re

from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.utils import get_column_letter

# ---- the City's form, word for word (the 2017 worksheet, read from the PDF: tests/test_worksheet.py) ---------------

CITY = "City of Ithaca"
TITLE = "Board of Zoning Appeals Worksheet"
# header fields: (label, the form's own printed value) left and right, as the form lays them out
HEADER_LEFT = [("Appeal Number:", "BZA-"), ("Use District:", None), ("Applicant:", None), ("Application Type:", None)]
HEADER_RIGHT = [("Address:", None), ("Date:", None), ("Owner:", None)]
COLUMN_NUMBER = "Column Number"
COLUMN_TITLE = "Column Title"
PROPOSED = "Proposed Condition and/or Use"
REGULATION = "District Regulation for Proposed"
NON_CONFORMING = "Note Non-Conforming Condition"
NON_CONFORMING_PROPOSAL = "Note Non-Conforming Conditions for Proposal"
ROW_LABELS = [PROPOSED, REGULATION, NON_CONFORMING, PROPOSED, REGULATION, NON_CONFORMING_PROPOSAL]
REAR = "Rear yard:\n% of depth or number of feet, whichever is less"

# Each column of the form: its number, its title, and the rules of a district's rulebook it holds (by the part of the
# rule id after the district: "R-3a.lot_area_multiple_family" -> "lot_area_multiple_family"), and which of the chart's
# cells it quotes (by the cell's section and row). The side yards are one rule with two lines: the wider side's is the
# form's Side Yard (the chart's "one side minimum", the larger number in every district), the narrower's its Other
# Side Yard. A rule that matches no column is listed under the form ("Other zoning rules"), never dropped.
COLUMNS = [
    ("2", "Use", r"use", lambda s, r: s == "Primary Uses"),
    ("3", "Accessory Use", r"home_occupation(_size)?|accessory_dwelling_unit|adu_\w+|private_garage",
     lambda s, r: s == "Accessory Uses"),
    ("4", "Off-Street Parking", r"parking(_\w+)?",
     lambda s, r: s not in ("Primary Uses", "Accessory Uses") and not s.startswith("Minimum Loading")),
    ("5", "Off-Street Loading", r"loading", lambda s, r: s.startswith("Minimum Loading")),
    ("6", "Lot Area (Sq. Feet)", r"lot_area(_\w+)?|lot_size_zero_lot_line", lambda s, r: s.startswith("Minimum Lot Size")),
    ("7", "Lot Width (Feet)", r"lot_width(_\w+)?", lambda s, r: s.startswith("Minimum Lot Width")),
    ("8", "Number of Stories", r"stories",
     lambda s, r: s.startswith("Maximum Building Height") and r.startswith("Number of stories")),
    ("9", "Height in Feet", r"height",
     lambda s, r: s.startswith("Maximum Building Height") and r.startswith("Height in feet")),
    ("10", "% of Lot Coverage", r"lot_coverage|green_space",
     lambda s, r: s.lower().startswith("maximum lot coverage") or "green" in s.lower()),
    ("11", "Front Yard", r"front_yard", lambda s, r: r.startswith("Front")),
    ("12", "Side Yard", r"side_yards", lambda s, r: r.startswith("Side (one side")),
    ("13", "Other Side Yard", r"side_yards", lambda s, r: r.startswith("Side (other side")),
    ("14/15", REAR, r"rear_yard", lambda s, r: r.startswith("Rear")),
    ("16", "Minimum Building Height", r"min_height|min_stories", lambda s, r: s.startswith("Minimum Building Height")),
]
NUMBERS = [c[0] for c in COLUMNS]
TITLES = [c[1] for c in COLUMNS]
# a rule that belongs to a column but whose chart cells aren't that column's words (it cites every lot size, for one)
NOT_QUOTED = {"lot_area_each_primary_building"}

# ---- the words Gordium writes ---------------------------------------------------------------------------------------

COMPLIES, FAILS, REVIEW = "complies", "does_not_comply", "needs_review"
NOT_APPLICABLE, MET, NOT_CHECKED = "not_applicable", "met_as_stated", "not_checked"
NEEDS_REVIEW = "Needs review"
NON_CONFORMING_WORD = "Non-conforming"
NO_RULE = "Not checked by Gordium: review it"
NO_RULE_SHORT = "Not checked by Gordium"
NOT_APPLICABLE_WORDS = "Not applicable"
MET_WORDS = "Met as you stated (Gordium doesn't check it)"
NOT_CHECKED_WORDS = "Not checked yet"
CONFORMS_AS_NOTED = "Conforms as noted (see Proposed): confirm"
DRAFT = ("Prepared with Gordium from its check of the model: draft rules, not yet reviewed by a licensed professional. "
         "Verify before submission.")
EXISTING_NOTE = ("Gordium reads the first three rows as the existing condition and the next three as the proposal (the "
                 "City's form labels both \"Proposed\"; only the last row says \"for Proposal\": a reading to confirm). "
                 "Gordium doesn't measure the existing building for zoning, so the existing condition is left for you "
                 "to fill in; its District Regulation row has the chart's words, as on the City's form (Gordium's "
                 "limit for this lot is worked out for the proposal, so it is only in the proposal's rows).")
KEY_NOTE = ("In the proposal's Non-Conforming row: \"Non-conforming\" only where Gordium measured a fail; \"Needs "
            "review\" where it couldn't decide, and \"Not checked yet\" where it waits on what the model doesn't show "
            "(the reason is in the Proposed row); \"Conforms as noted\" where it conforms on a reading of the law or "
            "an assumption Gordium states in the Proposed row, for you to confirm; \"Met as you stated\" where it "
            "rests on your statement, which Gordium doesn't check; \"Not applicable\" where the column's rules don't "
            "apply to this design; \"Not checked by Gordium\" where Gordium has no rule for it (for you to review). A "
            "blank cell means measured and conforming, with nothing to note. A value that needs review is never "
            "written as a number.")
OTHER_TITLE = "Other zoning lines of Gordium's check (not columns of this form)"
OTHER_HEADERS = ["Requirement", "District Regulation", "Proposed", "Non-Conforming?"]

CHART = re.compile(r"^(?P<section>.*?) · (?P<row>.*?) · (?P<column>[^·]+?): (?P<value>.*)$")
FOOTNOTE = re.compile(r"^(?:NOTES:\s*)?\((\d+)\)\s*(.*)$")
WHERE = re.compile(r"^(?P<doc>.*?), p\.(?P<page>\d+)")
NUMBER = re.compile(r"\d")
READING = re.compile(r"reading|confirm", re.IGNORECASE)            # a line resting on Gordium's reading
# a pass's own line with nothing added to it; or with the figures it passes at under every reading (design_checker's
# each_part._span_said, GOD-134: "…: complies under every reading: 4.0 to 9.8 occupants"), certain, nothing to confirm
PLAIN_PASS = re.compile(r"(^|: )complies(?: under every reading: [^()]*)?\.?$", re.IGNORECASE)


def _suffix(rule_id: str | None) -> str | None:
    return rule_id.split(".", 1)[1] if rule_id and "." in rule_id else None


def columns_of(item: dict) -> list[str]:
    """Which of the form's columns an item of the check is in (none: it is listed under the form). A side yard whose
    side isn't known (no measure, no "#narrower"/"#wider") is put in both, so it is never out of sight."""
    suffix = _suffix(item.get("rule"))
    if suffix is None:
        return []
    found = [number for number, _, rules, _ in COLUMNS if re.fullmatch(rules, suffix)]
    if found == ["12", "13"]:
        measure, ident = item.get("measure") or "", item.get("id") or ""
        if measure.startswith("side_yard_larger") or ident.endswith("#wider"):
            return ["12"]
        if measure.startswith("side_yard_smaller") or ident.endswith("#narrower"):
            return ["13"]
    return found


def rule_columns(rule_id: str) -> list[str]:
    """The columns a rule of the rulebook is in (a side-yard rule: both)."""
    suffix = _suffix(rule_id)
    return [] if suffix is None else [n for n, _, rules, _ in COLUMNS if re.fullmatch(rules, suffix)]


def _review_like(status: str) -> bool:
    """Anything but a measured answer, not applicable or met as stated: needs review, not checked yet, waiting, or a
    status this sheet doesn't know (said as needing review, never as conforming)."""
    return status not in (COMPLIES, FAILS, NOT_APPLICABLE, MET)


def _clean(text) -> str:
    return " ".join(str(text or "").split())


def _reason(item: dict) -> str:
    return _clean(item.get("reason")) or "Gordium couldn't decide it"


def _limit(item: dict) -> str:
    """Gordium's limit for this lot as the panel shows it ("≥ 30'-0\""), or "" when it has none worked out."""
    required = _clean(item.get("required"))
    if not required or required in ("—", "-") or not NUMBER.search(required):
        return ""
    sign = _clean(item.get("sign"))
    return required if not sign or required.startswith(sign) else f"{sign} {required}"


def noted(item: dict) -> str:
    """What a line that complies rests on, as the pane says it with it: its reason (Gordium's reading of the law,
    "confirm with the City zoning office"; the rule's other way, which needs larger yards) and its note ("assuming
    flat ground"). Never dropped: a pass that rests on one is said as such, not as a plain pass."""
    if item.get("status") != COMPLIES:
        return ""
    reason = _clean(item.get("reason"))
    if PLAIN_PASS.search(reason):       # "<part>: <rule>: complies" (each_part's line for a pass) says nothing more
        reason = ""
    return " · ".join(p for p in (reason, _clean(item.get("note"))) if p)


def fail_rests_on(item: dict) -> str:
    """What a measured fail rests on, when its reason says it rests on Gordium's reading of the law (to confirm with the
    City: a fail 1 sf over on one reading may conform on another) or the line has a note: said with it, never dropped."""
    if item.get("status") != FAILS:
        return ""
    reason = _clean(item.get("reason"))
    reason = reason if READING.search(reason) else ""
    return " · ".join(p for p in (reason, _clean(item.get("note"))) if p)


def _proposed_value(item: dict) -> str:
    """What the Proposed row says of one item: the measured value only where the check settled it (complies or fails),
    with what a pass rests on; otherwise the status in words, with its reason. Never a number for a value that needs
    review."""
    status = item.get("status")
    value = _clean(item.get("proposed"))
    if status in (COMPLIES, FAILS):
        said = value or ("Complies" if status == COMPLIES else NON_CONFORMING_WORD)
        rests = noted(item) or fail_rests_on(item)
        return f"{said} ({rests})" if rests else said
    if status == NOT_APPLICABLE:
        return f"{NOT_APPLICABLE_WORDS}: {_reason(item)}"
    if status == MET:
        return MET_WORDS
    if status == NOT_CHECKED:
        return f"{NOT_CHECKED_WORDS}: {_reason(item)}"
    return f"{NEEDS_REVIEW}: {_reason(item)}"


def _named(item: dict, text: str, many: bool) -> str:
    return f"{_clean(item.get('name'))}: {text}" if many else text


def proposed_cell(items: list[dict], use_column: bool = False) -> str:
    """The Proposed row's cell for a column's items. The Use column states the use (the architect's own word, never a
    measurement), then any review."""
    if use_column:
        uses = list(dict.fromkeys(_clean(i.get("proposed")) for i in items if _clean(i.get("proposed"))))
        reviews = [_proposed_value(i) for i in items if _review_like(i.get("status"))]
        return "\n".join(uses + [noted(i) for i in items if noted(i)] + reviews)
    many = len(items) > 1
    return "\n".join(_named(i, _proposed_value(i), many) for i in _ordered(items))


def _ordered(items: list[dict]) -> list[dict]:
    rank = {FAILS: 0, REVIEW: 1}
    return sorted(items, key=lambda i: rank.get(i.get("status"), 1 if _review_like(i.get("status")) else 2))


def non_conforming_cell(items: list[dict]) -> str:
    """The proposal's Non-Conforming row: "Non-conforming" for every measured fail (with what was measured and the
    limit), "Needs review" when anything else in the column isn't settled, "" only when every line complies (or is not
    applicable beside one that complies)."""
    lines = []
    many = len(items) > 1
    for i in items:
        if i.get("status") == FAILS:
            limit, value = _limit(i), _clean(i.get("proposed"))
            if value:
                said = f"{NON_CONFORMING_WORD}: {value}" + (f" ({limit} required)" if limit else "")
                said += " (rests on Gordium's reading: confirm, see Proposed)" if fail_rests_on(i) else ""
            else:               # no value shown (a building partly off the lot): its reason says why
                said = NON_CONFORMING_WORD + (f": {_clean(i.get('reason'))}" if _clean(i.get("reason")) else "")
            lines.append(_named(i, said, many))
    if any(_review_like(i.get("status")) and i.get("status") != NOT_CHECKED for i in items):
        lines.append(NEEDS_REVIEW)
    elif any(i.get("status") == NOT_CHECKED for i in items):
        lines.append(NOT_CHECKED_WORDS)
    if not lines:            # settled: each kind of settled-but-not-plain line said (met as stated, a noted pass)
        if any(i.get("status") == MET for i in items):
            lines.append(MET_WORDS)
        if any(noted(i) for i in items):
            lines.append(CONFORMS_AS_NOTED)
    if not lines and items and all(i.get("status") == NOT_APPLICABLE for i in items):
        lines.append(NOT_APPLICABLE_WORDS)
    return "\n".join(lines)


def _chart_quotes(item: dict) -> list[dict]:
    """The chart cells an item quotes ({section, row, value, at, cited}) and the numbered notes it quotes ({note, text,
    at}). `at` is (document, page), read from where the quote is: a chart's note is that page's own, so a "(3) ..."
    paragraph of the law is never taken for the chart's note 3. `cited`: the notes the cell's value, its row label
    and its heading cite ([fnN] where the cell is; "see note N" in the value)."""
    out = []
    for q in (item.get("detail") or {}).get("quotes") or []:
        text, where = _clean(q.get("text")), _clean(q.get("where"))
        at = WHERE.match(where)
        at = (at.group("doc"), at.group("page")) if at else None
        m = CHART.match(text) if q.get("chart") else None
        if m:
            value = m.group("value").strip()
            cited = [n for found in re.findall(r"\[fn([\d,]+)\]", value + " " + where) for n in found.split(",")]
            cited += re.findall(r"see note (\d+)", value, flags=re.IGNORECASE)
            out.append({"section": m.group("section").strip(), "row": m.group("row").strip(), "value": value,
                        "at": at, "cited": cited})
        elif FOOTNOTE.match(text) and at:
            n, words = FOOTNOTE.match(text).groups()
            out.append({"note": n, "text": words, "at": at})
    return out


def _same_use(row: str, use: str) -> bool:
    """A chart row for the use, though not spelt as Gordium names it: its first word and the start of the use's
    last ("Multiple dweling with 25 + units", the chart's own spelling, for "Multiple family dwelling")."""
    words, said = use.lower().split(), row.lower().split()
    return len(words) > 1 and bool(said) and said[0] == words[0] and words[-1][:4] in row.lower()


def regulation_cell(number: str, items: list[dict], use: str = "", this_lot: bool = True) -> str:
    """The chart's own words for the column, from the rules that applied (each cell once; the proposed use's own row
    where the column has rows by use), the chart notes they cite, then Gordium's limit for this lot where it worked
    one out and it is a single line. `this_lot` False: the chart's words only (the existing condition's row: a limit
    worked out for the proposed design is not the existing one's)."""
    _, _, _, wanted = next(c for c in COLUMNS if c[0] == number)
    applied = [i for i in items if i.get("status") != NOT_APPLICABLE]
    cells, notes = [], {}
    for i in applied:
        if _suffix(i.get("rule")) in NOT_QUOTED:
            continue
        for q in _chart_quotes(i):
            if "note" in q:
                notes.setdefault((q["at"], q["note"]), q["text"])
            elif wanted(q["section"], q["row"]) and (number != "2" or q["row"].lower() == use.lower()):
                if not any((c["row"], c["value"]) == (q["row"], q["value"]) for c in cells):
                    cells.append(q)
    no_row = False
    if number in ("4", "5", "6", "7") and use:
        # rows by use (lot size, width, parking, loading): the proposed use's own rows, else "Other use", else (parking)
        # the rows by a dwelling's sleeping rooms, which name no use; never another use's row (review round 4: a
        # church's parking quoted as "Dormitory: -", which reads as none required)
        own = [c for c in cells if c["row"].lower().startswith(use.lower())] or \
            [c for c in cells if _same_use(c["row"], use)]
        other = [c for c in cells if c["row"].lower().startswith("other use")]
        generic = [c for c in cells if "sleeping room" in c["row"].lower()] if number == "4" else []
        picked = own or other or generic
        no_row = bool(cells) and not picked
        quoted, cells = cells, picked
    named = number in ("2", "3", "4", "5", "6", "7") or len(cells) > 1
    lines = [f"{c['row']}: {c['value']}" if named else c["value"] for c in cells]
    if no_row:
        lines.append(f"No row of the chart for {use}: see the rule's section (Check tab)")
    # the notes the cells cite; with no row for the use, the notes of the rows quoted ("For all other uses see §325-20")
    cited = list(dict.fromkeys((c["at"], n) for c in (quoted if no_row else cells) for n in c["cited"]))
    lines += [f"Note {n}: {notes[(at, n)]}" for at, n in cited if (at, n) in notes]
    # Gordium's limit for this lot: only from lines the check settled (a line that needs review may wait on a limit
    # still to be worked out, such as the height bonus), and only when they agree on one
    settled = [i for i in applied if i.get("status") in (COMPLIES, FAILS)]
    limits = list(dict.fromkeys(_limit(i) for i in settled if _limit(i)))
    if this_lot and len(limits) == 1 and number != "2" and len(settled) == len(applied):
        lines.append(f"This lot: {limits[0]}")
    if not lines and number == "2":       # the use's own chart row not found: Gordium's word for it
        lines = [f"{use}: {_clean(i.get('required'))}" for i in applied
                 if _clean(i.get("required")) not in ("", "—", "-")]
    if not lines and this_lot:       # no chart cell: Gordium's own requirement for each settled line
        lines = [f"{_clean(i.get('name'))}: {_limit(i)}" for i in settled if _limit(i)]
    return "\n".join(dict.fromkeys(lines))


# ---- the sheet's content, as plain data (tested without Excel) -------------------------------------------------------

def worksheet(view: dict, facts: dict, rule_ids, not_applicable=()) -> dict:
    """The worksheet's content from a check's view: header values, each column's three cells for the proposal (the
    existing condition's are blank but its regulation), and every zoning line of the check that is no column.
    `rule_ids`: every rule of the district's rulebook (a column with none says Gordium doesn't check it), or
    {id: title} to name one in words;
    `not_applicable`: the ids of the rules that don't apply to this design (a column with only those says so)."""
    zoning = [i for i in view.get("items") or [] if not i.get("law")]
    use = next((_clean(i.get("proposed")) for i in zoning if _suffix(i.get("rule")) == "use"), "")
    placed = {n: [] for n in NUMBERS}
    other = []
    for i in zoning:
        found = columns_of(i)
        for n in found:
            placed[n].append(i)
        if not found:
            other.append(i)
    titles = dict(rule_ids) if isinstance(rule_ids, dict) else {}
    has_rules = {n: [r for r in rule_ids if n in rule_columns(r)] for n in NUMBERS}
    not_applicable = set(not_applicable)
    columns = []
    for number, title, _, _ in COLUMNS:
        items = placed[number]
        if items:
            cell = {"proposed": proposed_cell(items, number == "2"), "regulation": regulation_cell(number, items, use),
                    "regulation_chart": regulation_cell(number, items, use, this_lot=False),
                    "non_conforming": non_conforming_cell(items)}
            # a rule of the column the check gave no line and didn't set aside: said, never read as conforming
            shown = {i.get("rule") for i in items}
            missing = [r for r in has_rules[number] if r not in shown and r not in not_applicable]
            if missing:
                named = "; ".join(_clean(titles.get(r)) or r for r in missing)
                cell["non_conforming"] = "\n".join(p for p in (cell["non_conforming"], f"{NO_RULE_SHORT}: {named}") if p)
        elif has_rules[number] and set(has_rules[number]) <= not_applicable:
            cell = {"proposed": NOT_APPLICABLE_WORDS, "regulation": "", "regulation_chart": "",
                    "non_conforming": f"{NOT_APPLICABLE_WORDS}: Gordium's rules for this column don't apply to "
                                      f"this design"}
        else:            # no rule, or a rule the check gave no line: never blank, which would read as conforming
            cell = {"proposed": NO_RULE_SHORT, "regulation": "", "regulation_chart": "", "non_conforming": NO_RULE}
        columns.append({"number": number, "title": title, "items": [i.get("id") for i in items], **cell})
    rows = [{"id": i.get("id"), "requirement": _clean(i.get("name")),
             "regulation": regulation_other(i), "proposed": proposed_cell([i]),
             "non_conforming": non_conforming_cell([i])}
            for i in _ordered(other)]
    header = view.get("header") or {}
    return {"address": _clean(facts.get("address")), "district": _clean(facts.get("zone")), "columns": columns,
            "other": rows, "draft": _clean(header.get("draft")), "summary": _clean(view.get("summary"))}


def regulation_other(item: dict) -> str:
    """A line under the form: its citation, after Gordium's limit for this lot where the check settled the line (a
    line that needs review may wait on a limit still to be worked out)."""
    limit = _limit(item) if item.get("status") in (COMPLIES, FAILS) else ""
    citation = _clean((item.get("detail") or {}).get("citation"))
    return "\n".join(p for p in (limit, citation) if p)


# ---- the sheet itself ------------------------------------------------------------------------------------------------

FONT = "Times New Roman"          # the City's form's face
THIN, THICK = Side(style="thin"), Side(style="medium")
GREY = PatternFill("solid", fgColor="FFD9D9D9")      # the form's shading of the District Regulation rows
RED, AMBER = "FFC00000", "FF9A6400"
SHEET = "Zoning worksheet"
LABEL_WIDTH = 14
WIDTHS = [14, 12, 14, 12, 16, 14, 11, 12, 14, 12, 14, 12, 22, 14]
TABLE_TOP = 8                     # the Column Number row


def _cell(ws, row, col, value, bold=False, size=9, fill=None, color=None, center=True, italic=False):
    c = ws.cell(row=row, column=col, value=value if value != "" else None)
    c.font = Font(name=FONT, size=size, bold=bold, color=color, italic=italic)
    c.alignment = Alignment(wrap_text=True, vertical="center" if center else "top",
                            horizontal="center" if center else "left")
    if fill:
        c.fill = fill
    return c


def _box(ws, top, bottom, left, right):
    for r in range(top, bottom + 1):
        for c in range(left, right + 1):
            ws.cell(row=r, column=c).border = Border(left=THICK if c == left else THIN, right=THICK if c == right else THIN,
                                                     top=THICK if r == top else THIN, bottom=THICK if r == bottom else THIN)


def _ink(text: str) -> str | None:
    if re.search(rf"(^|\n|: ){NON_CONFORMING_WORD}", text or ""):
        return RED
    if any(w in (text or "") for w in (NEEDS_REVIEW, NO_RULE_SHORT, NOT_CHECKED_WORDS, CONFORMS_AS_NOTED)):
        return AMBER
    return None


def write(wb, data: dict, index: int = 0):
    """The worksheet tab, laid out as the City's form: title, header, the table of columns 2 to 16 with its six rows,
    then the notes and every other zoning line of the check."""
    ws = wb.create_sheet(SHEET, index)
    last = 1 + len(COLUMNS)
    ws.column_dimensions["A"].width = LABEL_WIDTH
    for n, w in enumerate(WIDTHS, start=2):
        ws.column_dimensions[get_column_letter(n)].width = w
    _cell(ws, 1, 1, CITY, bold=True, size=14, center=False)
    _cell(ws, 1, 8, TITLE, bold=True, size=14, center=False)
    values = {"Use District:": data["district"], "Address:": data["address"]}
    for r, (label, printed) in enumerate(HEADER_LEFT, start=3):
        _cell(ws, r, 1, label, bold=True, size=10, center=False)
        _cell(ws, r, 2, values.get(label) or printed or "", size=10, center=False)
    for r, (label, printed) in enumerate(HEADER_RIGHT, start=3):
        _cell(ws, r, 8, label, bold=True, size=10, center=False)
        _cell(ws, r, 9, values.get(label) or printed or "", size=10, center=False)
    top = TABLE_TOP
    _cell(ws, top, 1, COLUMN_NUMBER, center=False)
    _cell(ws, top + 1, 1, COLUMN_TITLE, center=False)
    for k, col in enumerate(data["columns"], start=2):
        _cell(ws, top, k, col["number"])
        _cell(ws, top + 1, k, col["title"])
    for r, label in enumerate(ROW_LABELS, start=top + 2):
        regulation = label == REGULATION
        _cell(ws, r, 1, label, fill=GREY if regulation else None, center=False)
        proposal = r >= top + 5
        for k, col in enumerate(data["columns"], start=2):
            if regulation:
                # the existing condition's: the chart's words only (this lot's limits are the proposal's)
                value = col["regulation"] if proposal else col["regulation_chart"]
            elif not proposal:
                value = ""                 # the existing condition: the architect's to fill in
            else:
                value = col["proposed"] if label == PROPOSED else col["non_conforming"]
            _cell(ws, r, k, value, fill=GREY if regulation else None,
                  color=_ink(value) if proposal and not regulation else None)
        ws.row_dimensions[r].height = 60 if regulation or proposal else 30
    ws.row_dimensions[top + 1].height = 40
    _box(ws, top, top + 1 + len(ROW_LABELS), 1, last)
    _box(ws, top + 2, top + 4, 1, last)
    r = top + 2 + len(ROW_LABELS) + 1
    for text in (DRAFT, EXISTING_NOTE, KEY_NOTE) + ((data["summary"],) if data["summary"] else ()):
        ws.merge_cells(start_row=r, start_column=1, end_row=r, end_column=last)
        _cell(ws, r, 1, text, size=9, center=False, italic=True)
        ws.row_dimensions[r].height = 28
        r += 1
    if data["other"]:
        r += 1
        _cell(ws, r, 1, OTHER_TITLE, bold=True, size=10, center=False)
        r += 1
        spans = [(1, 4), (5, 8), (9, 12), (13, last)]
        for (a, b), head in zip(spans, OTHER_HEADERS):
            ws.merge_cells(start_row=r, start_column=a, end_row=r, end_column=b)
            _cell(ws, r, a, head, bold=True, fill=GREY)
        first = r
        for row in data["other"]:
            r += 1
            for (a, b), key in zip(spans, ("requirement", "regulation", "proposed", "non_conforming")):
                ws.merge_cells(start_row=r, start_column=a, end_row=r, end_column=b)
                _cell(ws, r, a, row[key], center=False, color=_ink(row[key]) if key != "regulation" else None)
            ws.row_dimensions[r].height = 15 * max(2, min(8, 1 + max(len(str(row[k])) for k in row if k != "id") // 70))
        _box(ws, first, r, 1, last)
    ws.page_setup.orientation = "landscape"
    ws.page_setup.fitToWidth, ws.page_setup.fitToHeight = 1, 0
    ws.sheet_properties.pageSetUpPr.fitToPage = True
    ws.print_area = f"A1:{get_column_letter(last)}{r}"
    return ws
