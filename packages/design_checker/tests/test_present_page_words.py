"""A citation link's search words (present.link) read each page's lines through present._page_words: worked out once
per page of a file's content, where each link scanned every line of the document and split its page's lines again.
The same words as that scan, on every page every district's rules cite; kept by the file's content (never stale);
and handed out as copies (a caller can't change the next link's)."""

import shutil

import pytest

from design_checker import present
from rule_format.rulebook import REPO, load, rulebook_paths, rules_folder

CITY = REPO / "regulations/jurisdictions/new_york/ithaca_city"


def _scanned(j, file, page):
    """The old way: every line of the document scanned, this page's split."""
    return [present._searchable(t) for (pg, _), t in present._page_lines(j, file).items() if pg == page]


def _cited():
    """(file, page) of every source every district's rules cite, in a stable order."""
    found = set()
    for path in rulebook_paths(rules_folder(CITY)):
        for rule in load(path).get("rules") or []:
            for s in rule.get("sources") or []:
                if isinstance(s, dict) and s.get("file") and s.get("page") is not None:
                    found.add((s["file"], s["page"]))
    return sorted(found, key=str)


def test_every_cited_page_has_the_words_the_whole_document_scan_gives():
    cited = _cited()
    assert len(cited) > 20
    for file, page in cited:
        assert present._page_words(CITY, file, page) == _scanned(CITY, file, page), (file, page)
        assert present._page_words(CITY, file, page) == _scanned(CITY, file, page), (file, page)   # and kept


def test_the_words_handed_out_are_copies():
    file, page = _cited()[0]
    got = present._page_words(CITY, file, page)
    assert got and got[0]
    got[0].append("changed")
    got.append(["changed"])
    assert present._page_words(CITY, file, page) == _scanned(CITY, file, page)


def test_a_changed_file_gives_its_new_words(tmp_path):
    """Kept by the file's content (its SHA-256), as the lines are: a re-extraction's new text is read, never the old."""
    file, page = _cited()[0]
    j = tmp_path / "place"
    (j / "2_extracted_text").mkdir(parents=True)
    from pathlib import Path
    name = Path(file).stem + ".jsonl"
    shutil.copy(CITY / "2_extracted_text" / name, j / "2_extracted_text" / name)
    before = present._page_words(j, file, page)
    assert before == _scanned(j, file, page)
    rows = (j / "2_extracted_text" / name).read_text(encoding="utf-8").splitlines()
    import json
    edited = []
    for line in rows:
        r = json.loads(line)
        if r.get("page") == page and "line" in r:
            r["text"] = "Edited words of this line"
        edited.append(json.dumps(r))
    (j / "2_extracted_text" / name).write_text("\n".join(edited) + "\n", encoding="utf-8")
    after = present._page_words(j, file, page)
    assert after == _scanned(j, file, page) and after != before
    assert all(w == ["Edited", "words", "of", "this", "line"] for w in after)


@pytest.mark.parametrize("missing", ["no such file.pdf"])
def test_a_file_with_no_text_has_no_words(missing):
    assert present._page_words(CITY, missing, 1) == [] == _scanned(CITY, missing, 1)


@pytest.mark.parametrize("page", [[1], {"p": 1}, None, "1", 1.0])
def test_a_page_of_any_kind_gives_what_the_whole_document_scan_gives_and_a_link_never_fails(page):
    """A page no key can be (a list, a dict) is scanned as before, not refused; any other kind is looked up as the
    scan's == would match it (1.0 is page 1)."""
    file, _ = _cited()[0]
    assert present._page_words(CITY, file, page) == _scanned(CITY, file, page)
    present.link({"file": file, "page": page, "quote": "x"}, CITY, {})
