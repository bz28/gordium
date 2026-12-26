"""What the Rhino panel, the viewport and the report show for one check: the items, their statuses, the summary,
the header, and the notice when an item newly stops complying (docs/design/rhino_ui_spec.md).

Results still come only from the checker's `outcome()` (via check.py). This module can only make a result more
cautious, never less: an item the checker passes needs review when the lot lines are approximate and a 2'-0"
error could make it fail (spec C2), or when the roof isn't flat (C6); nothing that needs review or fails is ever
shown as complying. It also says each value the way an architect reads it (feet and inches, never rounded toward
compliance, C9), names what was measured (C8), quotes the code and cites it the way an examiner does (E1–E4), and
writes one summary used everywhere (D3).
"""

import ast
import datetime as _dt
import functools
import hashlib
import math
import re
import threading
import urllib.parse
from pathlib import Path

from rule_export.workbook import citer, page_link, sections_lookup
from rule_format import figures, formula
from rule_format import readings as shown_readings
from rule_format.place import places as _places
from rule_format.rulebook import (MEASURE_KINDS, REPO, _jsonl_rows, cited_folders, load, open_question_tags, outcome,
                                  research_entries)

from design_checker import reading_set, rhino_logic, site_json

COMPLIES, FAILS, REVIEW, NOT_CHECKED = "complies", "does_not_comply", "needs_review", "not_checked"
# rules the interior description sets aside by saying the house has none of a kind (egress.py: one item per claim,
# "Ramps: not applicable: the description says the house has no ramps (A-2)"): shown, counted toward nothing, never
# a pass (docs/decisions/2026-11-16_interior_absent_parts.md)
NOT_APPLICABLE = "not_applicable"
# a requirement a fact the architect states meets (a flag's met_when: docs/decisions/2026-11-30_met_as_stated.md):
# "Met (as you stated)", quoting the statement; settled, but never a pass (Gordium didn't verify it): shown and counted
# apart, never the row that makes a check comply nor a reason to review
MET = "met_as_stated"
# its words, quoting the statement (code_scope.stated_words): the flag's row and a rule's part alike
MET_WHY = "Met (as you stated). You stated: {stated}. Gordium doesn't check this; it rests on your statement."
MARK = {FAILS: "✕", REVIEW: "?", COMPLIES: "✓", NOT_CHECKED: "–", NOT_APPLICABLE: "–", MET: "☑"}
SETUP_MARK = "⚠"                          # a setup or system problem: never an item status
WORDS = {FAILS: ("does not comply", "do not comply"), REVIEW: ("needs review", "need review"),
         COMPLIES: ("complies", "comply"), NOT_CHECKED: ("not checked", "not checked"),
         NOT_APPLICABLE: ("not applicable", "not applicable"), MET: ("met (as you stated)", "met (as you stated)")}
ORDER = [FAILS, REVIEW, MET, COMPLIES, NOT_CHECKED, NOT_APPLICABLE]
# the rules not in the rulebook yet (Ben, 2026-10-21): the grey group's name, and each row's words, in the panel and
# the report's Check sheet alike
NOT_YET = "Not checked yet"
NOT_YET_WHY = "Not in Gordium yet — coming in a later version. Review this yourself for now: {}"
GROUPS = [("fails", "Does not comply"), ("review", "Needs review"), ("complies", "Complies"),
          ("use_details", rhino_logic.USE_DETAILS_TITLE), ("not_checked", "Not checked"), ("not_covered", NOT_YET)]

from model_measurement.project import fact_conflict_rows  # noqa: E402  (lot facts that disagree: shown)
from model_measurement.plugin_measuring import TAX_MAP_TOLERANCE as TOLERANCE  # noqa: E402  (lot lines from the tax map: right to within this)
from model_measurement.stops import Said, joined, mapped, parts_of, reason_part  # noqa: E402  (a reason's parts, kept as data)
LOT_LENGTHS = reading_set.LOT_LENGTHS
SITE_MEASURES = {"lot_area", "lot_width", "lot_depth", "use", "district"}
EIGHTH = 1 / 96                           # 1/8 in, in feet
PRECISION = ("Measured to 1/8 in.; values are never rounded toward compliance; near a limit they are shown with "
             "one more decimal.")
# the code's own words for each measurement (J5)
NAMES = {"front_yard": "Front yard", "rear_yard": "Rear yard", "side_yard_smaller": "Side yard",
         "side_yard_larger": "Side yard", "building_area": "Lot coverage", "building_height": "Building height",
         "stories": "Stories", "lot_area": "Lot area", "lot_width": "Lot width", "lot_depth": "Lot depth",
         "use": "Use", "parking_spaces": "Parking", "sleeping_rooms": "Parking",
         "front_yard_eaves": "Eaves into front yard", "side_yard_smaller_eaves": "Eaves into side yard",
         "side_yard_larger_eaves": "Eaves into side yard", "rear_yard_eaves": "Eaves into rear yard",
         "accessory_front_yard": "Accessory building", "accessory_side_yard": "Accessory building, side",
         "accessory_rear_yard": "Accessory building, rear", "accessory_buildings": "Accessory building"}
ZOOM = {"building_height": "front", "stories": "front"}
YARD_ROWS = {"front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard", "front_yard_eaves",
             "side_yard_smaller_eaves", "side_yard_larger_eaves", "rear_yard_eaves"}   # the main building's yards
SIGNS = {ast.GtE: "≥", ast.Gt: ">", ast.LtE: "≤", ast.Lt: "<", ast.Eq: "=", ast.NotEq: "≠"}


# ---- numbers as an architect reads them -----------------------------------------------------------------

def _eighths(feet: float, direction: str) -> int:
    x = feet / EIGHTH
    if abs(x - round(x)) < 1e-6:
        return int(round(x))
    return math.floor(x) if direction == "down" else math.ceil(x) if direction == "up" else int(round(x))


def feet_inches(feet: float, direction: str = "nearest") -> str:
    """25'-0", 22'-6", 30'-10 7/8": to 1/8 in, rounded in `direction` (down, up or nearest)."""
    n = _eighths(abs(feet), direction if feet >= 0 else {"down": "up", "up": "down"}.get(direction, direction))
    ft, rest = divmod(n, 96)
    inch, eighth = divmod(rest, 8)
    frac = ""
    if eighth:
        g = math.gcd(eighth, 8)
        frac = f" {eighth // g}/{8 // g}"
    return ("-" if feet < 0 and n else "") + f"{ft}'-{inch}{frac}\""


def _area(sf: float, direction: str) -> str:
    v = math.floor(sf) if direction == "down" else math.ceil(sf) if direction == "up" else round(sf)
    return f"{v:,} sf"


def _pct(x: float, direction: str, places: int) -> str:
    k = 10 ** places
    v = math.floor(x * k + 1e-9) / k if direction == "down" else math.ceil(x * k - 1e-9) / k if direction == "up" else round(x, places)
    return f"{v:.{places}f}".rstrip("0").rstrip(".") + "%"


def _toward(sign: str, for_proposed: bool) -> str:
    """Rounding that never favors compliance: a value that must be at least something rounds down, at most up;
    the required value the other way (stricter)."""
    at_least = sign in ("≥", ">")
    if for_proposed:
        return "down" if at_least else "up"
    return "up" if at_least else "down"


def value_text(value, unit: str, sign: str = "", for_proposed: bool = True) -> str:
    if value is None:
        return "—"
    if unit == "ft":
        return feet_inches(value, _toward(sign, for_proposed) if sign else "nearest")
    if unit == "sf":
        return _area(value, _toward(sign, for_proposed) if sign else "nearest")
    if unit == "count":
        return str(int(value)) if float(value).is_integer() else str(value)
    return str(value)


def _rounds_to_nothing(margin: float, unit: str) -> bool:
    """Whether a margin to spare, rounded down to the unit's step as it is shown, is zero (+0'-0", +0 sf, +0%)."""
    if unit == "ft":
        return _eighths(margin, "down") == 0
    if unit == "sf":
        return math.floor(margin + 1e-9) == 0
    if unit == "%":
        return math.floor(margin * 100 + 1e-9) == 0
    return margin == 0


def margin_text(margin: float, unit: str) -> str:
    """+11'-7", −2'-6", at limit: a margin is never overstated (a positive one rounds down, a shortfall up). A
    shortfall is never "at limit": however small, it shows as at least the smallest step (−0'-0 1/8", −1 sf). A
    margin to spare that rounds down to nothing is "at limit", never "+0'-0"" (seen on 106 Ithaca Rd's survey
    house: a side yard 10'-0" and a hair)."""
    if margin < 0 and unit in ("ft", "sf", "%"):
        least = {"ft": EIGHTH, "sf": 1.0, "%": 0.01}[unit]
        gap = max(-margin, least)
        return "−" + (feet_inches(gap, "up") if unit == "ft" else _area(gap, "up") if unit == "sf" else _pct(gap, "up", 2))
    if unit in ("ft", "sf", "%") and _rounds_to_nothing(margin, unit):     # margin >= 0 here
        return "at limit"
    if unit == "ft":
        return "+" + feet_inches(margin, "down")
    if unit == "sf":
        return "+" + _area(margin, "down")
    if unit == "%":
        return "+" + _pct(margin, "down", 2)
    return ("+" if margin > 0 else "−" if margin < 0 else "") + (f"{abs(margin):g}" if margin else "at limit")


# ---- reading a rule's check ------------------------------------------------------------------------------

def _compares(check: str) -> list[ast.Compare]:
    """Every `measure <op> limit` in a check, in reading order."""
    out = [n for n in ast.walk(formula.parse(check).body)
           if isinstance(n, ast.Compare) and len(n.ops) == 1 and isinstance(n.left, ast.Name)
           and type(n.ops[0]) in SIGNS]
    return sorted(out, key=lambda n: (n.lineno, n.col_offset))


def _blame(body, fails, compares: list[ast.Compare]) -> ast.Compare | None:
    """A limit of `compares` (the rule's, _compares) that makes `body` (the same check, parsed) fail, found down its
    own and/or shape, or None: `fails(c)` says a limit fails (as drawn, whatever its unknown part, or under every
    reading). An `and` fails by its first part that fails. An `or` fails only if every way fails: of the ways' own
    failing limits, the one on the rule's subject (the measure its first limit is on: a height rule's own height),
    else one on a measure no limit takes as an input (in the eaves rule "building_height <= 60 or (front_yard_eaves
    >= ... - 2 ...)" the height only says whether the bonus's eaves apply: the eave is shown), else the first. A
    flat `and` of limits gives the first that fails, as it always did."""
    at = {(c.lineno, c.col_offset): c for c in compares}
    subject = compares[0].left.id if compares else None
    inputs = {n for c in compares for n in formula.names(ast.unparse(c.comparators[0]))}

    def walk(node):
        if isinstance(node, ast.Compare):
            c = at.get((node.lineno, node.col_offset))
            return c if c is not None and fails(c) else None
        if isinstance(node, ast.BoolOp) and isinstance(node.op, ast.And):
            return next((b for b in (walk(v) for v in node.values) if b is not None), None)
        if isinstance(node, ast.BoolOp) and isinstance(node.op, ast.Or):
            found = [b for b in (walk(v) for v in node.values) if b is not None]
            return (next((b for b in found if b.left.id == subject), None)
                    or next((b for b in found if b.left.id not in inputs), None) or (found[0] if found else None))
        return None
    return walk(body)



# A "Lot facts disagree" row offers to re-enter the counts that disagree (r2 round 6): project.fact_conflict_rows.


def could_settle(rule: dict, values: dict, key: str) -> bool:
    """Would entering an optional stated fact change this rule's result? Only if the rule's outcome differs between the
    least and the most it can be (the most occupants in one unit: 1 to the occupants). Unknown bounds: no."""
    hi = (values or {}).get(rhino_logic.OPTIONAL.get(key))
    if key not in rhino_logic.OPTIONAL or type(hi) is not int or hi < rhino_logic.minimum(key):
        return False
    use = values.get("use")
    allowed = {"use": {use}} if isinstance(use, str) else {"use": set()}
    known = {k: v for k, v in values.items() if v is not None}
    return outcome(rule, known | {key: rhino_logic.minimum(key)}, allowed) != outcome(rule, known | {key: hi}, allowed)


def _evaluate(text: str, values: dict):
    """A rule's expression at these values. A limit that depends on the use (R-2c's side yards, coverage: "15 if use
    == ...") is worked out for the stated use, as envelope._known_true does; with no use stated it can't be (None)."""
    use = values.get("use")
    kinds = MEASURE_KINDS | ({"use": frozenset([use])} if isinstance(use, str) else {})
    try:
        return formula.evaluate(text, values, kinds)
    except (formula.EvaluationError, formula.MissingMeasure, ArithmeticError):
        return None


def _plain_rhs(node, values: dict, measured: dict) -> str:
    """The limit with each measurement's value written in: max(min(25% × lot depth 90'-0", 50'-0"), 20'-0"). A
    choice the values decide ("6000 if use == ... else 7500" for the stated use, "7000 if conversion else 6000") is
    written as the branch taken; one they don't decide is written whole."""

    class Fold(ast.NodeTransformer):
        def visit_IfExp(self, n):
            self.generic_visit(n)
            taken = _evaluate(ast.unparse(n.test), values)
            return n.body if taken is True else n.orelse if taken is False else n

    class Show(ast.NodeTransformer):
        def visit_Name(self, n):
            if n.id not in measured:            # a function (min, max), not a measurement
                return n
            m = measured.get(n.id) or {}
            shown = value_text(values.get(n.id), m.get("unit") or "")
            return ast.Name(id=f"{n.id.replace('_', ' ')} {shown}")

    text = ast.unparse(Show().visit(Fold().visit(ast.parse(ast.unparse(node), mode="eval"))))
    text = re.sub(r"\b0\.(\d+) \* ", lambda m: f"{int(m.group(1)) * 10 ** (2 - len(m.group(1)))}% × ", text)
    return text.replace(" * ", " × ")


# ---- citations (E2, E3) ----------------------------------------------------------------------------------

def _documents(j: Path) -> dict:
    return {d["file"]: d for d in load(j / "1_source_documents/sources.yaml")["documents"]}


def _is_chart(source: dict, documents: dict) -> bool:
    return "chart" in (documents.get(source.get("file")) or {}).get("title", "").lower()


def _footnotes(text: str) -> list[str]:
    return re.findall(r"\[fn(\d+)\]", text) + re.findall(r"^(?:NOTES:\s*)?\((\d+)\)", text)


# a chart row in the code's words, by how the chart's row label begins: the same row is cited the same way
# whichever rule cites it
CHART_ROWS = [("Front (minimum)", "Front yard"), ("Side (one side", "Side yard, one side"),
              ("Side (other side", "Side yard, other side"), ("Rear (minimum", "Rear yard"),
              ("Height in feet", "Building height"), ("Maximum Building Height", "Building height"),
              ("Number of stories", "Stories"), ("Percent of lot area", "Lot coverage")]


def _chart_row(text: str) -> str | None:
    for start, name in CHART_ROWS:
        if text.startswith(start):
            return name
    return None


def citation(source: dict, item_name: str, district: str, section_of, documents: dict) -> str:
    """As an examiner writes it: "§325-8, District Regulations Chart, R-1b, Rear yard column, note 16" for the
    chart (a footnote line: "…, note 16"); "§325-8A, p.25" for the law."""
    if _is_chart(source, documents):
        quote = " ".join(str(source.get("quote", "")).split())
        # the footnote itself, at the bottom of the page; or a district's column heading carrying one ("RU [fn3]
        # Regulations": its note, one name whichever rule cites it, PR2 review round 6)
        if re.match(r"^(NOTES:\s*)?\(\d+\)", quote) or re.match(r"^\S+ \[fn[\d,]+\] Regulations$", quote):
            return ", ".join(["§325-8", "District Regulations Chart", district] +
                             [f"note {n}" for n in _footnotes(quote)])
        # a row of the use list (chart p.2: a use and its marks, • / SP / - per district) is the Use column whichever
        # rule cites it, so one link has one name; a heading or a note on that page is not (PR2 review round 5)
        uses = (source.get("cell") or {}).get("section") in ("Primary Uses", "Accessory Uses") or (
            source.get("page") == 2 and re.search(r"(?:(?:•|SP|-)(?:\[fn[\d,]+\])?\s+){4,}", quote + " ") is not None)
        row = _chart_row((source.get("cell") or {}).get("row") or quote) or ("Use" if uses else item_name)
        return ", ".join(["§325-8", "District Regulations Chart", district, f"{row} column"])
    lines = source.get("lines") or [None]
    where = section_of(source.get("file"), source.get("page"), lines[0]) if lines[0] else ""
    return ", ".join(p for p in [where.split(" (")[0] if where else "", f"p.{source.get('page')}"] if p)


def combined(citations: list[str]) -> str:
    """One item's citations, as one line: a footnote cited with its row reads "…, Rear yard column, note 16"."""
    notes = [c.rsplit(", ", 1)[1] for c in citations if re.search(r", note \d+$", c) and "column" not in c]
    rest = [c for c in citations if not (re.search(r", note \d+$", c) and "column" not in c)]
    for k, c in enumerate(rest):
        if c.endswith(" column") and notes:
            rest[k] = c + ", " + ", ".join(notes)
            notes = []
            break
    return "; ".join(dict.fromkeys(rest + [f"District Regulations Chart, {n}" for n in notes]))


LINK_WORDS = 5        # the search's least length; longer only where another line on the page begins alike


_LIST_NUMBER = r"\((?:\d+|[a-z]|[ivx]+)\)"


def _searchable(text: str) -> list[str]:
    """The words a PDF viewer's search finds in one run. The PDF stores a footnote marker ([fn4] is a superscript
    digit) and a list number ("(1) ONE-FAMILY DETACHED DWELLING" on chapter 325 p.7, "HOME OCCUPATION — (1) A" on
    p.12) apart from the words around them, so a search across one lands nowhere: leading markers are left out, and
    the search stops before the next one."""
    text = re.sub(r"^(?:\s*(?:\[fn\w*\]|" + _LIST_NUMBER + r"))+", "", text)
    return re.split(r"\[fn|\s" + _LIST_NUMBER + r"(?=\s)", text)[0].split()


def _unique_start(words: list[str], page: list[list[str]]) -> str:
    """The first LINK_WORDS words, more if another line of the page begins with them too ("One-family dwelling,
    detached, zero lot line - -" begins a row of both chart p.3 sections), so the search lands on this one."""
    n = LINK_WORDS
    while n < len(words) and sum(line[:n] == words[:n] for line in page) > 1:
        n += 1
    return " ".join(words[:n])


def _page_lines(j: Path, file: str) -> dict:
    """{(page, line): text} of one document's extracted text (2_extracted_text/<file stem>.jsonl). Kept by the
    file's content (its SHA-256), as _chart_cells is, never by folder name: after a re-extraction in a long Rhino
    session the next citation link searches the new text, not the old. Display only."""
    return _lines_kept(j, file)[0]


def _lines_kept(j: Path, file: str) -> tuple:
    """(_page_lines' {(page, line): text}, {page: each of its lines' _searchable words, in that dict's order}, the
    second filled a page at a time as links ask for it): both kept together by the file's content, so one is never
    of other text than the other."""
    path = j / "2_extracted_text" / (Path(file).stem + ".jsonl")
    data = path.read_bytes() if path.exists() else b""
    key = (str(path), hashlib.sha256(data).digest())
    with _LINES_LOCK:
        found = _LINES.get(key)
    if found is None:
        found = ({(r["page"], r["line"]): r["text"] for r in _jsonl_rows(data) if "line" in r}, {})
        with _LINES_LOCK:
            _LINES[key] = found
            while len(_LINES) > 16:
                _LINES.pop(next(iter(_LINES)))
    return found


def _page_words(j: Path, file: str, page) -> list:
    """[_searchable(text) for each line of the page, in _page_lines' order]: worked out once per page of a file's
    content, where each link scanned every line of the document and split its page's lines again."""
    lines, pages = _lines_kept(j, file)
    try:
        hash(page)
    except TypeError:                         # a page no key can be (a list): scanned as before, never kept
        return [_searchable(t) for (pg, _), t in lines.items() if pg == page]
    with _LINES_LOCK:
        got = pages.get(page)
    if got is None:
        got = tuple(_searchable(t) for (pg, _), t in lines.items() if pg == page)
        with _LINES_LOCK:
            pages[page] = got
    return [list(w) for w in got]


_LINES: dict = {}                            # (file path, SHA-256 of its bytes) -> ({(page, line): text}, {page: words})
_LINES_LOCK = threading.Lock()


def anchor_text(source: dict, j: Path) -> str:
    """The words a source points at on its page: its quote; for a chart cell, its row's own line, the one of the
    cell's row lines that begins with the row label (a label alone, "One-family dwelling, detached", is a row of
    both the lot-size and the lot-width sections of chart p.3; a cell's first row line can be a neighbouring cell's
    wrapped words, which the PDF doesn't hold in that order); else the label."""
    if source.get("quote"):
        return str(source["quote"])
    want = source.get("cell") or {}
    label = " ".join(str(want.get("row") or "").split())
    cell = next((c for c in _chart_cells(j) if c.get("file") == source.get("file") and c.get("page") == source.get("page")
                 and c.get("section") == want.get("section") and " ".join(str(c.get("row", "")).split()) == label), None)
    lines = _page_lines(j, source.get("file") or "")
    own = [lines.get((source.get("page"), n)) or "" for n in (cell or {}).get("row_lines") or []]
    return next((t for t in own if label and " ".join(t.split()).startswith(label)), label)


def law_link(file, page, text: str, entry: dict, folder) -> str | None:
    """A law quote's PDF opened at its page, searching its first words as a zoning row's link does (`link`); None
    where the PDF can't be opened: no page, or a book kept outside the repo that names no `pdf_url` (sources.yaml:
    its repo address holds no copy). The 2026-12-21 correctness audit: no Building or Residential Code row could
    open the law."""
    if not file or type(page) is not int or not isinstance(entry, dict):
        return None
    if entry.get("kept_outside_repo") is True and not entry.get("pdf_url"):
        return None
    base = page_link(Path(folder), {file: entry}, file, page)
    words = " ".join(_searchable(str(text or ""))[:LINK_WORDS])
    return base + ("&search=" + urllib.parse.quote(f'"{words}"') if words else "")


def link(source: dict, j: Path, documents: dict) -> str:
    """The page, plus the first words of what the source points at on it (anchor_text), so two sections never
    share a link."""
    words = _unique_start(_searchable(anchor_text(source, j)), _page_words(j, source.get("file") or "", source.get("page")))
    base = page_link(j, documents, source["file"], source.get("page"))
    return base + ("&search=" + urllib.parse.quote(f'"{words}"') if words else "")


# ---- the item for one rule -------------------------------------------------------------------------------

def _user_text(text: str) -> str:
    """The measuring's own words for a reader of the panel: no internal phrasing (C11), no tags (tag_pattern: only those,
    "(overhangs)" stays). A reason made of parts keeps them, each part's words put the same way (stops.mapped)."""
    return mapped(text or "", _user_words) if isinstance(text, Said) else _user_words(text)


def _user_words(text: str) -> str:
    text = tag_pattern().sub("", text or "")
    text = re.sub(r"(is|are) (an )?open questions? for the architects",
                  lambda m: ("aren't" if m.group(1) == "are" else "isn't") + " settled yet: confirm with the zoning office",
                  text)
    text = text.replace("(an open question for the architects)", "(confirm with the zoning office)")
    text = text.replace("an open question for the architects", "not settled yet: confirm with the zoning office")
    return text


RANK = {FAILS: 0, REVIEW: 1, COMPLIES: 2}        # how favourable: the panel never shows a row above the checker


def _status(row: dict) -> str:
    """The checker's verdict for a row (check.row_verdict); for a row without one, its outcome as drawn."""
    if row.get("Verdict"):
        return row["Verdict"]
    if row.get("Fails") or row.get("Error") == "FAIL":
        return FAILS
    if (row.get("Named") or {}).get("result") == "pass":      # complies under every reading research lists
        return COMPLIES
    return COMPLIES if row.get("Error") == "PASS" else REVIEW


def _fails_whatever_part(expr: str, values: dict, unknown: dict) -> bool:
    """One limit of a rule that fails whatever its unknown values are (check.fails_whatever): it fails too, under
    every setting it was proven under (each unknown number in it provably truest at 0)."""
    numbers = [n for n in unknown["names"] if MEASURE_KINDS.get(n) == "number" and n in formula.names(expr)]
    return all(formula.truth_direction(expr, n) == -1 for n in numbers) and all(
        _evaluate(expr, dict(values, **s)) is False for s in unknown["settings"])


def _fails_every_reading(expr: str, values: dict, measured: dict, facts: dict) -> bool:
    """One limit of a rule that fails under every reading of THE reading set (reading_set.combos): a measurement it
    reads that has readings and no value (a pitched roof's height) leaves it unknown as drawn, yet it fails whichever
    reading is taken (#20 review round 1: the eaves rows named the front yard, which passed, for a side eave that
    failed, because every limit holds the height bonus)."""
    names = formula.names(expr)
    if not any(values.get(n) is None and (measured.get(n) or {}).get("readings") for n in names):
        return False
    every = reading_set.combos(names, values, measured, facts)
    return bool(every) and all(_evaluate(expr, trial) is False for trial, _ in every)


FACT_WORDS = {"sleeping_rooms": "bedrooms", "parking_spaces": "parking spaces"}   # interior facts, as asked


def _and(words: list[str]) -> str:
    return words[0] if len(words) == 1 else ", ".join(words[:-1]) + " and " + words[-1] if words else ""


def _holds(expr: str, values: dict, row: dict):
    """True / False / None for a comparison, and under every reading research lists for a row decided that way
    (check.named_result): True only if it holds under all of them, False only if under none."""
    combos = (row.get("Named") or {}).get("combos")
    if not combos:
        return _evaluate(expr, values)
    got = {_evaluate(expr, c) for c in combos}
    return True if got == {True} else False if got == {False} else None


from model_measurement import plugin_measuring as _measuring  # noqa: E402  (its open questions, by name)

