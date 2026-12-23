"""Pull every line of text out of an ICC-published code book (layout: icc in sources.yaml), such as the 2025
Residential Code of New York State, with its page and position. The output has the same shape as extract.py's
(a header row, then one {"page", "line", "text", x0, top, x1, bottom} per line), so quotes are checked the same way.

What is different from extract.py: ICC books print a fraction as a small raised numerator, a full-size slash and a
small lowered denominator (9/16 inch). Read line by line, the denominator falls onto a line of its own ("... than 9/"
then "16"), and the numerator looks like a footnote marker ("[fn9]/"): a quote would then read "not greater than 9"
where the book says nine-sixteenths. So, before lines are formed, each such fraction is put back together on its
line: numerator, slash and denominator become one word "9/16". A fraction right after a whole number is written
with a space ("1 1/4": one and a quarter), so it can never read as "11/4". Any small raised character that is not
part of a fraction is a footnote marker, as in extract.py ("[fna]").

A page printed sideways (the Building Code's Table 2902.1, pp.659-662: most of its characters turned a quarter turn,
reading from the bottom of the page up) is read as if the page were turned to read it: its turned characters become
lines of their own, placed after the level lines above them (the stamped number, the running head) and before the
level lines below (the footer), each row keeping where it is on the page as printed and saying it was read turned
("turned": 90). On every other page turned characters are left out and counted, as before.

Plain code, no AI, no judgment: the same PDF always gives the same file.
"""

import math
from importlib.metadata import version
from pathlib import Path

import pdfplumber

from . import book_text
from .extract import MAX_TILT, POSITION, SUPERSCRIPT, _body_size, _level, footnote_marks, sha256

EXTRACTOR = (f"pdfplumber {version('pdfplumber')} + pdfminer.six {version('pdfminer.six')} "
             "(icc layout: dedupe_chars, level text only, stacked fractions joined, extract_text_lines, "
             "footnotes as [fnN]; a sideways page's text read turned)")
TOUCH = 0.8          # points: how close a numerator or denominator must sit to its slash
QUARTER = 90         # degrees: a sideways page's text reads from the bottom of the page up


def extract_icc(pdf_path: Path, pages: list[int] | None = None) -> list[dict]:
    """The header row, then one row per line of text, page by page, top to bottom. `pages`: only these pages
    (1-based), for a book whose brought-in sections are a small part of it; None reads every page. Each page's
    cached objects are dropped once it is read, so a 1,000-page book is read in little memory."""
    head, rows, counts = _read(pdf_path, pages)
    return [book_text.header(*head, counts, None if pages is None else list(pages)), *rows]


def read_book(pdf_path: Path) -> list[dict]:
    """Every page, as the code cache keeps it (book_text.py): extract_icc(pdf_path), with the extractor key and
    each page's counts in the header, so the header of any selection of pages can be made again."""
    head, rows, counts = _read(pdf_path, None)
    return [book_text.header(*head, counts, None) | {"extractor_key": book_text.extractor_key(),
                                                     "page_counts": {str(p): list(c) for p, c in counts.items()}},
            *rows]


def _read(pdf_path: Path, pages: list[int] | None) -> tuple[tuple, list[dict], dict[int, tuple[int, int]]]:
    """(file, sha256, page count, extractor), the rows of the pages read, and each page's (rotated characters
    skipped, fractions joined)."""
    rows, counts = [], {}
    with pdfplumber.open(pdf_path) as pdf:
        wanted = range(1, len(pdf.pages) + 1) if pages is None else pages
        for page_number in wanted:
            page = pdf.pages[page_number - 1]
            side = sideways(page.chars)
            rotated = sum(not _level(c) and not (side and _turned(c)) for c in page.chars)
            lines, body, joined = icc_page_lines(page)
            counts[page_number] = (rotated, joined)
            for n, line in enumerate(lines, 1):
                text, styles = line_text(line, line.get("body", body))
                rows.append({"page": page_number, "line": n, "text": text,
                             **{k: round(line[k], 1) for k in POSITION}, **{k: v for k, v in styles.items() if v},
                             **({"turned": QUARTER} if line.get("turned") else {})})
            page.close()
        n_pages = len(pdf.pages)
    return (pdf_path.name, sha256(pdf_path), n_pages, EXTRACTOR), rows, counts


