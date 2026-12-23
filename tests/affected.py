"""Which Linux jobs a CI run needs (.github/workflows/ci.yml's `scope` job): the whole suite, the tests of the
packages a draft pull request touches, or none of the Python when a pull request changes only the Revit add-in's own
C# files.

    python tests/affected.py <event> <action> <label> <labels> <base> <head> <head sha> <pr number> [<draft>]

prints the mode on its first line:
- `full`: every Linux part and check. A push to main, the nightly run, a run by hand; a pull request that is ready for
  review (not a draft) and isn't add-in only; any pull request run while `merge-ready` or `full-ci` is on it; a change
  to what every test reads (conftest.py, pyproject.toml);
- `draft`: a push to a DRAFT pull request (GOD-161, Ben 2026-12-22: CI was the bottleneck, ~30 runs queued on the free
  plan's 20 jobs): only the tests of the packages its changes touch (draft_tests), the cheap generated-file checks, and
  the C# tests where C# changed, in two jobs rather than ten. Fast feedback only: it never passes `linux full suite`,
  which the merge scripts require. The full run on a draft: put the `full-ci` label on (its own run, then every push
  while it stays), once the review loop is clean; mark the PR ready only once that run is green;
- `addin`: a pull request push whose every changed file is an add-in file (is_addin): the Python parts and checks are
  skipped; the C# tests (and pane renders, their own workflow) still run. The merge helpers never merge on this: they
  need `linux full suite`, which only a full run passes;
- `none`: an event that starts nothing here: any label but merge-ready and full-ci; merge-ready or full-ci put on, or
  the PR marked ready for review, on a head whose full Linux run already passed (`linux full suite`: one full run per
  head is enough; merge_when_green.py takes merge-ready off and on again).

A draft prints two more lines: the test paths to run (space separated; empty for none) and `csharp` or `no-csharp`
(whether the C# tests run).

The changed files are the pull request's own: GitHub's test merge (HEAD, refs/pull/N/merge) against its first parent,
the base branch's head. A merge of main into the PR changes nothing here (main's files are in both).
When in doubt it says `full`: no changed file, git failing, a merge commit missing, anything unexpected (main()).
"""
import json
import os
import re
import subprocess
import sys
import urllib.request
from pathlib import Path, PurePosixPath

REPO = Path(__file__).resolve().parents[1]
ADDIN = "apps/revit_addin/"
# The add-in's own kinds of file: C# source, its views, its project files. Not Python (apps/revit_addin/tools holds
# pytest tests and the scripts they run), Markdown (the docs tests read every .md), JSON or YAML (rule_format's name
# check, rulebook._in_repo, asks whether a .py/.yaml/.md/.json/.jsonl name is a repo file, apps/ included), the lock
# files or global.json, PowerShell or anything else: those run everything. Python tests read some C# too (Marks.cs's
# marks, every field the add-in names): a change to one shows in the full run the merge-ready label starts, before
# any merge (tests/test_affected.py pins this list).
ADDIN_SUFFIXES = (".cs", ".xaml", ".csproj", ".props", ".slnx")
FULL_CHECK = "linux full suite"               # passes only on a full run whose every part and check passed (ci.yml)
# the labels that run the full suite: merge-ready (the merge scripts), full-ci (an agent, on a draft whose review loop
# is clean, before marking it ready)
FULL_LABELS = ("merge-ready", "full-ci")
# files every test reads: a draft changing one runs everything (no package's tests alone can tell); and every Python
# file in tests/ but its own tests and the two scripts only they import (reads_everything): the root conftest.py puts
# tests/ on every test's path, runs session_kept around every test, and host_source, moved_names, record_calls serve
# packages' tests (review round 1)
EVERYTHING = ("conftest.py", "pyproject.toml")
TESTS_OWN = ("tests/affected.py", "tests/check_shards.py", "tests/test_durations.json")
# a draft's tests for files outside a package (draft_tests): best effort, fast feedback only (the full run decides).
# The Rhino plugin's tests are design_checker's (host_source reads its scripts; apps/rhino_plugin/tests holds in-Rhino
# scripts pytest can't import), and rule_format's place tests load its logic script; the test sites and answer keys are read by the checker's, the measuring's and the
# rules' tests; tests/test_affected.py and test_shard_docs.py pin the workflows (review round 1)
DATA_TESTS = {"regulations/": ("packages/rule_format/tests",),
              "test_data/": ("packages/design_checker/tests", "packages/model_measurement/tests",
                             "packages/rule_format/tests"),
              # design_checker's guard reads every file in tests/ (test_host_source: no test reads a plugin file)
              "tests/": ("tests", "packages/design_checker/tests/test_host_source.py"), ".github/": ("tests",),
              "apps/revit_addin/tools/": ("apps/revit_addin/tools/tests",),
              # the C# tests' answers and real_site.py, read by the checker's tests too (round 3)
              "apps/revit_addin/tests/": ("packages/design_checker/tests",),
              "apps/rhino_plugin/": ("packages/design_checker/tests", "packages/rule_format/tests")}


