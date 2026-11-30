"""Which check set each rule is in: a topic an architect recognises (zoning, travel distance, stairs and doors...),
grouped into phase presets, so the results pane can show what matters in the phase a project is in
(docs/decisions/2026-11-29_check_sets.md). Plain code, no AI, words and data only: a set never reads or changes a
status, a verdict or a figure, and never decides what the checker runs.

A rule's set is worked out from where it is in its book, by the small reviewed mapping in check_sets.yaml (its header
says the order: a place's rule is zoning; a state law's rule by its own exception, else the longest section entry
its section is in, else its chapter's, else the book's `whole`). Never typed on the rule: the rule files stay as
they are, and a new rule in a mapped chapter gets its set with no edit.

    set_of(rule, place=False, where=Locator.for_folder(folder))   -> "stairs_ramps_and_doors", or None
    problems()                                                    -> what `python -m rule_format` refuses

The section is the piece the rule's first quote begins in, the same reading as the "By code" view
(design_checker/contents.py `in_code`: the first piece, in the sections file's order, whose lines hold the quote's
first line on its page), so a row's set and the chapter the pane files it under agree."""

import re
from pathlib import Path

from .labels import load_pieces
from .rulebook import REPO, jurisdictions, load, rulebook_paths, rules_folder, state_folders

SETS_FILE = Path(__file__).with_name("check_sets.yaml")
KEY = re.compile(r"[a-z][a-z0-9_]*")
FILE_KEYS = {"sets", "presets", "places", "books"}
SET_KEYS = {"key", "name", "covers"}
PRESET_KEYS = {"key", "name", "sets"}
BOOK_KEYS = {"chapters", "sections", "rules", "whole"}
MAX_SETS = 15        # the design's limit ("under about 15"): more and the picker stops being a glance


def mapping(path: Path = SETS_FILE) -> dict:
    """check_sets.yaml, read with the strict loader (a key given twice is refused). A fresh copy every call."""
    return load(path)


def set_names(data: dict | None = None) -> dict[str, str]:
    """{set key: its name}, in the pane's order."""
    data = mapping() if data is None else data
    return {s["key"]: s["name"] for s in data.get("sets") or []}


def presets(data: dict | None = None) -> list[dict]:
    """The phase presets, each {key, name, sets}, in order ("All", every set, is not listed: it is every set)."""
    data = mapping() if data is None else data
    return [dict(p) for p in data.get("presets") or []]


def catalog(data: dict | None = None) -> dict:
    """What the pane needs to list them: {"sets": [{key, name, covers}], "presets": [{key, name, sets}]}, in order."""
    data = mapping() if data is None else data
    return {"sets": [{"key": s["key"], "name": s["name"], "covers": " ".join(str(s["covers"]).split())}
                     for s in data.get("sets") or []],
            "presets": presets(data)}


# ---- where a rule is in its book --------------------------------------------------------------------------------

def section_of(piece_id) -> str | None:
    """A piece's section number for placing it: "1006.2.1" as written; "Table 716.1(2)" -> "716.1" (a table is in
    the section it is numbered by; "(2)" is which of its tables, not a subsection); "202:floor_area_gross" -> "202" (a
    definition is in its section). None for no piece."""
    if not isinstance(piece_id, str) or not piece_id.strip():
        return None
    head = piece_id.split(":")[0].strip()
    head = head[len("Table "):] if head.startswith("Table ") else head
    head = re.sub(r"\([^)]*\)", "", head).strip()
    return head or None