# Every open question the measuring asks, each with a short name for the panel: by its tag ("(lot_depth)"), or by
# its own words where it has none. A test checks that every question the measuring can ask is here.
QUESTION_NAMES = {
    "lot_depth": "which lot lines count as side and which as rear",
    "height_of_building": "how the height of a pitched roof is taken",
    "yard_projections": "whether a yard is measured to the wall or to overhangs, and what counts as part of the "
                        "building",
    "building_area": "whether parts above the ground floor that stick out count in coverage",
    "lot_width": "whether frontage on a curved street is measured along the curve or straight across",
    "story": "how many stories the blocks drawn hold",
    _measuring.ROOF_KIND: "whether the roof is a mansard roof or a pitched one",
    _measuring.ABOVE_ROOF: "whether what rises above the main roof counts in the height",
    _measuring.ACCESSORY: "whether another solid is part of the building or an accessory building",
    "main_building": "which building is the main building (the starting house is assumed, not picked)",
}
QUESTION_TAGS = {k for k in QUESTION_NAMES if re.fullmatch(r"[a-z_]+", k)}
# every tag the measuring writes after its words, for an engineer: an open question's ("(lot_depth)", a law
# question's own key: "(325-25C)", "(325-28C#1)") or the fact that answers it ("(eaves_confirmed)",
# "(accessory_frame)"). Never an architect's words: no plain-English bracket is a law question's key, has an
# underscore or is a bare section number ("(overhangs)", "(chord)" stay).
SECTION_TAG = r"\d{3}-\d+[A-Z]?(?:#\d+)?"      # a law question's key's shape, for one no place's files list


@functools.lru_cache(maxsize=1)
def law_question_keys() -> frozenset:
    """Every law question's own key in every place's files: each open question's tag ("325-28C#1") and its entry's
    id ("325-25C"), as the measuring names them (model_measurement.interpretations.question). Only keys no word
    could be: a definition's own name ("lot", "basement") is left out, so "(basement)" in a sentence stays."""
    keys = set()
    for p in _places():
        for tag, (where, _q, _r) in open_question_tags(research_entries(p.folder)).items():
            keys |= {tag, where.rsplit(" ", 1)[-1]}
    return frozenset(k for k in keys if not re.fullmatch(r"[a-z]+", k))


@functools.lru_cache(maxsize=1)
def tag_pattern() -> re.Pattern:
    keys = sorted(QUESTION_TAGS | law_question_keys(), key=lambda k: (-len(k), k))
    return re.compile(r"\s*\((?:" + "|".join(map(re.escape, keys)) + r"|[a-z0-9]+(?:_[a-z0-9]+)+|" + SECTION_TAG
                      + r")\)")


def question_name(question: str) -> str | None:
    """The short name of one open question the measuring asked (its tag's, or its own words'), or None."""
    tag = re.search(r"\(([a-z_]+)\)\s*$", question)
    return QUESTION_NAMES.get(tag.group(1) if tag else "") or QUESTION_NAMES.get(question.strip())


def _questions_of(record: dict) -> list[str]:
    """The open questions one measurement's own readings leave, by short name."""
    reason = (record or {}).get("reason") or ""
    if not reason.startswith("the readings give different values; "):
        return []
    labels = " ".join(r.get("reading") or "" for r in record.get("readings") or [])
    out = []
    for q in reason.split("; ")[1:]:
        if q.rstrip().endswith("(lot_depth)") and "lot line" not in labels:
            continue                        # its readings don't differ in which lines are side lines
        name = question_name(q) or _user_text(q)
        if name and name not in out:
            out.append(name)
    return out


def _depends(row: dict, status: str, measured: dict) -> str | None:
    """For a row (or one side yard: its own fields) that needs review and gives one answer under every reading:
    the open questions its result turns on (the checker's: check.turns_on, which also decided the status, so a
    result turning on none is simply the answer), each by its measurement's own short name; else None."""
    if not (row.get("Provisional") and not row.get("Survey") and status == REVIEW and row.get("Turns on")):
        return None
    asked = list(dict.fromkeys(q for n in row["Turns on"] for q in _questions_of(measured.get(n))))
    if not asked:
        return None
    word = "Complies" if row["Provisional"].startswith("passes") else "Does not comply"
    which = "an open question" if len(asked) == 1 else "open questions"
    return reason_part("depends", f"{word} under every reading, but it depends on {which}: {'; '.join(asked)}; confirm with "
                "the zoning office", questions=asked)


def _reason(row: dict) -> str | None:
    named = row.get("Named")
    if named and _status(row) == COMPLIES:
        return _user_text(named["text"][:1].upper() + named["text"][1:])
    if _status(row) != REVIEW:
        return None
    if named:
        return reason_part("named", _user_text("Needs review: " + named["text"] + " · confirm with the zoning office"))
    if row.get("Provisional") and "confirm the survey" in row["Provisional"]:
        word = "Complies" if row["Provisional"].startswith("passes") else "Does not comply"
        return reason_part("tax_map", f"{word} with the lot as drawn; the lot lines aren't from a survey · Pick survey lot lines…")
    if row.get("Provisional"):
        return reason_part("readings", _user_text(("Complies " if row["Provisional"].startswith("passes") else "Fails ") +
                                           row["Provisional"].split(" ", 1)[1] +
                                           " the law allows; confirm with the zoning office"))
    return _user_text(row.get("Why") or "")


def _bonus_waits(status: str, across_readings: bool) -> str:
    """How a row whose limit waits on the §325-16C height bonus begins, from its status (review round 12): it
    fails at every height reading, or even before the bonus (the base requirement is the least it can be), or it
    needs review. Never a status word the row doesn't have."""
    if status == FAILS:
        return ("Does not comply at any of the height's readings" if across_readings else
                "Does not comply even before the §325-16C height bonus")
    return "Needs review"


def _hint(name: str, sign: str, margin: float, unit: str) -> str | None:
    if margin is None or margin >= 0:
        return None
    gap = _gap(margin, unit)                  # rounded up: a fix never falls short
    if name.split(",")[0].endswith("yard"):          # "Side yard, East" too
        return f"To comply: move the building {gap} farther from that lot line."
    if name == "Building height":
        return f"To comply: lower the building {gap}."
    if name == "Lot coverage":
        return f"To comply: reduce the footprint by {gap}."
    return f"To comply: {'increase' if sign in ('≥', '>') else 'reduce'} it by {gap}."


def _alternatives(check: str, values: dict, measured: dict, facts: dict | None = None) -> list[list[tuple]]:
    """For a rule that allows several ways to comply (`a or b and c …`), each way's failing comparisons as
    (name, proposed, sign, required, gap, moved, drawn): what the architect could change. [] if the rule has one way. With
    `facts`, a comparison fails if it does under any reading of THE reading set and its gap is the worst one's,
    with the as-drawn gap after it when that differs ("9'-7 3/4" (7'-7 3/4" as drawn)"): doing it makes that way
    hold under every reading, never leaves it in review (the architect's review, pass 2); `moved`: it differs;
    `drawn`: it fails as drawn (what the reason lists)."""
    body = formula.parse(check).body
    if not (isinstance(body, ast.BoolOp) and isinstance(body.op, ast.Or)):
        return []
    out = []
    for alt in body.values:
        failing = []
        for c in ([alt] if isinstance(alt, ast.Compare) else
                  [v for v in getattr(alt, "values", []) if isinstance(v, ast.Compare)]):
            if not (len(c.ops) == 1 and isinstance(c.left, ast.Name) and type(c.ops[0]) in SIGNS):
                continue
            rs = readings(c, ast.unparse(c), values, measured, facts) if facts is not None else []
            worst = min((r["margin"] for r in rs), default=None)
            drawn = _evaluate(ast.unparse(c), values) is False
            if drawn or (worst is not None and worst < 0):
                proposed, required, margin, unit, sign = _numbers(c, values, measured, "")
                gap = _gap(margin, unit) if margin is not None else ""
                moved = worst is not None and margin is not None and _gap(min(worst, margin), unit) != gap
                if moved:
                    gap = _gap(min(worst, margin), unit) + (f" ({gap} as drawn)" if margin < 0 else "")
                need = -min(worst if worst is not None else margin, margin) if margin is not None else None
                change = {c.left.id: _step(need, unit) * (1 if sign in ("≥", ">") else -1)} if need else {}
                failing.append((NAMES.get(c.left.id, c.left.id.replace("_", " ")), value_text(proposed, unit, sign),
                                sign, value_text(required, unit, sign, False), gap, moved, drawn, change))
        out.append(failing)
    return out


def _range(measure: str, measured: dict, values: dict, sign: str) -> str | None:
    """The span of a measurement's readings when they disagree ("12'-0" to 15'-0""), each end rounded the
    cautious way; coverage as a share of the lot."""
    readings = [r["value"] for r in (measured.get(measure) or {}).get("readings") or [] if r.get("value") is not None]
    if len(set(readings)) < 2:
        return None
    lo, hi = min(readings), max(readings)
    if measure == "building_area" and values.get("lot_area"):
        lot = values["lot_area"]
        return f"{_pct(lo / lot * 100, 'up', 1)} to {_pct(hi / lot * 100, 'up', 1)}"
    unit = (measured.get(measure) or {}).get("unit") or ""
    return f"{value_text(lo, unit, sign)} to {value_text(hi, unit, sign)}"


SURVEY_ONLY = "passes with the lot as drawn (confirm the survey)"     # check.every_reading's words


def _raisers(items: list[dict], values: dict) -> dict:
    """measure -> [(comparison, item)]: for each rule with several ways to comply whose first way the design
    doesn't meet as drawn (the §325-16C height bonus: over 35'-0" only with every yard 1 ft larger per foot), the
    comparisons its other ways put on that measure: a yard it would raise."""
    out = {}
    for i in items:
        expr = i.get("_expr")
        body = ast.parse(expr, mode="eval").body if expr else None
        if not (isinstance(body, ast.BoolOp) and isinstance(body.op, ast.Or)):
            continue
        if _evaluate(ast.unparse(body.values[0]), values) is not False:
            continue
        for alt in body.values[1:]:
            comps = [c for c in ([alt] if isinstance(alt, ast.Compare) else getattr(alt, "values", []))
                     if isinstance(c, ast.Compare) and len(c.ops) == 1 and isinstance(c.left, ast.Name)
                     and type(c.ops[0]) in SIGNS]
            # a way the building can't take as drawn (over the bonus's own cap, 38'-6"): it raises nothing (the
            # review, R6: "…if it stays 60'-0" tall" offered a yard no 60 ft house could use)
            if any(c.left.id not in YARD_MEASURES and _evaluate(ast.unparse(c), values) is False for c in comps):
                continue
            for c in comps:
                if c.left.id in YARD_MEASURES:
                    out.setdefault(c.left.id, []).append((c, i))
    return out


def _while_raised(item, node, worst, raisers, values, measured, facts):
    """What a yard needs while the building keeps the height another rule's other way allows only with larger yards
    (the height bonus: "…; at least 33'-6" if it stays 36'-6" tall (the building height rule's other way raises
    this yard)"), from the same reading set, its worst reading, rounded up. As a clause ({"target", "height", "src",
    "changes", "also"}) the checker shows only when that rule then complies outright, every yard it raises with it
    (review round 4, G3), or None."""
    if item.get("measure") is None or not isinstance(values.get(node.left.id), (int, float)):
        return None
    more = []
    for c, src in raisers.get(node.left.id) or []:
        rs = readings(c, ast.unparse(c), values, measured, facts)
        low = min((r["margin"] for r in rs), default=None)
        if low is not None and low < worst - 1e-9:
            more.append((low, rs[0]["unit"], src))
    if not more:
        return None
    low, unit, src = min(more, key=lambda x: x[0])
    v = values[node.left.id]
    target = _up(v - low)                    # the distance it needs, rounded up once
    return {"target": feet_inches(target), "height": src["proposed"],
            "src": src["name"].lower(), "changes": {node.left.id: target - v},
            "also": [[src["rule"], None]]}           # the whole height rule: it complies, every raise held


def _step(amount: float, unit: str) -> float:
    """The change a hint names, as a number: `amount` rounded up the way its words are (to 1/8 in., a whole sf, a
    hundredth of a percent)."""
    k = {"ft": 96, "sf": 1, "%": 100}.get(unit, 1)
    return math.ceil(amount * k - 1e-9) / k


YARD_LINES = {"front_yard": "the front lot line", "rear_yard": "the rear lot line"}
# the eaves rows (PR 18, §325-18B) are their yards measured to the eaves: the same lot line, the same advice shape
# (the requirement for every part, eaves included), so the checker confirms what it says (#18 review round 26)
EAVE_YARD = {"front_yard_eaves": "front_yard", "side_yard_smaller_eaves": "side_yard_smaller",
             "side_yard_larger_eaves": "side_yard_larger", "rear_yard_eaves": "rear_yard"}


def _yard_line(name: str, measure: str) -> str:
    """The lot line a yard is measured from, as an architect says it: "the front lot line", "the west side lot
    line" (a side yard named by its compass side), else "that side lot line"."""
    measure = EAVE_YARD.get(measure, measure)
    if measure in YARD_LINES:
        return YARD_LINES[measure]
    side = name.split(", ", 1)[1] if ", " in name else ""
    return f"the {side.lower()} side lot line" if side in COMPASS else "that side lot line"


def _up(feet: float) -> float:
    """A distance rounded up to 1/8 in."""
    return math.ceil(feet * 96 - 1e-6) / 96


def _yard_advice(head, name, measure, value, need, required, note=""):
    """A yard's advice as its requirement, never one wall's move (review round 5, P2: on a stepped front, pulling
    back the nearest wall left the next one short): "keep every part of the building at least 25'-0" from the front
    lot line — now 22'-0 7/8" at its closest". Following it puts the building's closest part at the target, exactly
    what check.confirm_advice simulates. `need`: the exact shortfall (the target is the distance plus it, rounded up
    once: on a survey the requirement itself)."""
    target = _up(value + need)
    return {"head": head, "ways": [{"target": feet_inches(target), "changes": {measure: target - value}}],
            "yard": {"line": _yard_line(name, measure), "now": feet_inches(value, "down"),
                     "note": note if feet_inches(target) != required else "",
                     "part": "every part of the building, eaves included," if measure in EAVE_YARD else
                             "every part of the building"}}


def _drawn_advice(hint, node, margin, numbers, values, label="") -> dict | None:
    """The as-drawn "To comply" (_hint: the row's margin as drawn; coverage in sf) as advice, for the checker to
    confirm like any other (review round 3: without it, "lower the building 1'-6"" on a 36'-6" house was dropped,
    though lowering it makes the row comply)."""
    if not (hint or "").startswith("To comply: ") or node is None or margin is None:
        return None
    m, sign = node.left.id, numbers[4]
    if m == "building_area":
        allowed = _evaluate(ast.unparse(node.comparators[0]), values)
        if not isinstance(allowed, (int, float)) or not isinstance(values.get("building_area"), (int, float)):
            return None
        change = -_step(values["building_area"] - allowed, "sf")
    elif numbers[3] == "%":
        return None
    else:
        change = _step(-margin, numbers[3]) * (1 if sign in ("≥", ">") else -1)
    if (m in YARD_MEASURES or m in EAVE_YARD) and isinstance(values.get(m), (int, float)):
        required = _evaluate(ast.unparse(node.comparators[0]), values)
        return _yard_advice("To comply", label, m, values[m], -margin,
                            feet_inches(required, "up") if isinstance(required, (int, float)) else "")
    return {"head": "To comply", "ways": [{"text": hint[len("To comply: "):-1], "changes": {m: change}}]}


def advice_text(advice: dict | None) -> str | None:
    """A "To comply" sentence from its advice: "<head>: <way>, or <way>; <clause>." A yard's: "<head>: keep every part
    of the building at least <target> from <line>[ as drawn (<required> required, …)] — now <now> at its closest[;
    at least <target> if it stays <height> tall (…)]", or, its own figure not enough while the building stays that
    tall, "<head>: if it stays <height> tall, keep every part of the building at least <target> from <line> (…) —
    now <now> at its closest". None without either."""
    if not advice or not (advice.get("ways") or advice.get("clauses")):
        return None
    clauses = advice.get("clauses") or []
    yard = advice.get("yard")
    if yard is None:
        body = ", or ".join(w["text"] for w in advice["ways"]) + "".join("; " + c["text"] for c in clauses)
        return advice["head"] + ": " + body + "."
    raise_ = "(the {} rule's other way raises this yard)"
    now = f" — now {yard['now']} at its closest"
    if advice.get("ways"):
        body = (f"keep {yard.get('part', 'every part of the building')} at least {advice['ways'][0]['target']} "
                f"from {yard['line']}"
                f"{yard['note']}{now}" + "".join(f"; at least {c['target']} if it stays {c['height']} tall "
                                                 + raise_.format(c["src"]) for c in clauses))
    else:
        c = clauses[0]
        body = (f"if it stays {c['height']} tall, keep {yard.get('part', 'every part of the building')} at least "
                f"{c['target']} from "
                f"{yard['line']} {raise_.format(c['src'])}{now}")
    return advice["head"] + ": " + body + "."


def comply_hint(name: str, node, rs: list, values: dict, measured: dict, approx: bool) -> dict | None:
    """What to change so the row complies, from THE reading set (the verdict's own): the shortfall under its worst
    reading, rounded up, so the advised change makes it comply under every reading, never one that leaves it in
    review (the architect's review: "move 2'-11 3/8"" left a tax-map side yard needing review). On a tax-map lot
    it says so and gives the requirement too; on a survey, the one number. As advice: {"head", "ways": [{"text" or
    "target", "changes": {measure: signed change}}], "yard"} (advice_text says it; check.confirm_advice keeps only
    what the checker finds makes the row comply and no other row worse)."""
    sign = SIGNS[type(node.ops[0])]
    m = node.left.id
    worst = min(r["margin"] for r in rs)
    if worst >= 0:
        return None
    drawn, unit = _margin_of(node, values, measured)
    if m == "building_area":                     # coverage: the footprint, in sf, against the smallest allowed
        have = values.get("building_area")
        limits = [r["limit"] for r in rs if isinstance(r.get("limit"), (int, float))]
        if not isinstance(have, (int, float)) or not limits:
            return None
        need, as_drawn = have - min(limits), have - (_evaluate(ast.unparse(node.comparators[0]), values) or have)
        amount = lambda x: _area(x, "up")                                            # noqa: E731
        verb = lambda x: f"reduce the footprint by at least {amount(x)}"             # noqa: E731
        change = -_step(need, "sf")
    else:
        need, as_drawn = -worst, (-drawn if isinstance(drawn, (int, float)) else None)
        amount = lambda x: _gap(-x, unit)                                            # noqa: E731
        change = _step(need, unit) * (1 if sign in ("≥", ">") else -1)
        if m == "building_height":
            verb = lambda x: f"lower the building {amount(x)}"                       # noqa: E731
        else:
            verb = lambda x: f"{'increase' if sign in ('≥', '>') else 'reduce'} it by {amount(x)}"   # noqa: E731
    several = len({round(r["margin"], 9) for r in rs}) > 1
    whatever = "whatever the survey shows" if approx else "under every reading"
    head = "To comply " + whatever if several else "To comply"
    if (m in YARD_MEASURES or m in EAVE_YARD) and name.split(",")[0].endswith("yard") and \
            isinstance(values.get(m), (int, float)):
        required = _evaluate(ast.unparse(node.comparators[0]), values)
        req = feet_inches(required, "up") if isinstance(required, (int, float)) else ""
        note = (f" as drawn ({req} required, the lot lines ±{feet_inches(TOLERANCE)})" if approx else
                f" ({req} required, under every reading)") if several and req else ""
        return _yard_advice(head, name, m, values[m], need, req, note)
    shown = several and as_drawn and as_drawn > 0 and amount(as_drawn) != amount(need)
    drawn_part = f" ({amount(as_drawn)} as drawn)" if shown else ""
    return {"head": head, "ways": [{"text": verb(need) + drawn_part, "changes": {m: change}}]}


def _gap(margin: float, unit: str) -> str:
    """How much to change to comply, rounded UP (a fix that falls short by 1/8 in. is no fix)."""
    gap = abs(margin)
    if unit == "ft":
        return feet_inches(gap, "up")
    if unit == "sf":
        return _area(gap, "up")
    if unit == "%":
        return _pct(gap, "up", 2)
    return f"{math.ceil(gap - 1e-9):g}"


def _fix(name, proposed, sign, required, gap) -> str:
    """One way to comply, in an architect's words. A yard is made deeper keeping the others: moving the whole
    building would take the room from another yard, which may need it too (the height bonus raises them all)."""
    if name.endswith("yard"):
        return f"make the {name.lower()} {gap} deeper, keeping the other yards"
    if name == "Building height":
        return f"lower the building {gap}"
    return f"{'increase' if sign in ('≥', '>') else 'reduce'} {name.lower()} by {gap}"


def _holding_way(check: str, values: dict) -> list | None:
    """For a rule with several ways to comply (`a or b and c …`) that holds by a way other than the first, that
    way's comparisons; else None."""
    body = formula.parse(check).body
    if not (isinstance(body, ast.BoolOp) and isinstance(body.op, ast.Or)):
        return None
    for k, alt in enumerate(body.values):
        if _evaluate(ast.unparse(alt), values) is True:
            if k == 0:
                return None
            return [c for c in ([alt] if isinstance(alt, ast.Compare) else getattr(alt, "values", []))
                    if isinstance(c, ast.Compare) and len(c.ops) == 1 and isinstance(c.left, ast.Name)
                    and type(c.ops[0]) in SIGNS]
    return None


def _law_limit_way(check: str, values: dict, node):
    """For a rule whose ways to comply are each one limit on the same measure plus conditions only (R-1's occupancy:
    "unrelated_persons <= 1 or unrelated_persons <= 2 and owner_occupied and not accessory_dwelling_unit"), the limit
    the law sets here: the loosest of the ways whose conditions hold as stated (item 12: an owner-occupied R-1a house
    showed "1 required" where §325-3B allows 2). None for any other rule (a way with limits on other measures, e.g.
    the §325-16C height bonus raising the yards, keeps the row's own numbers)."""
    body = formula.parse(check).body
    if node is None or not (isinstance(body, ast.BoolOp) and isinstance(body.op, ast.Or)):
        return None
    m, op = node.left.id, type(node.ops[0])
    if op not in (ast.LtE, ast.Lt, ast.GtE, ast.Gt):
        return None
    best, best_limit = None, None
    for alt in body.values:
        parts = alt.values if isinstance(alt, ast.BoolOp) and isinstance(alt.op, ast.And) else [alt]
        limits = [p for p in parts if isinstance(p, ast.Compare)]
        others = [p for p in parts if not isinstance(p, ast.Compare)]
        if len(limits) != 1 or any(isinstance(n, ast.Compare) for p in others for n in ast.walk(p)):
            return None
        c = limits[0]
        if not (len(c.ops) == 1 and isinstance(c.left, ast.Name) and c.left.id == m and type(c.ops[0]) is op):
            return None
        if any(_evaluate(ast.unparse(p), values) is not True for p in others):
            continue                                   # this way's conditions don't hold (or aren't said)
        limit = _evaluate(ast.unparse(c.comparators[0]), values)
        if not isinstance(limit, (int, float)) or isinstance(limit, bool):
            continue
        looser = best_limit is None or (limit > best_limit if op in (ast.LtE, ast.Lt) else limit < best_limit)
        if looser:
            best, best_limit = c, limit
    return best


def _worst_reading(node, measured: dict, values: dict, review=()):
    """(worst reading, required) as text when the comparison fails under one of the measurement's readings, and the
    rule says fail there: none of its review conditions (`review`: the rule's review_when) holds at that reading
    (RU's note 3: two primary buildings on a lot over 60,000 sf fail the check but need review for the approvals,
    never "does not comply": PR2 review round 1)."""
    m = node.left.id
    readings = [r["value"] for r in (measured.get(m) or {}).get("readings") or [] if r.get("value") is not None]
    sign = SIGNS[type(node.ops[0])]
    if not readings:
        return None
    worst = min(readings) if sign in ("≥", ">") else max(readings)
    trial = dict(values, **{m: worst})
    if _evaluate(ast.unparse(node), trial) is not False:
        return None
    if any(_evaluate(r["when"], trial) is not False for r in review):
        return None
    shown = _display(*_numbers(node, trial, measured, ""))
    return shown[0], shown[1]


def _numbers(node, values: dict, measured: dict, name: str):
    """(proposed, required, margin, unit, sign) for one comparison; coverage as a percentage of lot area."""
    m = node.left.id
    sign = SIGNS[type(node.ops[0])]
    unit = (measured.get(m) or {}).get("unit") or ""
    proposed, required = values.get(m), _evaluate(ast.unparse(node.comparators[0]), values)
    if m == "building_area" and isinstance(required, (int, float)) and values.get("lot_area"):
        lot = values["lot_area"]                 # coverage in %, its own unit, even with the footprint unknown
        return (proposed / lot * 100 if isinstance(proposed, (int, float)) else None), required / lot * 100, None, \
            "%", sign
    if not isinstance(proposed, (int, float)) or not isinstance(required, (int, float)):
        return proposed, required, None, unit, sign
    margin = formula.margin(proposed, required, sign in ("≥", ">"))     # exact, as the comparison: never disagree
    return proposed, required, margin, unit, sign


def _pair(node, trial: dict, measured: dict, label: str):
    """_display of one comparison for one set of values, told whether it holds there (the checker's own verdict)."""
    return _display(*_numbers(node, trial, measured, label), holds=_evaluate(ast.unparse(node), trial))


def _display(proposed, required, margin, unit, sign, holds=None):
    """(proposed, required, margin text, margin) as a row shows them: each rounded the cautious way (the figure
    toward failing, the limit toward strict). `holds`: the checker's verdict on the comparison; a pass rounded to
    look like it misses its limit is written with the precision that reads it as met (_meeting_cells)."""
    if unit == "%" and not isinstance(proposed, (int, float)):
        return "—", _pct(required, _toward(sign, False), 1), "", None
    if unit == "%":
        margin = formula.margin(proposed, required, sign not in ("≤", "<"))
        if holds is True and margin < 0:
            margin = 0.0                             # a pass is never short (the float limit can part from the exact)
        places = 2 if abs(margin) < 0.5 else 1
        cells = _meeting_cells(proposed, required, unit, sign, places) if holds is True else None
        return (*(cells or (_pct(proposed, _toward(sign, True), places), _pct(required, _toward(sign, False), places))),
                margin_text(margin, "%"), margin)
    if holds is True and margin is not None and margin < 0:
        margin = 0.0                                 # a pass is never short or over (skeptic: "over by" on a pass)
    cells = _meeting_cells(proposed, required, unit, sign) if holds is True else None
    return (*(cells or (value_text(proposed, unit, sign, True), value_text(required, unit, sign, False))),
            margin_text(margin, unit) if margin is not None else "", margin)


