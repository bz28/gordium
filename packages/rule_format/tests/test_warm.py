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
    (tree / "packages/p/newer.yaml").write_text("newer: GOD-145 g\n", encoding="utf-8")
    said, code = rulebook.warm_report(tree)                     # review round 3: the message names the cap too
    assert code == 1 and "the cache's cap of stored readings removed it" in said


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


def test_a_kept_file_counts_only_if_it_reads_back(tree, monkeypatch):
    """#612 (b): a damaged reading on disk that warm can't replace (here every replace refused, as Windows refuses
    one while another process has the file open) is not kept: the worker would parse that text again."""
    import os
    rulebook.warm(tree)
    damaged = rulebook._parsed_path(rulebook._text((tree / "packages/p/kinds.yaml").read_bytes()))
    damaged.write_bytes(b"\0" * 32 + damaged.read_bytes()[32:])      # its fingerprint no longer matches

    def refused(*_):
        raise PermissionError("in use")
    monkeypatch.setattr(os, "replace", refused)
    assert rulebook.warm(tree) == (1, 1, 1)                         # before #612: (2, 0, 1), the damaged one "kept"
    assert damaged.is_file() and not rulebook._reads_back(damaged)


def test_with_parse_only_set_warm_says_so(tree, monkeypatch):
    """#612 (c): GORDIUM_PARSE_ONLY set by hand keeps nothing; warm names it, never "can't write to ..."."""
    monkeypatch.setenv(rulebook.PARSE_ONLY, "1")
    message, code = rulebook.warm_report(tree)
    assert rulebook.PARSE_ONLY in message and "can't write" not in message and code == 1
    assert not rulebook.PARSED.exists()                              # nothing written
    monkeypatch.delenv(rulebook.PARSE_ONLY)
    assert rulebook.warm_report(tree) == ("2 YAML files' readings kept on disk; 1 refused by the loader (never kept)", 0)


def test_the_not_kept_message_names_a_damaged_copy_too(tree, monkeypatch):
    """#612 review round 1: "not kept" covers a folder that can't be written and a damaged copy that couldn't be
    replaced; the message says both, never only "couldn't be written"."""
    blocker = tree / "blocker"
    blocker.write_text("a file, not a folder", encoding="utf-8")
    monkeypatch.setattr(rulebook, "PARSED", blocker / "parsed")
    message, code = rulebook.warm_report(tree)
    assert code == 1 and (f"2 read but NOT kept in {blocker / 'parsed'} (couldn't be written, a damaged copy "
                          "couldn't be replaced, or the cache's cap of stored readings removed it): the first check will parse them") in message


def _installer_warm_block() -> str:
    """The installer's lines that run warm and act on its exit code, as written."""
    lines = (rulebook.REPO / "apps/revit_addin/install_trial_addin.ps1").read_text(encoding="utf-8").splitlines()
    call = next(i for i, line in enumerate(lines) if line.strip() == "& $python -m rule_format warm")
    start = next((i for i in range(call - 1, call - 4, -1) if lines[i].strip() == "& {"), call)   # its own block
    end = next(i for i in range(call + 1, len(lines)) if lines[i].strip().startswith("if ($LASTEXITCODE")
               and lines[i].rstrip().endswith("}") or lines[i].strip() == "}" and lines[i - 1].strip().startswith(
                   '"but the first check'))
    return "\n".join(lines[start:end + 1])


def _run_installer_warm(tmp_path, python_path: str, parse_only: bool):
    """The installer's warm lines run for real in each PowerShell there is (pwsh and Windows PowerShell), with
    $ErrorActionPreference Stop as the installer sets it (and, on 7.3+, native commands' exit codes made errors too),
    then one line after them; all its output redirected inside PowerShell (*>&1), as stack_revit.ps1 runs the
    installer (2>&1): there Windows PowerShell 5.1 makes a native command's error output an error. [(run, said)]"""
    import os
    import shutil
    import subprocess
    import sys
    shells = [s for s in (shutil.which("pwsh"), shutil.which("powershell")) if s]
    if not shells:
        pytest.skip("no PowerShell")
    script = (f"& {{\n$ErrorActionPreference = 'Stop'\n$PSNativeCommandUseErrorActionPreference = $true\n"
              f"$python = '{sys.executable}'\n{_installer_warm_block()}\n'install carried on'\n}} *>&1 | "
              "ForEach-Object { \"$_\" }\n")
    env = dict(os.environ, PYTHONPATH=python_path)
    env.pop(rulebook.PARSE_ONLY, None)
    if parse_only:
        env[rulebook.PARSE_ONLY] = "1"
    runs = []
    for shell in shells:
        run = subprocess.run([shell, "-NoProfile", "-NonInteractive", "-Command", script], capture_output=True,
                             text=True, encoding="utf-8", errors="replace", env=env, timeout=120, cwd=tmp_path)
        runs.append((run, " ".join((run.stdout + run.stderr).split())))   # the console wraps long lines
    return runs


def test_a_failed_warm_warns_and_the_install_carries_on(tmp_path):
    """#612 (a): a failed warm never stops the install; it warns, saying what failed and that the first check will be
    slower. Here warm really runs and fails (GORDIUM_PARSE_ONLY set: exit 1)."""
    import os
    block = _installer_warm_block()
    assert "throw" not in block and "Write-Warning" in block and "first check will be slower" in block
    assert '$ErrorActionPreference = "Continue"; $PSNativeCommandUseErrorActionPreference = $false' in block
    for run, said in _run_installer_warm(tmp_path, os.environ.get("PYTHONPATH", ""), parse_only=True):
        assert run.returncode == 0, said
        assert "nothing kept: GORDIUM_PARSE_ONLY is set" in said and "No module named" not in said  # warm really ran
        assert "warm failed (exit 1" in said and "the first check will be slower" in said
        assert run.stdout.split()[-3:] == ["install", "carried", "on"]      # the line after warm's, reached


def test_a_warm_that_crashes_warns_and_the_install_carries_on(tmp_path):
    """#612 review round 1: a warm that crashes (a traceback on stderr, exit 1) still only warns: neither its error
    output when redirected inside PowerShell (`2>&1`, as stack_revit.ps1 runs the installer) nor its exit code (7.3+)
    throws."""
    fake = tmp_path / "fake" / "rule_format"
    fake.mkdir(parents=True)
    (fake / "__init__.py").write_text("", encoding="utf-8")
    (fake / "__main__.py").write_text("raise RuntimeError('warm crashed (GOD-145 test)')\n", encoding="utf-8")
    for run, said in _run_installer_warm(tmp_path, str(tmp_path / "fake"), parse_only=False):
        assert run.returncode == 0, said
        assert "warm crashed (GOD-145 test)" in said                # the traceback shown
        assert "warm failed (exit 1" in said and run.stdout.split()[-3:] == ["install", "carried", "on"]
