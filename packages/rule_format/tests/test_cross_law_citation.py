"""Cross-law citation (docs/decisions/2026-11-29_cross_law_citation.md): a state law's rules may quote another state
law folder's book where its state.yaml `cites` names that folder. The quote names the law it comes from (`law`), is
checked word for word against that law's text, must sit in a piece that law brought in and read a second time, and
its numbers come from that law's second reading. A cites list that can't be used is a problem said in words.

Made-up laws in a temporary folder for each rule of the check; New York's Existing Building Code, which cites the
Building Code, for the real thing (published.py's tests freeze it: an edited Building Code file makes it stale)."""

import hashlib
import json
from pathlib import Path

import pytest
import yaml

from document_extraction.book_text import as_printed, file_name, header
from document_extraction.icc_sections import text_fingerprint
from rule_format import code_numbers, state_law
from rule_format.rulebook import (CODE_CACHE_ENV, REPO, STATE_SETTINGS, Context, _source_problems, approval_hash,
                                  cited_folders, read_jsonl)

NY = REPO / "regulations/jurisdictions/new_york"
EBC, BC = NY / "new_york_state_existing_building", NY / "new_york_state_building"
BC_KEY, BC_BOOK = "new_york/new_york_state_building", "gov.ny.building.2025.pdf"
CITED, CITING = "test_state/cited_law", "test_state/citing_law"
PAGES = {1: ["R1.1 Riser height. The riser height shall be not more than 8 1/4 inches"],
         2: ["R1.2 Elsewhere. The tread depth shall be not less than 10 inches"]}


def _book(root: Path, cache: Path, key: str, name: str, pages: dict, read_twice: set, cites=None, sha_text=b""):
    """A made-up state law folder at root/key whose one book, `name`, is kept outside the repo (its text in the cache):
    each page one piece (R1.1, R1.2), the pieces in `read_twice` read a second time."""
    pdf = b"%PDF-1.4 " + name.encode() + sha_text
    sha = hashlib.sha256(pdf).hexdigest()
    j = root / key
    (j / "1_source_documents").mkdir(parents=True)
    (j / "2_extracted_text").mkdir()
    settings = {"name": key, "law": {"book": name}} | ({"cites": cites} if cites is not None else {})
    (j / STATE_SETTINGS).write_text(yaml.safe_dump(settings), encoding="utf-8")
    entry = {"file": name, "title": f"A code ({name[:3].upper()})", "publisher": "x", "url": "https://example.org",
             "sha256": sha, "kept_outside_repo": True, "layout": "icc",
             "brought_in": {"pages": ", ".join(str(p) for p in pages), "sections": ["R1"]}}
    (j / "1_source_documents/sources.yaml").write_text(yaml.safe_dump({"documents": [entry]}), encoding="utf-8")
    (cache / sha).mkdir(parents=True)
    (cache / sha / name).write_bytes(pdf)
    rows = [header(name, sha, len(pages), "made up", {p: (0, 0) for p in pages}, None)
            | {"page_counts": {str(p): [0, 0] for p in pages}},
            *({"page": p, "line": n, "text": t} for p, lines in pages.items() for n, t in enumerate(lines, 1))]
    text = cache / sha / file_name(entry)
    text.write_text("".join(json.dumps(r) + "\n" for r in rows), encoding="utf-8")
    printed = {(r["page"], r["line"]): r for r in as_printed(read_jsonl(text), None)[0][1:]}
    pieces = [{"id": lines[0].split()[0], "lines": [[p, 1, len(lines)]],
               "text_sha256": text_fingerprint([printed[(p, n)] for n in range(1, len(lines) + 1)])}
              for p, lines in pages.items()]
    cut = [{"file": name, "sha256": sha}, *pieces]
    (j / "2_extracted_text" / f"{Path(name).stem}.sections.jsonl").write_text(
        "".join(json.dumps(r) + "\n" for r in cut), encoding="utf-8")
    (j / "text_verification.yaml").write_text(yaml.safe_dump({"document": name, "pieces": {
        pid: {"piece_sha256": "x", "numbers": ["1"], "second_reading": "agrees"} for pid in read_twice}}),
        encoding="utf-8")
    return j


