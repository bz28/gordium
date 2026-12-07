"""Files are worked out once per exact content (rulebook._kept): load() and the extracted text Context reads.
The cache must never change an answer: never stale (a changed file is read again), never shared (a caller that
edits what it got can't change what the next caller gets), errors never kept, and it must be what makes the
second read fast."""
import datetime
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
    cold = load(path)                       # parsed (or read back from the disk's kept reading) and kept
    warm = load(path)                       # from the cache
    assert cold == want and warm == want
    assert type(warm) is type(want)
    assert pickle.dumps(cold) == pickle.dumps(want)   # every value of the very type the loader gives (1 vs 1.0)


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


# ---- a YAML text's reading kept on disk (rulebook._parsed_on_disk): the Python loader's own, read back exactly ------

@pytest.fixture
def on_disk(tmp_path, monkeypatch):
    """The disk's kept readings in a folder of the test's own, and a count of the texts really parsed."""
    monkeypatch.setattr(rulebook, "PARSED", tmp_path / "parsed")
    parsed = []
    real = yaml.load
    monkeypatch.setattr(yaml, "load", lambda text, Loader: (parsed.append(text), real(text, Loader=Loader))[1])
    return parsed


def every_yaml_in_the_repository():
    out = subprocess.run(["git", "ls-files", "*.yaml", "*.yml"], capture_output=True, text=True, encoding="utf-8",
                         cwd=REPO, check=True)
    return [REPO / p for p in out.stdout.split()]


def test_every_yaml_file_reads_the_same_from_disk_as_parsed(on_disk):
    """Every YAML file git holds, parsed (and written), then read back from the disk with nothing in memory: the very
    value the strict loader gives, of the very same types; the second time nothing is parsed."""
    files = every_yaml_in_the_repository()
    assert len(files) > 200
    readings = {}
    for path in files:
        try:
            readings[path] = ("value", pickle.dumps(rulebook.load_bytes(path.read_bytes())))
        except Exception as e:                      # noqa: BLE001  (a refusal is a reading too)
            readings[path] = ("error", f"{type(e).__name__}: {e}")
    parsed_first = len(on_disk)
    rulebook._KEPT.clear()
    for path in files:
        try:
            again = ("value", pickle.dumps(rulebook.load_bytes(path.read_bytes())))
        except Exception as e:                      # noqa: BLE001
            again = ("error", f"{type(e).__name__}: {e}")
        assert again == readings[path], path.relative_to(REPO).as_posix()
    refused = sum(r[0] == "error" for r in readings.values())
    assert parsed_first >= len(files) - refused and len(on_disk) == parsed_first + refused   # only refusals again


VALUES = "a: 1\nb: 1.0\nc: -0.0\nd: [x, 'y', ~, yes]\ne: 2026-12-06\nf: 2026-12-06 10:00:00+02:00\n" \
         "g: !!binary aGVsbG8=\nh: !!set {p: null}\ni: !!omap [{k: 1}]\nj: &x {k: v}\nk: *x\n"


def test_every_kind_of_value_yaml_reads_comes_back_from_disk_exactly(on_disk):
    first = rulebook._parsed_on_disk(VALUES)
    again = rulebook._parsed_on_disk(VALUES)
    assert len(on_disk) == 1
    assert pickle.dumps(again) == pickle.dumps(first) == pickle.dumps(yaml.load(VALUES, Loader=_StrictLoader))
    assert again["f"].tzinfo == datetime.timezone(datetime.timedelta(hours=2)) and again["j"] is again["k"]


def _file_of(text):
    return next(rulebook.PARSED.rglob("*.pickle"))


@pytest.mark.parametrize("spoil", ["cut short", "one bit", "digest", "empty"])
def test_a_spoilt_file_is_parsed_again_and_written_again(on_disk, spoil):
    want = rulebook._parsed_on_disk(VALUES)
    f = _file_of(VALUES)
    held = f.read_bytes()
    f.write_bytes({"cut short": held[:-7], "one bit": held[:40] + bytes([held[40] ^ 1]) + held[41:],
                   "digest": bytes(32) + held[32:], "empty": b""}[spoil])
    assert pickle.dumps(rulebook._parsed_on_disk(VALUES)) == pickle.dumps(want)
    assert len(on_disk) == 2 and f.read_bytes() == held


def test_a_file_holding_any_other_class_is_never_run(on_disk):
    """A pickle naming os.system (or any class but a date's), with a right digest: refused, parsed instead."""
    rulebook._parsed_on_disk(VALUES)
    f = _file_of(VALUES)
    evil = b"cos\nsystem\n(S'echo pwned'\ntR."
    f.write_bytes(__import__("hashlib").sha256(evil).digest() + evil)
    assert rulebook._parsed_on_disk(VALUES)["a"] == 1 and len(on_disk) == 2