def chapter_of(section) -> str | None:
    """The chapter a section number is in: an ICC section's number without its last two digits ("1010.2" -> "10",
    "407.4" -> "4"), the Residential Code's keeping its R ("R318.7" -> "R3"), an appendix's letters alone ("BF103.2"
    -> "BF"), and an NFPA section's first number ("16.2.5" -> "16": its chapters are numbered, its sections dotted).
    None for anything else."""
    if not isinstance(section, str):
        return None
    m = re.fullmatch(r"([A-Z]*)(\d+)", section.split(".")[0])
    if m is None:
        return None
    letters, digits = m.groups()
    if letters and letters != "R":
        return letters
    return letters + (str(int(digits) // 100) if len(digits) >= 3 else str(int(digits)))


_KEPT: dict = {}           # folder -> (its sections files' sizes and times, its Locator): Locator.kept


def _in(section: str, prefix: str) -> bool:
    return section == prefix or section.startswith(prefix + ".")


class Locator:
    """Which piece of which document a quote's first line is in, for one law folder's documents (their sections
    files, 2_extracted_text/<doc>.sections.jsonl)."""

    def __init__(self, pieces: dict[str, dict[str, dict]]):
        self.at: dict[tuple, list[tuple]] = {}            # (file, page) -> [(first, last, piece id)], file order
        for file, by_id in pieces.items():
            for pid, piece in by_id.items():
                for line in piece.get("lines") or []:
                    if isinstance(line, (list, tuple)) and len(line) == 3:
                        page, first, last = line
                        self.at.setdefault((file, page), []).append((first, last, pid))

    @classmethod
    def for_folder(cls, folder) -> "Locator":
        pieces = {}
        for path in sorted((Path(folder) / "2_extracted_text").glob("*.sections.jsonl")):
            header, by_id = load_pieces(path)
            pieces[header.get("file")] = by_id
        return cls(pieces)

    @classmethod
    def kept(cls, folder) -> "Locator":
        """for_folder, kept until one of the folder's sections files changes (a long-running worker checks on every
        edit; the files change only when cut again). Never changed by a caller."""
        paths = sorted((Path(folder) / "2_extracted_text").glob("*.sections.jsonl"))
        mark = tuple((str(p), p.stat().st_size, p.stat().st_mtime_ns) for p in paths)
        key = str(Path(folder).resolve())
        if key not in _KEPT or _KEPT[key][0] != mark:
            _KEPT[key] = (mark, cls.for_folder(folder))
        return _KEPT[key][1]

    def piece(self, file, page, line) -> str | None:
        for first, last, pid in self.at.get((file, page), []):
            if isinstance(line, int) and first <= line <= last:
                return pid
        return None


def where(rule: dict, locator: Locator) -> tuple[str | None, str | None, str | None]:
    """(document, section, chapter) of a rule's first quote: the first source with a file. Each None when not known
    (no source, no lines, a line in no piece)."""
    sources = [s for s in (rule.get("sources") or []) if isinstance(s, dict) and s.get("file")]
    if not sources:
        return None, None, None
    first = sources[0]
    lines = first.get("lines") if isinstance(first.get("lines"), list) else []
    piece = locator.piece(first.get("file"), first.get("page"), lines[0]) if lines else None
    section = section_of(piece)
    return first.get("file"), section, chapter_of(section)


def _first_cited(rule: dict) -> str | None:
    """The law (state law folder) a rule's first quote cites, or None where its first quote is its own law's."""
    sources = [s for s in (rule.get("sources") or []) if isinstance(s, dict) and s.get("file")]
    return sources[0].get("law") if sources and isinstance(sources[0].get("law"), str) else None


def unplaced(shown: str, rule: dict, file, section, chapter) -> str:
    """Why a rule is in no check set, naming the fix that can place it. A first quote of a law it cites places it
    nowhere, as the By code view does (decision 5 of docs/decisions/2026-11-29_cross_law_citation.md): no chapter or
    section of check_sets.yaml can place it, so the words say to put a quote of its own law first."""
    cited = _first_cited(rule)
    if cited:
        return (f"{shown}: {rule.get('id')}: no check set: its first quote is of a law it cites ({cited}, {file}), "
                f"which places it nowhere (decision 5 of docs/decisions/2026-11-29_cross_law_citation.md): put a "
                f"quote of its own law first")
    return (f"{shown}: {rule.get('id')}: no check set (its first quote is in {file or 'no document'}, section "
            f"{section or 'not found'}, chapter {chapter or 'not known'}): place its chapter or section in "
            f"rule_format/check_sets.yaml")


def _placed(rule_id, file, section, chapter, data: dict) -> tuple[str | None, str]:
    """(set, how it was placed: "rule", "section <n>", "chapter <n>", "whole" or "") from a book's entry."""
    book = (data.get("books") or {}).get(file)
    if not isinstance(book, dict):
        return None, ""
    exceptions = book.get("rules") or {}
    if rule_id in exceptions:
        return exceptions[rule_id], "rule"
    if section:
        matches = [p for p in (book.get("sections") or {}) if _in(section, str(p))]
        if matches:
            best = max(matches, key=len)
            return book["sections"][best], f"section {best}"
    if chapter and chapter in (book.get("chapters") or {}):
        return book["chapters"][chapter], f"chapter {chapter}"
    if book.get("whole"):
        return book["whole"], "whole"
    return None, ""


def set_of(rule: dict, place: bool, locator: Locator | None = None, data: dict | None = None) -> str | None:
    """The check set of one rule: a place's rule (`place`: from its 5_zoning_rules/) is the mapping's `places`; a
    state law's by where its first quote is (`locator`, that folder's documents). None when nothing places it,
    which validation refuses."""
    data = mapping() if data is None else data
    if place:
        return data.get("places")
    if locator is None or not isinstance(rule, dict):
        return None
    file, section, chapter = where(rule, locator)
    return _placed(rule.get("id"), file, section, chapter, data)[0]


# ---- what validation refuses ------------------------------------------------------------------------------------

def mapping_problems(data, documents: set[str] | None = None) -> list[str]:
    """Everything wrong with check_sets.yaml on its own: its shape, every set named once with a name, at most
    MAX_SETS, every set in exactly one preset, every placement naming a known set, every book a document some
    sources.yaml lists (`documents`; not checked when None)."""
    if not isinstance(data, dict):
        return ["must be a mapping with sets, presets, places and books"]
    p = [f"unknown key {k!r}" for k in sorted(set(data) - FILE_KEYS)]
    p += [f"missing {k!r}" for k in sorted(FILE_KEYS - set(data))]
    sets = data.get("sets") if isinstance(data.get("sets"), list) else []
    if not sets:
        p.append("sets: must be a non-empty list")
    keys = []
    for i, s in enumerate(sets):
        if not isinstance(s, dict) or set(s) != SET_KEYS:
            p.append(f"sets[{i}]: must have exactly key, name and covers")
            continue
        if not (isinstance(s["key"], str) and KEY.fullmatch(s["key"])):
            p.append(f"sets[{i}]: key {s['key']!r} must be lowercase with underscores")
            continue
        for k in ("name", "covers"):
            if not (isinstance(s[k], str) and s[k].strip()):
                p.append(f"sets[{i}]: {k} must be words")
        keys.append(s["key"])
    known = set(keys)
    p += [f"sets: {k!r} is listed more than once" for k in sorted(known) if keys.count(k) > 1]
    if len(known) > MAX_SETS:
        p.append(f"sets: {len(known)} sets, more than {MAX_SETS}: merge some (the picker must read at a glance)")
    in_presets: list[str] = []
    preset_keys = []
    for i, pr in enumerate(data.get("presets") if isinstance(data.get("presets"), list) else []):
        if not isinstance(pr, dict) or set(pr) != PRESET_KEYS:
            p.append(f"presets[{i}]: must have exactly key, name and sets")
            continue
        if not (isinstance(pr["key"], str) and KEY.fullmatch(pr["key"])):
            p.append(f"presets[{i}]: key {pr['key']!r} must be lowercase with underscores")
        else:
            preset_keys.append(pr["key"])
        if not (isinstance(pr["name"], str) and pr["name"].strip()):
            p.append(f"presets[{i}]: name must be words")
        if not isinstance(pr["sets"], list) or not pr["sets"]:
            p.append(f"presets[{i}]: sets must be a non-empty list")
            continue
        p += [f"presets[{i}]: unknown set {k!r}" for k in pr["sets"] if not _is(k, known)]
        in_presets += [k for k in pr["sets"] if _is(k, known)]
    if not isinstance(data.get("presets"), list) or not preset_keys:
        p.append("presets: must be a non-empty list")
    p += [f"presets: {k!r} is listed more than once" for k in sorted(set(preset_keys)) if preset_keys.count(k) > 1]
    p += [f"set {k!r} is in {in_presets.count(k)} presets: each set is in exactly one" for k in keys
          if in_presets.count(k) != 1]
    if not _is(data.get("places"), known):
        p.append(f"places: {data.get('places')!r} is not a set")
    books = data.get("books") if isinstance(data.get("books"), dict) else None
    if books is None:
        p.append("books: must be a mapping of document -> its placements")
        books = {}
    for file, book in books.items():
        if documents is not None and file not in documents:
            p.append(f"books: {file!r} is not a document any sources.yaml lists")
        if not isinstance(book, dict) or not book or set(book) - BOOK_KEYS:
            p.append(f"books.{file}: must have only chapters, sections, rules and whole")
            continue
        if "whole" in book and not _is(book["whole"], known):
            p.append(f"books.{file}.whole: {book['whole']!r} is not a set")
        for part in ("chapters", "sections", "rules"):
            entries = book.get(part, {})
            if not isinstance(entries, dict):
                p.append(f"books.{file}.{part}: must be a mapping")
                continue
            for k, v in entries.items():
                if not isinstance(k, str):
                    p.append(f"books.{file}.{part}: {k!r} must be quoted text")
                if not _is(v, known):
                    p.append(f"books.{file}.{part}.{k}: {v!r} is not a set")
    return p


def _is(value, known: set) -> bool:
    """Whether a value is one of the known set keys: text first (a list or a mapping where a key belongs is a
    problem to report, never an error that stops the validator)."""
    return isinstance(value, str) and value in known


def _documents(repo: Path) -> set[str]:
    out = set()
    for folder in jurisdictions(repo) + state_folders(repo):
        sources = folder / "1_source_documents" / "sources.yaml"
        if sources.is_file():
            for entry in (load(sources) or {}).get("documents") or []:
                if isinstance(entry, dict) and entry.get("file"):
                    out.add(entry["file"])
    return out


def placements(repo: Path = REPO, data: dict | None = None) -> tuple[list[dict], list[str]]:
    """Every rule of every law folder's rulebooks, placed: ([{folder, id, file, section, chapter, set, how}],
    problems). A rule no placement reaches is a problem naming its book, section and chapter."""
    data = mapping() if data is None else data
    rows, problems = [], []
    places = set(jurisdictions(repo))
    for folder in jurisdictions(repo) + state_folders(repo):
        shown = folder.relative_to(Path(repo) / "regulations/jurisdictions").as_posix()
        try:
            locator = None if folder in places else Locator.for_folder(folder)
            for path in rulebook_paths(rules_folder(folder)):
                book = load(path)
                for rule in (book.get("rules") or []) if isinstance(book, dict) else []:
                    if not isinstance(rule, dict):
                        continue
                    if folder in places:
                        file = section = chapter = None
                        got, how = data.get("places"), "place"
                    else:
                        file, section, chapter = where(rule, locator)
                        got, how = _placed(rule.get("id"), file, section, chapter, data)
                    rows.append({"folder": shown, "id": rule.get("id"), "file": file, "section": section,
                                 "chapter": chapter, "set": got, "how": how})
                    if got is None:
                        problems.append(unplaced(shown, rule, file, section, chapter))
        except Exception as e:  # reported, never raised: one broken folder mustn't hide the rest
            problems.append(f"{shown}: check sets not worked out ({type(e).__name__}: {e})")
    return rows, problems


def problems(repo: Path = REPO, path: Path = SETS_FILE) -> tuple[list[str], list[dict]]:
    """What `python -m rule_format` refuses about check sets: the mapping's own problems, every rule placed, and
    every rule exception live (it names a rule of that book, and gives a set other than what the rule would get
    without it: an exception that changes nothing is noise someone will misread). (problems, placements)."""
    try:
        data = mapping(path)
    except Exception as e:  # reported, never raised
        return [f"can't read {path.name} ({type(e).__name__}: {e})"], []
    try:
        found = mapping_problems(data, _documents(repo))
    except Exception as e:  # reported, never raised
        found = [f"{path.name} not checked ({type(e).__name__}: {e})"]
    if found:
        return found, []
    rows, placed = placements(repo, data)
    found += placed
    by_book: dict[tuple, dict] = {(r["file"], r["id"]): r for r in rows if r["file"]}
    for file, book in (data.get("books") or {}).items():
        for rid, given in (book.get("rules") or {}).items():
            row = by_book.get((file, rid))
            if row is None:
                found.append(f"books.{file}.rules: {rid!r} is not a rule whose first quote is in {file}")
                continue
            without = _placed(None, row["file"], row["section"], row["chapter"], data)[0]
            if without == given:
                found.append(f"books.{file}.rules: {rid!r} would be in {given!r} anyway: take the exception out")
    return found, rows


def counts(rows: list[dict], data: dict | None = None) -> list[tuple[str, str, dict[str, int]]]:
    """[(set key, its name, {law folder: rules in it})], in the pane's order: the table `python -m rule_format
    sets` prints."""
    data = mapping() if data is None else data
    out = []
    for key, name in set_names(data).items():
        by: dict[str, int] = {}
        for r in rows:
            if r["set"] == key:
                by[r["folder"]] = by.get(r["folder"], 0) + 1
        out.append((key, name, by))
    return out


def main(argv: list[str]) -> int:
    """`python -m rule_format sets`: each set, its preset, and how many rules of each law folder are in it."""
    found, rows = problems(REPO, SETS_FILE)
    if not rows:                                  # the mapping itself can't be read: its problems, no table
        for problem in found:
            print(f"✗ {problem}")
        return 1
    data = mapping(SETS_FILE)
    preset_of = {k: p["name"] for p in presets(data) for k in p["sets"]}
    folders = sorted({r["folder"] for r in rows})
    print("| Set | Preset | " + " | ".join(folders) + " | All |")
    print("|---|---|" + "---|" * (len(folders) + 1))
    for key, name, by in counts(rows, data):
        print(f"| {name} | {preset_of.get(key, '')} | " + " | ".join(str(by.get(f, 0)) for f in folders)
              + f" | {sum(by.values())} |")
    print(f"| All | | " + " | ".join(str(sum(r['folder'] == f for r in rows)) for f in folders) + f" | {len(rows)} |")
    for problem in found:
        print(f"✗ {problem}")
    return 1 if found else 0