@pytest.fixture
def laws(tmp_path, monkeypatch):
    """(the citing law, the cited law): the citing law's own book, own.pdf, and the cited law's, code.pdf, whose page 1
    piece (R1.1) was read a second time and page 2's (R1.2) wasn't."""
    root, cache = tmp_path / "regulations/jurisdictions", tmp_path / "cache"
    monkeypatch.setenv(CODE_CACHE_ENV, str(cache))
    cited = _book(root, cache, CITED, "code.pdf", PAGES, {"R1.1"})
    citing = _book(root, cache, CITING, "own.pdf", {1: ["R9.1 Own words. Something here"]}, {"R9.1"}, cites=[CITED])
    return citing, cited


QUOTE = {"law": CITED, "file": "code.pdf", "page": 1, "lines": [1, 1], "quote": "not more than 8 1/4 inches"}


def test_a_law_that_cites_another_loads_its_book_beside_its_own(laws):
    citing, cited = laws
    ctx = Context.for_jurisdiction(citing)
    assert ctx.problems == [] and ctx.cites == [CITED] and ctx.cited == {"code.pdf": CITED}
    assert set(ctx.sources) == {"own.pdf"} and set(ctx.cited_sources) == {"code.pdf"}   # its own sources unchanged
    assert set(ctx.pages) == {"own.pdf", "code.pdf"} and set(ctx.verification) == {"own.pdf", "code.pdf"}
    assert "R1.1" not in ctx.pieces                    # the cited law's pieces are its own, never this law's to label
    assert cited_folders(citing) == [(CITED, cited)]
    settings = yaml.safe_load((citing / STATE_SETTINGS).read_text(encoding="utf-8"))
    (citing / STATE_SETTINGS).write_text(yaml.safe_dump(settings | {"cites": ["C:/x", "/" + CITED, CITED, CITED]}),
                                         encoding="utf-8")
    assert cited_folders(citing) == [(CITED, cited)]           # a drive or absolute path never; each law once
    odd = citing.parents[1] / "Test_State/Odd_Law"
    odd.mkdir(parents=True)
    (odd / STATE_SETTINGS).write_text("name: odd\n", encoding="utf-8")
    (citing / STATE_SETTINGS).write_text(yaml.safe_dump(settings | {"cites": ["Test_State/Odd_Law"]}),
                                         encoding="utf-8")
    assert cited_folders(citing) == []                         # a name in capitals, though the folder is there


def test_a_cited_quote_is_checked_word_for_word_against_the_cited_text(laws):
    ctx = Context.for_jurisdiction(laws[0])
    assert _source_problems([QUOTE], ctx) == []
    wrong = QUOTE | {"quote": "not more than 8 inches"}
    assert "quote isn't at lines 1-1" in _source_problems([wrong], ctx)[0]


@pytest.mark.parametrize("change, said", [
    ({"law": None}, "is a document of test_state/cited_law: say so, law: test_state/cited_law"),
    ({"law": "test_state/other_law"}, "source law 'test_state/other_law' isn't a law this one cites"),
    ({"law": CITED, "file": "own.pdf", "lines": [1, 1], "quote": "Something here"}, "is this law's own document"),
    ({"file": "elsewhere.pdf"}, "source file 'elsewhere.pdf' is not in sources.yaml of test_state/cited_law"),
    ({"page": 2, "quote": "not less than 10 inches"}, "not in a piece test_state/cited_law brought in and read a second"),
    ({"cell": [1, 1]}, "a chart cell of test_state/cited_law can't be cited from another law"),
])
def test_a_cited_quote_that_doesnt_name_its_law_or_sits_outside_a_read_piece_is_refused(laws, change, said):
    ctx = Context.for_jurisdiction(laws[0])
    source = {k: v for k, v in (QUOTE | change).items() if v is not None}
    found = _source_problems([source], ctx)
    assert any(said in p for p in found), found