def _steps(unit: str, places: int = 1) -> list | None:
    """The grids a unit is shown on, coarsest first: 1/8 in to 1/64 in; whole sq ft to a thousandth; % from its
    places to six."""
    return ([EIGHTH / 2 ** k for k in range(4)] if unit == "ft" else [1, 0.1, 0.01, 0.001] if unit == "sf"
            else [10 ** -p for p in range(places, 7)] if unit == "%" else None)


def _meeting_cells(proposed, required, unit: str, sign: str, places: int = 1) -> tuple | None:
    """For a comparison that holds, (proposed, required) when the cautious rounding (_display's) reads it as missing
    its limit, else None (as rounded). Never rounded kinder: the coarsest finer grid where, still rounded the cautious
    way, it reads as met (22'-6 3/16" beside ≥ 22'-6 3/16"); equal to the checker, both as the limit (15'-0 1/4"
    beside ≥ 15'-0 1/4"); else the exact decimals (figures.apart). 2026-12-02, the coordinator: no pass may read as a
    fail."""
    steps = _steps(unit, places)
    if steps is None or not isinstance(proposed, (int, float)) or not isinstance(required, (int, float))             or sign not in figures.TOWARD_FAILING:
        return None
    rnd = _writer_rounding(unit)                     # the cells' own rounding (skeptics: _area has no snap, _pct 1e-9)
    base = (rnd(float(proposed), steps[0], figures.TOWARD_FAILING[sign]),
            rnd(float(required), steps[0], figures.TOWARD_STRICT[sign]))
    if figures.meets(*base, sign):
        return None                                  # reads as met already: the cells as they are
    got = figures.meeting(proposed, required, sign, steps, rnd)
    if got is not None:
        v, l, step = got
        return _on_grid(v, unit, step), _on_grid(l, unit, step)
    unit_words = {"ft": " ft", "sf": " sf", "%": "%"}[unit]
    v, l = figures.meeting_decimals(proposed, required, sign)     # still never kinder; else as the limit
    return v + unit_words, l + unit_words


def _writer_rounding(unit: str):
    """x on a grid, rounded as the cells are written: feet as _eighths (a millionth of a step snaps), sq ft as _area
    (none), % as _pct (1e-9)."""
    def rnd(x: float, step: float, direction: str) -> float:
        if unit == "%":                              # exactly as _pct: x times the places, a billionth either way
            k = round(1 / step)
            q = x * k
            return (math.floor(q + 1e-9) if direction == "down" else math.ceil(q - 1e-9) if direction == "up"
                    else round(q)) / k
        if unit == "sf" and step == 1:               # exactly as _area: no snap
            return float(math.floor(x) if direction == "down" else math.ceil(x) if direction == "up" else round(x))
        return figures.rounded(x, step, direction)   # feet as _eighths (a millionth of a step snaps); finer sq ft the
    return rnd                                       # same, so float noise is never a digit (skeptic: 512.29 for 512.3)


def _on_grid(x: float, unit: str, step: float) -> str:
    """A number already on a grid of `step`, as the unit writes it: 22'-6 3/16", 2,100.4 sf, 28.35%."""
    if unit == "ft":
        den = round(8 * EIGHTH / step)               # parts of an inch: 8, 16, 32, 64
        n = round(abs(x) / (1 / 12 / den))
        ft, rest = divmod(n, 12 * den)
        inch, part = divmod(rest, den)
        frac = ""
        if part:
            g = math.gcd(part, den)
            frac = f" {part // g}/{den // g}"
        return ("-" if x < 0 and n else "") + f"{ft}'-{inch}{frac}\""
    decimals = max(0, round(-math.log10(step)))
    if unit == "sf":
        return f"{x:,.{decimals}f} sf"
    return f"{x:.{decimals}f}".rstrip("0").rstrip(".") + "%"


LEAST = {"ft": EIGHTH, "sf": 1.0, "%": 0.01}     # the smallest step each unit is shown in


def _amount(x: float, unit: str, direction: str) -> str:
    """An amount (never signed) in the row's unit, rounded in `direction`: 2'-0 5/8", 570 sf, 3.24%."""
    if unit == "ft":
        return feet_inches(x, direction)
    if unit == "sf":
        return _area(x, direction)
    if unit == "%":
        return _pct(x, direction, 2)
    return f"{x:g}"


def _margin_of(node, trial: dict, measured: dict):
    """(margin, unit) of one comparison for one set of values, exactly as the row shows it (coverage in %)."""
    proposed, required, margin, unit, sign = _numbers(node, trial, measured, "")
    if unit == "%" and isinstance(proposed, (int, float)) and isinstance(required, (int, float)):
        margin = formula.margin(proposed, required, sign not in ("≤", "<"))
    verdict = _evaluate(ast.unparse(node), trial)
    if isinstance(margin, (int, float)) and margin < 0 and verdict is True:
        margin = 0.0                                 # a pass is never short or over, whatever the float limit says
    if margin == 0.0 and unit in LEAST and sign in ("≤", "≥") and verdict is False:
        # the checker's own verdict says it fails (compared exactly; the margin is worked out from a float limit, or
        # in %, which can count them equal): never "at limit" (skeptic rounds 3, 4)
        margin = -LEAST[unit]
    return margin, unit


def readings(node, expr: str, values: dict, measured: dict, facts: dict) -> list[dict]:
    """One row's readings: THE reading set (reading_set.combos, the checker's own: its verdict is decided over the
    same set) of every name its expression and its comparison read, each with the comparison `node`'s margin as
    the row shows it ("margin", "unit"), whether `expr` holds ("holds": True, False or None), and the row's own
    measure before any slack ("value") and its points ("points"). Empty when a value is unknown, a margin can't be
    worked out, or there are too many."""
    names = formula.names(ast.unparse(node)) | formula.names(expr)
    every = reading_set.combos(names, values, measured, facts)
    if not every:
        return []
    m, out = node.left.id, []
    for trial, picks in every:
        margin, unit = _margin_of(node, trial, measured)
        if margin is None:
            return []
        value, points, raised = picks.get(m, (values.get(m), None, 0.0))
        if raised and isinstance(node.ops[0], (ast.GtE, ast.Gt)):    # its own margin with the slack's full depth
            margin -= raised                                          # (the trial is kept at 0 for the verdict)
        out.append({"margin": margin, "unit": unit, "holds": _evaluate(expr, trial), "value": value,
                    "points": points, "limit": _evaluate(ast.unparse(node.comparators[0]), trial)})
    return out


def delta_words(status: str, span, unit: str, approx: bool, maximum: bool = False) -> str:
    """The Delta, in words, everywhere it is shown (the panel, the notice, the report), from the row's margin over
    every reading (`span`: lowest, highest) and its final status. Short, to fit the panel's narrow Delta column in
    two lines (the architect's review, 2026-10-28: "at least 0'-5 1/4" if confirmed" was cut off). On one reading
    (a survey) the margin itself: "+2'-0"" to spare, "−1'-4" short" under a minimum, "1'-6" over" past a maximum
    (`maximum`: the rule is a most, ≤ or <); over several, what is true whichever is right: "at least 1'-0" short"
    (short under every one: the red part), "up to 2'-9" over" (under some: amber), "≥ +3'-0"" to spare. Never
    overstated ("at least" and "≥" round down, "up to" up) and never kinder than the status: a bare "+" only on a
    row that complies; a row that needs review for another reason says its room "if confirmed"."""
    if span is None:
        return ""
    low, high = span
    least = LEAST.get(unit, 0)
    one = not approx and low == high
    gap = " over" if maximum else " short"
    if high < 0:                       # short (or over) under every reading
        if one:
            words = (margin_text(high, unit).lstrip("−") if maximum else margin_text(high, unit)) + gap
        elif _rounds_to_nothing(-high, unit):
            words = "less than " + _amount(least, unit, "up") + gap     # never "at least 0'-0" short"
        else:
            words = "at least " + _amount(-high, unit, "down") + gap
        # the certain words only on a row that fails; one in review (it may comply another way) says to see why
        return words if status == FAILS else words + "; see why"
    if low < 0:                        # short (or over) under some
        return "up to " + _amount(max(-low, least), unit, "up") + gap
    if _rounds_to_nothing(low, unit):
        return "at limit" if one else "at the limit at worst"
    if status in (COMPLIES, REVIEW):
        room = margin_text(low, unit) if one else "≥ +" + _amount(low, unit, "down")
        return room + (" if confirmed" if status == REVIEW else "")
    # a row that fails another way: its room here, never with the "+" of a row that complies (review round 1 of
    # panel-wording, P3: "+2'-0" here; see why" under a ✕)
    room = margin_text(low, unit).lstrip("+") if one else "at least " + _amount(low, unit, "down")
    return room + " room here; see why"


TAX_OFF = f"if the tax-map lines are {TOLERANCE:g} ft off"     # what the worst case of a tax-map lot means


def _plain_margin(m: float, unit: str, maximum: bool) -> str:
    """One margin as a row says it: "+2'-0 1/2"" to spare, "at limit", "1'-4" short" (a minimum) or "1'-6" over"
    (a maximum); never overstated (room rounds down, a shortfall up)."""
    if m >= 0:
        return margin_text(m, unit)
    return _amount(max(-m, LEAST.get(unit, 0)), unit, "up") + (" over" if maximum else " short")


def tax_delta(status: str, drawn: float, span, unit: str, maximum: bool = False,
              several: bool = False) -> tuple[str, str]:
    """A Delta that says the margin as drawn first, then, in brackets, the other end of the readings that decides
    the status (the audit of main, 2026-10-29: "≥ +0'-0 1/2"" beside 12'-0 1/2" against 10'-0" read as a bug, the
    tax map's 2 ft taken out unsaid). `drawn`: the least margin with the lot lines as drawn (the tightest reading of
    the rest); `span`: the least and most over every reading. On a tax-map lot whose only doubt is where its lines
    are (`several` False):
      room under every reading      "+2'-0 1/2" (+0'-0 1/2" if the tax-map lines are 2 ft off)"   the worst
      room as drawn, short at worst "+1'-11 3/4" (0'-0 1/4" short if the tax-map lines are 2 ft off)"
      short as drawn, room at best  "0'-3" short (+1'-9" if the tax-map lines are 2 ft off the other way)"
      short under every reading     "2'-11 1/2" short (still 0'-11 3/8" short if …2 ft off the other way)",
                                    the certain shortfall rounded down
    With several readings as drawn too (`several`: which lot line is the rear), the other end may be another
    reading's, so it is said so, never put down to the tax map: "+3'-5 1/4" if confirmed (at least +0'-5 1/4" under
    every reading)", "6'-4" short (+3'-10" under another reading)", "11'-1 3/4" short (still 1'-1 7/8" short under
    every reading)", "+2'-10 5/8" if confirmed (0'-1 3/8" short under another reading)".
    The verdict is the checker's and unchanged: only the words. Never overstated (room rounds down, a shortfall
    up) and never kinder than the status: a row in review says its room "if confirmed", one that fails another way
    its room "room here; see why". Returns (words, the panel cell's shorter form: the two numbers signed, one a
    line, the second after "worst" or "best", to fit the narrow Delta column's two lines (measured in Rhino); the
    detail has the words whole)."""
    low, high = span
    head = _plain_margin(drawn, unit, maximum)
    if drawn >= 0 and status == REVIEW:      # "at limit if confirmed" too: never read as a pass (review round 2)
        head += " if confirmed"
    elif drawn >= 0 and status == FAILS:            # "at limit here", never "at limit room here" (review round 1)
        head = ("at limit here" if head == "at limit" else head.lstrip("+") + " room here") + "; see why"
    worst = drawn >= 0 or low >= 0       # the worst: how much room is certain, or how short it may be; else the
    end, word = (low, "worst") if worst else (high, "best")      # best: whether it could comply another way
    certain = end < 0 and drawn < 0      # short even at best: the certain shortfall, rounded DOWN
    gap = " over" if maximum else " short"
    if certain:
        tail = "still" + gap if _rounds_to_nothing(-end, unit) else "still " + _amount(-end, unit, "down") + gap
    else:
        tail = _plain_margin(end, unit, maximum)
    if not several:
        tail += " " + TAX_OFF + ("" if worst else " the other way")
    elif certain:
        tail += " under every reading"
    elif end >= 0 and worst:                 # "at limit at worst", never "at least at limit" (review round 2)
        tail = "at limit at worst" if tail == "at limit" else "at least " + tail + " under every reading"
    else:
        tail += " under another reading"
    cell_end = margin_text(end, unit) if not certain else (
        ("over" if maximum else "short") if _rounds_to_nothing(-end, unit) else "−" + _amount(-end, unit, "down"))
    # short even at best on a row in review for another reason: the certain words with "see why", as delta_words
    # a row that fails another way but has room under some reading points to why too (review round 2)
    why = "; see why" if (certain and status != FAILS) or (status == FAILS and drawn < 0 and not certain) else ""
    # the cell is never kinder than the status either (review round 1 of plain-words: "+2'-0" / worst +0'-6"" beside
    # a ✕, "+4'-0 3/4" / worst +2'-0 3/4"" in review without "if confirmed"): a ✕ row's room has no "+" and says
    # "see why"; a row in review with room under every reading says the certain room "if confirmed"
    if drawn >= 0 and status == FAILS:
        cell = ("at limit" if head.startswith("at limit") else margin_text(drawn, unit).lstrip("+") + " room") \
            + "\nsee why"
    elif status == FAILS and why:           # short as drawn, room at best, failing another way: never "best +…"
        cell = margin_text(drawn, unit) + "\nsee why"                   # beside a ✕ (review round 3)
    elif drawn >= 0 and end >= 0 and status == REVIEW:
        cell = f"{word} {cell_end}\nif confirmed"
    elif drawn >= 0 and status == REVIEW:    # room as drawn, short at worst: "if so" (the head's "if confirmed", short
        cell = f"{margin_text(drawn, unit)} if so\n{word} {cell_end}"       # enough for the two-line column)
    else:
        cell = f"{margin_text(drawn, unit)}\n{word} {cell_end}"
    return f"{head} ({tail}){why}", cell

VARIES = " (varies)"


def _tightest(item: dict, rs: list[dict], unit: str) -> None:
    """A row whose readings disagree on the length itself (which lot line is the rear: "34'-11 7/8" to 36'-3 3/8""
    against "24'-1 7/8" to 32'-10 1/8"", ranges in both columns, hard to read: the audit of main, 2026-10-29): the
    panel's cells show the tightest reading's pair, the one whose margin is least, each marked "(varies)" so it is
    never taken for the only reading; the Delta is that pair's margin; the detail line says both ranges whole
    (item["cells"]: the panel's Proposed and Required). Lengths only; anything else keeps its span."""
    if unit != "ft" or " to " not in str(item.get("proposed") or "") or not rs:
        return
    r = min(rs, key=lambda r: r["margin"])
    if not isinstance(r.get("value"), (int, float)) or not isinstance(r.get("limit"), (int, float)):
        return
    sign = item.get("sign") or ""
    # that reading's own pair: a pass with the precision that reads it as met (its margin, worked out exactly)
    meets_it = r["margin"] > 0 or (r["margin"] == 0 and sign in ("≥", "≤"))
    cells = _meeting_cells(r["value"], r["limit"], unit, sign) if meets_it else None
    p_text, r_text = cells or (value_text(r["value"], unit, sign), value_text(r["limit"], unit, sign, for_proposed=False))
    item["cells"] = {"proposed": p_text + VARIES, "required": r_text + VARIES}


def _worst_case(expr: str, values: dict, names: set, measured: dict, facts: dict) -> dict | None:
    """The values (a reading of THE reading set, reading_set.combos: the open questions, and on the tax map each
    lot line off by up to TOLERANCE, the lot area at either end) under which `expr` doesn't hold, or None if it
    holds under every one. Too many to work out, or a value unknown: the values as drawn (never a pass)."""
    every = reading_set.combos(names, values, measured, facts)
    if not every:
        return dict(values)
    return next((trial for trial, _ in every if _evaluate(expr, trial) is not True), None)


def _is_maximum(node) -> bool:
    """Whether a comparison sets a most (`measure <= limit`, `<`): past it the Delta says "over", not "short"."""
    return isinstance(node.ops[0], (ast.LtE, ast.Lt))


YARD_MEASURES = ("front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard")
COLOURS_NOTE = ("In the model: red is the part over the yard line whichever way the tax map's lot lines "
                f"(±{feet_inches(TOLERANCE)}) really lie (certain); amber is the part that depends on where a survey "
                "puts them.")


def _which(approx: bool, open_: bool) -> str:
    return " and ".join(([f"where the tax map's lot lines really are (±{feet_inches(TOLERANCE)})"] if approx else []) +
                        (["the open questions"] if open_ else [])) or "its readings"


def settle(items: list[dict], values: dict, measured: dict, facts: dict) -> None:
    """The ONE place each row's Delta, "approx" mark, colours and tax-map detail line are decided, from its
    readings (`readings`: THE reading set, on its expression and the comparison it was decided on, raised if a
    raise applies), AFTER every status change. The status is the checker's (check.row_verdict: the only place a
    row complies or fails); settle only ever lowers it (a complies with a reading that doesn't becomes needs
    review), never raises it. The panel, the notice, the report, the plan's labels and the red and amber all read
    only these.
      delta    the words (delta_words) for its final status;
      approx   whether the tax map's lot lines moved any value it reads;
      colour   a yard's: "red" (fails: short under every reading), "amber" (short under some), or "none";
      limits   for a yard in colour, per reading of where its line is: the lot-line point and how deep from the
               drawn line the wall is short under every ("near") and under some ("far") reading of the rest.
    A wall `x` from the drawn line has margin (margin + x − value) under a reading: short when x < value −
    margin. Red is short under every reading, amber under some (check.plan draws them)."""
    tax = bool((measured.get("lot_area") or {}).get("tolerance")) and not facts.get("lot_surveyed")
    raisers = _raisers(items, values)
    for i in items:
        node, expr = i.pop("_node", None), i.pop("_expr", None)
        # its own measurement is an open question (to the wall or to the overhangs?): the checker never lets it
        # comply, whatever is moved, so no "To comply" (the review, F5). An open question it turns on only through
        # its limit (the lot depth) goes away with the right change (lower the roof: the bonus no longer applies).
        # (Its own value is then unknown, so it has no as-drawn hint either.)
        stuck = node is not None and node.left.id in (i.pop("_turns_on", None) or [])
        i.update(delta="", approx=False, colour="none", limits=[])
        i["detail"].setdefault("colours", None)
        if node is None:
            continue
        rs = readings(node, expr or ast.unparse(node), values, measured, facts)
        if not rs:                       # no reading set (a value unknown): the margin as drawn, if it has one
            margin, unit = _margin_of(node, values, measured)
            if margin is not None:
                i["delta"] = delta_words(i["status"], (margin, margin), unit, False, _is_maximum(node))
            continue
        span, unit = (min(r["margin"] for r in rs), max(r["margin"] for r in rs)), rs[0]["unit"]
        reads = formula.names(ast.unparse(node)) | formula.names(expr or "")
        lot = tax and bool(reads & (LOT_LENGTHS | {"lot_area"}))
        approx = tax and bool(formula.names(ast.unparse(node)) & (LOT_LENGTHS | {"lot_area"}))  # its own margin's
        open_ = any(values.get(n) is None for n in reads)
        holds = {r["holds"] for r in rs}
        if i["status"] == COMPLIES and holds != {True}:      # short under some reading: never a pass (only
            # ever more cautious: the checker alone decides a row complies or fails)
            i.update(status=REVIEW, mark=MARK[REVIEW], reason=reason_part("tax_map",
                f"Complies as drawn, but not under every reading of {_which(lot, open_)} · Pick survey lot lines…"))
        i.update(delta=delta_words(i["status"], span, unit, approx, _is_maximum(node)), approx=approx)
        # the readings with the lot lines as drawn (a survey's): the margin as drawn, said first on a tax-map lot
        base = readings(node, expr or ast.unparse(node), values, measured, {**facts, "lot_surveyed": True}) \
            if approx else rs
        _tightest(i, base, unit)
        several = len({round(r["margin"], 9) for r in base or []}) > 1
        if base and (approx or i.get("cells")):    # a tax-map lot, or a span shown by its tightest pair
            i["delta"], i["delta_cell"] = tax_delta(i["status"], min(r["margin"] for r in base), span, unit,
                                                    _is_maximum(node), several or not approx)   # a survey:
            #   never the tax map's words, even when every reading as drawn agrees (review round 2 of plain-words)
        body = ast.parse(expr or ast.unparse(node), mode="eval").body
        one_way = not isinstance(body, ast.BoolOp) or (i.get("_raised") and isinstance(body.op, ast.And))
        if (i.get("_advice") or {}).get("crossing"):     # partly off the lot: its one advice, move it back (PR 18)
            pass
        elif node.left.id in SITE_MEASURES:            # a lot's own size is no design change (the review, F1, R4)
            if (i.get("hint") or "").startswith("To comply"):
                i["hint"], i["_advice"] = None, None
        elif span[0] < 0 and one_way and not stuck and (not i.get("hint") or i["hint"].startswith("To comply")):
            advice = comply_hint(i["name"], node, rs, values, measured, approx)
            if advice and isinstance(i.get("_raised"), tuple):   # a raised yard: the raise must hold too
                for way in advice["ways"]:
                    way["also"] = [list(i["_raised"])]
            clause = _while_raised(i, node, span[0], raisers, values, measured, facts) if advice else None
            if clause:
                advice["clauses"] = [clause]          # (shown alone if the yard's own figure isn't enough)
            if advice:                               # (the checker confirms each part: check.confirm_advice)
                i["hint"], i["_advice"] = advice_text(advice), advice
        i.pop("_raised", None)
        if i.get("cells"):              # a span of readings: each end said, then the tightest (the cells' pair)
            i["detail"]["line"] = (f"{i['proposed']} proposed, {i['required']} required, depending on the reading; "
                                   f"the tightest: {i['cells']['proposed'].replace(VARIES, '')} against "
                                   f"{i['cells']['required'].replace(VARIES, '')} · "
                                   f"{i['delta']}")
        elif approx and i["detail"].get("line"):
            i["detail"]["line"] = f"{i['proposed']} proposed, {i['required']} required · {i['delta']}"
        if node.left.id not in YARD_MEASURES or i["status"] not in (FAILS, REVIEW) or span[0] >= 0:
            continue
        i["colour"] = "red" if i["status"] == FAILS and span[1] < 0 else "amber"
        by_line = {}
        for r in rs:
            if r["points"] and isinstance(r["value"], (int, float)):
                depth = r["value"] - r["margin"]
                key = tuple(map(tuple, r["points"]))
                near, far = by_line.get(key, (depth, depth))
                by_line[key] = (min(near, depth), max(far, depth))
        i["limits"] = [{"points": [list(p) for p in k], "near": n, "far": f} for k, (n, f) in by_line.items()]
        if approx:
            i["detail"]["colours"] = COLOURS_NOTE


def _best_case(expr: str, values: dict, names: set, measured: dict, facts: dict) -> dict | None:
    """The values (a reading of THE reading set, as _worst_case's) under which `expr` holds, or None if it fails
    under every one: on a tax-map lot a rule fails only if it fails under every reading of where the lines are
    (Ben, 2026-10-21)."""
    return next((trial for trial, _ in reading_set.combos(names, values, measured, facts) or []
                 if _evaluate(expr, trial) is True), None)


def _scope(extras: dict, measured: dict) -> str:
    s = extras.get("scope") or {}
    area = (measured.get("building_area") or {})
    footprint = area.get("value")
    if footprint is None and area.get("readings"):
        footprint = max(r["value"] for r in area["readings"])
    parts = []
    if s.get("solids") is not None:
        parts.append((f"{s['groups']} group, " if s.get("groups") else "") + f"{s['solids']} solid" +
                     ("s" if s["solids"] != 1 else "") + (f" on {s['layer']}" if s.get("layer") else ""))
    if footprint is not None:
        parts.append(f"footprint {_area(footprint, 'up')}")
    return "Measured: " + " · ".join(parts) if parts else ""


def _calc(node, values, measured, required) -> str | None:
    """How the required value was worked out, when it isn't just a number from the chart."""
    if node is None or required in ("—", None) or isinstance(node.comparators[0], ast.Constant):
        return None
    if node.left.id == "building_area":
        allowed = _evaluate(ast.unparse(node.comparators[0]), values) if values.get("lot_area") else None
        if allowed is None or values.get("building_area") is None:
            return None
        return (f"Allowed: {_plain_rhs(node.comparators[0], values, measured)} = {_area(allowed, 'down')}; "
                f"footprint {_area(values['building_area'], 'up')}")
    return f"Required: {_plain_rhs(node.comparators[0], values, measured)} = {required}"


