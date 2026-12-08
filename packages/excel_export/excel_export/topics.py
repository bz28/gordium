"""What the workbook calls a code book's lines: each line by its topic, each book by its own name, as the Revit pane
names them. Words only: nothing here reads or changes a status.

A state law's results were once all about egress, so its results heading (state.yaml `results_title`, "Egress (NY
State Building Code 2025)") and its short name ("Egress") named every one of its lines. The law now holds smoke alarms,
sprinklers, interior finishes, rated walls and the rest (live eval of four client models, 2026-12-08: 1,833 of 2,086
Check-tab rows read "Egress · Needs review"). So the workbook names, as the pane does:

- a line's topic by its check set (the row's `check_set`, named in the view's catalog `check_sets`: rule_format/
  check_sets.yaml; the pane's topic headings, Gordium.Revit.Reading/CheckSets.cs);
- a line of no topic (a law's own line: the interior drawing, which code governs) and a book by the book's title as the
  pane's code menu names it (the view's `code_books`: "2025 Building Code of New York State (BCNYS)", CodeBookRun);
- a line about the building as a whole by its rule alone, never with the law's short name in front ("Smoke alarms in
  each sleeping room (R314.3)", not "Egress · Smoke alarms …").

Where the view doesn't say (an older answer), the law's own words stand."""

from __future__ import annotations

SEP = " · "


def set_names(view: dict) -> dict:
    """{check set key: its name} from the view's catalog; {} where there is none or it can't be read."""
    sets = (view or {}).get("check_sets")
    sets = sets.get("sets") if isinstance(sets, dict) else None
    return {s["key"]: s["name"].strip() for s in sets if isinstance(s, dict) and isinstance(s.get("key"), str)
            and isinstance(s.get("name"), str) and s["name"].strip()} if isinstance(sets, list) else {}


def book_titles(view: dict) -> dict:
    """{law key: its book's title} from the view's code_books; {} where there are none."""
    books = (view or {}).get("code_books")
    return {b["key"]: b["title"].strip() for b in books if isinstance(b, dict) and isinstance(b.get("key"), str)
            and isinstance(b.get("title"), str) and b["title"].strip()} if isinstance(books, list) else {}


def topic(item: dict, sets: dict, books: dict) -> str | None:
    """A law's line's topic: its check set's name, else its book's title, else None (the caller keeps its own words)."""
    return _get(sets, item.get("check_set")) or _get(books, item.get("law_key"))


def book(item_or_section_key: str | None, books: dict, fallback: str) -> str:
    """A law's book by its title (the pane's), else `fallback` (the law's own heading)."""
    return _get(books, item_or_section_key) or fallback


def _get(names: dict, key) -> str | None:
    """names[key] for a key that is words; None for anything else (a key of an odd shape never stops the report)."""
    return names.get(key) if isinstance(key, str) else None


def item_name(item: dict) -> str:
    """A law's line's name without the law's short name in front ("Egress · Smoke alarms …" is "Smoke alarms …"): a
    rule about the building as a whole is named by its rule. Any other name as it is: a part's line (it carries its
    `element`, each_part) keeps its part's name, even a room the architect named "Egress"."""
    name = str(item.get("name") or "")
    short = item.get("law_short")
    if item.get("element"):
        return name
    if isinstance(short, str) and short and name.startswith(short + SEP) and len(name) > len(short + SEP):
        return name[len(short + SEP):]
    return name