def test_without_the_cited_text_the_piece_rule_still_holds_and_the_quote_is_skipped_never_passed(laws, monkeypatch,
                                                                                                  tmp_path):
    monkeypatch.setenv(CODE_CACHE_ENV, str(tmp_path / "no_cache_here"))
    ctx = Context.for_jurisdiction(laws[0])
    assert "code.pdf" in ctx.uncached
    assert _source_problems([QUOTE], ctx) == [] and len(ctx.skipped) == 1
    outside = QUOTE | {"page": 2, "quote": "not less than 10 inches"}
    assert any("not in a piece" in p for p in _source_problems([outside], ctx))


@pytest.mark.parametrize("source, said", [
    ({"law": CITED, "file": "code.pdf", "page": 1, "quote": "not more than 8 1/4 inches"}, "needs 'page' (number), 'lines'"),
    (QUOTE | {"cell": [1, 1]}, "a chart cell of test_state/cited_law can't be cited"),
    ({"law": CITED, "file": "code.pdf", "page": 1, "cell": [1, 1]}, "a chart cell of test_state/cited_law can't be cited"),
])
def test_without_the_cited_text_a_badly_shaped_cited_source_is_still_refused(laws, monkeypatch, tmp_path, source,
                                                                              said):
    """Review round 1 (F1): a cited source without lines, or a cited cell, was only skipped where the cache isn't (the
    certificate's compile, CI): its shape and its piece are checked before anything is skipped now."""
    monkeypatch.setenv(CODE_CACHE_ENV, str(tmp_path / "no_cache_here"))
    ctx = Context.for_jurisdiction(laws[0], use_cache=False)
    found = _source_problems([source], ctx)
    assert any(said in p for p in found), found


def test_only_the_cited_laws_own_second_reading_counts_for_its_book(laws):
    """Review round 1 (F2, hardening): a second reading the citing law keeps for the cited book (here marking R1.2 read
    twice) is never used: with the cited law's own reading gone, no piece of its book is read twice."""
    citing, cited = laws
    (cited / "text_verification.yaml").unlink()
    (citing / "2_extracted_text/code.sections.jsonl").write_bytes((cited / "2_extracted_text/code.sections.jsonl")
                                                                  .read_bytes())
    (citing / "text_verification.code.yaml").write_text(yaml.safe_dump({"document": "code.pdf", "pieces": {
        pid: {"piece_sha256": "x", "numbers": ["1"], "second_reading": "agrees"} for pid in ("R1.1", "R1.2")}}),
        encoding="utf-8")
    ctx = Context.for_jurisdiction(citing)
    assert "code.pdf" not in ctx.verification
    assert any("not in a piece" in p for p in _source_problems([QUOTE], ctx))


@pytest.mark.parametrize("change, said", [
    (lambda e: [e, e], "listed more than once in test_state/cited_law's sources.yaml"),
    (lambda e: [e | {"bogus_gate": 1}], "(of test_state/cited_law) unknown field 'bogus_gate'"),
])
def test_a_cited_books_entry_is_checked_as_this_laws_own_are(laws, change, said):
    """Review round 1 (F3, hardening): the citing law's certificate never stands on a cited entry its law's checks
    refuse (the cited law's own validation says so too)."""
    citing, cited = laws
    path = cited / "1_source_documents/sources.yaml"
    (entry,) = yaml.safe_load(path.read_text(encoding="utf-8"))["documents"]
    path.write_text(yaml.safe_dump({"documents": change(entry)}), encoding="utf-8")
    ctx = Context.for_jurisdiction(citing)
    assert any(said in p for p in ctx.problems), ctx.problems
    assert _source_problems([QUOTE], ctx)                      # its file has problems: never quoted


def test_a_cited_book_whose_name_this_law_also_uses_is_a_problem(tmp_path, monkeypatch):
    root, cache = tmp_path / "regulations/jurisdictions", tmp_path / "cache"
    monkeypatch.setenv(CODE_CACHE_ENV, str(cache))
    _book(root, cache, CITED, "code.pdf", PAGES, {"R1.1"})
    citing = _book(root, cache, CITING, "code.pdf", PAGES, {"R1.1"}, cites=[CITED], sha_text=b" another copy")
    ctx = Context.for_jurisdiction(citing)
    assert any("is a document of this law and of test_state/cited_law" in p for p in ctx.problems)
    assert ctx.cited == {} and "code.pdf" in ctx.file_problems          # never quoted as either book
    without_law = {k: v for k, v in QUOTE.items() if k != "law"}
    assert any("has problems: is a document of this law and of" in p for p in _source_problems([without_law], ctx))
    assert _source_problems([QUOTE], ctx)