def _items_for(row, rule, measured, values, facts, extras, cite, documents, j, use_names) -> list[dict]:
    check = rule.get("check")
    compares = _compares(check) if check else []
    names = formula.names(check) if check else set()
    primary = compares[0] if compares else None
    body = formula.parse(check).body if check else None
    unknown = row.get("Unknown")            # not measured: a limit that fails at every value they could take

    def fails(c):
        return (_evaluate(ast.unparse(c), values) is False or unknown and _fails_whatever_part(ast.unparse(c), values, unknown)
                or _fails_every_reading(ast.unparse(c), values, measured, facts))
    if _status(row) == FAILS and isinstance(body, ast.BoolOp):
        # a rule that is several limits at once (the eaves into every yard, and/or nested): name and show one that
        # fails, found down the rule's own and/or shape (_blame), never a limit that holds (review of the CBD branch,
        # P2: "Eaves into rear yard … does not comply" showed the passing rear eave)
        primary = _blame(body, fails, compares) or primary
    elif (_status(row) == REVIEW and rule.get("review_when") and isinstance(body, ast.BoolOp)
          and isinstance(body.op, ast.And) and all(isinstance(v, ast.Compare) for v in body.values)):
        # a several-limit rule held back by its own review_when (its reason is the row's): name the limit that
        # review is about, the measure it holds below a limit (the which-side eaves review: that side's eave),
        # never simply the first limit (#18: "Eaves into front yard" for a side eave's question)
        why_text = " ".join(str(row.get("Why") or "").split())
        whys_said = {" ".join(w.split()) for w in str(row.get("Why") or "").split("; ")}
        at_least = {c.left.id for c in compares if isinstance(c.ops[0], (ast.GtE, ast.Gt))}
        about = []                      # (measure, the limit the review holds it below), in the rule's order
        for r in rule["review_when"]:
            reason = " ".join(str(r.get("reason") or "").split())
            # the row's reason is this one: a whole entry of it, or (a reason with "; " of its own) all of it in it
            if reason and (reason in whys_said or len(reason) > 40 and reason in why_text):
                # each measure the review holds below a limit, where that holds as drawn (or can't be told), on a
                # measure the rule asks to be at least something: that limit is what the review is about
                about += [n for n in ast.walk(formula.parse(r["when"]).body)
                          if isinstance(n, ast.Compare) and len(n.ops) == 1 and isinstance(n.left, ast.Name)
                          and isinstance(n.ops[0], (ast.Lt, ast.LtE)) and n.left.id in at_least
                          and _evaluate(ast.unparse(n), values) is not False]
        failing = next((c for c in compares if _fails_every_reading(ast.unparse(c), values, measured, facts)), None)
        if failing is not None:         # a limit failing under every reading is named first (#18 round 4)
            primary = failing
        elif about:
            # the limit the question is about, as a requirement: "at least" the review's own limit (the side that
            # may be the 10 ft one: 7'-0" against 8'-0", never against the 5 ft side's 3'-0" it already meets)
            n = about[0]
            primary = ast.Compare(left=n.left, ops=[ast.GtE()], comparators=n.comparators)
    elif (_status(row) == COMPLIES and isinstance(body, ast.BoolOp) and isinstance(body.op, ast.And)
          and len(compares) > 1 and all(isinstance(v, ast.Compare) for v in body.values)
          and len({c.left.id for c in compares}) == 1):
        # a range on one measure (R-3aa's stories: at least 2, at most 3): the limit it is nearest, never simply
        # the first (the light run in Rhino, 2026-10-28: 3 stories showed "2 required" beside "complies")
        def slack(c):
            have, limit = values.get(c.left.id), _evaluate(ast.unparse(c.comparators[0]), values)
            ok = isinstance(have, (int, float)) and isinstance(limit, (int, float))
            return abs(have - limit) if ok else float("inf")
        primary = min(compares, key=slack)
    measure = primary.left.id if primary is not None else None
    name = NAMES.get(measure) or row.get("Short") or row.get("Requirement")
    if primary is None and names == {"use"}:          # use in [...]: the use, and whether it's permitted
        name = "Use"
    column = name                                     # the chart's column it cites, whatever the row is called
    if measure == "lot_area" and "primary_buildings" in names:   # §325-8B(1): beside the use's own Lot area row,
        name = "Lot area per main building"           # never a second "Lot area" (the audit of main, 2026-10-29)
    site = bool(names) and names <= SITE_MEASURES
    status, reason = _status(row), _reason(row)
    reason = _depends(row, status, measured) or reason
    splits = [c for c in compares if c.left.id in ("side_yard_smaller", "side_yard_larger")] if measure in (
        "side_yard_smaller", "side_yard_larger") else []
    # two side yards: always in the same order (by name), so equal yards never swap with the model's units
    same = len(splits) == 2 and len({ast.unparse(c.comparators[0]) for c in splits}) == 1
    parts = sorted(((c, _side_name(c.left.id, measured, facts.get("plan_north_deg") or 0.0, extras.get("side_lines"),
                                   same)) for c in splits),
                   key=lambda p: p[1]) \
        if len(splits) == 2 else [(primary, name)]
    district = facts.get("zone") or ""
    sources = rule.get("sources") or []
    quotes = [q for q in (_quote(s, j, documents, district, cite) for s in sources) if q is not None]
    # each source as an examiner cites it, with its own link (named by the rule's item: both side yards cite the
    # same chart rows)
    cited = [(citation(s, column, district, cite.section, documents), link(s, j, documents))
             for s in sources if s.get("file")]
    out = []
    for node, label in parts:
        st, why = status, reason
        here = None                 # this side yard's own readings, when it was decided by them (below)
        expr = ast.unparse(node) if splits else check
        side_row = None
        if splits and node is not None and node.left.id in (row.get("Sides") or {}):
            st = row["Sides"][node.left.id]                 # each side yard: the checker's verdict for it, and
            side_row = {"Verdict": st, "Provisional": (row.get("Side provisional") or {}).get(node.left.id),
                        "Turns on": (row.get("Side turns on") or {}).get(node.left.id),
                        "Named": (row.get("Side named") or {}).get(node.left.id),
                        "Why": (measured.get(node.left.id) or {}).get("reason") or row.get("Why")}
            why = _depends(side_row, st, measured) or _reason(side_row)   # that verdict alone, never the pair's
                                                            # (complies: none; review: its open question)
        elif splits and node is not None and status != REVIEW:   # (no checker verdict per side: as drawn)
            holds = _evaluate(expr, values)
            st = COMPLIES if holds is True else FAILS if holds is False else REVIEW
        checker = st                                         # never shown above this (the guard in view)
        drawn = _evaluate(expr, values) if expr else None    # the row's expression as drawn (a flag has none)
        clean = row.get("Error") in ("PASS", "FAIL") or bool(splits)    # nothing but the readings undecided
        tax = not facts.get("lot_surveyed") and bool((measured.get("lot_area") or {}).get("tolerance"))
        raised = []                 # the rule complies another way it allows (the §325-16C height bonus): its
        if node is not None and drawn is True and st != FAILS and not splits and \
                _evaluate(ast.unparse(node), values) is False:         # (as drawn: the checker's status stands)
            way = _holding_way(check, values)          # numbers are that way's, and the yards it raises
            if way:
                node = next((c for c in way if c.left.id == node.left.id), node)
                raised = [c for c in way if c.left.id != node.left.id]
        if node is not None and not splits and not raised and check:
            node = _law_limit_way(check, values, node) or node     # the limit the law sets here (owner-occupied: 2)
        numbers = _numbers(node, values, measured, label) if node is not None else (None, None, None, "", "")
        proposed, required, margin_t, margin = (*_display(*numbers, holds=_evaluate(ast.unparse(node), values)),)             if node is not None else ("—", "—", "", None)
        if node is not None:
            margin_t, margin = _never_at_limit_failing(st, margin_t, margin, node, numbers, values)
        if name == "Use":
            proposed = use_names.get(values.get("use"), values.get("use") or "—")
            required = {COMPLIES: "permitted", FAILS: "not permitted"}.get(st, "—")
        if st in (COMPLIES, REVIEW) and drawn is True and clean and tax and names & LOT_LENGTHS:
            worst = _worst_case(expr, values, names, measured, facts)   # complies as drawn: say how it may not
            if worst is not None:
                bad = next((c for c in ([node] + raised if raised else _compares(expr))     # the way it uses
                            if _evaluate(ast.unparse(c), worst) is False), node)
                w = _pair(bad, worst, measured, label)
                what = "" if bad.left.id == node.left.id else NAMES.get(bad.left.id, bad.left.id.replace("_", " ")) + " "
                st = REVIEW
                why = reason_part("tax_map", f"Lot lines are from the tax map (±{feet_inches(TOLERANCE)}): at worst "
                       f"{what}{w[0]} against {w[1]} · Pick survey lot lines…")
        own_named = (side_row or row).get("Named")
        if st == REVIEW and tax and node is not None and (own_named or {}).get("result") == "pass" and \
                formula.names(expr) & LOT_LENGTHS:
            # complies under every reading research lists as drawn; only the tax map's lines hold it back: say so,
            # and how (never "confirm with the zoning office": a survey settles it; review round 20)
            worst = _worst_case(expr, values, formula.names(expr), measured, facts)
            if worst is not None:
                w = _pair(node, worst, measured, label)
                why = reason_part("tax_map", f"Lot lines are from the tax map (±{feet_inches(TOLERANCE)}): as drawn it complies under "
                       f"every reading; at worst {w[0]} against {w[1]} · Pick survey lot lines…")
        tol = (measured.get("lot_area") or {}).get("tolerance")
        every = reading_set.rule_names(rule)
        survey_only = "lot_area" in every and (measured.get("lot_area") or {}).get("value") is None and all(
            values.get(n) is not None for n in every - {"lot_area"})        # nothing else it reads is open
        if st == COMPLIES and tol and tax and node is not None and row.get("Provisional") == SURVEY_ONLY:
            why = (f"Complies even at the tax-map worst case (lot area {_area(tol['low'], 'down')})"
                   " · Pick survey lot lines…")                        # the checker's verdict, said
        elif st == REVIEW and tol and tax and node is not None and survey_only:
            # waiting only on the survey: say why from the reading set (the lot area at its ends, spec C2)
            bad = _worst_case(expr, values, names, measured, facts)
            if bad is None:
                pass
            elif _evaluate(expr, values) is False and _best_case(expr, values, names, measured, facts) is not None:
                w = _pair(node, _best_case(expr, values, names, measured, facts), measured, label)
                why = reason_part("tax_map", f"Lot lines are from the tax map (±{feet_inches(TOLERANCE)}): as drawn it does not comply, "
                       f"but at best {w[0]} against {w[1]} · Pick survey lot lines…")
            else:
                w = _pair(node, bad, measured, label)
                why = reason_part("tax_map", f"Lot lines are from the tax map (±{feet_inches(TOLERANCE)}): at worst {w[0]} "
                       f"against {w[1]} · Pick survey lot lines…")
        as_drawn_fails = (drawn is False and clean) or (not side_row and (row.get("Readings") or {}).get("result") == "fail")
        if st == REVIEW and as_drawn_fails and tax and node is not None and (names & LOT_LENGTHS or tol):
            # fails as drawn, but the checker found a reading of the tax-map lines under which it complies: say how
            best = _best_case(expr, values, names, measured, facts)
            if best is not None:
                if _evaluate(ast.unparse(node), best) is True:      # its own comparison holds at best: say how
                    w = _pair(node, best, measured, label)
                    could = f"at best {w[0]} against {w[1]}"
                else:                                               # it holds the rule's other way at best
                    could = "it could comply the rule's other way if the lines are off in its favour"
                why = reason_part("tax_map", f"Lot lines are from the tax map (±{feet_inches(TOLERANCE)}): as drawn it does not comply, "
                       f"but {could} · Pick survey lot lines…")
        own = side_row or row                               # a side yard: its own words, never the pair's
        if st == FAILS and own.get("Provisional") and (side_row or not row.get("Error") == "FAIL") and \
                not (why or "").startswith("Does not comply whichever way it is read"):
            why = ("Does not comply with the lot as drawn; the lot lines aren't from a survey · Pick survey lot lines…"
                   if "confirm the survey" in own["Provisional"] else
                   "Fails under every reading considered (" + ", ".join(dict.fromkeys(
                       NAMES.get(n, n.replace("_", " ")).lower() for n in sorted(formula.names(expr) if expr else names)
                       if (measured.get(n) or {}).get("value") is None and (measured.get(n) or {}).get("readings")))
                   + ")")             # what was read (never the doubled "fails under every reading")
        line = _detail_line(proposed, required, margin_t, numbers[4] if node is not None else "", margin)
        hint = _hint(label, numbers[4], margin, numbers[3]) if node is not None and margin is not None else None
        if node is not None and node.left.id == "building_area" and margin is not None and margin < 0:
            allowed = _evaluate(ast.unparse(node.comparators[0]), values)
            if isinstance(allowed, (int, float)) and values.get("building_area") is not None:
                hint = f"To comply: reduce the footprint by at least {_area(values['building_area'] - allowed, 'up')}."
        advice = _drawn_advice(hint, node, margin, numbers, values, label)
        if advice and advice.get("yard"):            # a yard's: its requirement for every part (round 6, P3)
            hint = advice_text(advice)
        if raised and st == FAILS:               # fails anyway: nothing to raise
            raised = []
        if raised and st == COMPLIES:            # (on a tax-map lot the reason stays the tax map: the yards still rise)
            hint, why = None, "Complies using the rule's other way, which needs: " + "; ".join(dict.fromkeys(
                f"{NAMES.get(c.left.id, c.left.id)}{'s' if c.left.id.startswith('side_yard') else ''} "
                f"{SIGNS[type(c.ops[0])]} "
                f"{value_text(_evaluate(ast.unparse(c.comparators[0]), values), (measured.get(c.left.id) or {}).get('unit') or '', SIGNS[type(c.ops[0])], False)}"
                for c in raised))
        as_is = (measured.get(node.left.id) or {}).get("measured_as_is") if node is not None else None
        if as_is is not None and proposed == "—":      # measured, but the result waits (existing ground): the value
            proposed = value_text(as_is, (measured.get(node.left.id) or {}).get("unit") or "", numbers[4])   # with ?
        spanned = False
        if node is not None and proposed == "—":        # the readings disagree: show their span, not a dash
            span = _range(node.left.id, measured, values, numbers[4])
            if span:
                proposed, spanned = span, True
                if node.left.id == "building_area" and values.get("lot_area"):    # the limit in the same unit
                    allowed = _evaluate(ast.unparse(node.comparators[0]), values)
                    if isinstance(allowed, (int, float)):
                        required = _pct(allowed / values["lot_area"] * 100, _toward(numbers[4], False), 1)
                worst = _worst_reading(node, measured, values, rule.get("review_when") or ())
                # (the overhang question in coverage is settled in PR 18: coverage_seen_from_above, so
                # term-index's "both ways" words for it have nothing left to say)
                if worst is not None:                   # say the bad one first: "probably fine" it isn't
                    head = reason_part("readings", f"At worst {worst[0]} against {worst[1]}: does not comply under that "
                                "reading.")
                    why = joined([head, why], " ") if why else reason_part("readings", str(head) + " ")
        bound = ((measured.get("stories") or {}).get("reason") or "") if measure == "stories" else ""
        if st == REVIEW and "could hold up to" in bound:     # the drawing allows a range: say why, plainly,
            # every open question kept (the main building's, the accessory one), the bad reading first
            qs = [_user_text(q.replace(" (story)", "")) for q in bound.split("; ")[1:] if q.strip()]
            worst = why.split(": does not comply under that reading.")[0] + ": does not comply under that reading. " \
                if (why or "").startswith("At worst") else ""
            said_ = "; ".join(dict.fromkeys(q[0].upper() + q[1:] if i == 0 else q for i, q in enumerate(qs)))
            why = reason_part("readings", worst + said_ + ".")
            if not (measured.get("stories") or {}).get("count_settles") and PICK_MAIN_WHY not in why:
                hint = PICK_MAIN if (measured.get("stories") or {}).get("main_assumed") else hint
        span_ft = None                   # a limit read two ways (the lot depth open), in feet: its range
        if node is not None and required == "—" and st in (REVIEW, FAILS):
            # the limit waits on an open measurement (the lot depth, on which lines are side or rear): show the
            # limit's range over its readings, and say once what it depends on (architect review P1-3)
            limit_expr = ast.unparse(node.comparators[0])
            open_ = [n for n in sorted(formula.names(limit_expr))
                     if values.get(n) is None and (measured.get(n) or {}).get("readings")]
            got = []
            if open_:
                import itertools
                for combo in itertools.product(*[[r["value"] for r in measured[n]["readings"]] for n in open_]):
                    x = _evaluate(limit_expr, dict(values, **dict(zip(open_, combo))))
                    if isinstance(x, (int, float)):
                        got.append(x)
            if got:
                unit = (measured.get(node.left.id) or {}).get("unit") or ""
                lo, hi = min(got), max(got)
                span_ft = [lo, hi] if unit == "ft" else None
                required = (value_text(lo, unit, numbers[4], False) if hi - lo < 1e-9 else
                            f"{value_text(lo, unit, numbers[4], False)} to {value_text(hi, unit, numbers[4], False)}")
                # the same limit under every reading: it depends on none of them (#20 review round 1)
                limit_q = [] if hi - lo < 1e-9 else list(dict.fromkeys(q for n in open_ for q in _questions_of(measured[n])))
                rest = list(dict.fromkeys(q for n in sorted(every - set(open_)) if values.get(n) is None
                                          and (measured.get(n) or {}).get("readings")
                                          for q in _questions_of(measured[n]) if q not in limit_q))
                sets = " and ".join(NAMES.get(n, n.replace("_", " ").capitalize()).lower() for n in open_)
                complying = (why or "").startswith("Complies")    # every reading complies: its own words stay
                if limit_q and st == FAILS:
                    why = (f"Does not comply whichever way it is read: needs {required} (the {sets} depends on "
                           f"{'; '.join(limit_q)})")
                elif limit_q and not complying and not (why or "").startswith("Lot lines are from the tax map") and \
                        not ((side_row or row).get("Provisional") or "").startswith("passes"):
                    # (the tax map's own sentence, and "complies under every reading, but it depends on …", say more)
                    why = reason_part("depends", f"Needs {required}, depending on {'; '.join(limit_q)} (it sets the {sets}): "
                               "ask the zoning office" + (f"; also open: {'; '.join(rest)}" if rest else ""),
                               questions=limit_q + rest)
        if spanned and not line:      # a span: the detail says it whole, with its limit (a narrow panel cuts the cell)
            line = (_detail_line(proposed, required, margin_t, numbers[4], None) if required not in ("—", None)
                    else f"{proposed} proposed")          # (its limit not worked out: never "— required")
        alts = _alternatives(check, values, measured, facts) if st == FAILS and not why and not splits else []
        shown = [[x for x in alt if x[6]] for alt in alts]          # the reason: what fails as drawn
        if len(alts) > 1 and all(shown):                # several ways to comply, none met: say each one
            why = "Does not comply either way the rule allows: " + "; or ".join(
                ", ".join(f"{n} {p}, needs {s} {r}" for n, p, s, r, *_ in alt) for alt in shown)
            ways = [alt[0] for alt in alts if len(alt) == 1]
            if ways:
                advice = {"head": "To comply" + (" whatever the survey shows" if any(w[5] for w in ways) else ""),
                          "ways": [{"text": _fix(*w[:5]), "changes": w[7]} for w in ways]}
                hint = advice_text(advice)
        base_calc = None
        if (node is not None and st != COMPLIES and required in ("—", None) and values.get("building_height") is None
                and "building_height" in formula.names(ast.unparse(node.comparators[0]))):
            # a limit raised by the §325-16C height bonus, while the height can't be measured: show the base
            # requirement (no bonus) and say it may be more; never as complying
            limit = ast.unparse(node.comparators[0])
            unit = (measured.get(node.left.id) or {}).get("unit") or ""
            height = measured.get("building_height") or {}
            # why the bonus can't be worked out, read from the height's own measurement (review rounds 10-11)
            as_is = height.get("measured_as_is") is not None or bool(height.get("measured_as_is_readings"))
            # (a height measured with readings that disagree: the limit's range over them, said by the
            # one range block above; here the height isn't measured at all, or only on existing grade)
            base = _evaluate(limit, dict(values, building_height=0.0))
            if isinstance(base, (int, float)):
                required = f"{numbers[4]} {value_text(base, unit, numbers[4], False)}".strip()
                waits = ("the height is measured as if the ground were flat; the bonus needs it from the grade plane"
                         if as_is and facts.get("grade_is") != "existing" and (height.get("flat_margin")
                                                                               or _measuring.flat_assumption_unsafe(facts))
                         else
                         "the height is measured from existing grade only; the bonus needs it from finished grade"
                         if as_is else "the height isn't measured yet")
                more = f"more if the §325-16C height bonus applies; {waits}"
                why = joined([why, reason_part("height_bonus", f"({more})")], " ") if why else \
                    reason_part("height_bonus", f"{_bonus_waits(st, False)} ({more})")
                line = f"{proposed} proposed · {required} required before the §325-16C height bonus"
                base_calc = f"Required: {required} before the §325-16C height bonus ({waits})"
        applied = _applied(names, measured)
        if applied["note"]:                     # Gordium's reading, applied: always said, never hidden
            note = reason_part("reading_applied", applied["note"])
            why = joined([why, note], " · ") if why else note
        if row.get("Crossing"):                 # a building partly on another lot: fails, whatever else
            # the row's own verdict, the crossing set aside: its only failing fact? Never on a distance row (a yard,
            # eaves, an accessory building's yards): moving the building back changes the distance itself
            distance = node is not None and (node.left.id in YARD_ROWS or node.left.id.endswith("_yard"))
            was = st
            alone = was == COMPLIES and not distance
            st, why = FAILS, "Does not comply: " + row["Crossing"]
            # the only advice: move it back (no other "To comply" is shown for it; settle and
            # check.confirm_advice keep it as it is: no measured change can be simulated for it). "To comply" only
            # where the crossing is the row's only failing fact; anywhere else moving back is not enough (a yard, a
            # 50 ft height, a frame shed's 6 ft, coverage): its first step (#18 review rounds 26-27)
            advice = {"head": "To comply" if alone else "First",
                      "ways": [{"text": "move it back onto the lot", "changes": {}}], "crossing": True}
            hint = advice_text(advice)
            if was == COMPLIES and (node is None or node.left.id not in YARD_ROWS):   # failing fact: the crossing
                proposed, required, margin_t = "partly off the lot", "on the lot", ""
        out.append({
            "id": rule["id"] + ("#" + label.split(", ")[-1].lower() if splits else ""), "rule": rule["id"],
            "name": label, "group": "site" if site else "building", "status": st, "mark": MARK[st],
            "proposed": proposed, "required": required, "margin": margin_t if st != REVIEW or margin_t else "",
            "_node": node,                        # the comparison it was decided on (a raise replaces it); popped
            "_expr": expr,                        # and its whole expression (settle reads both)
            "_checker": checker,                  # the checker's verdict for it: the most it may show (view)
            # the open questions that verdict turns on: while there are any, no change to the design makes it comply
            "_turns_on": (side_row if side_row is not None else row).get("Turns on") or [],
            # the stated facts it reads that aren't set (R-3a's lot size: dwelling units…): its own "Enter …" button
            "needs": (rhino_logic.needs_of(reading_set.rule_names(rule), values,
                                           lambda k: st == REVIEW and could_settle(rule, values, k)) + (
                ["stories"] if "stories" in reading_set.rule_names(rule) and (
                    (measured.get("stories") or {}).get("stories_refused") or     # refused: Enter again, always
                    rhino_logic.stories_needed(measured.get("stories"))
                    and (measured.get("stories") or {}).get("count_settles", True)) else [])) if st != COMPLIES else [],
            # the count typed was refused (the measuring's code): the plugin rolls it back by this, never by words
            "refused": ((measured.get("stories") or {}).get("stories_refused")
                        if "stories" in reading_set.rule_names(rule) else None),
            "sign": numbers[4] if node is not None else "", "reason": why, "hint": hint,
            "_advice": advice if hint and advice and hint == advice_text(advice) else None,
            "_raises": list(raised),              # the comparisons themselves (worst cases need them); popped
            "zoom": ZOOM.get(measure, "top"), "measure": node.left.id if node is not None else None,
            "objects": (measured.get(node.left.id) or {}).get("objects", []) if node is not None else [],
            "points": (measured.get(node.left.id) or {}).get("points") if node is not None else None,
            # the limit as drawn, in feet, for the plan's faint required line (a yard, the height); None otherwise
            "limit_ft": (numbers[1] if node is not None and numbers[3] == "ft" and isinstance(numbers[1], (int, float))
                         else None),
            "limit_span_ft": span_ft,
            "detail": {
                "line": line,
                "quotes": quotes,
                "citation": combined(list(dict.fromkeys(c for c, _ in cited))),
                "links": list(dict.fromkeys(u for _, u in cited)),
                "cited": [{"citation": c, "link": u} for c, u in dict.fromkeys(cited)],
                "calc": base_calc or _calc(node, values, measured, required),
                "scope": _scope(extras, measured),
                # how the lot lines were read from the outline drawn, when it was cleaned (decided 2026-10-21)
                "outline": next((measured[n]["outline"] for n in sorted(names)
                                 if (measured.get(n) or {}).get("outline")), None),
                "precision": PRECISION,
                "at_limit": (f"At the limit: {proposed} exact" if margin_t == "at limit" else None),
                "basis": applied["all"],
                # what might be eaves (each overhang's fingerprint): what a confirmation (eaves_confirmed) names
                "eave_candidates": list(dict.fromkeys(c for n in sorted(names)
                                                      for c in (measured.get(n) or {}).get("eave_candidates") or [])),
            }})
        if node is not None and node.left.id == "building_height":
            out[-1]["detail"].update(_height_detail(j, facts, values, node, numbers))
        if row.get("Overruled"):
            # a building partly off the lot fails whatever the answer: its own fail, words and advice stay (round
            # 3), and nothing else of the formula's (its limit, margin, line: round 5)
            keep = ({k: out[-1][k] for k in ("status", "mark", "reason", "hint", "_advice") if k in out[-1]}
                    if row.get("Crossing") else {})
            _overruled_item(out[-1], row["Overruled"])
            out[-1].update(keep)
    return out


def _overruled_item(item: dict, why: str) -> None:
    """A zoning row whose reading an answer overrules (check.py's "Overruled", GOD-198 review round 2): what was
    measured, and the answer and the reading as its reason, alone; nothing of the formula's (its limit, margin,
    working, advice, the reading it applied, a limit line on the plan), which would read as a result the answer may
    change."""
    item.update({"required": "", "margin": "", "sign": "", "_node": None, "_expr": None, "_raises": [],
                 "_turns_on": [], "_advice": None, "hint": None, "needs": [], "limit_ft": None, "limit_span_ft": None,
                 "reason": reason_part("review", why), "_overruled": True})   # (_raise_yards leaves it alone)
    item["detail"].update({"line": "", "calc": None, "at_limit": None, "basis": []})
    diagram = item["detail"].get("diagram")
    if isinstance(diagram, dict) and diagram.get("limit") is not None:    # the height section draws no limit line
        item["detail"]["diagram"] = {**diagram, "limit": None, "text": {**(diagram.get("text") or {}), "limit": "—"}}