# where tests live (test_roots): each file of these is a test or a helper tests import as a plain module
TEST_ROOTS = ("packages/*/tests", "apps/revit_addin/tools/tests", "tests")
# a Markdown file anywhere: the docs tests read every one (the docs index, its links and headers)
DOCS_TESTS = ("packages/rule_format/tests/test_docs_index.py", "tests/test_shard_docs.py")


def _test_root(path):
    """The test folder a test file belongs to (one of TEST_ROOTS), or None."""
    p = PurePosixPath(path)
    if p.parts[:1] == ("packages",) and len(p.parts) > 3 and p.parts[2] == "tests":
        return f"packages/{p.parts[1]}/tests"
    if path.startswith("apps/revit_addin/tools/tests/"):
        return "apps/revit_addin/tools/tests"
    if p.parts[:1] == ("tests",):
        return "tests"
    return None


def _texts(root):
    """Every Python file of the test folders and the add-in's tools, read once (path -> text)."""
    files = [f for pattern in TEST_ROOTS + ("apps/revit_addin/tools",) for f in root.glob(f"{pattern}/**/*.py")]
    texts = {f.relative_to(root).as_posix(): f.read_text(encoding="utf-8", errors="replace") for f in files}
    texts.pop("tests/test_affected.py", None)       # names every kind of file as data, never imports one
    return texts


def importers(path, root=REPO, texts=None):
    """The test folders whose files use this Python file, as tests use a shared helper (a test module's box(),
    routes_layouts, tools/evals' make_ny_build_data: review round 2): `import name`, `from name import`,
    `from x.name import`, `from x import name`, or its file name (`name.py`, loaded by path: review round 3), and
    through helpers that use it in turn (a helper of a helper: round 3). Scans every test folder and the add-in's tools."""
    texts = _texts(root) if texts is None else texts
    found, seen, todo = set(), {path}, [path]
    while todo:
        name = PurePosixPath(todo.pop()).stem
        if not name.isidentifier():
            continue
        word = re.compile(rf"^[ \t]*(from[ \t]+[\w.]*\b{name}\b[\w.]*[ \t]+import|import[ \t]+[\w., \t]*\b{name}\b|"
                          rf"from[ \t]+[\w.]+[ \t]+import[ \t]+.*\b{name}\b)|\b{name}\.py\b", re.M)  # one line each
        for rel, text in texts.items():
            if rel in seen or not word.search(text):
                continue
            seen.add(rel)
            found.add(_test_root(rel))
            if not PurePosixPath(rel).name.startswith("test_"):      # a helper: whatever uses it uses this too
                todo.append(rel)
    return found - {None}


def reads_everything(path):
    """Whether every test may read this file: EVERYTHING, or a file in tests/ that isn't one of its own tests or the
    scripts only they use (TESTS_OWN)."""
    if path in EVERYTHING:
        return True
    p = PurePosixPath(path)
    return (len(p.parts) == 2 and p.parts[0] == "tests" and path not in TESTS_OWN
            and not p.name.startswith("test_"))


def is_addin(path):
    """Whether a changed file (a repo-relative POSIX path) is one of the add-in's own C# files."""
    p = PurePosixPath(path)
    return path.startswith(ADDIN) and ".." not in p.parts and p.suffix in ADDIN_SUFFIXES


def addin_only(changed):
    """True only when there are changed files and each is an add-in file."""
    changed = [c for c in changed if c]
    return bool(changed) and all(is_addin(c) for c in changed)


def draft_tests(changed, root=REPO):
    """(the test paths a draft runs, whether the C# tests run) for these changed files: a package's own tests for any
    file in it (packages/<name>/tests); DATA_TESTS for files outside a package; for a Python file tests import as a
    helper (any file in a test folder, the add-in's tools, the C# tests' Python), every test folder that uses it
    (importers); for any
    Markdown file, the docs tests (DOCS_TESTS); nothing for the rest (the add-in's C#: the C# tests and the full run
    check those). A package's own code runs its own tests only, never its users' (fast feedback: the full run
    checks them). Sorted, each path once, only paths that exist.
    The C# tests run for any of the add-in's C# files (is_addin, its tools' too) and anything else under
    apps/revit_addin/ but its tools (its lock files, global.json, its tests' answers). Raises ValueError for a file
    every test reads (reads_everything): main() then says full."""
    paths, csharp, texts = set(), False, None
    for c in (c for c in changed if c):
        p = PurePosixPath(c)
        if ".." in p.parts:
            raise ValueError(f"a changed path leaves the repository: {c}")
        if reads_everything(c):
            raise ValueError(f"{c} is read by every test")
        if is_addin(c) or (c.startswith(ADDIN) and not c.startswith("apps/revit_addin/tools/")):
            csharp = True
        if len(p.parts) >= 3 and p.parts[0] == "packages":
            paths.add(f"packages/{p.parts[1]}/tests")
        for prefix, tests in DATA_TESTS.items():
            if c.startswith(prefix) and not (prefix == "apps/revit_addin/tools/" and is_addin(c)):
                paths.update(tests)
        if p.suffix == ".py" and (_test_root(c) or c.startswith("apps/revit_addin/tools/")
                                  or c.startswith("apps/revit_addin/tests/")):
            texts = _texts(root) if texts is None else texts           # read once for every changed helper
            paths.update(importers(c, root, texts))
        if p.suffix == ".md":
            paths.update(DOCS_TESTS)
    kept = {t for t in paths if (root / t).exists()}
    # a file whose folder runs anyway is left out (pytest would collect it once; the line stays short)
    kept = {t for t in kept if not any(t.startswith(d + "/") for d in kept)}
    return sorted(kept), csharp