def test_a_cited_books_chart_cells_are_never_loaded(laws, monkeypatch):
    """Review round 2: a cited book's cells can't be quoted, and its districts are its own law's: never loaded."""
    from rule_format.rulebook import Context as C
    loaded = []
    monkeypatch.setattr(C, "_load_cells", lambda self, name, *a: loaded.append(name))
    citing, cited = laws
    for folder, name in ((cited, "code"), (citing, "own")):
        path = folder / "1_source_documents/sources.yaml"
        (entry,) = yaml.safe_load(path.read_text(encoding="utf-8"))["documents"]
        path.write_text(yaml.safe_dump({"documents": [entry | {"chart_pages": [1]}]}), encoding="utf-8")
        (folder / "2_extracted_text" / f"{name}.cells.jsonl").write_text("{}\n", encoding="utf-8")
    C.for_jurisdiction(citing)
    assert loaded == ["own.pdf"]


def test_a_cited_documents_fingerprint_is_in_what_an_approval_covers(laws):
    ctx = Context.for_jurisdiction(laws[0])
    rule = {"id": "x", "sources": [QUOTE]}
    before = approval_hash(rule, ctx)
    ctx.cited_sources["code.pdf"] = ctx.cited_sources["code.pdf"] | {"sha256": "0" * 64}   # a replaced cited PDF
    assert approval_hash(rule, ctx) != before


@pytest.mark.parametrize("cites, said", [
    ("test_state/cited_law", "cites must be a list"),
    ([], "cites must be a list"),
    ([CITED, CITED], f"cites names {CITED} twice"),
    ([CITING], f"cites names this law itself ({CITING})"),
    (["test_state/no_such_law"], "cites 'test_state/no_such_law' is no state law folder"),
    (["../test_state/cited_law"], "is no state law folder"),
    (["test_state"], "is no state law folder"),
    (["C:/x"], "is no state law folder"),                 # review round 1 (F6): a drive, never joined on
    (["/test_state/cited_law"], "is no state law folder"),
    (["Test_State/Odd_Law"], "is no state law folder"),
    (["test_state/cited.law"], "is no state law folder"),
])
def test_a_cites_list_that_cant_be_used_is_a_problem(laws, cites, said):
    root = laws[0].parents[1]
    for odd in ("Test_State/Odd_Law", "test_state/cited.law"):  # folders with a state.yaml, refused by name alone
        (root / odd).mkdir(parents=True, exist_ok=True)
        (root / odd / STATE_SETTINGS).write_text("name: odd\n", encoding="utf-8")
    found = state_law.cites_problems(laws[0], cites)
    assert any(said in p for p in found), found


def test_the_loop_walk_follows_only_good_names_and_lists(laws):
    """Review round 2: a refused name is never followed, and a cites that is words, not a list, is never searched as
    words (a name that merely contains this law's is no loop)."""
    citing, cited = laws
    settings = yaml.safe_load((cited / STATE_SETTINGS).read_text(encoding="utf-8")) | {"cites": CITING + "_v2"}
    (cited / STATE_SETTINGS).write_text(yaml.safe_dump(settings), encoding="utf-8")
    assert not any("cites this law back" in p for p in state_law.cites_problems(citing, [CITED]))
    odd = citing.parents[1] / "Test_State/Odd_Law"
    odd.mkdir(parents=True)
    (odd / STATE_SETTINGS).write_text(yaml.safe_dump({"name": "odd", "cites": [CITING]}), encoding="utf-8")
    found = state_law.cites_problems(citing, ["Test_State/Odd_Law"])
    assert any("is no state law folder" in p for p in found) and not any("back" in p for p in found)


