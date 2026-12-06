"""Files are worked out once per exact content (rulebook._kept): load() and the extracted text Context reads.
The cache must never change an answer: never stale (a changed file is read again), never shared (a caller that
edits what it got can't change what the next caller gets), errors never kept, and it must be what makes the
second read fast."""
import json
import os
import pickle
import subprocess
import time

import pytest
import yaml

from rule_format import rulebook
from rule_format.rulebook import REPO, Context, _StrictLoader, jurisdictions, load, rulebook_paths


def fresh(path):
    """The reading before the cache: the strict loader on the file's text, nothing kept."""
    return yaml.load(path.read_text(encoding="utf-8"), Loader=_StrictLoader)


def every_yaml():
    """Every rulebook and term file of every jurisdiction, and every answer key: all the YAML a check reads."""
    out = []
    for j in jurisdictions():
        out += rulebook_paths(j / "5_zoning_rules")
        out += sorted((j / "4_term_definitions").glob("*.yaml"))
        out += [j / "1_source_documents/sources.yaml"]
    out += rulebook_paths(REPO / "test_data/answer_keys")
    return [p for p in out if p.is_file()]


@pytest.fixture(autouse=True)
def empty_cache():
    rulebook._KEPT.clear()
    yield
    rulebook._KEPT.clear()


@pytest.mark.parametrize("path", every_yaml(), ids=lambda p: p.relative_to(REPO).as_posix())
def test_every_rulebook_and_term_file_reads_the_same_cold_warm_and_fresh(path):
    want = fresh(path)
    cold = load(path)                       # parsed and kept
    warm = load(path)                       # from the cache
    assert cold == want and warm == want
    assert type(warm) is type(want)
    assert pickle.dumps(cold) == pickle.dumps(want)   # every value of the very type the Python loader gives (1 vs 1.0)


def test_there_are_rulebooks_to_compare():
    assert any(p.parent.name == "5_zoning_rules" for p in every_yaml())


def test_a_changed_file_is_read_again_even_with_the_same_size_and_date(tmp_path):
    f = tmp_path / "R-1b.yaml"
    f.write_text("district: R-1b\nlimit: 10\n", encoding="utf-8")
    stat = f.stat()
    assert load(f)["limit"] == 10
    f.write_text("district: R-1b\nlimit: 20\n", encoding="utf-8")       # same length
    os.utime(f, ns=(stat.st_atime_ns, stat.st_mtime_ns))                # and the same date
    assert f.stat().st_size == stat.st_size
    assert load(f)["limit"] == 20


def test_what_a_caller_gets_is_its_own_copy_at_every_level(tmp_path):
    f = tmp_path / "R-1b.yaml"
    f.write_text("district: R-1b\nrules:\n  - id: R-1b.a\n    check: height <= 35\n    sources: [{page: 3}]\n",
                 encoding="utf-8")
    first = load(f)
    first["rules"][0]["check"] = "True"            # a caller edits what it got, deep down
    first["rules"][0]["sources"][0]["page"] = 99
    first["rules"].append({"id": "R-1b.extra"})
    first["district"] = "R-9"
    again = load(f)
    assert again == fresh(f)
    assert again["rules"][0]["check"] == "height <= 35" and len(again["rules"]) == 1
    third = load(f)
    assert third is not again and third["rules"] is not again["rules"]
    assert third["rules"][0]["sources"][0] is not again["rules"][0]["sources"][0]


def test_a_real_rulebook_edited_by_a_caller_never_reaches_the_next():
    path = next(p for p in every_yaml() if p.parent.name == "5_zoning_rules")
    got = load(path)
    for rule in got["rules"]:
        rule["check"] = "True"                  # would turn every rule into a pass if it leaked
        rule.pop("review_when", None)
    assert load(path) == fresh(path)


def test_a_file_that_fails_to_parse_is_never_kept(tmp_path):
    f = tmp_path / "bad.yaml"
    f.write_text("a: 1\na: 2\n", encoding="utf-8")          # a duplicate key: the strict loader refuses it
    for _ in range(2):
        with pytest.raises(yaml.constructor.ConstructorError, match="duplicate key"):
            load(f)
    assert not rulebook._KEPT
    f.write_text("a: 1\nb: 2\n", encoding="utf-8")
    assert load(f) == {"a": 1, "b": 2}
    f.write_bytes(b"a: \xff\n")                             # not UTF-8: the same error as read_text gives
    with pytest.raises(UnicodeDecodeError):
        load(f)


