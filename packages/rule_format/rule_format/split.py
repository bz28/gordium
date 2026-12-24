"""Split a code book's rulebook kept in one file into one file per chapter of the book (rulebook.RULE_FILES), the
same rulebook read whole: the same keys, the same rules, ids and order. Decided 2026-11-28:
docs/decisions/2026-11-28_rulebook_by_chapter.md.

    python -m rule_format split <rulebook>      # general.yaml -> general.yaml (its keys, rule_files) + general/*.yaml

Plain text work, never a YAML rewrite: each rule's lines are moved as they are (byte for byte, its comments with
it), so a split is a pure move a reviewer can see. Run again on the latest one-file rulebook (main's, say), it
writes the same files from it: the folder's old rule files are taken away first. It refuses, and writes nothing,
unless the rulebook read whole after the split equals the one-file rulebook exactly (keys, every rule, in order) and
every line of the one file but a chapter's own marker comment is in the new files.

Which file a rule goes in: the chapter its section is in, from its id (an ICC book numbers a section by its
chapter: 308.5 is Chapter 3's, 1004.7 Chapter 10's; "general.bc_table_1006_2_1_b" is Table 1006.2.1's), so a file
starts at the first rule of each chapter. A rule that sits among a later chapter's rules (drafted with them) stays
where it is, in that chapter's file, and the file's header names it: the order of the rules never changes.
"""

import re
import textwrap
import sys
from pathlib import Path

import yaml

from .rulebook import RULE_FILES, _StrictLoader, joined_rulebook, kept_in_files, read_jsonl, read_rulebook, utf8_console

SECTION = re.compile(r"\.bc_(?:table_)?(\d{3,4})(?:_|$)")      # general.bc_1004_7_outdoor_areas -> 1004
DECISION = "docs/decisions/2026-11-28_rulebook_by_chapter.md"


class SplitError(ValueError):
    pass


def chapter_of(rule_id: str) -> int:
    """The book chapter a rule's section is in, from its id: 308.5 -> 3, 1004.7 -> 10."""
    m = SECTION.search(rule_id)
    if not m:
        raise SplitError(f"{rule_id}: no section number in its id (general.bc_<section>_...), so no chapter")
    return int(m.group(1)[:-2])


def _chunks(lines: list[str]) -> tuple[list[str], list[tuple[list[str], list[str]]], list[str]]:
    """(the lines before `rules:`, [(comment lines just before a rule, the rule's own lines)], comment lines after
    the last rule). The rules list must be the file's last key, its items at the margin ("- id: ...")."""
    try:
        start = lines.index("rules:\n")
    except ValueError:
        raise SplitError("no `rules:` line at the margin") from None
    head, items, comments, current = lines[:start], [], [], None
    for line in lines[start + 1:]:
        if line.startswith("- "):
            current = (comments, [line])
            items.append(current)
            comments = []
        elif line.startswith("#"):
            comments.append(line)
        elif line.startswith(" ") and current is not None and not comments:
            current[1].append(line)
        elif not line.strip():
            (current[1] if current is not None and not comments else comments).append(line)
        else:
            raise SplitError(f"a line the split can't place (after `rules:`, a key at the margin?): {line.rstrip()!r}")
    return head, items, comments


def _titles(book: Path) -> dict[int, str]:
    """{chapter: its title} from the law folder's contents lists (2_extracted_text/*.contents.jsonl), if any."""
    for folder in book.parents:
        if (folder / "2_extracted_text").is_dir():
            out = {}
            for path in sorted((folder / "2_extracted_text").glob("*.contents.jsonl")):
                for row in read_jsonl(path):
                    if row.get("kind") == "chapter" and str(row.get("number", "")).isdigit():
                        out.setdefault(int(row["number"]), str(row.get("title") or "").strip())
            return out
    return {}


