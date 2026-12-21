"""Which Linux jobs a CI run needs (.github/workflows/ci.yml's `scope` job): the whole suite, or none of the Python
when a pull request changes only the Revit add-in's own C# files.

    python tests/affected.py <event> <action> <label> <labels> <base> <head> <head sha> <pr number>

prints one word:
- `full`: every Linux part and check. A push to main, the nightly run, a run by hand, and any pull request run that
  isn't add-in only, or whose label merge-ready is on;
- `addin`: a pull request push whose every changed file is an add-in file (is_addin): the Python parts and checks are
  skipped; the C# tests (and pane renders, their own workflow) still run. The merge helpers never merge on this: they
  need `linux full suite`, which only a full run passes;
- `none`: a label put on that starts nothing here: any label but merge-ready, or merge-ready on a head whose full
  Linux run already passed (`linux full suite`: its push run, when it wasn't add-in only, or an earlier merge-ready
  run: merge_when_green.py takes the label off and on again, and one full run per head is enough).

The changed files are the pull request's own: GitHub's test merge (HEAD, refs/pull/N/merge) against its first parent,
the base branch's head. A merge of main into the PR changes nothing here (main's files are in both).
When in doubt it says `full`: no changed file, git failing, a merge commit missing, anything unexpected (main()).
"""
import json
import os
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


def is_addin(path):
    """Whether a changed file (a repo-relative POSIX path) is one of the add-in's own C# files."""
    p = PurePosixPath(path)
    return path.startswith(ADDIN) and ".." not in p.parts and p.suffix in ADDIN_SUFFIXES


def addin_only(changed):
    """True only when there are changed files and each is an add-in file."""
    changed = [c for c in changed if c]
    return bool(changed) and all(is_addin(c) for c in changed)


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


def decide(event, action, label, labels, changed, full_already=lambda: False, now=lambda: []):
    """The mode (module docstring). `labels`: the event's; `now`: a function giving the PR's labels now; `changed`:
    a function giving the changed files; `full_already`: whether a full run on the head passed. Any may raise: the
    caller then says `full`."""
    if event != "pull_request":
        return "full"
    if action == "labeled" and label != "merge-ready":
        return "none"
    if action == "labeled":
        # merge-ready just went on: a full run, unless one is going or passed on this head already (the push run of a
        # head that isn't add-in only, or an earlier merge-ready run). ci.yml queues this run behind the head's push
        # run (it never cancels it), so that run's parts are listed by now.
        return "none" if full_already() else "full"
    if "merge-ready" in labels or not addin_only(changed()) or "merge-ready" in now():
        return "full"
    return "addin"


def main(argv):
    event, action, label, labels, base, head, sha, number = argv
    try:
        mode = decide(event, action, label, json.loads(labels or "[]"), lambda: changed_files(base, head),
                      lambda: full_run_on(sha), lambda: labels_now(int(number)))
    except Exception as e:                     # when in doubt, everything
        print(f"deciding failed ({type(e).__name__}: {e}): running everything", file=sys.stderr)
        mode = "full"
    print(mode)


if __name__ == "__main__":
    main(sys.argv[1:])