def icc_page_lines(page) -> tuple[list[dict], float, int]:
    """A page's lines of level text, its normal text size, and how many stacked fractions were joined. On a sideways
    page (`sideways`) its turned text too, read turned (`turned_lines`), each such line carrying its own normal text
    size ("body") and "turned": True."""
    deduped = page.dedupe_chars()
    level = deduped.filter(lambda o: o.get("object_type") != "char" or _level(o))
    body = _body_size(level)
    chars = [dict(c) for c in level.chars]
    joined = join_fractions(chars, body)
    textmap = pdfplumber.utils.chars_to_textmap(chars, layout_bbox=page.bbox, layout_width=page.width,
                                                layout_height=page.height)
    lines = textmap.extract_text_lines(strip=True, return_chars=True)
    if not sideways(page.chars):
        return lines, body, joined
    turned, turned_joined = turned_lines([c for c in deduped.chars if _turned(c)], page.width, page.height,
                                         page.initial_doctop)
    return place_turned(lines, turned), body, joined + turned_joined


def _angle(char: dict) -> float:
    a, b = char["matrix"][:2]
    return math.degrees(math.atan2(b, a))


def _turned(char: dict) -> bool:
    """Is this character turned a quarter turn, reading from the bottom of the page up (within MAX_TILT)?"""
    return abs(_angle(char) - QUARTER) <= MAX_TILT


def sideways(chars) -> bool:
    """Is the page printed sideways: more than half of its characters turned a quarter turn (`_turned`)? A page
    with a few turned words (a label in a figure) is not: those are left out and counted, as on any page."""
    chars = list(chars)
    return bool(chars) and 2 * sum(map(_turned, chars)) > len(chars)


def turn(char: dict, width: float, height: float, doctop: float = 0.0) -> dict:
    """A turned character as it sits on the page turned a quarter turn clockwise, so that it reads left to right:
    the page's left edge becomes its top, and its bottom edge its left. Where it is on the page as printed is kept
    ("printed": x0, top, x1, bottom)."""
    x0, x1, top, bottom = height - char["bottom"], height - char["top"], char["x0"], char["x1"]
    # its font size: pdfplumber gives a turned character's size as its length along the line, so a narrow i or l
    # would read as a small raised footnote marker
    size = math.hypot(*char["matrix"][:2])
    return dict(char, x0=x0, x1=x1, top=top, bottom=bottom, y0=width - bottom, y1=width - top,
                doctop=doctop + top, width=x1 - x0, height=bottom - top, upright=True, size=size,
                matrix=(size, 0, 0, size, x0, width - bottom),
                printed=(char["x0"], char["top"], char["x1"], char["bottom"]))


def turned_lines(chars: list[dict], width: float, height: float, doctop: float = 0.0) -> tuple[list[dict], int]:
    """A sideways page's turned characters read as lines, the page turned to read them (`turn`): stacked fractions
    joined and footnote markers found against the turned text's own normal size, as on a level page. Each line
    keeps where it is on the page as printed (x0, top, x1, bottom: the box around its characters), its text size
    ("body") and "turned": True. Returns (lines, fractions joined)."""
    chars = [turn(c, width, height, doctop) for c in chars]
    if not chars:
        return [], 0
    sizes: dict[float, int] = {}
    for c in chars:
        sizes[round(c["size"], 1)] = sizes.get(round(c["size"], 1), 0) + 1
    body = max(sizes, key=lambda size: (sizes[size], size))
    joined = join_fractions(chars, body)
    textmap = pdfplumber.utils.chars_to_textmap(chars, layout_bbox=(0, 0, height, width), layout_width=height,
                                                layout_height=width)
    lines = textmap.extract_text_lines(strip=True, return_chars=True)
    for line in lines:
        boxes = [c["printed"] for c in line["chars"]]
        line.update(x0=min(b[0] for b in boxes), top=min(b[1] for b in boxes), x1=max(b[2] for b in boxes),
                    bottom=max(b[3] for b in boxes), body=body, turned=True)
    return lines, joined


def place_turned(level: list[dict], turned: list[dict]) -> list[dict]:
    """A sideways page's lines in reading order: the level lines above the turned text (the stamped number, the
    running head), then the turned lines, then the level lines below it (the footer)."""
    if not turned:
        return level
    start = min(line["top"] for line in turned)
    above = [line for line in level if line["bottom"] <= start]
    return above + turned + [line for line in level if line["bottom"] > start]


