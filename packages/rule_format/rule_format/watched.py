"""What the Python worker watches of Gordium's own files (rule_format/revalidation.py), and the names every walk of the
repo leaves out (rulebook.generated_name). It imports nothing of Gordium's, so the worker can look at its files before
it loads (and reads) any of them (design_checker/__main__.py, `serve`): what it then reads at import is what it looked
at, or a change the next look finds."""

import hashlib
import os
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]

# The names that are no file of the repo's own (generated_name): the walk of the repo (rulebook.repo_file_names) skips
# them, and so do the folder listings a published law's certificate keeps (rule_format/published.py): one rule for
# both, so a certificate never leaves out a name this walk could see, and publishing never changes what it sees.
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
                   # and its "no ramps" tick held back, and refused (make_apartment_answer.py four_unit_ramp_held
                   # four_unit_ramp_refused; GOD-223)
                   "four_unit_ramp_held_check_answer.json", "four_unit_ramp_refused_check_answer.json",
                   # and the twelve-unit with spot grades round it, finished and plain (make_apartment_answer.py
                   # twelve_unit_finished_spots twelve_unit_plain_spots; GOD-241)
                   "twelve_unit_apartment_finished_spots_check_answer.json",
                   "twelve_unit_apartment_plain_spots_check_answer.json",
                   # and the pane renders' made-up near-limit readings (make_near_limit_answer.py)
                   "near_limit_check_answer.json")
PUBLISHED_SUFFIX = ".published.json"
# "_five_facts_check_answer.json": the pane's tests' answers with the five facts stated, made by
# apps/revit_addin/tools/evals/make_five_facts_answers.py and gitignored, as the apartment answers above are
GENERATED_SUFFIXES = (".egg-info", PUBLISHED_SUFFIX, ".rhl", ".3dmbak", "_five_facts_check_answer.json")


# the documents Office writes an owner file "~$name" beside while open (it keeps the document's own suffix)
OFFICE_SUFFIXES = (".xlsx", ".xlsm", ".xls", ".docx", ".docm", ".doc", ".pptx", ".ppt")


def open_beside(name: str) -> bool:
    """Whether a name is what an editor or Office writes beside a file it has open, never read by a check (GOD-191):
    Excel's and Word's owner file "~$name" of an Office document (written while regulations/.../ithaca_city_rules.xlsx
    is open, and often left after), an editor's backup "name~" and an autosave "#name#". The one list of them:
    published.place_files and shared_files, the folder listings (published._listing), the repo walk
    (rulebook.repo_file_names, through generated_name) and the worker's watch (watched_files, revalidation.status) all
    leave them out, so opening a spreadsheet never makes a certificate stale or the worker restart. Never a name the
    compile can read: it finds rule, label and text files by their suffix (.yaml, .jsonl), so a "~$" name with any
    other suffix than an Office document's still counts (review round 1: "~$x.yaml" in a rule files folder is read by
    rule_files_problems, so it must make the certificate stale), and "name~" and "#name#" end in no suffix any reader
    looks for."""
    return (name.startswith("~$") and name.lower().endswith(OFFICE_SUFFIXES)) or name.endswith("~") \
        or (len(name) > 1 and name.startswith("#") and name.endswith("#"))


# the suffixes the compile finds the law's files by (rule, label, settings and text files), however they are named
READ_SUFFIXES = (".yaml", ".yml", ".jsonl")


def hidden_law_file(name: str) -> bool:
    """A hidden name ending in a suffix the compile finds files by (".x.yaml"; "._chapter_03.yaml", the copy macOS
    writes beside a file): the compile's walks (rglob, glob) see it as any other, so it is never left out as hidden
    (GOD-191 follow-up: a hidden rule file added after a publish left the certificate current while a fresh compile
    refused the law). Every certificate and the worker's watch count it, so one appearing makes the certificate
    stale, and the compile reports it as a problem (rulebook.hidden_file_problems): never read unseen, never left out
    unseen. Other hidden names (.DS_Store, a publish's lock and temporary files) stay left out. An editor's lock of an
    open rule file (Emacs's ".#R-1b.yaml") is one too, the safe way: on Windows the compile's walks read it, so the law
    is refused (and elsewhere its certificate stale) until the file is saved and the lock goes."""
    return name.startswith(".") and name.lower().endswith(READ_SUFFIXES)


def hidden(name: str) -> bool:
    """A hidden name every walk leaves out: a dot name but a hidden_law_file."""
    return name.startswith(".") and not hidden_law_file(name)


def tool_made(name: str) -> bool:
    """A file or folder a tool makes as it runs, or publish writes (GENERATED_NAMES, GENERATED_SUFFIXES, hidden names)."""
    return hidden(name) or name in GENERATED_NAMES or name.endswith(GENERATED_SUFFIXES)


def generated_name(name: str) -> bool:
    return tool_made(name) or open_beside(name)


WATCHED = ("packages", "regulations", "docs/research")      # what the worker holds read: its code, the law, the reports
WRITTEN = (".pyc", ".pyo", ".tmp")                          # what Python and publish write beside them (never read)
LAW = ("regulations", "docs/research")                      # of WATCHED, the files a certificate counts by folder

# What no certificate counts of the law (LAW), one rule for the certificates (published.place_files, shared_files,
# _folder_inputs, _shared) and the worker's watch, so the two can't drift apart: in a law folder (under JURISDICTIONS)
# the folder publish writes (its certificates), and anywhere by file name a hidden file (a publish's lock and
# temporary files) and what an editor or Office writes beside a file it has open. A certified file can be in any
# other folder (a "build/", "tests/" or ".x/" of rule files too: the compile finds rule files by their suffix; and the
# shared files, regulations/ outside JURISDICTIONS and docs/research/, in any folder at all), so the watch holds every
# other file of the law: a certified file it doesn't hold says restart for every law, every time (review of the #656
# merge). It holds more than the certificates count (a place's source PDFs, its forms but forms.yaml: place_files),
# which only says restart when one changes, the safe way.
UNCERTIFIED_FOLDERS = ("7_published_rulebooks",)
JURISDICTIONS = "regulations/jurisdictions"


def uncertified_name(name: str) -> bool:
    """A file name of the law no certificate counts, in any folder: a hidden file (but a hidden_law_file), or one
    open_beside."""
    return hidden(name) or open_beside(name)


def watched_files(repo: Path = REPO) -> list[Path]:
    """What the worker holds read: of the law (LAW), every file a certificate could count (all but UNCERTIFIED_FOLDERS
    and uncertified_name; a place's source PDFs and forms too, which no certificate counts); of the code (packages/),
    every file but the tests and what Python and the tools write there (compiled code, caches, build records:
    generated_name, WRITTEN), and what an editor or Office writes beside a file it has open."""
    out = []
    for top in WATCHED:
        law = top in LAW
        for dirpath, dirs, names in os.walk(repo / top):
            if law:
                if Path(dirpath).is_relative_to(repo / JURISDICTIONS):
                    dirs[:] = [d for d in dirs if d not in UNCERTIFIED_FOLDERS]
                out += [Path(dirpath) / n for n in names if not uncertified_name(n)]
                continue
            # never into a folder of what tools make (a __pycache__, .pytest_cache) or the tests (open_beside is of
            # file names only: a folder "old~" is walked)
            dirs[:] = [d for d in dirs if d != "tests" and not tool_made(d) and not d.endswith(".egg-info")]
            # (generated_name leaves out what an editor or Office writes beside an open file too: open_beside)
            out += [Path(dirpath) / n for n in names if not generated_name(n) and not n.endswith(WRITTEN)]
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
