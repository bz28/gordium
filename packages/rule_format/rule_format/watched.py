"""What the Python worker watches of Gordium's own files (rule_format/revalidation.py), and the names every walk of the
repo leaves out (rulebook.generated_name). It imports nothing of Gordium's, so the worker can look at its files before
it loads (and reads) any of them (design_checker/__main__.py, `serve`): what it then reads at import is what it looked
at, or a change the next look finds."""

import hashlib
import os
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]

# folder listings a published law's certificate keeps (rule_format/published.py): one rule for both, so a certificate
# never leaves out a name this walk could see, and publishing never changes what it sees.
# Every name the repo's .gitignore files ignore is one (test_published pins it): Rhino's lock and backup files beside
# an open model (review round 2) are no more the repo's than a Python cache. Except a name Python can import: a
# compiled module (.pyd, .pyc) beside a validator's .py is imported in its place, so it must change the listing
# (review round 3); Python's own caches are in __pycache__, left out whole.
# The Revit pane's apartment answers are made before the C# tests and the pane renders (apps/revit_addin/tools/evals/
# make_apartment_answer.py, gitignored) in a folder Maine's compile walks: made after a publish, either would otherwise
# make that certificate stale.
GENERATED_NAMES = ("__pycache__", "bin", "obj", "TestResults", "7_published_rulebooks", "venv", "dist", "build",
                   "four_unit_apartment_check_answer.json", "twelve_unit_apartment_check_answer.json",
                   # and the twelve-unit with nothing stated (make_apartment_answer.py, the pane renders' "unstated" answer)
                   "twelve_unit_apartment_unstated_check_answer.json",
                   # and the four-unit stated as a house of Group A-1 (make_apartment_answer.py four_unit_use_conflict)
                   "four_unit_use_conflict_check_answer.json",
                   # and its apartments' uses read from their Functions (make_apartment_answer.py four_unit_use_read)
                   "four_unit_use_read_check_answer.json",
                   # and the pane renders' made-up near-limit readings (make_near_limit_answer.py)
                   "near_limit_check_answer.json")
PUBLISHED_SUFFIX = ".published.json"
# "_five_facts_check_answer.json": the pane's tests' answers with the five facts stated, made by
# apps/revit_addin/tools/evals/make_five_facts_answers.py and gitignored, as the apartment answers above are
GENERATED_SUFFIXES = (".egg-info", PUBLISHED_SUFFIX, ".rhl", ".3dmbak", "_five_facts_check_answer.json")


def generated_name(name: str) -> bool:
    return name.startswith(".") or name in GENERATED_NAMES or name.endswith(GENERATED_SUFFIXES)


WATCHED = ("packages", "regulations", "docs/research")      # what the worker holds read: its code, the law, the reports
WRITTEN = (".pyc", ".pyo", ".tmp")                          # what Python and publish write beside them (never read)
# what an editor or Office writes beside a file it has open (never read): Excel's and Word's owner file "~$name", a
# backup "name~", an autosave "#name#" (the rules spreadsheet, regulations/.../ithaca_city_rules.xlsx, is opened to read)
# only Office's own names: a "~$x.yaml" is read by the rule compile by its suffix (#656), so it is watched
OFFICE = (".xlsx", ".xls", ".xlsm", ".docx", ".docm", ".doc", ".pptx", ".ppt")


def _open_beside(name: str) -> bool:
    """Office's owner file "~$name.xlsx" (Office suffixes only), an editor's backup "name~" or autosave "#name#"."""
    return (name.startswith("~$") and name.lower().endswith(OFFICE)) or name.endswith("~") or \
        (len(name) > 1 and name.startswith("#") and name.endswith("#"))


def watched_files(repo: Path = REPO) -> list[Path]:
    """What the worker holds read: every file under WATCHED but the tests and what Python and the tools write there
    (compiled code, caches, build records, the certificates and the publishing lock: generated_name, WRITTEN), and what
    an editor or Office writes beside a file it has open."""
    out = []
    for top in WATCHED:
        for dirpath, dirs, names in os.walk(repo / top):
            # never into a folder of what tools make (a __pycache__, .pytest_cache, the certificates) or the tests
            dirs[:] = [d for d in dirs if d != "tests" and not generated_name(d) and not d.endswith(".egg-info")]
            out += [Path(dirpath) / n for n in names if not generated_name(n) and not n.endswith(WRITTEN)
                    and not _open_beside(n)]
    return out


def files_now(kept: dict | None = None, repo: Path = REPO) -> dict:
    """{repo path: (mtime_ns, size, sha256)} of the watched files now; a file whose time and size are as `kept` has
    them keeps its sha256 unread (a file that can't be read raises)."""
    out = {}
    for f in watched_files(repo):
        name = f.relative_to(repo).as_posix() if f.is_relative_to(repo) else f.as_posix()
        try:
            s = os.stat(f)
        except FileNotFoundError:       # gone since the listing: absent (a change, if it was there before)
            continue
        was = (kept or {}).get(name)
        same = was is not None and was[0] == s.st_mtime_ns and was[1] == s.st_size
        if not same:
            try:
                was = (s.st_mtime_ns, s.st_size, hashlib.sha256(f.read_bytes()).hexdigest())
            except FileNotFoundError:
                continue
        out[name] = was
    return out