def line_text(line: dict, body: float) -> tuple[str, dict[str, list[list[int]]]]:
    """A line's text, with each footnote marker sealed ("[fna]", as extract.py does) and a space put before a
    fraction that follows a whole number ("1 1/4"); and where the text is in italics and in bold, as [start, end]
    offsets into it ({"italic": [...], "bold": [...]}). The book prints its defined terms in italics (R201.1), so the
    italics say which definitions a section uses; it prints each section's number and title, and each defined term
    where it is defined, in bold, so the bold says where a section or a definition starts."""
    out, in_run, i = [], False, 0
    slanted: list[bool] = []                     # one per character of `out`
    heavy: list[bool] = []
    chars = line["chars"]
    for t, mark in zip(line["text"], footnote_marks(line, body)):
        if mark != in_run:  # a space is never marked, so a run always closes before it
            out.append("[fn" if mark else "]")
            slanted += [False] * len(out[-1])          # one entry per character, so the offsets are the text's
            heavy += [False] * len(out[-1])
            in_run = mark
        if t != " ":
            if chars[i].get("after_number") and out and out[-1] != " ":
                out.append(" ")
                slanted.append(False)
                heavy.append(False)
            slanted.append(_italic(chars[i]))
            heavy.append(_bold(chars[i]))
            i += 1
        else:                                    # a space inside a run of italic words is italic too
            slanted.append(None)
            heavy.append(None)
        out.append(t)
    if in_run:
        out.append("]")
        slanted.append(False)
        heavy.append(False)
    return "".join(out), {"italic": _runs(slanted), "bold": _runs(heavy)}


def _italic(char: dict) -> bool:
    name = char.get("fontname", "").split("+")[-1]
    return "-It" in name or "Italic" in name or "Oblique" in name


def _bold(char: dict) -> bool:
    return "Bold" in char.get("fontname", "").split("+")[-1]


def _runs(slanted: list) -> list[list[int]]:
    """[start, end] (end exclusive) of each run of italic characters; a space joins two italic words."""
    runs, start = [], None
    for k, v in enumerate(slanted + [False]):
        if v is None:
            following = next((w for w in slanted[k + 1:] if w is not None), False)
            v = start is not None and following
        if v and start is None:
            start = k
        elif not v and start is not None:
            runs.append([start, k])
            start = None
    return runs


def join_fractions(chars: list[dict], body: float) -> int:
    """Put each stacked fraction back on its line, in place: a full-size "/" with small digits touching it on
    the left, raised (the numerator), and small digits touching it on the right, lowered (the denominator).
    The digits take the slash's height and size, so they read as one word with it; a fraction right after a
    digit gets a space before it ("1 1/4"). Returns how many fractions were joined."""
    small = lambda c: c["size"] < SUPERSCRIPT * body and c["text"].isdigit()
    joined = 0
    for slash in chars:
        if slash["text"] != "/" or slash["size"] < SUPERSCRIPT * body:
            continue
        numerator = _run(chars, slash, small, left=True)
        denominator = _run(chars, slash, small, left=False)
        if not numerator or not denominator:
            continue
        if not (all(chars[i]["bottom"] < slash["bottom"] - 1 for i in numerator)
                and all(chars[i]["bottom"] > slash["bottom"] for i in denominator)):
            continue
        for i in numerator + denominator:
            chars[i].update(top=slash["top"], bottom=slash["bottom"], size=slash["size"],
                            y0=slash["y0"], y1=slash["y1"], doctop=slash["doctop"])
        before = [c for c in chars if c is not slash and abs(c["top"] - slash["top"]) < 1
                  and c["size"] >= SUPERSCRIPT * body and abs(c["x1"] - chars[numerator[0]]["x0"]) <= TOUCH]
        if before and before[0]["text"].isdigit():
            chars[numerator[0]]["after_number"] = True     # written "1 1/4", never "11/4"
        joined += 1
    return joined


def _run(chars: list[dict], slash: dict, small, left: bool) -> list[int]:
    """The small digits touching `slash` on one side, in reading order: indexes into `chars`."""
    run, edge = [], slash["x0"] if left else slash["x1"]
    while True:
        near = [i for i, c in enumerate(chars) if small(c) and i not in run
                and abs((c["x1"] if left else c["x0"]) - edge) <= TOUCH
                and abs(c["top"] - slash["top"]) < slash["size"]]
        if not near:
            break
        i = near[0]
        run.append(i)
        edge = chars[i]["x0"] if left else chars[i]["x1"]
    return run[::-1] if left else run