def _first_place(rule: dict) -> tuple:
    """(file, page, first line) of a rule's first quote with a file: where its section is looked up."""
    src = next((x for x in rule.get("sources") or [] if isinstance(x, dict) and x.get("file")), {})
    lines = src.get("lines") if isinstance(src.get("lines"), list) else []
    return src.get("file"), src.get("page"), lines[0] if lines else None


def _readings_shown(got: list[dict], rule: dict, measured: dict) -> list[dict]:
    """A zoning rule's readings as its rows show them (rule_format.readings), less any its measuring applied and
    says already (the reason's "reading_applied" part, from the measurements' basis): each said once."""
    names = formula.names(rule["check"]) if rule.get("check") else set()
    said = {b.get("id") for n in names for b in (measured.get(n) or {}).get("basis") or [] if isinstance(b, dict)}
    return [{k: r[k] for k in ("id", "holder", "kind", "text")} for r in got if r["id"] not in said]


def _applied(names: set, measured: dict) -> dict:
    """What research settled that a rule's measurements apply (each measurement's `basis`): {"all": each one's
    words (the law, Gordium's reading, or an answer), "note": the readings to confirm, short, for the reason}."""
    found = {}
    for n in sorted(names):
        for b in (measured.get(n) or {}).get("basis") or []:
            found.setdefault(b["id"], b)
    notes = []
    for b in found.values():
        if b["kind"] == "reading":
            first = shown_readings.first_sentence(b["text"].split(": ", 1)[-1])
            notes.append(f"{shown_readings.prefix(b['confirm_with'])}: {first}")
        elif b["kind"] == "answer":
            notes.append(b["text"])
    return {"all": [b["text"] for b in found.values()], "note": " · ".join(dict.fromkeys(notes))}


def _height_detail(j: Path, facts: dict, values: dict, node, numbers) -> dict:
    """E5: what an examiner checks a height by. The city's whole HEIGHT OF BUILDING and GRADE PLANE definitions,
    each spot grade with where it is and its elevation, and the numbers for a section diagram (not to scale) of
    the lot lines, the yards, the grade plane, the building and the limit. Zoom to opens the front elevation."""
    terms = load(j / "4_term_definitions/definitions.yaml") or {}
    definitions = [{"term": terms[k]["term"], "text": " ".join(" ".join(str(s["quote"]).split())
                                                             for s in terms[k].get("sources") or [] if s.get("quote"))}
                   for k in ("height_of_building", "grade_plane") if k in terms]
    spots = [f"({feet_inches(p[0])}, {feet_inches(p[1])}) · elevation {feet_inches(p[2])}"
             for p in facts.get("grade_points") or [] if len(p) >= 3]
    limit = numbers[1] if isinstance(numbers[1], (int, float)) else None
    diagram = {k: values.get(m) for k, m in (("height", "building_height"), ("front", "front_yard"),
                                              ("rear", "rear_yard"), ("depth", "lot_depth"))}
    diagram["limit"] = limit
    diagram["label"] = "Diagram, not to scale"
    rounding = {"height": "up", "limit": "down", "front": "down", "rear": "down"}     # never toward compliance
    diagram["text"] = {k: feet_inches(diagram[k], d) if isinstance(diagram[k], (int, float)) else "—"
                       for k, d in rounding.items()}
    return {"definitions": definitions, "spots": spots, "diagram": diagram,
            "zoom_note": "Zoom to opens the front elevation"}


COMPASS = ("North", "Northeast", "East", "Southeast", "South", "Southwest", "West", "Northwest")
MIXED = "mixed"             # a side yard's readings measured toward different lines: no one name is true