def test_windows_line_endings_read_exactly_as_before(tmp_path):
    f = tmp_path / "crlf.yaml"
    f.write_bytes(b'quote: "Rear yard\r\n  25 ft"\r\nblock: |\r\n  one\r\n  two\r\nold_mac: "a\rb"\r\n')
    assert load(f) == fresh(f)


def test_the_cache_stays_bounded(tmp_path):
    for i in range(rulebook._KEPT_MAX + 20):
        f = tmp_path / f"f{i}.yaml"
        f.write_text(f"n: {i}\n", encoding="utf-8")
        assert load(f) == {"n": i}
    assert len(rulebook._KEPT) == rulebook._KEPT_MAX
    assert load(tmp_path / "f0.yaml") == {"n": 0}          # dropped, then read again


def test_a_jurisdictions_context_is_the_same_cold_and_warm_and_its_own_copy():
    for j in jurisdictions():
        cold = Context.for_jurisdiction(j)
        warm = Context.for_jurisdiction(j)
        assert cold == warm
        name = next(iter(warm.pages), None)
        if name is None:
            continue
        page = next(iter(warm.pages[name]))
        warm.pages[name][page].clear()                      # a caller wipes a page: quotes would stop matching
        third = Context.for_jurisdiction(j)
        assert third == cold and third.pages[name][page]


def test_extracted_text_from_another_pdf_version_is_still_refused(tmp_path):
    j = next(iter(jurisdictions()))
    name, entry = next((n, e) for n, e in Context.for_jurisdiction(j).sources.items()
                       if (j / "2_extracted_text" / f"{os.path.splitext(n)[0]}.jsonl").exists())
    real = j / "2_extracted_text" / f"{os.path.splitext(name)[0]}.jsonl"
    ctx = Context(measures=set(), uses=set(), topics=set(), sources={})
    ctx._load_extracted(name, entry["sha256"], real)        # right version: read, and kept
    assert ctx.pages[name] and not ctx.problems
    other = Context(measures=set(), uses=set(), topics=set(), sources={})
    other._load_extracted(name, "0" * 64, real)             # same bytes, a different PDF expected: refused
    assert name not in other.pages and "different version" in other.problems[0]
    copy = tmp_path / real.name
    data = real.read_bytes()
    copy.write_bytes(data.replace(entry["sha256"].encode(), b"f" * 64, 1))   # the header changed: read again
    third = Context(measures=set(), uses=set(), topics=set(), sources={})
    third._load_extracted(name, entry["sha256"], copy)
    assert name not in third.pages and "different version" in third.problems[0]


def test_reading_a_rulebook_again_is_much_faster_than_parsing_it():
    path = max((p for p in every_yaml() if p.parent.name == "5_zoning_rules"), key=lambda p: p.stat().st_size)
    t = time.perf_counter()
    for _ in range(5):
        fresh(path)
    parse = (time.perf_counter() - t) / 5
    load(path)
    t = time.perf_counter()
    for _ in range(5):
        load(path)
    again = (time.perf_counter() - t) / 5
    assert again < parse / 3, (again, parse)                # ~50x in practice; 3x leaves room for a busy machine


def blank():
    return Context(measures=set(), uses=set(), topics=set(), sources={})


@pytest.mark.parametrize("loader,suffix", [("_load_extracted", ".jsonl"), ("_load_cells", ".cells.jsonl")])
def test_a_stale_file_with_a_broken_row_is_still_re_extract_never_a_crash(tmp_path, loader, suffix):
    """Review round 1: the version in the header is checked before any row is read, as before the cache."""
    f = tmp_path / f"doc{suffix}"
    f.write_text(json.dumps({"file": "doc.pdf", "sha256": "a" * 64}) + "\n"
                 + json.dumps({"page": "not a number", "columns": [{"no": "name"}], "value": 1}) + "\n", encoding="utf-8")
    ctx = blank()
    j = [REPO / "regulations/jurisdictions/new_york/ithaca_city"] if loader == "_load_cells" else []   # its settings
    getattr(ctx, loader)("doc.pdf", "b" * 64, f, *j)
    assert "different version" in ctx.problems[0] and not ctx.pages and not ctx.cells
    with pytest.raises((KeyError, ValueError)):                       # the right version, broken: still loud
        getattr(blank(), loader)("doc.pdf", "a" * 64, f, *j)