def test_cites_that_come_back_to_the_law_are_a_problem(laws):
    citing, cited = laws
    settings = yaml.safe_load((cited / STATE_SETTINGS).read_text(encoding="utf-8")) | {"cites": [CITING]}
    (cited / STATE_SETTINGS).write_text(yaml.safe_dump(settings), encoding="utf-8")
    assert any("cites this law back" in p for p in state_law.cites_problems(citing, [CITED]))
    assert state_law.cites_problems(citing, [CITED]) == state_law.cites_problems(citing, [CITED])   # never loops


def test_a_good_cites_list_is_no_problem_and_is_said_with_the_other_settings(laws):
    citing, _ = laws
    assert state_law.cites_problems(citing, [CITED]) == []
    ctx = Context.for_jurisdiction(citing)
    assert not any("cites" in p for p in state_law.state_settings_problems(citing, ctx))


# ---- the real thing: New York's Existing Building Code cites the Building Code -----------------------------------------

DEAD_END = {"law": BC_KEY, "file": BC_BOOK, "page": 344, "lines": [37, 38],
            "quote": "the exit access shall be arranged such that dead-end corridors do not exceed 20 feet (6096 mm) in "
                     "length"}


def test_the_existing_building_code_cites_the_building_code():
    ctx = Context.for_jurisdiction(EBC, use_cache=False)
    assert ctx.problems == [] and ctx.cites == [BC_KEY] and ctx.cited == {BC_BOOK: BC_KEY}
    assert ctx.cited_sources[BC_BOOK]["sha256"] == yaml.safe_load(
        (BC / "1_source_documents/sources.yaml").read_text(encoding="utf-8"))["documents"][0]["sha256"]
    assert state_law.state_settings_problems(EBC, ctx) == []


def test_a_cited_building_code_number_comes_from_the_building_codes_second_reading():
    """1020.5's 20 ft: a rule of the Existing Building Code quoting it may use 20, never a number the quote doesn't
    state (the Building Code's own second reading, read in the repo: no code cache needed)."""
    ctx = Context.for_jurisdiction(EBC, use_cache=False)
    assert _source_problems([DEAD_END], ctx) == []           # its words: checked where the cache is, else skipped
    rule = {"id": "x", "kind": "rule", "for_each": "corridor"}
    assert code_numbers.problems(rule | {"check": "corridor_dead_end_length <= 20"}, [DEAD_END], ctx) == []
    assert code_numbers.problems(rule | {"check": "corridor_dead_end_length <= 25"}, [DEAD_END], ctx)
    across = DEAD_END | {"lines": [36, 38]}                  # from the piece before: in no one piece read twice
    assert any("not in a piece" in p for p in _source_problems([across], ctx))


def test_a_rule_whose_first_quote_is_a_cited_laws_is_in_no_check_set_and_told_to_quote_its_own_first():
    """The merge with check sets (2026-11-30): a rule is placed in a check set by its first quote, as the By code view
    files it (decision 5: a cited law's first quote places it nowhere), so an Existing Building Code rule quoting the
    Building Code's 1020.5 first is in no set, and the rule check says to put a quote of its own law first (a chapter
    or section added to check_sets.yaml can't place it). Its own quote first: placed in the Existing Building Code's."""
    from rule_format import check_sets
    from rule_format.rulebook import load, rulebook_paths, rules_folder
    locator = check_sets.Locator.for_folder(EBC)
    own = next(r for p in rulebook_paths(rules_folder(EBC)) for r in load(p).get("rules") or [])
    cited_first = {"id": "probe_cited_first", "sources": [DEAD_END, *own["sources"]]}
    own_first = {"id": "probe_own_first", "sources": [*own["sources"], DEAD_END]}
    assert check_sets.set_of(own_first, False, locator) == check_sets.set_of(own, False, locator) is not None
    file, section, chapter = check_sets.where(cited_first, locator)
    assert check_sets.set_of(cited_first, False, locator) is None
    said = check_sets.unplaced("EBC", cited_first, file, section, chapter)
    assert "put a quote of its own law first" in said and BC_KEY in said
    assert "place its chapter or section" in check_sets.unplaced("EBC", own, None, None, None)