def split(book: Path) -> dict[Path, str]:
    """{file: its new text}: the rulebook file (its keys, rule_files) and one file per chapter. Raises SplitError."""
    book = Path(book)
    text = book.read_text(encoding="utf-8")
    whole = yaml.load(text, Loader=_StrictLoader)
    if kept_in_files(whole):
        raise SplitError(f"{book.name} is already kept in files (rule_files): split the one-file rulebook (restore "
                         "it first, e.g. git checkout origin/main -- <it>)")
    if not isinstance(whole, dict) or list(whole)[-1:] != ["rules"] or not whole["rules"]:
        raise SplitError(f"{book.name}: a mapping whose last key is a non-empty `rules`")
    lines = text.splitlines(keepends=True)
    if lines and not lines[-1].endswith("\n"):
        lines[-1] += "\n"
    head, items, tail = _chunks(lines)
    ids = [yaml.safe_load(rule[0][2:].strip()).get("id") if rule[0].startswith("- id:") else None for _, rule in items]
    if ids != [r.get("id") for r in whole["rules"]]:
        raise SplitError("each rule must start with its `- id:` line at the margin")
    titles = _titles(book)

    files: list[dict] = []                       # [{chapter, header, kept_here, body}]
    for (comments, rule), rid in zip(items, ids):
        ch = chapter_of(rid)
        kept = [c for c in comments if not re.match(r"# -{3,} ?end of ", c)]     # an end marker: the file ends there
        if not files or ch > files[-1]["chapter"]:
            header = []
            if kept and kept[0].startswith("# ---"):       # the chapter's own marker ("# ---- Chapter 4 (...) ----")
                header = [c.rstrip("\n") for c in kept if c.startswith("#")]
                header[0] = re.sub(r"^# -{3,} ?", "# ", header[0])
                header[-1] = re.sub(r" ?-{3,}$", "", header[-1])
                kept = [c for c in kept if not c.startswith("#")]
            files.append({"chapter": ch, "header": header, "kept_here": [], "body": []})
        elif ch < files[-1]["chapter"]:
            files[-1]["kept_here"].append(rid)
        files[-1]["body"] += kept + rule
    if any(line.strip() and not re.match(r"# -{3,} ?end of ", line) for line in tail):
        raise SplitError("comments after the last rule: the split can't place them")

    stem, out = book.stem, {}
    names = []
    for f in files:
        name = f"chapter_{f['chapter']:02d}.yaml"
        names.append(f"{stem}/{name}")
        title = titles.get(f["chapter"])
        named = f"Chapter {f['chapter']}" + (f" ({title.lower()})" if title else "") + ": its rules"
        said = ("Its rules" if f["header"] else named) + (", in the "
                f"rulebook's order. One of {book.name}'s rule_files (the rulebook is them, read in that order: "
                f"{DECISION}).")
        if f["kept_here"]:
            said += (" Kept here, among this chapter's rules where they were drafted, so the rulebook's order is "
                     "unchanged: " + ", ".join(f["kept_here"]) + ".")
        lines_out = f["header"] + textwrap.wrap(said, 117, initial_indent="# ", subsequent_indent="# ",
                                                break_on_hyphens=False)
        body = f["body"]
        while body and not body[-1].strip():
            body = body[:-1]
        out[book.parent / stem / name] = "\n".join(lines_out) + "\nrules:\n" + "".join(body)

    keys = [line for line in head if not line.startswith("#")]
    comments = [line for line in head if line.startswith("#")]
    index = "".join(comments)
    index += (f"# Its rules are kept in one file per chapter of the book, in {stem}/, read in the order rule_files\n"
              f"# lists them: one rulebook, the same ids and order ({DECISION}).\n"
              f"# Split from the one-file rulebook by `python -m rule_format split`.\n")
    index += "".join(keys) + f"{RULE_FILES}:\n" + "".join(f"- {n}\n" for n in names)
    out[book] = index
    _verify(book, whole, text, out)
    return out


def _verify(book: Path, whole: dict, text: str, out: dict[Path, str]) -> None:
    """The new files, read whole as the checker reads them, are the one-file rulebook exactly (keys, rules, order);
    and every line of it that isn't a comment is in them, as many times as it was in the one file."""
    from collections import Counter
    got = joined_rulebook(book, {p: t.encode("utf-8") for p, t in out.items()})
    if got != whole or list(got) != list(whole) or [r["id"] for r in got["rules"]] != [r["id"] for r in whole["rules"]]:
        raise SplitError("the split rulebook read whole differs from the one-file rulebook: nothing written")
    kept = Counter(line for p, t in out.items() if p != book for line in t.splitlines()
                   if not line.startswith("#") and line != "rules:")
    before = Counter(line for line in text.split("\nrules:\n", 1)[1].splitlines() if not line.startswith("#"))
    if before != kept:
        raise SplitError(f"the rule files' lines differ from the one file's: {list((before - kept) + (kept - before))[:3]}")


def write(book: Path) -> list[Path]:
    """Split `book` and write the files (the folder's old rule files taken away first); returns what was written."""
    book = Path(book)
    whole = yaml.load(book.read_text(encoding="utf-8"), Loader=_StrictLoader)
    out = split(book)
    folder = book.parent / book.stem
    if folder.is_dir():
        for old in folder.glob("*.yaml"):
            old.unlink()
    folder.mkdir(exist_ok=True)
    for path, t in out.items():
        path.write_bytes(t.encode("utf-8"))
    if joined_rulebook(book, read_rulebook(book)) != whole:      # read back from disk: the same rulebook
        raise SplitError("the files written read back differently: check the folder")
    return list(out)


def main(argv: list[str]) -> int:
    if len(argv) != 1:
        print("usage: python -m rule_format split <rulebook.yaml>")
        return 2
    try:
        written = write(Path(argv[0]))
    except SplitError as e:
        print(f"✗ {argv[0]}: {e}")
        return 1
    for p in written:
        print(f"✓ wrote {p}")
    return 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    utf8_console()
    sys.exit(main(sys.argv[1:]))