def test_extracted_text_and_chart_cells_match_a_reading_without_the_cache():
    """Context's pages and cells against the same files read straight from disk the way the code did before the
    cache (read_jsonl, then the same loops written out here), for every document of every jurisdiction."""
    from rule_format.place import place
    from rule_format.rulebook import district_name, read_jsonl, tokenize
    checked = 0
    for j in jurisdictions():
        ctx = Context.for_jurisdiction(j)
        every_district = set()
        for name, entry in ctx.sources.items():
            stem = os.path.splitext(name)[0]
            text, cells_file = j / "2_extracted_text" / f"{stem}.jsonl", j / "2_extracted_text" / f"{stem}.cells.jsonl"
            if name in ctx.file_problems:
                continue
            if text.exists():
                rows = read_jsonl(text)
                pages = {}
                for row in rows[1:]:
                    pages.setdefault(int(row["page"]), {})[int(row["line"])] = tokenize(row["text"])
                assert ctx.pages[name] == pages
                checked += 1
            if entry.get("chart_pages") and cells_file.exists():
                rows, cells, districts = read_jsonl(cells_file), {}, set()
                for r in rows[1:]:
                    if "columns" in r:
                        districts |= {district_name(c["name"]) for c in r["columns"] if place(j).district_column.fullmatch(c["name"])}
                        # a column holding several districts (Ithaca's "Central Business": CBD-50 ... CBD-140)
                        districts |= {d for c in r["columns"] for d in place(j).shared_columns.get(c["name"], [])}
                    elif "value" in r and not r.get("heading"):
                        cells[(r["page"], r["section"], r["row"].strip(), r["column"])] = r
                assert ctx.cells[name] == cells
                every_district |= districts
                checked += 1
        assert ctx.districts == every_district          # none missing, none from elsewhere
    assert checked


# ---- the libyaml loader (rulebook._strict_load): the same values as the Python loader, every time -----------------

def _both(text: str):
    """(the Python strict loader's reading, _strict_load's): each the value pickled (so 1 and 1.0, a list and a
    tuple, -0.0 and 0.0 differ) or the error's type and words."""
    def read(how):
        try:
            return "value", pickle.dumps(how(text))
        except Exception as e:                      # noqa: BLE001  (an error is a reading too: it must be the same)
            return "error", f"{type(e).__name__}: {e}"
    return read(lambda t: yaml.load(t, Loader=_StrictLoader)), read(rulebook._strict_load)


def every_yaml_in_the_repository():
    out = subprocess.run(["git", "ls-files", "*.yaml", "*.yml"], capture_output=True, text=True, cwd=REPO, check=True)
    return [REPO / p for p in out.stdout.split()]


def test_every_yaml_file_in_the_repository_reads_the_same_by_libyaml_as_by_the_python_loader():
    """Every YAML file git holds (rulebooks, terms, sources, answer keys, scenarios, settings): the very same value,
    of the very same types, either way. A file added later that the two read apart fails here, in its own PR."""
    files = every_yaml_in_the_repository()
    assert len(files) > 200
    for path in files:
        text = path.read_bytes().decode("utf-8").replace("\r\n", "\n").replace("\r", "\n")   # as load_bytes reads it
        python, c = _both(text)
        assert python == c, path.relative_to(REPO).as_posix()


