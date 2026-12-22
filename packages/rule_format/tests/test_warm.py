"""rulebook.warm (GOD-145): every YAML file's reading kept on disk before the worker's first check, by the very
function load() reads through, so the worker then reads each text from disk and parses none of them."""

import pytest
import yaml

from rule_format import rulebook


@pytest.fixture
def tree(tmp_path, monkeypatch):
    monkeypatch.setattr(rulebook, "PARSED", tmp_path / "parsed")
    monkeypatch.delenv(rulebook.PARSE_ONLY, raising=False)
    (tmp_path / "regulations/x").mkdir(parents=True)
    (tmp_path / "packages/p/tests").mkdir(parents=True)
    (tmp_path / "regulations/x/rules.yaml").write_bytes(b"rules:\r\n  - id: warm.a\r\n    note: GOD-145 a\r\n")
    (tmp_path / "packages/p/kinds.yaml").write_text("kinds: [GOD-145 b]\n", encoding="utf-8")
    (tmp_path / "packages/p/tests/case.yaml").write_text("case: GOD-145 c\n", encoding="utf-8")
    (tmp_path / "regulations/x/bad.yaml").write_text("a: 1\na: 2\n", encoding="utf-8")    # a duplicate key: refused
    return tmp_path


def test_every_file_is_read_once_and_the_worker_then_parses_none(tree, monkeypatch):
    assert rulebook.warm(tree) == (2, 0, 1)                 # the tests' own file left out; the refused one counted
    monkeypatch.setattr(yaml, "load", lambda *a, **k: pytest.fail("parsed: warm didn't keep its reading"))
    assert rulebook.load(tree / "regulations/x/rules.yaml") == {"rules": [{"id": "warm.a", "note": "GOD-145 a"}]}
    assert rulebook.load(tree / "packages/p/kinds.yaml") == {"kinds": ["GOD-145 b"]}


def test_without_warm_the_first_read_parses(tree, monkeypatch):
    """The other side of the test above: with nothing kept, load() parses (so the test above shows warm's work)."""
    parsed = []
    real = yaml.load
    monkeypatch.setattr(yaml, "load", lambda *a, **k: parsed.append(1) or real(*a, **k))
    (tree / "packages/p/other.yaml").write_text("other: GOD-145 d\n", encoding="utf-8")
    rulebook.load(tree / "packages/p/other.yaml")
    assert parsed


def test_a_refused_file_is_never_kept(tree):
    rulebook.warm(tree)
    with pytest.raises(yaml.YAMLError):
        rulebook.load(tree / "regulations/x/bad.yaml")


def test_a_bad_date_is_refused_not_a_crash(tree):
    """Review round 1: the safe loader raises a plain ValueError for an impossible date; warm counts it, never stops
    the install on it (the worker meets the same error reading that file)."""
    (tree / "regulations/x/date.yaml").write_text("d: 2026-02-30\n", encoding="utf-8")
    assert rulebook.warm(tree) == (2, 0, 2)


def test_readings_that_cant_be_written_are_counted_as_not_kept(tree, monkeypatch):
    """Review round 1: a folder that can't be written (here under a plain file) keeps nothing; warm says so, never
    "kept"."""
    blocker = tree / "blocker"
    blocker.write_text("a file, not a folder", encoding="utf-8")
    monkeypatch.setattr(rulebook, "PARSED", blocker / "parsed")
    assert rulebook.warm(tree) == (0, 2, 1)


def test_what_warm_counts_as_kept_is_on_disk_when_it_ends(tree, monkeypatch):
    """Review round 2: the count is made once every write is done (here one reading is evicted by the cap and said
    so, never counted as kept)."""
    import os
    monkeypatch.setattr(rulebook, "PARSED_MOST", 2)
    rulebook.warm(tree)                                         # both good files' readings on disk
    for f in rulebook.PARSED.glob("*/*.pickle"):
        os.utime(f, (1, 1))                                     # written long ago
    (tree / "packages/p/new.yaml").write_text("new: GOD-145 e\n", encoding="utf-8")   # one more to write
    kept, unkept, _ = rulebook.warm(tree)
    on_disk = len(list(rulebook.PARSED.glob("*/*.pickle")))
    assert kept == on_disk == 2 and unkept == 1                 # 3 readings, room for 2: one honestly not kept


def test_a_reading_warm_found_on_disk_is_never_evicted_by_its_own_later_writes(tree, monkeypatch):
    """Review round 3: warm makes each reading it reads the newest (os.utime), so with room for this run's readings
    an old one it found on disk outlives an unrelated stale one when warm writes a new one."""
    import os
    rulebook.warm(tree)
    for f in rulebook.PARSED.glob("*/*.pickle"):
        os.utime(f, (1, 1))                                     # this run's two readings, written long ago
    stale = rulebook.PARSED / "zz" / "stale.pickle"
    stale.parent.mkdir(parents=True, exist_ok=True)
    stale.write_bytes(b"x")
    os.utime(stale, (2, 2))                                     # an unrelated reading, newer than both
    monkeypatch.setattr(rulebook, "PARSED_MOST", 3)
    (tree / "packages/p/new.yaml").write_text("new: GOD-145 f\n", encoding="utf-8")
    assert rulebook.warm(tree)[:2] == (3, 0)                    # without the utime: (2, 1), a reading evicted
    assert not stale.exists()