def changed_files(base, head, cwd=REPO):
    """Every path changed between the two commits (a rename as its old and its new path). Raises if git fails."""
    out = subprocess.run(["git", "diff", "--name-only", "--no-renames", "-z", base, head], cwd=cwd,
                         capture_output=True, check=True).stdout
    return [p for p in out.decode("utf-8").split("\0") if p]


def full_run_on(sha, read=None):
    """Whether a full Linux run on this commit passed: its `linux full suite` check succeeded, in any run. Only that
    check says so: a part that passed may belong to a run whose other parts failed (putting the label on again must
    then run it again), or to a run of the ci.yml before this one, which has no `linux full suite` at all (the merge
    scripts would wait for one forever, review round 1). A run still going isn't counted: the label's run waits behind
    the head's push run (ci.yml's concurrency), so that run has finished by the time this is asked."""
    read = read or _read_checks
    return any(r.get("name") == FULL_CHECK and r.get("status") == "completed" and r.get("conclusion") == "success"
               for r in read(sha))


def _api(path):
    req = urllib.request.Request(f"https://api.github.com/repos/{os.environ['GITHUB_REPOSITORY']}/{path}",
                                 headers={"Authorization": f"Bearer {os.environ['GH_TOKEN']}",
                                          "Accept": "application/vnd.github+json"})
    return json.loads(urllib.request.urlopen(req, timeout=30).read())


def _read_checks(sha):
    out, page = [], 1
    while True:
        got = _api(f"commits/{sha}/check-runs?per_page=100&filter=all&page={page}")
        out += got["check_runs"]
        if len(out) >= got["total_count"] or not got["check_runs"]:
            return out
        page += 1


def labels_now(number):
    """The PR's labels as they are now. A push run's payload holds them as they were when the push came; the merge
    scripts put merge-ready on seconds after opening a PR, and a label run that started first is cancelled by the
    push run (review round 1): the push run, seeing the label now, then runs the full suite itself."""
    return [l["name"] for l in _api(f"issues/{number}/labels?per_page=100")]


def draft_now(number):
    """Whether the PR is a draft now (a push run's payload says what it was at the push: marked ready since, its
    ready_for_review run cancels this one, ci.yml's concurrency, and a push after that is read here as ready)."""
    return bool(_api(f"pulls/{number}").get("draft"))


def decide(event, action, label, labels, changed, full_already=lambda: False, now=lambda: [], draft=lambda: False):
    """The mode (module docstring). `labels`: the event's; `now`: a function giving the PR's labels now; `changed`:
    a function giving the changed files; `full_already`: whether a full run on the head passed; `draft`: whether the
    PR is a draft (the payload's and, asked last, the PR's now). Any may raise: the caller then says `full`."""
    if event != "pull_request":
        return "full"
    if action == "labeled" and label not in FULL_LABELS:
        return "none"
    if action in ("labeled", "ready_for_review"):
        # merge-ready or full-ci just went on, or the PR was marked ready: a full run, unless one passed on this head
        # already (an earlier full-ci or merge-ready run, or the push run of a head that wasn't a draft). ci.yml queues
        # a label's run behind the head's push run (it never cancels it), so that run's parts are listed by now.
        return "none" if full_already() else "full"
    if any(l in labels for l in FULL_LABELS):
        return "full"
    files = [c for c in changed() if c]
    if not files or any(reads_everything(c) for c in files):        # nothing read: everything
        return "full"
    if any(l in now() for l in FULL_LABELS):
        return "full"
    if addin_only(files):
        return "addin"
    return "draft" if draft() else "full"


def main(argv):
    event, action, label, labels, base, head, sha, number = argv[:8]
    payload_draft = (argv[8] if len(argv) > 8 else "") == "true"
    tests, csharp = [], True
    try:
        files = []
        def changed():
            files[:] = changed_files(base, head)
            return files
        mode = decide(event, action, label, json.loads(labels or "[]"), changed, lambda: full_run_on(sha),
                      lambda: labels_now(int(number)), lambda: payload_draft and draft_now(int(number)))
        if mode == "draft":
            tests, csharp = draft_tests(files)
    except Exception as e:                     # when in doubt, everything
        print(f"deciding failed ({type(e).__name__}: {e}): running everything", file=sys.stderr)
        mode = "full"
    print(mode)
    if mode == "draft":
        print(" ".join(tests))
        print("csharp" if csharp else "no-csharp")


if __name__ == "__main__":
    main(sys.argv[1:])