def test_a_refused_text_is_never_written_and_refused_the_same_every_time(on_disk):
    for _ in range(2):
        with pytest.raises(yaml.constructor.ConstructorError, match="duplicate key"):
            rulebook._parsed_on_disk("a: 1\na: 2\n")
    assert len(on_disk) == 2 and not list(rulebook.PARSED.rglob("*.pickle"))


def test_another_loader_or_pyyaml_never_reads_what_this_one_wrote(on_disk, monkeypatch):
    rulebook._parsed_on_disk(VALUES)
    monkeypatch.setattr(rulebook, "_LOADER", "another loader's fingerprint")
    rulebook._parsed_on_disk(VALUES)
    assert len(on_disk) == 2 and len(list(rulebook.PARSED.rglob("*.pickle"))) == 2


def test_the_fingerprint_is_pyyamls_version_the_loaders_code_and_the_python():
    import inspect
    import sys
    assert rulebook._LOADER == __import__("hashlib").sha256(
        f"{yaml.__version__}\0{inspect.getsource(_StrictLoader)}\0{sys.implementation.name}\0{sys.version}"
        .encode("utf-8")).hexdigest()


def test_another_python_never_reads_what_this_one_wrote(monkeypatch):
    """A newer Python may read a text differently (its integer digit limit): its own key, so its own readings."""
    import sys
    here = rulebook._loader_fingerprint()
    monkeypatch.setattr(sys, "version", sys.version + " (another build)")
    assert rulebook._loader_fingerprint() != here
    monkeypatch.undo()
    monkeypatch.setattr(sys.implementation, "name", "another")
    assert rulebook._loader_fingerprint() != here


def test_a_folder_that_cant_be_written_only_parses(on_disk, monkeypatch, tmp_path):
    blocker = tmp_path / "a_file"
    blocker.write_text("not a folder", encoding="utf-8")
    monkeypatch.setattr(rulebook, "PARSED", blocker / "parsed")
    assert rulebook._parsed_on_disk(VALUES)["a"] == 1 and rulebook._parsed_on_disk(VALUES)["a"] == 1
    assert len(on_disk) == 2


def test_a_compile_for_a_certificate_parses_and_never_reads_or_writes_the_disk(on_disk, monkeypatch):
    """Review round 2: the publish compile (published.fresh sets PARSE_ONLY) records every file it opens as the
    certificate's inputs, so it must never open a kept reading."""
    monkeypatch.setenv(rulebook.PARSE_ONLY, "1")
    rulebook._parsed_on_disk(VALUES)
    rulebook._parsed_on_disk(VALUES)
    assert len(on_disk) == 2 and not rulebook.PARSED.exists()


def test_a_certificate_never_names_a_kept_reading_as_its_input(tmp_path):
    """The real fresh compile of a law folder, with readings on disk: none of the cache's files is an input."""
    from rule_format import published
    folder = REPO / "regulations/jurisdictions/new_york/ithaca_city"
    rulebook.load(folder / "5_zoning_rules/R-1a.yaml")             # a reading kept on disk before the compile
    certs = published.fresh(folder)
    inputs = [k for cert in certs.values() for k in json.loads(cert)["inputs"]]
    assert inputs and not [k for k in inputs if k.startswith(".cache/")]


def test_at_most_parsed_most_readings_stay_on_disk_and_the_oldest_go(on_disk, monkeypatch):
    monkeypatch.setattr(rulebook, "PARSED_MOST", 3)
    for i in range(5):
        rulebook._parsed_on_disk(f"n: {i}\n")
        time.sleep(0.01)
    left = sorted(f.read_bytes() for f in rulebook.PARSED.glob("*/*.pickle"))
    assert len(left) == 3
    assert rulebook._parsed_on_disk("n: 4\n") == {"n": 4} and len(on_disk) == 5        # the newest: read back
    assert rulebook._parsed_on_disk("n: 0\n") == {"n": 0} and len(on_disk) == 6        # the oldest: let go


def test_a_write_that_fails_leaves_no_part_behind(on_disk, monkeypatch):
    def refuse(src, dst):
        raise PermissionError("held by another worker")
    monkeypatch.setattr(rulebook.os, "replace", refuse)
    assert rulebook._parsed_on_disk(VALUES)["a"] == 1
    assert not [f for f in rulebook.PARSED.rglob("*") if f.is_file()]