def compass(dx: float, dy: float, plan_north_deg: float = 0.0) -> str | None:
    """The true compass point (8 of them) a plan direction (dx, dy) faces, the plan turned `plan_north_deg` from
    true north; None for no direction."""
    if abs(dx) < 1e-6 and abs(dy) < 1e-6:
        return None
    turn = math.radians(plan_north_deg or 0.0)
    east = dx * math.cos(turn) + dy * math.sin(turn)            # back from the plan to true north
    north = -dx * math.sin(turn) + dy * math.cos(turn)
    return COMPASS[int((math.degrees(math.atan2(east, north)) % 360 + 22.5) // 45) % 8]


def _side_name(measure: str, measured: dict, plan_north_deg: float = 0.0, side_lines=None,
               same_minimum: bool = False) -> str:
    """Side yard, East/Northeast/...: the true compass direction, on 8 points, from the building to the lot line the
    yard was measured to. `plan_north_deg` is how far the plan is turned from true north (a looked-up lot is drawn
    turned so its street runs along the bottom: lookup_box.frame's rotation); 0 for a lot drawn by hand (plan north
    = +y). Without a measured line: when both sides need the same minimum, the compass names of the lot's two
    side lines (`side_lines`, from the checker: which row is which can't mislead then); otherwise, or if both point
    the same way, narrower or wider."""
    def facing(pts):
        if not pts:
            return None
        return compass(pts[0][0] - pts[-1][0], pts[0][1] - pts[-1][1], plan_north_deg)   # lot line minus building
    def faces(name):
        """The one direction every reading of a side yard was measured toward, or None if they differ (under one
        reading the narrower yard is to one side line, under another to the other: no compass name is true)."""
        m = measured.get(name) or {}
        found = {facing(r.get("points")) for r in m.get("readings") or []} or {facing(m.get("points"))}
        return found.pop() if len(found) == 1 else MIXED
    a, b = faces("side_yard_smaller"), faces("side_yard_larger")
    if a and b and a != b and MIXED not in (a, b):
        return "Side yard, " + (a if measure == "side_yard_smaller" else b)
    # the lot's side lines' names only when no reading says where the yard was measured to; never when the readings
    # point different ways (the narrower yard is to one line under one reading, to the other under another: F5)
    if a is None and b is None and same_minimum and side_lines and len(set(side_lines)) == 2:
        return "Side yard, " + (sorted(side_lines)[0] if measure == "side_yard_smaller" else sorted(side_lines)[1])
    return "Side yard, " + ("narrower" if measure == "side_yard_smaller" else "wider")


def _chart_cells(j: Path) -> tuple:
    """Every chart cell the extraction read (2_extracted_text/*.cells.jsonl): file, page, section, row, column,
    value, lines. Kept by the files' content (their SHA-256), the way rule_format.rulebook keeps rulebooks, never
    by folder name: after a re-extraction in a long Rhino session the next panel shows the new text, not the
    old. Display only (the checker's cells come from rule_format.rulebook)."""
    files = [(f.name, f.read_bytes()) for f in sorted((j / "2_extracted_text").glob("*.cells.jsonl"))]
    key = tuple((name, hashlib.sha256(data).digest()) for name, data in files)
    with _CELLS_LOCK:
        found = _CELLS.get(key)
    if found is None:
        out = []
        for _, data in files:
            rows = _jsonl_rows(data)         # the first row names the file; then a page's columns, then each cell
            name = rows[0].get("file") if rows else None
            out += [dict(r, file=name) for r in rows[1:] if "column" in r and "value" in r]
        found = tuple(out)
        with _CELLS_LOCK:
            _CELLS[key] = found
            while len(_CELLS) > 8:
                _CELLS.pop(next(iter(_CELLS)))
    return found


_CELLS: dict = {}                            # (file name, SHA-256 of its bytes) per file -> the cells read from them
_CELLS_LOCK = threading.Lock()


def _quote(source: dict, j: Path, documents: dict, district: str, cite) -> dict | None:
    """The city's words for one source, as the panel shows them (E1, E4). A chart row is quoted as its section and
    row label and the district's own cell ("Minimum Lot Size · One-family dwelling, detached · R-1B: "6,000 sf""),
    never the whole row of every district; the bare row of district names (it only says which column) is left
    out. Law text and footnotes are quoted as they are. A cell source is quoted as exactly that cell; if the chart
    has no such cell, as the source's own words (its section, row and column), never a neighbouring cell."""
    text = " ".join(str(source.get("quote", "")).split())
    if _is_chart(source, documents) and not re.match(r"^\(\d+\)", text):
        if text and all(re.fullmatch(r"R-\w+|\[fn\d+\]", w) for w in text.split()):
            return None
        lines = source.get("lines") or []
        cell = next((c for c in _chart_cells(j) if c["file"] == source.get("file") and c["page"] == source.get("page")
                     and c["column"].upper() == district.upper() and lines and lines[0] in (c.get("row_lines") or [])),
                    None)
        if cell is None and isinstance(source.get("cell"), dict):
            # exactly the cell cited, by the key the rule checks use (rule_format.rulebook._cell: page, section,
            # row stripped, column): never a near match, which once quoted a lot-width rule as the lot-size cell
            want = source["cell"]
            key = (source.get("page"), want.get("section"), str(want.get("row", "")).strip(), want.get("column"))
            cell = next((c for c in _chart_cells(j) if c["file"] == source.get("file")
                         and (c["page"], c.get("section"), c["row"].strip(), c["column"]) == key), None)
        if cell is not None and str(cell.get("value") or "").strip():   # a heading row has no value: its own words
            section = re.sub(r"\s*\[fn[\d,]+\]", "", cell.get("section") or "")
            row = re.sub(r"\s*\[fn[\d,]+\]", "", cell["row"])
            return {"text": f"{section} · {row} · {cell['column']}: {cell['value']}", "where": cite(source),
                    "chart": True}
    # "chart": the chart's own shorthand ("R-1B: 25%/ 50 ft [fn16]"), which the panel keeps under "How it's worked
    # out" (its footnotes, "(16) But not less than 20 ft.", and the law's words are plain and stay in view)
    return {"text": text or _cell_words(source), "where": cite(source),
            "chart": _is_chart(source, documents) and not re.match(r"^\(\d+\)", text)}


def _cell_words(source: dict) -> str:
    c = source.get("cell") or {}
    return " · ".join(str(c[k]) for k in ("section", "row", "column") if c.get(k))


def _never_at_limit_failing(st: str, margin_t, margin, node, numbers: tuple, values: dict):
    """(margin text, margin) for a row: its margin is worked out from a float limit (or in %, for coverage), which can
    count two numbers equal that the checker, comparing exactly, tells apart, so a shortfall read "at limit" on a
    failing row (skeptics, 2026-12-02). A comparison that fails at "at least" or "at most" is never at its limit: it
    shows the least step short or over (−0.01%, −0'-0 1/8")."""
    if st == FAILS and margin_t == "at limit" and numbers[3] in LEAST and numbers[4] in ("≤", "≥") and (
            _evaluate(ast.unparse(node), values) is False):
        margin = -LEAST[numbers[3]]
        return margin_text(margin, numbers[3]), margin
    return margin_t, margin


def _detail_line(proposed, required, margin_t, sign, margin) -> str:
    if proposed in ("—", None):
        return ""
    if margin is None:
        return f"{proposed} proposed · {required} required"
    if margin_t == "at limit":
        return f"{proposed} proposed {sign} {required} required · at the limit"
    if margin < 0:
        word = "over by" if sign in ("≤", "<") else "short"
        return f"{proposed} proposed, {required} required → {word} {margin_t.lstrip('−')}"
    return f"{proposed} proposed {sign} {required} required · {margin_t}"


# ---- the whole view --------------------------------------------------------------------------------------

def _building_items(items: list[dict]) -> list[dict]:
    """The items counted as the building's: not the rules not in Gordium yet, not the use details still waiting for
    an answer (their own group, "use_details"), and not what the interior description says the house has none of
    (not applicable: shown, never counted, so never a pass and never a reason to review), nor what is met as the
    architect states it (MET: counted apart, by _summary, never the row that makes a check comply)."""
    return [i for i in items if i["group"] != "not_covered" and not i.get("use_detail")
            and i["status"] not in (NOT_APPLICABLE, MET)]


OUTLINE_MATCH_FT = 0.01   # the lot as drawn is the lookup's outline when every corner is within this (a hundredth of a foot)


def overlays_cleared(lot: dict | None, facts: dict) -> str | None:
    """The day an address lookup found no overlay on this lot (facts' overlays_none_found), or None. Only for the address
    it was found at, never once the architect says the lot is in the South Hill Overlay, and only while the lot
    in the model is still exactly the outline it was found for: the same corners in the same order (from any corner,
    either way round), each within OUTLINE_MATCH_FT, every line straight. A lot redrawn, moved, edited or picked since,
    a curved line, no lot, or no such fact: None, and the overlays row stays (principle 4). Plain code over the saved
    facts and the model: a live session and the reopened file decide alike."""
    found = (facts or {}).get("overlays_none_found")
    edges = (lot or {}).get("edges") or []
    if not isinstance(found, dict) or found.get("value") is not True or not edges:
        return None
    if facts.get("south_hill_overlay") is True:      # the architect says the lot is in one: theirs outranks the lookup
        return None
    if not (facts.get("address") and found.get("address")
            and rhino_logic.same_site_address(str(facts["address"]), str(found["address"]))):
        return None                                  # another address (or none) on a lot of the same shape
    if any(e.get("curved") or len(e.get("points") or []) != 2 for e in edges):
        return None
    drawn = [tuple(e["points"][0]) for e in edges]
    if any(math.dist(e["points"][1], edges[(i + 1) % len(edges)]["points"][0]) > OUTLINE_MATCH_FT
           for i, e in enumerate(edges)):
        return None                                  # not one closed ring of lines end to end
    saved = [tuple(p) for p in found.get("lot_outline") or []]
    if len(saved) > 1 and math.dist(saved[0], saved[-1]) <= OUTLINE_MATCH_FT:
        saved = saved[:-1]                           # a ring written closed
    n = len(saved)
    if n < 3 or n != len(drawn):
        return None
    for ring in (drawn, drawn[::-1]):
        for k in range(n):
            if all(math.dist(saved[i], ring[(k + i) % n]) <= OUTLINE_MATCH_FT for i in range(n)):
                return str(found.get("date"))
    return None


# How long an address lookup's "no overlay on this lot" counts (overlays_lookup). FEMA's flood map changes in two
# ways: a full map revision takes effect six months after its Letter of Final Determination, and is posted as
# "pending" from then (the lookup asks the pending and preliminary maps, so one on its way keeps the row); a Letter of
# Map Revision takes effect about 120 days after its second local newspaper notice and is never posted as pending.
# 90 days is well inside six months: a full revision now in effect was pending at the lookup, with three months to
# spare for FEMA posting it. A LOMR that took effect after the lookup is missed whatever the limit; 90 days limits
# how long such a miss can last. Not a promise: the site line that replaces the row still says "not confirmed". Older (or an age that can't be told): the row stays, and says to look the address up again.
LOOKUP_FRESH_DAYS = 90


def day_of(text) -> _dt.date | None:
    """A YYYY-MM-DD day as a date, or None (anything else: a time, another format, not a real day)."""
    if not (isinstance(text, str) and re.fullmatch(r"\d{4}-\d{2}-\d{2}", text.strip())):
        return None
    try:
        return _dt.date.fromisoformat(text.strip())
    except ValueError:                               # 2026-02-30
        return None


def checked_today(today) -> str | None:
    """The day of the check as the host gave it (YYYY-MM-DD, the place's own day: rhino_logic.city_day), or None
    when it gave none. The checker never reads the clock itself (principle 3: the same design, saved facts and day
    give the same answer); a day that isn't one is refused, never taken as no day."""
    if today is None:
        return None
    if isinstance(today, _dt.datetime) or not (isinstance(today, _dt.date) or day_of(today)):
        raise ValueError(f"today must be the day of the check as YYYY-MM-DD, not {today!r}")
    return today.isoformat() if isinstance(today, _dt.date) else today.strip()


def age_words(day: _dt.date, today: _dt.date) -> str:
    """How long ago `day` was, as said beside it: today, yesterday, 12 days ago, 3 months ago (whole calendar
    months), 2 years ago (from 24 months)."""
    days = (today - day).days
    months = (today.year - day.year) * 12 + today.month - day.month - (today.day < day.day)
    if days == 0:
        return "today"
    if days == 1:
        return "yesterday"
    if months < 1:
        return f"{days} days ago"
    if months < 24:
        return f"{months} month{'s' if months > 1 else ''} ago"
    return f"{months // 12} years ago"


def overlays_lookup(lot: dict | None, facts: dict, today: str | None) -> dict | None:
    """The address lookup's "no overlay on this lot" (overlays_cleared) and how old it is on `today` (the host's
    day, checked_today), or None when there is none for this lot. {date, age, cleared, why}: `cleared` only while
    it is at most LOOKUP_FRESH_DAYS old on a day the host gave; otherwise the overlays row stays and `why` says so,
    with the date (principle 4: a lookup whose age can't be told is never taken as fresh)."""
    date = overlays_cleared(lot, facts)
    if date is None:
        return None
    day, now = day_of(date), day_of(today)
    if day is None:
        why = (f"the address lookup found none, but its date ({date}) can't be read: look the address up again "
               "in the start box, or review them yourself")
        return {"date": date, "age": None, "cleared": False, "why": why}
    if now is None:
        why = (f"the address lookup found none on {date}, but this check wasn't given today's date, so how old "
               "that is can't be told: review them yourself")
        return {"date": date, "age": None, "cleared": False, "why": why}
    if day > now:
        why = (f"the address lookup found none, but its date ({date}) is after today ({today}), so how old it is "
               "can't be told: "
               "look the address up again in the start box, or review them yourself")
        return {"date": date, "age": None, "cleared": False, "why": why}
    age, days = age_words(day, now), (now - day).days
    if days > LOOKUP_FRESH_DAYS:              # said in days beside the limit in days ("2 months" can be 91 days)
        why = (f"the address lookup found none {days} days ago ({date}), but a lookup counts for {LOOKUP_FRESH_DAYS} "
               "days only (flood maps change): look the address up again in the start box, or review them yourself")
        return {"date": date, "age": age, "cleared": False, "why": why}
    return {"date": date, "age": age, "cleared": True, "why": None}


RELEASE = "release."      # the id prefix of a row this release doesn't check (not_checked_yet.yaml's not_in_this_release)
TO_ANSWER = ("to answer", "to answer")                               # a row waiting on a fact the architect can enter
NOT_IN_RELEASE = ("not checked in this release", "not checked in this release")   # one Gordium can't check yet


def waiting_parts(items: list[dict]) -> list[str]:
    """The counted rows not checked, by what the architect does next (Ben, 2026-11-09): "1 to answer" (a row waiting on
    a fact the model doesn't show, bedrooms, parking spaces: its "Enter …" button answers it) and "1 not checked in this
    release" (overlays: for you to review for now). A row not checked for any other reason is "not checked". Each holds
    the whole design at needs review (state): missing data is never a pass."""
    waiting = [i for i in _building_items(items) if i["status"] == NOT_CHECKED]
    kinds = [(TO_ANSWER, [i for i in waiting if i.get("needs")]),
             (NOT_IN_RELEASE, [i for i in waiting if not i.get("needs") and str(i.get("id") or "").startswith(RELEASE)]),
             (WORDS[NOT_CHECKED], [i for i in waiting if not i.get("needs")
                                   and not str(i.get("id") or "").startswith(RELEASE)])]
    return [f"{len(rows)} {words[0 if len(rows) == 1 else 1]}" for words, rows in kinds if rows]


LAW_GROUP = "law"         # an item of a law a place inherits (egress: design_checker/egress.py), grouped by that law


def summary(items: list[dict]) -> str:
    """The check's one line, grouped by law (Ben, 2026-11-12: zoning and egress are two separate results): with no
    item of an inherited law, zoning's line alone (_summary), exactly as before; with them, "Zoning complies ·
    Egress waiting: no rooms drawn yet" or "Zoning: 1 needs review · Egress: 1 does not comply · 12 need review", each
    law's words counted over its own items only. A law still waiting says so in words ("waiting", never a count of
    passes), so the line never reads as all complying while it waits; the design's state (state(), over every item)
    is then needs review at best."""
    laws, left_out = {}, []
    for i in items:
        if i["group"] == LAW_GROUP and i.get("code_not_checked"):
            left_out.append(i["name"])          # a book left out in Setup: its own words, never among a law's counts
        elif i["group"] == LAW_GROUP:
            laws.setdefault(i.get("law_short") or "Building code", []).append(i)
    if not laws and not left_out:
        return _summary(items)
    zoning = [i for i in items if i["group"] != LAW_GROUP]
    # choice B (Ben, 2026-11-15): while a law waits, the headline says each law's own answer in words, "Zoning
    # complies · Egress waiting: no rooms drawn yet"; never one overall pass, and zoning's counts once it doesn't
    off = [i for i in zoning if i.get("code_not_checked")]
    # zoning not checked (no rulebook for the place, or left out in Setup: design_checker/code_books.py): said so first,
    # in its own words ("Local zoning: not checked"), never a count of passes
    out = [off[0]["name"]] if off and len(off) == len(zoning) else         ["Zoning complies" if zoning and state(zoning) == COMPLIES else "Zoning: " + _summary(zoning)]
    for name, mine in laws.items():
        waiting = [i for i in mine if i.get("waiting")]
        # the waiting item's own reason ("no rooms drawn yet"), so another reason a law waits is said as it is
        # a law's own counts as an architect counts them (design_checker/grouping.py: grouping only, never a status)
        out.append(f"{name} waiting: {waiting[0]['waiting']}" if waiting and len(waiting) == len(mine)
                   else f"{name}: " + _law_summary(mine))
    return " · ".join(out + left_out)


# counted by rule, as the Revit pane counts them (Ben's decision 5 of 2026-12-06: "2 rules fail (3 places)";
# apps/revit_addin/src/Gordium.Revit.Reading/RuleCounts.cs): each rule once, under the worst verdict any of its places
# has, in this order; said in the pane's order, with the pane's verbs
RULE_WORST = [FAILS, REVIEW, NOT_CHECKED, MET, COMPLIES, NOT_APPLICABLE]
RULE_SAID = [FAILS, REVIEW, NOT_CHECKED, COMPLIES, MET, NOT_APPLICABLE]
RULE_VERBS = {FAILS: ("fails", "fail"), REVIEW: ("needs review", "need review"),
              NOT_CHECKED: ("not checked yet", "not checked yet"), COMPLIES: ("complies", "comply"),
              MET: ("met (as you stated)", "met (as you stated)"), NOT_APPLICABLE: ("doesn't apply", "don't apply")}


def _rule_counts(items: list[dict]) -> str:
    """A line counted by rule, its places in brackets where they differ: "2 rules fail (3 places) · 600 need review
    (912 places) · 41 comply". A status the pane doesn't know counts as needs review (never as a pass). What isn't a
    rule's result is said apart in its own words, never counted again among the rules (review round 2 of the eval
    fixes: counted twice, a house's line said "105 need review" and then the same parts as "13 parts not read yet"):
    Gordium's own gaps ("13 parts not read yet · 109 sections not checked yet", grouping.counts) and the use details
    still to answer ("2 use details to answer", as _summary). When the check needs review though no rule fails or needs
    review, "needs review" comes first, as in _summary: the line never reads as a pass."""
    from design_checker import grouping

    def st(i):
        return i["status"] if i["status"] in RULE_WORST else REVIEW
    # a rule with any place Gordium checked is counted at its worst over every place, its gaps too (review round 3: a rule
    # complying at one window and not read at the other was counted "complies"); only a rule all of whose places are
    # Gordium's gaps is said apart, as those gaps
    def key(i):
        return i.get("rule") or i["id"]
    gap = {id(i) for i in items if grouping.tier(i) == grouping.BY_HAND_T}
    checked = {key(i) for i in items if id(i) not in gap}
    gaps = [i for i in items if id(i) in gap and key(i) not in checked]
    # the same for the use details still to answer (review round 4): said apart only for a rule that is all use details
    ruled = {key(i) for i in items if id(i) not in gap and not i.get("use_detail")}
    details = [i for i in items if i.get("use_detail") and id(i) not in gap and key(i) not in ruled]
    apart = {id(i) for i in gaps + details}
    counted = [i for i in items if id(i) not in apart]
    worst = {}
    for i in counted:
        k = key(i)
        if k not in worst or RULE_WORST.index(st(i)) < RULE_WORST.index(worst[k]):
            worst[k] = st(i)
    parts = []
    for v in RULE_SAID:
        rules = sum(1 for w in worst.values() if w == v)
        if not rules:
            continue
        places = sum(1 for i in counted if st(i) == v and worst[key(i)] == v)
        verb = RULE_VERBS[v][0 if rules == 1 else 1]
        head = (f"{rules} rule{'' if rules == 1 else 's'} " if not parts else f"{rules} ") + verb
        parts.append(head + ("" if places == rules else f" ({places} place{'' if places == 1 else 's'})"))
    if gaps:
        c = grouping.counts(gaps)
        if c["not_read"]:
            parts.append(grouping._plural(c["not_read"], "part", "parts") + " not read yet")
        if c["sections"]:
            parts.append(grouping._plural(c["sections"], "section", "sections") + " not checked yet")
        if c["sections_unknown"]:
            parts.append("sections not checked yet: can't tell which")
    if details:
        parts.append(f"{len(details)} use detail{'s' if len(details) != 1 else ''} to answer")
    if parts and state(items) != COMPLIES and not any(w in (FAILS, REVIEW) for w in worst.values()):
        parts.insert(0, WORDS[REVIEW][0])
    return " · ".join(parts) or "nothing checked"


def law_waits(items: list[dict]) -> bool:
    """Whether a law only waits, so its line is said in words ("Egress waiting: no rooms drawn yet", as its section):
    its waiting line (egress._waiting_item: not checked, "no rooms drawn yet") and at most lines that don't apply (the
    Building Code's "This building is under …" note, counted toward nothing: egress._scope_items). An item marked
    waiting with any other status, or any item that fails, needs review or complies, means the law is counted, never
    folded into "waiting": a fail is never hidden behind the words (the checker sends no such waiting item today)."""
    def calm(i):
        return i.get("waiting") and i.get("status") == NOT_CHECKED
    return any(calm(i) for i in items) and all(calm(i) or (i.get("status") == NOT_APPLICABLE and not i.get("waiting"))
                                               for i in items)


def export_view(view: dict) -> dict:
    """The view as the export says it (check._report's workbook): its line the pane's verdict line (export_line), each
    law's line on the codes summary counted by rule (law_rule_summary), a law that only waits keeping its section's
    words (law_waits)."""
    by_law = {}
    for i in view["items"]:
        if i.get("law_key"):
            by_law.setdefault(i["law_key"], []).append(i)
    # its line, on the tab the workbook opens on (the zoning worksheet), is the pane's verdict line, as the Check tab's
    # A1 (review round 2 of the calm exports: it was rule_summary's count by kind, "13 comply" under Needs review)
    # each law's line under a verdict that isn't Complies says no pass word (calmed, as the printed Summary's counts:
    # review round 4 of PR C, Codes summary said "1 rule complies" under "Needs review: 1 rule waits on you")
    # each law's line is its code book's line in the pane, word for word (book_line: client-model eval of 2026-12-08,
    # Codes summary said 73 Residential Code rules where the pane and the Summary said 128, setting apart the rules all
    # of whose places Gordium can't read; Ben: the same counts in the pane, the badge, the Summary and Excel)
    may = verdict(view["items"], view.get("state"))[0] == COMPLY_TITLE
    books = {d.get("key"): d for d in view.get("contents") or [] if isinstance(d, dict)}
    return {**view, "summary": export_line(view), "sections": [
        {**sc, "summary": calmed(book_line(by_law[sc["key"]], books.get(sc["key"])), may)}
        if by_law.get(sc["key"]) and not law_waits(by_law[sc["key"]]) else sc
        for sc in view.get("sections") or []]}


# ---- a code book's line, as the Revit pane says it (Gordium.Revit.Reading: ResultViews.CodeTree's Line) --------------
# The same words as the pane's line under each code book, so Codes summary, the pane and the printed Summary give each
# book the same counts. The cross-language test (apps/revit_addin/tests/Gordium.Revit.Reading.Tests/
# SameCountsEverywhereTests.cs) runs this copy beside the pane's on the real permit models' answers.

_UNCHECKED_COVERAGE = ("not_checked_yet", "not_brought_in")       # ResultViews.UncheckedCoverage
_SAID_VERBS = {FAILS: ("fails", "fail"), REVIEW: ("needs review", "need review"),
               NOT_CHECKED: ("not checked yet", "not checked yet"), COMPLIES: ("complies", "comply"),
               MET: ("met (as you stated)", "met (as you stated)"), NOT_APPLICABLE: ("doesn't apply", "don't apply")}


def rule_tallies_line(items: list[dict]) -> str:
    """"2 rules fail · 600 need review · 41 comply · 22 don't apply" (RuleCounts.Line): each rule once, under the worst
    verdict any of its places has (as the pane reads a status: _verdict_of), in the pane's order, zero counts left out,
    the first naming rules, no places; "No results" for none."""
    worst = {}
    for i in items:
        k, v = _rule_key(i), _verdict_of(i)
        if k not in worst or _RULE_WORST.index(v) < _RULE_WORST.index(worst[k]):
            worst[k] = v
    parts = []
    for v in RULE_SAID:
        n = sum(1 for w in worst.values() if w == v)
        if n:
            verb = _SAID_VERBS[v][0 if n == 1 else 1]
            parts.append(f"{n} {verb}" if parts else f"{'1 rule' if n == 1 else f'{n} rules'} {verb}")
    return " · ".join(parts) or "No results"


def _nothing_in(section: dict) -> bool:
    """A section with nothing to check (ResultViews.NothingIn): its contents say so, all of it brought in, no piece of
    it waiting for rules."""
    return ((section.get("coverage") or NOT_IN_CONTENTS) == "not_for_checking" and section.get("whole") is True
            and not _unchecked_pieces(section))


NOT_IN_CONTENTS = "not_brought_in"
BOOK_NOT_CHECKED = "Not checked"                                     # ResultViews.BookNotCheckedLine


def _unchecked_pieces(section: dict) -> list:
    return [p for p in section.get("pieces") or [] if isinstance(p, dict)
            and (p.get("coverage") or NOT_IN_CONTENTS) in _UNCHECKED_COVERAGE]


def _plural_kind(kind: str, n: int) -> str:
    return kind if n == 1 else "appendices" if kind == "appendix" else kind + "s"


def book_line(items: list[dict], book: dict | None) -> str:
    """A code book's line as the pane says it under the book (ResultViews.CodeTree, Line): its rules by verdict
    (rule_tallies_line), then the parts of the book Gordium hasn't checked, by what they are ("43 chapters not checked
    yet · 36 appendices not checked yet, nor parts of the others"), from the book's contents (view.contents) and where
    its rules are in it (in_code). A book with no contents (the Existing Building Code's aren't read yet): its rules
    alone."""
    if items and all(_code_not_checked(i) for i in items):
        # a whole book not checked here: why, as the check says it, never "1 rule not checked yet"
        why = list(dict.fromkeys(i.get("reason") for i in items))
        return why[0] if len(why) == 1 and isinstance(why[0], str) and why[0] else BOOK_NOT_CHECKED
    parts = [rule_tallies_line(items)] if items else []
    chapters = [c for c in (book or {}).get("chapters") or [] if isinstance(c, dict)]
    placed = {}                                     # chapter number -> the sections its rows are in
    for i in items:
        where = i.get("in_code") if isinstance(i.get("in_code"), dict) else None
        if where and where.get("document") == (book or {}).get("document"):
            placed.setdefault(where.get("chapter"), set()).add(where.get("section"))
    here, inside = [], False                        # the greyed chapters not checked yet; parts of the others
    for c in chapters:
        sections = [x for x in c.get("sections") or [] if isinstance(x, dict)]
        if c.get("number") not in placed:          # no rule here: the chapter greyed, not checked unless nothing in it is
            if not (sections and all(_nothing_in(x) for x in sections)):
                here.append(c.get("kind") or "chapter")
            continue
        mine = placed[c.get("number")]
        for x in sections:
            if ((x.get("number") not in mine and not _nothing_in(x))
                    or (x.get("number") in mine and (_unchecked_pieces(x) or x.get("whole") is not True))):
                inside = True
    for kind in dict.fromkeys(here):
        n = here.count(kind)
        parts.append(f"{n} {_plural_kind(kind, n)} not checked yet")
    if inside:
        if len(parts) == (1 if items else 0):
            parts.append("parts inside not checked yet")
        else:
            parts[-1] += ", nor parts of the others"
    return " · ".join(parts) or "Nothing to check here"


def calmed(words: str, may_comply: bool) -> str:
    """Words said as the calm pane says them (CalmPane.Calmed): "for architect review" for "for you to confirm against
    the code" (the pane says "review", never "check by hand": GOD-30); unless the design may be said to comply, no pass word ("complies" said as "meets the code", "13 comply" as
    "13 meet the code", never "does not comply")."""
    s = words.replace("for you to confirm against the code", "for architect review")
    if may_comply:
        return s
    s = (s.replace("Nothing fails yet. ", "").replace("Nothing fails and nothing needs review", "Nothing needs review")
         .replace("Every result Gordium checked complies.", "Nothing is open in the topics shown.")
         .replace("complies", "meets the code").replace("Complies", "Meets the code").replace("All comply", "All meet the code"))
    s = re.sub(r"(?<=\d )comply\b|(?<=\d rule )comply\b|(?<=\d rules )comply\b", "meet the code", s)
    return s[:1].upper() + s[1:]


# ---- the verdict the Revit pane says (the calm pane, docs/decisions/2026-12-07_calm_pane.md) ------------------------
# The same counts as the pane's verdict line (Gordium.Revit.Reading: ResultViews.WorkOf, CalmPane.Verdict), so the
# workbook says what the pane, its ribbon badge and its Summary say (the calm pane's safety rule 4). The
# cross-language test (apps/revit_addin/tests/Gordium.Revit.Reading.Tests/ExportVerdictTests.cs) runs this
# copy on the pane's answers and pins both.

_RULE_WORST = (FAILS, REVIEW, NOT_CHECKED, MET, COMPLIES, NOT_APPLICABLE)
# the asks of something to put in the model (ResultViews.NeedsInput, the "Needs input" filter: a question or a mark, a
# fix in the model, a survey, a measure); any other kind (an open question about the law, confirm, decide, a word not
# known) is the architect's own reading: "Architect review" (GOD-20; GOD-121, one split of the rules everywhere)
_NEEDS_INPUT = ("mark", "fix_model", "survey", "measure")


def _verdict_of(i: dict) -> str:
    """An item's verdict as the pane reads it (Verdicts.OfRow): a word not known is needs review; "not applicable" or
    "met as stated" without a reason is needs review (never set aside without its why)."""
    st = i.get("status")
    if st not in _RULE_WORST:
        return REVIEW
    if st in (NOT_APPLICABLE, MET) and not str(i.get("reason") or "").strip():
        return REVIEW
    return st


def _text(v) -> str | None:
    """A text field as the pane reads it (ResultRows.Text): a non-empty string other than the worker's "—", else None."""
    return v if isinstance(v, str) and v and v != "—" else None


def _asks(i: dict) -> list[dict]:
    """An item's asks as the pane reads them (ResultViews.Asks): each with a key and a headline, both text."""
    return [a for a in (i.get("asks") or []) if isinstance(a, dict) and isinstance(a.get("key"), str) and a["key"]
            and isinstance(a.get("headline"), str) and a["headline"]]


def _rule_key(i: dict) -> str:
    return _text(i.get("rule")) or i["id"]


def _law_down(i: dict) -> bool:
    """A law's own line saying its rules didn't run (CheckFirst.LawDown): no rule, a law key, an id ending ".rules" or
    ".waiting", read before any "#<law key>" the checker adds to a second law's line of the same id (GOD-31)."""
    return (_text(i.get("rule")) is None and _text(i.get("law_key")) is not None
            and i["id"].partition("#")[0].endswith((".rules", ".waiting")))


def _code_not_checked(i: dict) -> bool:
    """A whole code book Gordium doesn't check here (RuleWork.NotCheckedBooks): the worker's `code_not_checked` line,
    of no rule, with its name ("Local zoning: not checked")."""
    return (i.get("code_not_checked") is True and _text(i.get("rule")) is None and isinstance(i.get("name"), str)
            and bool(i["name"]))


def _books_not_checked(items: list[dict], worst: dict, down: set) -> list[str]:
    """The names of the whole code books not checked here (RuleWork.NotCheckedBooks): each rule key once, in the
    answer's order, named by its first line."""
    names = {}
    for i in items:
        k = _rule_key(i)
        if _verdict_of(i) == NOT_CHECKED and _code_not_checked(i) and worst[k] == NOT_CHECKED and k not in down:
            names.setdefault(k, i["name"])
    return list(names.values())


def verdict_counts(items: list[dict]) -> dict:
    """Every rule once, at its worst place: the rules that fail (and their places), wait on you, are to review,
    aren't checked yet, and the laws that didn't run (ResultViews.WorkOf). An older checker that sends no asks: every
    rule in review counts as needing review (told False)."""
    worst = {}
    for i in items:
        k, v = _rule_key(i), _verdict_of(i)
        if k not in worst or _RULE_WORST.index(v) < _RULE_WORST.index(worst[k]):
            worst[k] = v
    down = {_rule_key(i) for i in items if _verdict_of(i) in (REVIEW, NOT_CHECKED) and _law_down(i)
            and worst[_rule_key(i)] in (REVIEW, NOT_CHECKED)}
    review = {k for k, v in worst.items() if v == REVIEW} - down
    told = any(_verdict_of(i) == REVIEW and _asks(i) for i in items)
    if told:
        from_you = {_rule_key(i) for i in items if _verdict_of(i) == REVIEW and _rule_key(i) in review
                    and any(a.get("kind") in _NEEDS_INPUT for a in _asks(i))}
    else:
        from_you = set(review)
    return {"fails": len([k for k, v in worst.items() if v == FAILS]),
            "fail_places": sum(1 for i in items if _verdict_of(i) == FAILS),
            "from_you": len(from_you), "by_hand": len(review - from_you),
            "not_checked": len({k for k, v in worst.items() if v == NOT_CHECKED} - down), "laws_down": len(down),
            "not_checked_books": _books_not_checked(items, worst, down),
            "complies": len([k for k, v in worst.items() if v == COMPLIES]),
            "settled": len([k for k, v in worst.items() if v in (COMPLIES, MET, NOT_APPLICABLE)]), "told": told,
            "met": len([k for k, v in worst.items() if v == MET]),
            "not_applicable": len([k for k, v in worst.items() if v == NOT_APPLICABLE])}


def settled_line(c: dict) -> str:
    """"14 rules comply · 2 don't apply" (RuleCounts.Line of the settled rules, said Complies, met as stated, doesn't
    apply): each rule once, zero counts left out, the first naming rules, no places."""
    parts = []
    for n, one, many in ((c["complies"], "complies", "comply"), (c["met"], "met (as you stated)", "met (as you stated)"),
                         (c["not_applicable"], "doesn't apply", "don't apply")):
        if n:
            verb = one if n == 1 else many
            parts.append(f"{n} {verb}" if parts else f"{'1 rule' if n == 1 else f'{n} rules'} {verb}")
    return " · ".join(parts)


def verdict_line(c: dict) -> str:
    """"2 rules fail · 253 need input · 253 for architect review · 8 not checked yet · Local zoning: not checked · 1 law
    didn't run" (CalmPane.CountLine): the pane's filters' counts, in rules (GOD-121), zero counts left out, the first count
    naming rules, a whole code book not checked here named by its line, never counted as a rule."""
    parts = []
    named = []

    def rules(n):
        if named:
            return str(n)
        named.append(1)
        return "1 rule" if n == 1 else f"{n} rules"
    if c["fails"]:
        n = c["fails"]
        parts.append(f"{rules(n)} {'fails' if n == 1 else 'fail'}")
    # each filter's rules (CalmPane.CountLine): an older checker that tells nothing apart has every rule in review
    # under Architect review, as the pane's button says
    need_input = c["from_you"] if c["told"] else 0
    for_review = c["by_hand"] if c["told"] else c["from_you"] + c["by_hand"]
    if need_input:
        parts.append(f"{rules(need_input)} {'needs' if need_input == 1 else 'need'} input")
    if for_review:
        parts.append(f"{rules(for_review)} for architect review")
    # the rules not checked yet counted; a whole code book not checked here named by its own line (CalmPane.CountLine)
    books = c.get("not_checked_books") or []
    if c["not_checked"] - len(books):
        parts.append(f"{rules(c['not_checked'] - len(books))} not checked yet")
    parts += books
    if c["laws_down"]:
        parts.append("1 law didn't run" if c["laws_down"] == 1 else f"{c['laws_down']} laws didn't run")
    return " · ".join(parts)


def verdict(items: list[dict], state: str) -> tuple[str, str]:
    """The pane's verdict of the whole check and its count line (CalmPane.Verdict, every topic on, not stale): "Does not
    comply" when any rule fails; "Needs review" while anything is open, nothing was checked, or the checker doesn't say
    the design complies or no rule complies; "Complies" only otherwise, its line the settled rules counted and the
    caveat (review round 3 of PR C: it once fell back to the export's own line, by law with places, without the caveat)."""
    c = verdict_counts(items)
    line = verdict_line(c)
    if c["fails"]:
        return "Does not comply", line
    # the checker's own "does not comply" is never softened, even with no failing row (CalmPane.CheckerFails)
    if state == FAILS:
        return "Does not comply", line or "The checker says the design does not comply: see Details."
    if line:
        return "Needs review", line
    # nothing open, still no pass: the pane's own words (review round 1 of PR C: the export's own line, which can say
    # "1 rule complies", stood under "Needs review")
    if not c["settled"]:
        return "Needs review", NO_RESULTS
    if state != COMPLIES or not c["complies"]:
        return "Needs review", NOT_WHOLE
    return COMPLY_TITLE, settled_line(c) + ". " + COMPLY_CAVEAT


# the verdict of a design that complies (CalmPane.ComplyTitle, GOD-121): never said as compliance with the whole code
COMPLY_TITLE = "Complies with the rules Gordium checks"
# the caveat said after a Complies line (CalmPane.ComplyCaveat)
COMPLY_CAVEAT = "Gordium doesn't check every part of the code: the code books below show what it covers."
# the pane's words when nothing is open but it can't say the design complies (ResultViews.NoResults, CalmPane.NotWhole)
NO_RESULTS = "Gordium gave no results for this project."
NOT_WHOLE = "Gordium can't say this design meets the code yet: see Details."


def workbook_title(view: dict) -> str:
    """The Check tab's title (A1): the pane's verdict and its one count line, as the pane, its badge and its Summary say
    them ("GORDIUM | Does not comply: 2 rules fail · 253 need input · 253 for architect review · 8 not checked yet")."""
    return "GORDIUM | " + export_line(view)


def printed(line: str) -> str:
    """The verdict's line as paper says it (CalmPane.Printed): the pane's Details named as the pane's, the counts word for
    word (review round 3 of PR C: the workbook said "see Details." and has none)."""
    return line.replace("under Details", "under Details in Gordium's pane").replace(
        "see Details.", "see Details in Gordium's pane.")


def _in_workbook(line: str) -> str:
    """The line as a workbook says it: no code books are listed below it there (review round 4 of PR C): Codes summary
    lists them."""
    return line.replace("the code books below show", "the Codes summary tab shows")


def export_line(view: dict) -> str:
    """The pane's verdict and its one count line, as the export says them on every tab that gives the check's count (the
    Check tab's title, the zoning worksheet's line, Codes summary where no worksheet is written), as the printed Summary
    says them (printed): "Does not comply: 2 rules fail · 253 need input · 253 for architect review"."""
    title, line = verdict(view["items"], view.get("state"))
    return f"{title}: {_in_workbook(printed(line))}"


def law_rule_summary(items: list[dict]) -> str:
    """An inherited law's line for the export (_rule_counts: its rules, then what Gordium can't read or check yet)."""
    return _rule_counts(items)


def rule_summary(items: list[dict]) -> str:
    """The check's one line counted by rule, as the Revit pane says it, for what is exported from it (the workbook's
    headline: eval of the UX stack, the export said "626 to review" of places where the pane said rules): grouped by
    law as summary() is, a law still waiting said in words ("Egress waiting: no rooms drawn yet"), never a count of
    passes."""
    laws = {}
    for i in items:
        if i["group"] == LAW_GROUP:
            laws.setdefault(i.get("law_short") or "Building code", []).append(i)
    zoning = [i for i in items if i["group"] != LAW_GROUP]
    if not laws:
        return _rule_counts(zoning)
    out = ["Zoning: " + _rule_counts(zoning)]
    for name, mine in laws.items():
        out.append(f"{name} waiting: {next(i['waiting'] for i in mine if i.get('waiting'))}" if law_waits(mine)
                   else f"{name}: " + law_rule_summary(mine))
    return " · ".join(out)


def _law_summary(items: list[dict]) -> str:
    from design_checker import grouping
    return grouping.summary(items)


def _summary(items: list[dict]) -> str:
    """One line, the same everywhere: every item counted (site rows too), bad news first, no zero counts, never
    a check mark: "1 does not comply · 2 need review · 7 comply · 1 to answer · 1 not checked in this release" (the
    rows not checked, by what to do next: waiting_parts). The use details still to answer are counted apart, last:
    "· 5 use details to answer" (not among the problems, and never among the passes). When the design needs review
    only because of rows still waiting (no row fails or needs review), the line says so first: "needs review · 7 comply
    · 1 to answer · 1 not checked in this release", never a line of passes on a design that isn't one (Ben,
    2026-11-09)."""
    counted = _building_items(items)
    parts = []
    for st in (FAILS, REVIEW, COMPLIES):
        n = sum(1 for i in counted if i["status"] == st)
        if n:
            parts.append(f"{n} {WORDS[st][0 if n == 1 else 1]}")
    met = sum(1 for i in items if i["status"] == MET and i["group"] != "not_covered")
    if met:                                  # settled, beside what complies, in its own words: never "comply"
        parts.append(f"{met} {WORDS[MET][0]}")
    parts += waiting_parts(items)
    d = sum(1 for i in items if i.get("use_detail"))
    if d:
        parts.append(f"{d} use detail{'s' if d != 1 else ''} to answer")
    if parts and state(items) == REVIEW and not any(i["status"] in (FAILS, REVIEW) for i in counted):
        parts.insert(0, WORDS[REVIEW][0])
    return " · ".join(parts) or "nothing checked"


def state(items: list[dict]) -> str:
    """The design's one overall answer: does not comply if any counted row does; else needs review if any counted row
    needs review, any use detail waits for an answer, or any counted row is not checked (waiting on a fact, or not in
    this release: Ben, 2026-11-09); complies only when every counted row complies. Nothing counted is needs review: a
    check that decided nothing never passes (principle 4)."""
    counted = _building_items(items)
    for st in (FAILS, REVIEW):
        if any(i["status"] == st for i in counted):
            return st
    # a use detail left unanswered is not a problem with the building, but it is not a pass either: never "complies"
    if any(i.get("use_detail") for i in items):
        return REVIEW
    # every counted row complies, and there is one: nothing left waiting, nothing unchecked (principle 4)
    return COMPLIES if counted and all(i["status"] == COMPLIES for i in counted) else REVIEW


from model_measurement.stops import stop as _stop  # noqa: E402

PICK_MAIN_WHY = _stop("no_main_building")        # the measuring's exact words when several buildings could be it
PICK_MAIN = "Pick the main building…"            # the row's hint, and the panel's button
PICK_ADU_WHY = _stop("no_adu_building")          # a detached ADU's rules waiting for its building to be picked
PICK_ADU = "Pick the ADU's building…"            # the row's hint, and the panel's button
# every reason a detached ADU's rows give that the pick answers: none picked, the picked solid gone, or the main
# building (or a part of it) picked
PICK_ADU_WHYS = (PICK_ADU_WHY, _stop("adu_not_found"), _stop("adu_is_main"))
ASSUMED_MAIN_NOTE = "assuming the starting house is the main building"      # a Gordium reading: to confirm
ASSUMED_MAIN = "Main building: the starting house (assumed) · change it with Main building…"


BUILDING_MEASURES = ("front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard", "building_height", "stories")
# (model_measurement's own lists: a yard added there is never left out here)
from model_measurement.plugin_measuring import ACCESSORY_YARDS, EAVE_YARDS  # noqa: E402
from model_measurement.plugin_measuring import LEFT_OUT_CLEARANCE, WITH_LEFT_OUT  # noqa: E402
LEFT_OUT_ACCESSORY = ACCESSORY_YARDS + ("accessory_buildings", "accessory_distances_apply")


def _raise_yards(items, measured, values, facts):
    """A rule that complies by its other way (the §325-16C height bonus: every yard 1 ft larger per extra foot)
    raises the yards that way names: each yard row that doesn't already fail then shows that larger minimum and
    its true margin, so a "+2'-0"" never invites moving the house onto a yard the bonus needs. Only ever stricter.
    On a tax-map lot the raised comparison gets the same worst case as every other item (C2): every lot length it
    depends on (the yard, and the lot depth the rear minimum is taken from) off by the tolerance."""
    for i in items:
        for c in i.pop("_raises", None) or []:
            m, sign = c.left.id, SIGNS[type(c.ops[0])]
            req, v = _evaluate(ast.unparse(c.comparators[0]), values), values.get(m)
            if not isinstance(req, (int, float)) or not isinstance(v, (int, float)):
                continue
            unit = (measured.get(m) or {}).get("unit") or ""
            margin = formula.margin(v, req, sign in ("≥", ">"))   # exact, as the comparison (skeptic: "short" at 0)
            expr = ast.unparse(c)
            worst = _worst_case(expr, values, formula.names(expr), measured, facts) if not facts.get("lot_surveyed") else None
            for t in items:
                if t is i or t.get("measure") != m or t["status"] == FAILS or t.get("_overruled"):
                    continue
                shown = _display(v, req, margin, unit, sign, holds=_evaluate(expr, values))
                margin = shown[3]                        # a pass is never short (the guarded margin, skeptic round 3)
                t["proposed"], t["required"], t["margin"], t["hint"] = shown[0], shown[1], shown[2], None
                t["_node"] = c                           # its Delta and colours are the raised minimum's
                if unit == "ft":                         # the plan's faint required line too (review round 1, F1)
                    t["limit_ft"] = req
                t["_raised"] = (i["rule"], expr)         # (and its "To comply", confirmed against it: settle)
                t["_expr"] = f"({t['_expr']}) and ({expr})" if t.get("_expr") else expr
                if worst is not None:                    # the raised minimum fails at the tax-map worst case
                    w = _pair(c, worst, measured, t["name"])
                    t.update(status=REVIEW, mark=MARK[REVIEW], reason=reason_part("tax_map",
                        f"Lot lines are from the tax map (±{feet_inches(TOLERANCE)}): at worst {w[0]} against "
                        f"{w[1]}, the minimum {i['name'].lower()}'s other way needs · Pick survey lot lines…"))
                elif t["status"] == COMPLIES:
                    t["reason"] = (f"At least {t['required']} while {i['name'].lower()} uses the rule's other way, "
                                   "which raises this yard")
                # (a row in review for another reason keeps it, with the raised numbers)
                t["detail"]["line"] = _detail_line(t["proposed"], t["required"], t["margin"], sign, margin)
                t["detail"]["calc"] = f"Required: {t['required']}, raised by {i['name'].lower()}'s other way"
                t["detail"]["at_limit"] = f"At the limit: {t['proposed']} exact" if t["margin"] == "at limit" else None
    for i in items:
        i.pop("_raises", None)


APART_SHOWN = 5             # objects standing apart named on a row; more are counted


def _apart_names(apart) -> str:
    """The objects standing apart named for the architect: each by its name in the tool and its id (or its id
    alone), so the row says which to measure or mark; past APART_SHOWN, how many more."""
    said = [f"\"{o['name']}\" ({o['id']})" if o.get("name") else str(o["id"]) for o in apart[:APART_SHOWN]]
    more = len(apart) - len(said)
    return ", ".join(said) + (f" and {more} more" if more else "")


SAME_DISTANCE = 1e-6     # ft: two measurements of one distance (to the building, and to it with an object far off)
#                          differ by no more than float noise; any more is the object changing it


def _clear_of_yards(measured: dict, values: dict, facts: dict, rules_by_id: dict | None = None, items=()):
    """Whether a left-out object stands clearly outside every required yard an item checks, as `clear(item, id)`: its
    outline was sent (site_description left_out[].outline), and with it read as part of the building (§325-18A: a
    freestanding deck, porch, landing or ramp is "a part of the building in ... the determination of required yards"),
    its outline grown by LEFT_OUT_CLEARANCE (the measuring's WITH_LEFT_OUT yards), the item's own expression still
    holds under every reading of THE reading set (_worst_case: the open questions, and on the tax map each lot line
    off by up to TOLERANCE). A required yard is the open space from its lot line to the least distance a row asks
    (§325-3B YARD); the yards measured to the building and the object together comply exactly when the object is
    outside every such space the row asks for, since the row complies for the building alone. Not clear (needs
    review) whenever any of it can't be told: no outline, a yard not measured with it, an item with no expression.

    Each side yard is measured to the building's own side lot line for it (measure._yards_to's sides_by), so a row
    named for one side is held only by an object in that side's yard, and the eaves are paired by the building's own
    walls. But with the object read as part of the building, the narrower side is found again (§325-18A): an object
    nearer its side line than the building's narrower side makes its own side the narrower, and the other side, now
    the wider, must meet the wider side's minimum, to the walls and to the eaves (§325-18B) alike. So a row of a rule
    reading both sides is clear only if, besides its own expression, the rule's whole check (with any §325-16C raise
    of its rows, _raise_yards) holds in every reading with the sides paired as the object makes them
    (`by_object_pairing`): the walls' nearer side the narrower, both pairs swapped together; within
    LEFT_OUT_CLEARANCE of a tie, either way; an object that changes neither side yard to the walls in any reading
    (`moves_walls`) leaves the building's own pairing, reading by reading. A row named for one side (its expression
    reads one of a pair) counts only the parts of the check (its top-level "and"s) that read its own side, wherever
    the pairing puts it, so an object in the west side yard doesn't hold the east row; a part reading both sides counts for both, and a row
    reading both (or neither, as the eaves row) counts every part. And none of the rule's review_when may hold so
    (R-3a's eaves: which side is the 10 ft one, open when the walls with the object leave it so): it held for the
    building alone in no reading, since the row complies."""
    raised: dict = {}                           # rule id -> the raised comparisons of its rows (_raise_yards)
    for t in items:
        if isinstance(t.get("_raised"), tuple):
            raised.setdefault(t["rule"], []).append(t["_raised"][1])
    walls = ("side_yard_smaller", "side_yard_larger")
    pairs = [walls, ("side_yard_smaller_eaves", "side_yard_larger_eaves")]

    def placed_at(oid: str, names: set):
        placed, vals = dict(measured), dict(values)
        for n in names & set(SLAB_YARDS):
            rec = ((measured.get(n) or {}).get(WITH_LEFT_OUT) or {}).get(oid)
            if rec is None:
                return None
            placed[n], vals[n] = rec, rec.get("value")
        return placed, vals

    def holds(expr: str, oid: str) -> bool:
        names = formula.names(expr)
        got = placed_at(oid, names)
        return got is not None and _worst_case(expr, got[1], names, got[0], facts) is None

    def moves_walls(oid: str) -> bool:
        """Whether the object changes a side yard to the walls in any reading (or can't be told): if it doesn't, the
        narrower side with it is the building's own, reading by reading, and the rows are paired as for the building
        alone (review round 3: a planter far from both side lines never re-pairs readings the building itself has)."""
        for n in walls:
            base, rec = measured.get(n) or {}, ((measured.get(n) or {}).get(WITH_LEFT_OUT) or {}).get(oid)
            if rec is None:
                return True

            def seen(r):
                vs = [r.get("value")] + [x.get("value") for x in r.get("readings") or []]
                return sorted(v for v in vs if isinstance(v, (int, float))), sum(v is None for v in vs)
            (a, na), (b, nb) = seen(base), seen(rec)
            if na != nb or len(a) != len(b) or any(abs(x - y) > SAME_DISTANCE for x, y in zip(a, b)):
                return True
        return False

    def by_object_pairing(expr: str, oid: str, mine: set, whens=()) -> bool:
        names = formula.names(expr) | set(walls) | {n for w in whens for n in formula.names(w)}
        def ands(node):                         # the top-level "and"s, nested ones flattened
            return ([p for v in node.values for p in ands(v)]
                    if isinstance(node, ast.BoolOp) and isinstance(node.op, ast.And) else [ast.unparse(node)])
        parts = [(p, formula.names(p)) for p in ands(ast.parse(expr, mode="eval").body)]
        other = {a: b for pr in pairs for a, b in (pr, pr[::-1])}
        got = placed_at(oid, names)
        if got is None:
            return False
        every = reading_set.combos(names, got[1], got[0], facts)     # THE reading set, as _worst_case's
        if not every:
            return False                        # a value unknown, or too many readings: never clear
        present_pairs = [pr for pr in pairs if set(pr) <= names]
        moved = moves_walls(oid)
        for trial, _ in every:                  # each reading paired on its own (its pairing, its lot lines)
            near, far = trial[walls[0]], trial[walls[1]]
            if not isinstance(near, (int, float)) or not isinstance(far, (int, float)):
                return False
            ways = [far >= near] if abs(far - near) > LEFT_OUT_CLEARANCE else [True, False]
            if not moved:
                ways = [True]                   # the building's own pairing, as its rows were decided
            for keep in ways:
                t, side = dict(trial), set(mine)
                if not keep:                    # the object's side is the narrower now: both pairs swap
                    for small, large in present_pairs:
                        t[small], t[large] = trial[large], trial[small]
                    side = {other.get(n, n) for n in mine}      # this row's side, under its new name
                for part, reads in parts:
                    if (not side or reads & side) and _evaluate(part, t) is not True:
                        return False
                if any(_evaluate(w, t) is not False for w in whens):
                    return False                # the rule's own needs-review (which side is the wider: open)
        return True

    def clear(item: dict, oid: str) -> bool:
        expr = item.get("_expr")
        if not expr or not formula.names(expr) & set(SLAB_YARDS) or not holds(expr, oid):
            return False
        rule = (rules_by_id or {}).get(item.get("rule")) or {}
        check = rule.get("check")
        if check and any(set(pr) <= formula.names(check) for pr in pairs):
            whole = " and ".join(f"({e})" for e in [check, *raised.get(item["rule"], [])])
            own = formula.names(expr) & {n for pr in pairs for n in pr}
            one_side = not any(set(pr) <= own for pr in pairs) and len({n.removesuffix("_eaves") for n in own}) == 1
            mine = own if one_side else set()       # set(): the row counts every part of the check
            return by_object_pairing(whole, oid, mine, [r["when"] for r in rule.get("review_when") or []])
        return True
    return clear


def _never_clear(item: dict, oid: str) -> bool:
    return False


def _placed_words(inside, unknown, facts=None, measured=None) -> str:
    """The objects keeping a yard row waiting, in words: those not clearly outside its required yards (their outline
    sent), then those whose place isn't known (none sent)."""
    said = []
    if inside:
        one = len(inside) == 1
        tax = reading_set.tax_map(measured or {}, facts)
        said.append(f"{_apart_names(inside)} on the lot {'is' if one else 'are'}n't measured and "
                    f"{'is' if one else 'are'} not clearly outside the required yards checked here (in one, or within "
                    f"{feet_inches(LEFT_OUT_CLEARANCE)} of one" +
                    (f", or of where the tax map's lot lines may really be (±{feet_inches(TOLERANCE)})" if tax else "")
                    + ")")
    if unknown:
        one = len(unknown) == 1
        said.append(f"{_apart_names(unknown)} on the lot {'stands' if one else 'stand'} apart from the building and "
                    f"{'isn' if one else 'aren'}'t measured")
    return " and ".join(said)


def _cautious_for_left_out(items, left_out, touching, rules_by_id=None, apart=None, clear=_never_clear,
                           facts=None, measured=None):
    """Solids on the lot that aren't measured can change a result that looks like it complies (never a false
    pass): lot coverage counts every building on the lot, principal and accessory (§325-8A), so it needs review
    whenever one is left out; one touching the building may be part of it (a porch or deck counts in the yards,
    §325-18A), so then the yards (to the walls and to the eaves), height and stories need review too. Any of them
    may itself be an accessory building (§325-25), so the accessory buildings' count and distances need review
    whenever one is left out. One standing apart from the building that could be a structure may be a freestanding
    deck, porch, landing or ramp, "part of the building in both the determination of required yards and lot
    coverage" (§325-18A), and no other building or structure may occupy a yard (§325-3B YARD): each required yard row
    (to the walls and to the eaves) needs review, naming it, unless its outline was sent and it stands clearly outside
    that row's required yards (`clear`); with no outline sent, every one, wherever it stands.
    An item counts by every measurement its rule's formula reads, not only its own.
    `touching` is the ids of the left-out solids that touch the measured buildings; not given, any of them might.
    `apart` is the ones standing apart that could be a structure, each {id, name} (site_json.STANDING_APART); not
    given, every one not touching is. `clear(item, id)`: whether one standing apart is clearly outside every required
    yard the item checks (_clear_of_yards, from the outline the tool sent): then it keeps that yard row waiting no
    more; one inside or touching a yard, or whose place isn't sent, still does, named."""
    if not left_out:
        return
    n = len(left_out)
    some = f"{n} object{'s' if n != 1 else ''} on the lot {'aren' if n != 1 else 'isn'}'t measured"
    near = list(left_out) if touching is None else [o for o in left_out if o in set(touching)]
    if apart is None:
        apart = [{"id": o, "name": None} for o in left_out if o not in set(near)]
    for i in items:
        if i["status"] != COMPLIES:
            continue
        reads = _formula_names(i, rules_by_id) | ({i.get("measure")} - {None})
        if "building_area" in reads:
            why = f"Complies for the buildings measured; {some}, and lot coverage counts every building on the lot"
        elif reads & set(LEFT_OUT_ACCESSORY):
            why = f"Complies for the buildings measured; {some}, and one may be an accessory building (§325-25)"
        elif reads & set(BUILDING_MEASURES + EAVE_YARDS) and near:
            why = (f"Complies for the buildings measured; {len(near)} object{'s' if len(near) != 1 else ''} "
                   "touching the building isn't measured (a porch or deck is part of the building, §325-18A)")
        elif reads & set(SLAB_YARDS) and (held := [o for o in apart if not clear(i, o["id"])]):
            inside = [o for o in held if _has_place(measured, o["id"])]
            unknown = [o for o in held if o not in inside]
            why = (f"Complies for the buildings measured; {_placed_words(inside, unknown, facts, measured)}: "
                   "a freestanding deck, porch, landing or ramp is part of the building in the yards (§325-18A), and "
                   "no other structure may stand in a required yard (§325-3B YARD)")
        else:
            continue
        i.update(status=REVIEW, mark=MARK[REVIEW], hint="Add to check…", reason=reason_part("scope", why + " · Add to check…"))


SLAB_YARDS = BUILDING_MEASURES[:4] + EAVE_YARDS     # the required yards, to the walls and to the eaves
SLAB_KIND_WORDS = "porch, deck, landing or ramp; patio, terrace or walk; parking or driveway"


def _slab_names(slabs) -> str:
    """The slabs named for the architect: each by its name (the tool's, e.g. a Revit floor type "Concrete 10\\"")
    and its id, so the row says which element to mark."""
    said = [f"\"{s['name']}\" ({s['id']})" if s.get("name") else s["id"] for s in slabs]
    return ("the slab " if len(said) == 1 else "the slabs ") + ", ".join(said)


def _has_place(measured, oid) -> bool:
    """Whether the left-out object's outline was sent and measured against the yards (WITH_LEFT_OUT)."""
    return any(oid in ((measured or {}).get(n) or {}).get(WITH_LEFT_OUT, {}) for n in SLAB_YARDS)


def _cautious_for_site_slabs(items, slabs, rules_by_id=None, clear=_never_clear, facts=None, measured=None):
    """Slabs on the ground outside the building (the site description's left_out[].slab; site_json.SLAB_KINDS) can
    change a result that looks like it complies, and only by what they are, which the tool can't tell (never a false
    pass; never a failure either, since a slab isn't measured):
    - one not marked may be a porch, deck, landing or ramp, which is "part of the building in both the determination
      of required yards and lot coverage" (§325-18A; BUILDING AREA, §325-3B): lot coverage and every required yard
      (to the walls and to the eaves) need review, naming it;
    - a patio, terrace or walk is exempt from lot coverage, but "neither pergolas or terraces and patios above grade
      shall be located in a required yard" (§325-3B BUILDING AREA; TERRACE OR PATIO: "Terraces and patios above grade
      shall not encroach into required yards"), and its height above the ground isn't measured: every required yard
      needs review, naming it;
    - a parking area, parking space or driveway changes nothing ("shall not include parking areas and parking
      spaces", §325-3B BUILDING AREA).
    With the slab's outline sent, `clear(item, id)` (_clear_of_yards) says whether it is clearly outside every required
    yard a yard row checks: then it keeps that row waiting no more (lot coverage still waits on an unmarked one: it may
    be a porch or deck wherever it stands); one inside or touching a yard still does, named.
    Run before _cautious_for_left_out, so a row an unmarked slab changes names the slab (it is left out too)."""
    unmarked = [s for s in slabs or [] if s["slab"] == "unmarked"]
    patios = [s for s in slabs or [] if s["slab"] == "patio"]
    for i in items:
        if i["status"] != COMPLIES:
            continue
        reads = _formula_names(i, rules_by_id) | ({i.get("measure")} - {None})
        yards = bool(reads & set(SLAB_YARDS))
        held_unmarked = unmarked if "building_area" in reads else \
            [s for s in unmarked if not clear(i, s["id"])] if yards else []
        held_patios = [s for s in patios if not clear(i, s["id"])] if yards else []
        placed = "building_area" not in reads and any(_has_place(measured, s["id"]) for s in held_unmarked + held_patios)
        where = (" · where it stands it isn't clearly outside the required yards checked here (in one, or within "
                 f"{feet_inches(LEFT_OUT_CLEARANCE)} of one" +
                 (f", or of where the tax map's lot lines may really be (±{feet_inches(TOLERANCE)})"
                  if reading_set.tax_map(measured or {}, facts) else "") + ")") if placed else ""
        if held_unmarked:
            why = (f"Complies for the buildings measured; {_slab_names(held_unmarked)} on the lot "
                   f"{'isn' if len(held_unmarked) == 1 else 'aren'}'t marked, and a porch, deck, landing or ramp counts in "
                   "lot coverage and the yards (§325-18A) · mark what each is (" + SLAB_KIND_WORDS + ")" + where)
        elif held_patios:
            why = (f"Complies for the buildings measured; {_slab_names(held_patios)} (patio, terrace or walk) may not be in "
                   "a required yard if above grade (§325-3B, TERRACE OR PATIO), and its height above the ground isn't "
                   "measured yet" + where)
        else:
            continue
        i.update(status=REVIEW, mark=MARK[REVIEW], hint=None, reason=reason_part("scope", why))


# What each looked-up fact decides (facts["unsettled"]): every measurement worked out from it. The lot outline decides
# the lot's area, width and depth and every yard; the street side decides which line is the front, so the yards and
# the lot's width and depth; the ground decides height and stories. An item needs review when ANY name in its rule's
# formula is one of them, not only its own measurement: the height bonus (§325-16C) complies through the yards and
# the lot depth (review round 1 of PR #19: it stayed "complies" on a doubtful lot).
# Every measurement worked out from the lot lines is model_measurement's own list (LOT_LINE_MEASURES: the main
# yards, their eaves and the accessory buildings' yards): one list, so a yard added there is never left out here
# (the merge of #18 onto main left the accessory yards out: accessory_buildings stayed "complies" on a doubtful lot).
from model_measurement.plugin_measuring import LOT_LINE_MEASURES  # noqa: E402
UNSETTLED_DECIDES = {
    "lot": ("lot_area",) + LOT_LINE_MEASURES,
    "street": LOT_LINE_MEASURES,
    "ground": ("building_height", "stories"),
}
UNSETTLED_NAMES = {"lot": "lot outline", "street": "street side", "ground": "ground levels"}


def _formula_names(item, rules_by_id):
    """Every measurement the item's rule reads (its formula), else its own measurement."""
    rule = (rules_by_id or {}).get(item.get("rule")) or {}
    try:
        return set(formula.names(rule["check"])) if rule.get("check") else {item.get("measure")} - {None}
    except Exception:                            # a formula that can't be read: its own measurement, at least
        return {item.get("measure")} - {None}


def _cautious_for_unsettled(items, unsettled, rules_by_id=None):
    """A looked-up fact found doubtful, not yet confirmed or changed by the architect: every item whose rule reads a
    measurement worked out from it needs review (coordinator, 2026-10-20: never a false pass)."""
    for key, why in (unsettled or {}).items():
        decides = set(UNSETTLED_DECIDES.get(key) or ())
        for i in items:
            if i["status"] != COMPLIES or not (_formula_names(i, rules_by_id) & decides):
                continue
            i.update(status=REVIEW, mark=MARK[REVIEW], hint="Edit site…",
                     reason=reason_part("looked_up", f"Complies on the looked-up {UNSETTLED_NAMES[key]}, which needs "
                                        f"review: {why} · confirm it (I checked this) or change it in Edit site…",
                                        fact=key, name=UNSETTLED_NAMES[key]))


def _on_context(extras):
    """The left-out objects on the neighbourhood's layers (PR #23: its footprints are editable), said on the row."""
    k = len((extras or {}).get("context_left_out") or [])
    return (f" · {k} on the neighbourhood layers (Gordium::Context): move {'them' if k != 1 else 'it'} to the "
            "Building layer if part of your design") if k else ""


def _advice(extras, left_out):
    """What the host says the architect can do about some left-out objects (extras["left_out_advice"], {id: words},
    e.g. a linked file to reload), said on the row once each, in the left-out objects' order. Words only: the row
    and every result it touches stay as they are."""
    advice = (extras or {}).get("left_out_advice") or {}
    said = []
    for i in left_out:
        words = advice.get(i)
        if words and words not in said:
            said.append(words)
    return "".join(" · " + w for w in said)


def _unmarked_slabs(extras, left_out):
    """The left-out row's words for the slabs among its objects that aren't marked: which they are, and what to
    mark them (words only: _cautious_for_site_slabs decides the rows)."""
    slabs = [s for s in (extras or {}).get(site_json.SITE_SLABS) or [] if s["slab"] == "unmarked" and s["id"] in left_out]
    return (f" · {_slab_names(slabs)} {'is a slab' if len(slabs) == 1 else 'are slabs'} on the ground outside the "
            f"building: mark what {'it is' if len(slabs) == 1 else 'each is'} ({SLAB_KIND_WORDS})") if slabs else ""


def view(rows, interior, rules_by_id, measured, facts, extras=None, jurisdiction=None) -> dict:
    """Every item, grouped; the summary; the header. `extras` is what the Rhino command adds: what it sent
    (scope), objects on the lot it didn't include, and the grade and lot sources."""
    extras = extras or {}
    j = REPO / (jurisdiction or facts["jurisdiction"])
    documents = _documents(j)
    section_of = sections_lookup(j)
    cite = citer(j, documents)
    cite.section = section_of            # the examiner's citation needs the section alone
    uses_file = j / "4_term_definitions/uses.yaml"
    use_names = {k: v.get("name", k) for k, v in (load(uses_file) or {}).items()
                 if isinstance(v, dict)} if uses_file.exists() else {}
    values = {k: m.get("value") for k, m in measured.items()}
    if values.get("lot_area") is None and (measured.get("lot_area") or {}).get("readings"):
        values = dict(values, lot_area=measured["lot_area"]["readings"][0]["value"])   # the lot as drawn
    items = []
    shown = shown_readings.on_rules(list(rules_by_id.values()), lambda r: (section_of(*where) if (where := _first_place(r))[2] is not None
                                                                    else "") or None)
    for row in rows:
        rule = rules_by_id[row["Rule id"]]
        got = _items_for(row, rule, measured, values, facts, extras, cite, documents, j, use_names)
        mine = _readings_shown(shown.get(row["Rule id"]) or [], rule, measured)
        for i in got if mine else []:            # Gordium's readings: in the detail only, never the status (GOD-184)
            i.setdefault("detail", {})["readings"] = mine
        items += got
    left_out = extras.get("not_included") or []
    _raise_yards(items, measured, values, facts)
    clear = _clear_of_yards(measured, values, facts, rules_by_id, items)   # where each left-out object stands, if sent
    _cautious_for_site_slabs(items, extras.get(site_json.SITE_SLABS), rules_by_id, clear, facts, measured)
    _cautious_for_left_out(items, left_out, extras.get("touching"), rules_by_id, extras.get(site_json.STANDING_APART),
                           clear, facts, measured)
    _cautious_for_unsettled(items, facts.get("unsettled"), rules_by_id)
    for i in items:                                  # THE guard: never above the checker's verdict (round 3)
        checker = i.pop("_checker", None)
        i.pop("_overruled", None)                    # (_raise_yards's mark, done with)
        if checker is not None and RANK[i["status"]] > RANK[checker]:
            i.update(status=checker, mark=MARK[checker])
    settle(items, values, measured, facts)          # Delta, colours, approx: from each row's readings, last
    for i in items:                                  # a row that needs review always says why (stress F12, F13)
        if i["status"] == REVIEW and not (i.get("reason") or "").strip():
            i["reason"] = reason_part("unsettled", "Needs review: the checker can't settle it from the drawing as it is" +
                               (f" ({i['delta']})" if i.get("delta") else ""))
    for i in items:                                  # waiting on the main building: the row says how to pick it
        if PICK_MAIN_WHY in (i.get("reason") or "") and not i.get("hint"):
            i["hint"] = PICK_MAIN
        elif (any(w in (i.get("reason") or "") for w in PICK_ADU_WHYS) and not i.get("hint")
              and facts.get("accessory_dwelling_unit") is True and facts.get("adu_detached") is True):
            i["hint"] = PICK_ADU        # only once a detached ADU is said to be on the lot: before, its question
    if facts.get("ground_assumed") == "flat":                 # on the rows the ground decides (MVP, Ben 2026-10-20)
        for i in items:                                       # the main building's, and the detached ADU's size row
            check_reads = re.findall(r"\w+", str((rules_by_id.get(i.get("rule")) or {}).get("check") or ""))
            if i.get("measure") in ("building_height", "stories") or {"adu_height", "adu_stories"} & set(check_reads):
                i["note"] = "assuming flat ground"
    for i in items:                                  # measured from an assumed main building: said on the row
        if (measured.get(i.get("measure")) or {}).get("main_assumed"):
            i["note"] = "; ".join(n for n in (i.get("note"), ASSUMED_MAIN_NOTE) if n)
    for k, (conflict, needs) in enumerate(fact_conflict_rows(facts)):   # facts that disagree (r2 round 5): said
        items.append({"id": f"facts.conflict#{k + 1}", "rule": None, "name": "Lot facts disagree", "group": "site",
                      "status": REVIEW, "mark": MARK[REVIEW], "proposed": "", "required": "", "margin": "", "sign": "",
                      "zoom": None, "measure": None, "objects": [], "points": None,
                      # the same "Enter …" button as a row waiting on these counts, to correct either one
                      "hint": rhino_logic.enter_words(needs), "reason": reason_part("facts_conflict", conflict),
                      "needs": list(needs),
                      "detail": {"line": "", "quotes": [], "citation": "", "links": [], "calc": None,
                                 "scope": _scope(extras, measured), "precision": PRECISION, "at_limit": None}})
    if left_out:
        n = len(left_out)
        items.append({"id": "scope.not_included", "rule": None, "name": "Objects on the lot not included",
                      "group": "building", "status": REVIEW, "mark": MARK[REVIEW], "proposed": str(n), "required": "0",
                      "margin": "", "sign": "", "zoom": "top", "measure": None, "objects": list(left_out),
                      "points": None, "hint": "Add to check…",
                      "ground_like": [o for o in extras.get("ground_like") or [] if o in left_out],
                      "reason": reason_part("scope", f"{n} object{'s' if n != 1 else ''} on the lot {'aren' if n != 1 else 'isn'}'t "
                                "measured (not on the Building layer) · Add to check…" + _on_context(extras) + (
                                    f" (" + str(len(extras.get("ground_like") or [])) + " looks like the ground: if it is, "
                                    "This is the ground)" if extras.get("ground_like") else "") + _advice(extras, left_out)
                                + _unmarked_slabs(extras, left_out)),
                      "detail": {"line": "", "quotes": [], "citation": "", "links": [], "calc": None,
                                 "scope": _scope(extras, measured), "precision": PRECISION, "at_limit": None}})
    for row in interior:
        rule = rules_by_id[row["Rule id"]]
        needs = row.get("needs") or rhino_logic.needs_of(reading_set.rule_names(rule), values)
        measure = next((c.left.id for c in _compares(rule["check"])), None) if rule.get("check") else None
        items.append({"id": rule["id"], "rule": rule["id"],
                      "name": (NAMES.get(measure) or row.get("Requirement") or rule["id"]) + " · needs input",
                      "group": "not_checked",
                      "status": NOT_CHECKED, "mark": MARK[NOT_CHECKED], "proposed": "", "required": "", "margin": "",
                      "sign": "", "zoom": None, "measure": None, "objects": [], "points": None,
                      "needs": list(needs),               # exactly what its "Enter …" asks for
                      "hint": rhino_logic.answer_words(needs), "reason": rhino_logic.needs_reason(needs),
                      "detail": {"line": "", "quotes": [{"text": " ".join(str(s.get("quote", "")).split()),
                                                         "where": cite(s)} for s in rule.get("sources") or []],
                                 "citation": "", "links": [], "calc": None, "scope": "", "precision": "",
                                 "at_limit": None}})
    gaps = load(j / "not_checked_yet.yaml") if (j / "not_checked_yet.yaml").exists() else {}
    for g in gaps.get("not_in_this_release") or []:
        lookup = extras.get("overlays_none_found") if g.get("left_out_when") == "overlays_none_found" else None
        if lookup and lookup["cleared"]:
            continue                 # the lookup found none on this very lot, every source answering, lately (check_site)
        items.append({"id": "release." + g["id"], "rule": None,          # short in the list; in full below
                      "name": g["name"].split(" (")[0] + " · not in this release",
                      "group": "not_checked", "status": NOT_CHECKED, "mark": MARK[NOT_CHECKED], "proposed": "",
                      "required": "", "margin": "", "sign": "", "zoom": None, "measure": None, "objects": [],
                      "points": None, "hint": None,
                      "reason": g["name"] + ": " + (lookup["why"] if lookup else g["why"]),   # too old: says so
                      "detail": {"line": "", "quotes": [], "citation": "", "links": [], "calc": None, "scope": "",
                                 "precision": "", "at_limit": None}})
    for g in gaps.get("not_covered") or []:
        items.append({"id": "gap." + g["id"], "rule": None, "name": f"{g['section']} {g['name']}",
                      "group": "not_covered", "status": NOT_CHECKED, "mark": "", "proposed": "", "required": "",
                      "margin": "", "sign": "", "zoom": None, "measure": None, "objects": [], "points": None,
                      "hint": None, "reason": NOT_YET_WHY.format(g["section"]),
                      "detail": {"line": "", "quotes": [], "citation": g["section"], "links": [], "calc": None,
                                 "scope": "", "precision": "", "at_limit": None}})
    for i in items:                                  # how far off in words, and why each row in review needs it (PR 5)
        if "how_far" not in i and (words := how_far_of(i)):
            i["how_far"] = words
        if i["status"] == REVIEW and not i.get("causes"):
            i["causes"] = zoning_causes(i)
    for i in items:                                  # what a row in review says, as data: each part of its reason
        if i["status"] == REVIEW:                    # (ui_data reads its asks from these, never from the words)
            i["stops"] = reason_parts(i.get("reason"))
    for i in items:                                  # the use details still to answer: their own group (never a pass)
        i["use_detail"] = rhino_logic.is_use_detail(i, facts)
        if i["use_detail"]:                          # when to answer, in the row (the group's title is short)
            i["reason"] = f"{rhino_logic.USE_DETAILS_WHEN}: {i['reason']}" if i.get("reason") else \
                rhino_logic.USE_DETAILS_WHEN
            if "stops" in i:                         # its own part, so the parts are still the reason
                rest = [dict(p) for p in i["stops"]]
                if rest:
                    rest[0]["sep"] = ": "
                i["stops"] = [{"code": "use_detail", "params": {}, "words": rhino_logic.USE_DETAILS_WHEN}] + rest
    return {"items": items, "summary": summary(items), "state": state(items),
            "header": header(facts, dict(extras, waiting_main=any(
                PICK_MAIN_WHY in (m.get("reason") or "") for m in measured.values()),
                main_assumed=any(m.get("main_assumed") for m in measured.values())), documents, use_names),
            "groups": grouped(items)}


# ---- what the panel needs beyond the words (docs/revit/ui_design_pass.md section 4, PR 5; panel_data) ----------

_AMOUNT = r"""(?:\d+'-\d+(?: \d+/\d+)?"|[\d,]+(?:\.\d+)? sf|[\d.]+%|[\d.]+)"""


def _plain_value(v):
    if v is None or isinstance(v, (bool, int, float)):
        return v
    if isinstance(v, (list, tuple)):
        return [_plain_value(x) for x in v]
    return str(v)


def reason_parts(reason) -> list[dict]:
    """A row's reason as data: [{code, params, words, sep?}], one per part (model_measurement.stops.Said: a
    measuring's stop by its key and blanks, or the row's own reason by what it is: "depends", "tax_map", "scope" …);
    words with no parts kept are one part, "words". Each part's words are its whole words as the row shows them, and
    `sep` the words before it (none on the first), so the parts joined in order are the reason exactly."""
    parts = parts_of(reason)
    seps = ("",) + tuple(reason.seps) if isinstance(reason, Said) else ("",) * len(parts)
    return [{"code": c, "params": {k: _plain_value(v) for k, v in (b or {}).items()}, "words": str(w),
             **({"sep": sep} if sep else {})} for (c, b, w), sep in zip(parts, seps)]


def how_far_of(item: dict) -> str | None:
    """A zoning row's how far off in words that always carry their direction, from its Delta (delta_words,
    tax_delta: the same amounts, never re-worked): a room's "+2'-0"" is "2'-0" to spare", "≥ +3'-0"" "at least
    3'-0" to spare", a shortfall's sign dropped beside its word ("−1'-4" short" is "1'-4" short"). A row with no
    Delta but a margin (a host's own item): its margin in words, "past the limit" for a shortfall, never the bare
    signed number. None when it gives neither."""
    delta = (item.get("delta") or "").strip()
    if delta:
        words = re.sub(r"≥ \+(" + _AMOUNT + ")", r"at least \1 to spare", delta)
        words = re.sub(r"\+(" + _AMOUNT + ")", r"\1 to spare", words)
        words = re.sub(r"−(" + _AMOUNT + r") (short|over)", r"\1 \2", words)
        words = re.sub(r"−(" + _AMOUNT + ")", r"\1 past the limit", words)
        return words
    margin = (item.get("margin") or "").strip()
    if not margin or margin == "—":
        return None
    if margin == "at limit":
        return "at the limit"
    if m := re.fullmatch(r"\+(" + _AMOUNT + ")", margin):
        return f"{m.group(1)} to spare"
    if m := re.fullmatch(r"[−-](" + _AMOUNT + ")", margin):
        return f"{m.group(1)} past the limit"
    return None                                       # never a bare number with no direction


def zoning_causes(item: dict) -> list[dict]:
    """A zoning (or the view's own) row in review: its cause as panel_data says causes, from what the row asks for:
    facts to enter (its `needs`) or a building to pick are the architect's to state ("mark"); the lot lines to pick
    from a survey likewise; anything else a person decides from its reason."""
    from design_checker import panel_data
    objects = [o for o in item.get("objects") or [] if isinstance(o, str)]
    needs = [n for n in item.get("needs") or [] if isinstance(n, str)]
    if needs:
        try:                                          # the facts' own words, as the row's "Enter …" button says them
            words = rhino_logic.enter_words(needs)
        except KeyError:
            words = "Enter " + ", ".join(n.replace("_", " ") for n in needs)
        # the facts' own fields (a host names its mark from them: Revit's Gordium: Zone feeds facts.zone)
        return [{"kind": panel_data.MARK, "key": "facts:" + ",".join(sorted(needs)), "words": words,
                 "elements": [], "needs": needs, "field": "facts." + needs[0], "fields": ["facts." + n for n in needs]}]
    if item.get("hint") in (PICK_MAIN, PICK_ADU):
        return [{"kind": panel_data.MARK, "key": "pick:" + item["hint"], "words": item["hint"], "elements": objects}]
    reason = (item.get("reason") or "").strip()
    if "Pick survey lot lines" in reason:
        return [{"kind": panel_data.MARK, "key": "survey_lot_lines", "words": "Pick survey lot lines…",
                 "elements": objects}]
    return [{"kind": panel_data.DECIDE, "key": f"reason:{item.get('id')}", "words": reason or "needs review",
             "elements": objects}]


# the interior description's whole lists that no host states with a tick (the stairs and the guards each have one,
# "these are all the stairs"): a list not sent is the model's to fix, each with its card's headline (ui_data)
LISTS_PLACED = {"rooms": "Place a Room in every space of the model, so Gordium can read the interior"}


def _rooms_left_out() -> str:
    """The Building Code routes' words where the description sends no rooms list (model_measurement.routes.floor)."""
    from model_measurement.routes.floor import NO_ROOM_READ
    from model_measurement.routes.stops import Stop
    return Stop("key_left_out", key="rooms", words=NO_ROOM_READ).reason


def law_causes(item: dict) -> list[dict]:
    """An inherited law's own row in review that is no part's (egress._own_item's: the interior drawing's problems,
    an escape opening not checked, a rule not written for each part, the sections not checked yet, a has-none
    reading, rules refused, nothing applied, waiting for rooms), with its cause as panel_data says causes, from what
    the row is: the drawing's to give (a mark it asks the architect to set, or the model), Gordium's gap (check it by
    hand), or a person's decision. Words only: never a status."""
    from design_checker import egress, panel_data
    short = (item.get("law_short") or "").lower()
    iid, reason = str(item.get("id") or ""), (item.get("reason") or "").strip()
    elements = [o for o in item.get("objects") or [] if isinstance(o, str)]
    part = item.get("part") if isinstance(item.get("part"), dict) else {}
    if not elements and isinstance(part.get("id"), str):
        elements = [part["id"]]
    tail = iid[len(short) + 1:] if short and iid.startswith(short + ".") else iid
    twin = "#" + str(item.get("law_key") or "")
    if item.get("law_key") and tail.endswith(twin):   # egress.check's rename of an id two laws share
        tail = tail[:-len(twin)]
    if tail.startswith("interior#") or item.get("waiting"):
        # the drawing's problem: a mark when it asks the architect to state something (a flag an entry doesn't give,
        # or a kind the drawing doesn't say it has all of), read back from the measuring's own words (asked_field),
        # with the description's field it needs; else the model is the architect's to fix. Classed by the row's id
        # and the measuring's words, never by a word like "marked"
        from model_measurement.interior import asked_field
        before = egress.INTERIOR_PROBLEM.split("{why}")[0]
        drawing = reason.startswith(before) and tail.startswith("interior#")
        field = asked_field(reason[len(before):]) if drawing else None
        if drawing and reason[len(before):] == _rooms_left_out():     # the routes' words for the same list
            field = "rooms"
        if field in LISTS_PLACED:
            # a whole list no host's tick states (the rooms: Revit sends the Rooms placed, and has no "these are all
            # the rooms" tick): the model's to fix, said as the fix, never a field to answer (Europa's rooms, #409)
            return [{"kind": panel_data.FIX_MODEL, "key": f"drawing:{reason}", "words": reason, "elements": elements,
                     "headline": LISTS_PLACED[field]}]
        return [{"kind": panel_data.MARK if field else panel_data.FIX_MODEL, "key": f"drawing:{reason}",
                 "words": reason, "elements": elements, **({"field": field} if field else {})}]
    if tail.startswith(egress.HAS_NONE_ID):
        return [{"kind": panel_data.DECIDE, "key": f"has_none:{tail}", "words": reason, "elements": elements}]
    if tail.startswith("skipped#") or tail in (egress.NOT_YET_ID, "rules", "nothing_applied")             or reason == egress.NOT_PER_PART or (item.get("open") or {}).get("gordium") == egress.SECTIONS:
        # Gordium doesn't check it (an escape opening it skipped, rules it can't use, nothing that applied, a rule
        # not written for each part, the sections it has no rules for): for you to review
        return [{"kind": panel_data.BY_HAND, "key": f"by_hand:{reason}", "words": reason, "elements": elements}]
    clashes = item.get("clashes")
    if isinstance(clashes, list) and clashes and all(isinstance(c, dict) and isinstance(c.get("words"), str)
                                                     for c in clashes):
        # a where-provided feature stated No that the model contradicts (egress._feature_clashes): its answer, or the
        # model, is the architect's to correct, one card for every row it holds (the person's check comes after)
        return [{"kind": {"model": panel_data.FIX_MODEL, "decide": panel_data.DECIDE,
                          "may_no": panel_data.DECIDE, "answer": panel_data.MARK,
                          "model_no": panel_data.FIX_MODEL}.get(c.get("unread"), panel_data.MARK),
                 "key": f"{'unread' if c.get('unread') else 'clash'}:{c.get('key')}", "words": c["words"],
                 "elements": elements, **({"field": c["field"]} if isinstance(c.get("field"), str) else {})}
                for c in clashes]
    waiting = item.get("waiting_facts")
    if isinstance(waiting, list) and waiting and all(isinstance(m, str) for m in waiting):
        # a building flag whose applies_when waits on blank Setup facts (egress._waiting_facts): each fact is the
        # question that settles it, asked once for every row it settles; the person's check comes once it applies
        from design_checker import code_scope, each_part, egress
        held = item.get(egress.HELD_ITEM_KEY) if isinstance(item.get(egress.HELD_ITEM_KEY), dict) else {}
        return [{"kind": panel_data.MARK, "key": f"fact:{m}",
                 # a tick the host held back (egress._held_words): ticked, never "not stated" (GOD-223)
                 "words": egress.HELD_CARD.format(what=each_part._words({}, m), why=held[m]) if m in held else
                 f"{each_part._words({}, m)}: not stated for the project", "elements": [], "measure": m,
                 "field": code_scope.field_of(m)} for m in waiting]
    return [{"kind": panel_data.DECIDE, "key": f"reason:{iid}", "words": reason or "needs review", "elements": elements}]


def law_quote_sources(items: list[dict]) -> None:
    """Each quote of an inherited law's row with its source: the file, PDF page and lines its words are on, and the
    document's own address (`url`, its publisher's page, from the law's sources.yaml), from the rule's sources
    (each_part puts them in `detail.sources`, in the order egress quotes them). Only where the two lists match one
    for one (never a source put beside another's words); a quote that has them is left as it is."""
    docs = {}
    for i in items:
        d = i.get("detail") or {}
        srcs, quotes = d.get("sources"), d.get("quotes")
        if i.get("group") != LAW_GROUP or not isinstance(srcs, list) or not isinstance(quotes, list) \
                or len(srcs) != len(quotes) or not srcs:
            continue
        key = i.get("law_key")
        if key not in docs:
            folder = REPO / "regulations/jurisdictions" / str(key)
            docs[key] = {}
            # its own documents, then those of each law it cites (state.yaml `cites`), as its rules may quote them
            for top in [folder] + ([c for _, c in cited_folders(folder)] if key else []):
                path = top / "1_source_documents/sources.yaml"
                try:
                    found = {x["file"]: x for x in load(path)["documents"]} if key and path.exists() else {}
                except Exception:
                    found = {}
                docs[key] = found | docs[key]          # its own first: a name two laws share is never cited
        for q, s in zip(quotes, srcs):
            if not isinstance(q, dict) or not isinstance(s, dict) or "file" in q:
                continue
            entry = docs[key].get(s.get("file")) or {}
            q.update(file=s.get("file"), page=s.get("page"), lines=s.get("lines"),
                     document=entry.get("title"), url=entry.get("url"),
                     in_repo=entry.get("kept_outside_repo") is not True)


def grouped(items: list[dict]) -> list[dict]:
    """The panel's groups in order (empty ones left out); site items carry "Site · " in their group label.

    Each law a place inherits (egress) is grouped by design_checker/grouping.py (docs/decisions/
    2026-11-16_results_grouping.md): its own "Does not comply" right after zoning's, its "Needs review" (what the
    architect can act on) after zoning's, then its "Architect review: not read by Gordium yet", then its "Complies"
    (folded) after zoning's. Each of these groups has `lines` (a part's rules, or one cause Gordium can't read yet,
    each with its items) and `count` (what the headline counts). A law still waiting for rooms is one group titled
    by its law ("Egress (NY State Residential Code 2025)"), as before (#106)."""
    from design_checker import grouping
    law_quote_sources(items)                          # each law quote's file, page and lines (PR 5): words only
    for i in items:                                   # a law's own rows in review (no part's): their causes too
        if i.get("group") == LAW_GROUP and i.get("status") == REVIEW and not i.get("causes"):
            i["causes"] = law_causes(i)
    by = {"fails": [], "review": [], "complies": [], "use_details": [], "not_checked": [], "not_covered": []}
    laws = {}                                        # an inherited law's items, by law, in the order given
    for i in items:
        if i["group"] == LAW_GROUP:
            key = i.get("law_key") or "law"
            laws.setdefault(key, {"key": key, "title": i.get("law") or "Building code",
                                  "short": i.get("law_short") or i.get("law") or "Building code", "items": []}
                            )["items"].append(i)
            continue
        key = ("not_covered" if i["group"] == "not_covered" else "use_details" if i.get("use_detail") else
               "not_checked" if i["status"] == NOT_CHECKED else
               {FAILS: "fails", REVIEW: "review", COMPLIES: "complies"}[i["status"]])
        by[key].append(i["id"])
    zoning = [{"key": k, "title": t, "items": by[k]} for k, t in GROUPS if by[k]]
    by_id = {i["id"]: i for i in items}
    for g in zoning:                                  # "Fix these first": the rows to review, by their first cause
        if g["key"] == "review":
            g["causes"] = grouping.cause_cards([by_id[x] for x in g["items"]])
    after = {grouping.FAILS_T: "fails", grouping.REVIEW_T: "review", grouping.BY_HAND_T: "review",
             grouping.COMPLIES_T: "complies"}       # each law tier goes after this zoning group (or where it would be)
    place = {k: n for n, (k, _) in enumerate(GROUPS)}
    tail, placed = [], []
    for law in laws.values():
        mine = law["items"]
        if all(i.get("waiting") for i in mine):      # waiting for rooms: shown as it always was
            tail.append({"key": law["key"], "title": law["title"], "items": [i["id"] for i in mine]})
            continue
        lines = grouping.lines(mine)
        c = grouping.counts(mine)
        count = {grouping.FAILS_T: c["fails"], grouping.REVIEW_T: c["review"],
                 grouping.BY_HAND_T: len(lines[grouping.BY_HAND_T]),
                 # every item in it, under a heading that names what it holds when it holds not-applicable or met
                 # rows (grouping.tier_title): "Egress · Complies or not applicable · 9", never "Complies · 9" for 8
                 grouping.COMPLIES_T: c["complies"] + c["met"] + c["not_applicable"]}
        status = {i["id"]: i.get("status") for i in mine}
        for rank, t in enumerate(grouping.TIERS):
            if lines[t]:
                heading = grouping.tier_title(t, (status[x] for ln in lines[t] for x in ln["items"]))
                placed.append(((place[after[t]], rank), {
                    "key": f"{law['key']}:{t}", "title": f"{law['short']} · {heading}",
                    "items": [x for ln in lines[t] for x in ln["items"]], "lines": lines[t], "count": count[t],
                    "folded": t in grouping.FOLDED, "law": law["title"],
                    "name": law["short"],          # its heading without its result, while the list is out of date
                    **({"causes": grouping.cause_cards([by_id[x] for ln in lines[t] for x in ln["items"]])}
                       if t in (grouping.REVIEW_T, grouping.BY_HAND_T) else {})}))
    out = [((place[g["key"]], -1), g) for g in zoning] + placed       # zoning's group first, then the law's
    return [g for _, g in sorted(out, key=lambda x: x[0])] + tail


def existing_ground(facts: dict) -> bool:
    """Whether the grade points may be today's ground: stated so (grade_is existing), or plain spot grades with no kind
    stated (Revit's "Spot grades" with "Gordium: Spot grades are finished ground" blank: grade_label's "not stated as
    finished"), where the header offers "Set grade…"."""
    return facts.get("grade_is") == "existing" or (facts.get("grade_is") is None and facts.get("grade_from") == "spot")


def grade_label(facts: dict) -> str:
    """Where the grade comes from, in words: "4 finished spot grades you placed (your statement of the finished
    ground)", "6 spot grades (finished)", "terrain (finished)", "4 spot grades (not stated as finished)", "flat at
    elevation 0'-0"", or "not set". Ground is "finished" only where the host says so (grade_is finished, or Revit's
    Finished spot grades: measure.ground_not_finished's own rule), never by default (GOD-218: Revit's plain spot
    grades were labelled finished while height and stories waited on them). GOD-241: and never where the measuring
    itself doesn't take it as finished (ground_not_finished), so the line claims finished ground exactly when the
    measuring does."""
    kind = ("existing" if facts.get("grade_is") == "existing" else
            "finished" if facts.get("grade_is") == "finished" or facts.get("grade_from") == "finished_spots" else
            "not stated as finished")
    if facts.get("ground_assumed") == "flat":                 # the MVP's assumption, said wherever the grade is
        fall = facts.get("ground_fall")                       # a lookup found the ground: say plainly how it falls
        why = _measuring.flat_assumption_unsafe(facts)        # and that height and stories wait on it (the measuring's)
        if why:                                               # a fall only when it is one (not NaN, -1, or none)
            return (f"assumed flat, but the looked-up ground falls about {fall:g} ft across the lot: height and "
                    "stories need review" if why != _measuring.stop("flat_unknown") else
                    f"assumed flat (elevation {feet_inches(facts.get('grade_elevation') or 0)}), but the lot's ground "
                    "levels weren't read in full: height and stories need review")
        if fall:
            return f"assumed flat (the looked-up ground falls only about {fall:g} ft across the lot)"
        return f"assumed flat (elevation {feet_inches(facts.get('grade_elevation') or 0)})"   # the team's words
    points = facts.get("grade_points") or []
    if points:
        if facts.get("grade_from") == "finished_spots" and kind == "finished":
            # the architect's own statement of the finished ground, never something Gordium measured (Ben's call,
            # default chosen, GOD-218: placing finished spot grades declares the ground clicked the finished ground)
            n = len(points)
            return f"{n} finished spot grade{'' if n == 1 else 's'} you placed (your statement of the finished ground)"
        source = "terrain" if facts.get("grade_from") == "terrain" else f"{len(points)} spot grade{'' if len(points) == 1 else 's'}"
        if kind == "finished" and _measuring.ground_not_finished(facts):
            return f"{source} (not stated as finished)"
        return f"{source} ({kind})"
    if facts.get("ground_is_flat") and facts.get("grade_elevation") is not None:          # (flat: say which kind)
        # flat ground stated with its elevation is the architect's own grade plane (measure.ground_not_finished)
        return f"flat at elevation {feet_inches(facts['grade_elevation'])}" + (" (existing)" if kind == "existing" else "")
    if facts.get("grade_from") == "spot" and kind == "existing":
        # Revit's plain spot grades answered not finished: no heights sent (GOD-218), the ground still stated
        return "spot grades (existing)"
    return "not set"


def header(facts: dict, extras: dict, documents: dict, use_names: dict) -> dict:
    law = next((d for d in documents.values() if "chapter 325" in d.get("title", "").lower()), {})
    chart = next((d for d in documents.values() if "chart" in d.get("title", "").lower()), {})
    through = re.search(r"amendments through (Ord\. No\. [\w-]+(?: \([^)]*\))?)", " ".join(str(law.get("notes", "")).split()))
    # the ordinance and its date only ("Ord. No. 2026-02 (May 6, 2026)"): the sources' note on what it changed
    # ("PUDs only") read as if the code applied only to PUDs
    amended = re.sub(r"\s*\(([^;)]*)[^)]*\)", r" (\1)", through.group(1)) if through else ""
    code = "Ch. 325" + (f" as amended through {amended}" if through else "") + (
        " · District Regulations Chart, " + re.sub(r".*\((.*)\).*", r"\1", chart["title"]) if chart else "")
    use = facts.get("use") or ""
    lot = ("Lot lines: survey" if facts.get("lot_surveyed") else
           f"Lot lines: tax map, approximate (±{feet_inches(TOLERANCE)})")
    grade = ("Ground: " if facts.get("ground_assumed") == "flat" else "Grade: ") + grade_label(facts)
    actions = (["Pick survey lot lines…"] if not facts.get("lot_surveyed") else []) + (
        # today's ground (stated, or plain spot grades): the way to say the finished grade offered (GOD-122 review)
        ["Set grade…"] if grade_label(facts) == "not set" or existing_ground(facts) else [])
    # several buildings: which one the yards, height and stories are measured to, said, with a way to change it.
    # The checker's word decides it (its measuring asked for a pick), never a count made in Rhino (review round 1)
    main = ("Main building: not picked yet" if extras.get("waiting_main") else
            ASSUMED_MAIN if extras.get("main_assumed") else
            "Main building: " + extras["main_name"] if facts.get("main_building") and extras.get("main_name") else None)
    return {"place": " · ".join(p for p in [facts.get("address") or "", facts.get("zone") or "",
                                            use_names.get(use, use.replace("_", " "))] if p),
            "code": code, "lot": lot, "grade": grade, "actions": actions, "main": main,
            "sources": source_lines(extras.get("sources") or {}) + (
                [OVERLAYS_NONE_LINE.format(**extras["overlays_none_found"])]
                if (extras.get("overlays_none_found") or {}).get("cleared") else [])}


# Said where each site fact's source is said, when the overlays row is left out: what was asked, when, and how long ago
OVERLAYS_NONE_LINE = ("Overlays: none found · flood map and City maps looked up {age} ({date}): FEMA Zone X, minimal "
                      "flood hazard; the City's historic, gorge and zoning maps and parcel record · not confirmed")


SOURCE_NAMES = {"address": "Address", "zone": "Zoning district", "use": "Use", "lot": "Lot", "street": "Front lot line (on the street)",
                "corner_lot": "Corner lot", "ground_marked": "Marked as the ground", "starting_house": "Starting house",
                "ground": "Ground", "dwelling_units": "Dwelling units", "rooms_let_for_profit": "Rooms let for profit",
                "conversion": "Conversion of an existing building"}


def source_lines(sources: dict) -> list[str]:
    """Each site fact with where it came from, as the panel and the report show it: "Zoning district: R-1b ·
    entered by you · confirmed by you, 2026-10-20"; a box default left as it was, "Use: One-family dwelling,
    detached · suggested by Gordium · default, not changed by you". The checker never reads these: only the facts'
    values."""
    out = []
    for key, name in SOURCE_NAMES.items():
        s = sources.get(key)
        if not s or s.get("value") in (None, ""):
            continue
        who = (f"confirmed by {s['confirmed_by']}, {s.get('date')}" if s.get("confirmed_by") else
               rhino_logic.UNTOUCHED if key in rhino_logic.BOX_DEFAULTS and s.get("source") != rhino_logic.ENTERED
               else "not confirmed")
        out.append(f"{name}: {s['value']} · {s.get('source') or 'not known'} · {who}")
    return out


def notice(before: dict | None, items: list[dict]) -> tuple[dict, str | None]:
    """(statuses now, the notice): one line for the items that don't comply now and did at the last check
    ("Rear yard no longer complies · 20'-0" proposed · 22'-6" required · −2'-6" short", Delta in the panel's
    words), several merged ("2 items no
    longer comply: Rear yard; Lot coverage"). None on the first check or when nothing newly fails."""
    now = {i["id"]: i["status"] for i in items}
    if before is None:
        return now, None
    new = [i for i in items if i["status"] == FAILS and before.get(i["id"]) != FAILS]
    if not new:
        return now, None
    if len(new) == 1:
        i = new[0]
        detail = " · ".join(p for p in [f"{i['proposed']} proposed" if i["proposed"] not in ("", "—") else "",
                                         f"{i['required']} required" if i["required"] not in ("", "—") else "",
                                         i.get("delta") or ""] if p)
        return now, f"{i['name']} no longer complies" + (" · " + detail if detail else "")
    return now, f"{len(new)} items no longer comply: " + "; ".join(i["name"] for i in new)   # names hold commas