# texts where a C and a Python YAML reader could part: each must read the same (value, or error word for word)
TRICKY = [
    "a: 1\na: 2\n",                                  # a duplicate key: refused
    "a: {b: 1, b: 2}\n",                              # ... in a flow mapping
    "- 1\n- 1.0\n- 0x1f\n- 0o17\n- 017\n- 1_000\n- 1e3\n- .inf\n- -.inf\n- .nan\n- -0.0\n- 0.0\n",
    "- yes\n- No\n- on\n- OFF\n- ~\n- null\n- 'yes'\n- \"1\"\n- 1:20\n- 190:20:30.15\n",
    "d: 2026-12-06\nt: 2026-12-06 10:00:00\nz: 2026-12-06T10:00:00Z\n",
    "a: &x [1, 2]\nb: *x\nc: {<<: {k: 1}, j: 2}\n",
    "b: !!binary aGVsbG8=\ns: !!str 12\nf: !!float 3\n",
    "\ufeffa: 1\n",                                   # a byte-order mark at the start
    "a: 1\n\ufeffb: 2\n",                            # ... and later on
    "a: \"tab\there\"\nb: 'it''s'\nc: \"\\u00e9\\x41\"\n",
    "a: |\n  one\n   two\n\n  three\nb: >-\n  folded\n  text\n",
    "a: x\u2028y\nb: p\x85q\nc: u\u2029v\n",          # line breaks YAML 1.1 counts
    "a:\tb\n",                                        # a tab after the colon (libyaml takes it, Python doesn't)
    "a: 1\t\nb:\t[1,\t2]\n- x\n",
    "a: [1,\t2]\n",
    "a: \"x\ty\"\n",
    "a: 1 \t# comment\n",
    "%YAML 1.1\n---\na: 1\n",                         # a directive
    "%TAG ! tag:example.com,2026:\n---\na: !x 1\n",
    "\ta: 1\n",                                       # a tab as indentation
    "a: 1\n---\nb: 2\n",                             # two documents: refused by load()
    "",                                               # nothing: None
    "# only a comment\n",
    "a: [1, 2\n",                                     # unclosed
    "a: 'unclosed\n",
    "? [1, 2]\n: pair\n",                             # a key that is a list
    "a: !!python/object:os.system ls\n",             # never constructed: refused by the safe loader
    "a: !custom 1\n",
    "a: \x07bell\n",                                  # a character the Python reader refuses
    "a: \x00\n",
    "a: \ud7ff\ue000\ufffd\U0001F600\n",
    "k" * 1100 + ": 1\n",                             # a key past the 1024-character simple-key limit
    "a: b: c\n",
    "a:\n  - b\n  c: d\n",
    "- - - 1\n",
    "a: 'x'y\n",
    "a: \"esc \\q\"\n",                               # an unknown escape
]


@pytest.mark.parametrize("text", TRICKY, ids=range(len(TRICKY)))
def test_texts_a_c_and_a_python_reader_could_read_apart_read_the_same(text):
    python, c = _both(text)
    assert python == c


def test_libyaml_does_the_parsing_where_pyyaml_has_it(monkeypatch):
    """The speed-up itself: PyYAML's wheels (Linux, Windows, Mac) carry libyaml, and the C loader reads a rulebook;
    without it, the Python loader alone (the same answers, slower)."""
    assert yaml.__with_libyaml__ and rulebook._StrictCLoader is not None
    used = []
    real = yaml.load
    monkeypatch.setattr(yaml, "load", lambda text, Loader: (used.append(Loader), real(text, Loader=Loader))[1])
    assert rulebook._strict_load("a: 1\n") == {"a": 1}
    assert used == [rulebook._StrictCLoader]
    monkeypatch.setattr(rulebook, "_StrictCLoader", None)
    assert rulebook._strict_load("a: 1\n") == {"a": 1}
    assert used[-1] is _StrictLoader


def test_a_text_libyaml_refuses_is_refused_in_the_python_loaders_own_words(monkeypatch):
    """Errors come from the Python loader, word for word (their marks, a line of the text, as before)."""
    with pytest.raises(yaml.constructor.ConstructorError) as got:
        rulebook._strict_load("rules:\n  - id: a\n    id: b\n")
    with pytest.raises(yaml.constructor.ConstructorError) as want:
        yaml.load("rules:\n  - id: a\n    id: b\n", Loader=_StrictLoader)
    assert str(got.value) == str(want.value) and "line 2" in str(got.value)
