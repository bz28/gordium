"""The worker's re-validation (GOD-185 part 3): a law certificate found missing or out of date with its files is published
again in the background, and until that is done each check says so, the law's rules unused (needs review, never a
pass). Once Gordium's files change on disk after the worker started, it says to restart instead.

Only a process that turns it on (`start`: the Python worker the Rhino and Revit hosts run, `python -m design_checker
serve`) re-validates. Every other reader of a certificate (the recorders, goldens, replay, the tests) keeps refusing a
stale one as it did (published.frozen; design_checker/recorders.py), so nothing it writes ever rests on rules published
behind its back.

- One re-validation at a time in a process (a thread lock decides who starts it), and one publisher at a time across
  processes: published.ensure() holds the publishing lock and looks again, under it, at what is still stale, so two
  workers (or a worker and a test run) never publish one law twice.
- A check made meanwhile reads the certificate as it is: published.publish swaps a certificate in whole (os.replace),
  and frozen() reads one's bytes once and checks them against the files, so a check takes the old one (stale: needs
  review) or the new one (current: the full rows), never part of each. The next check once it is done has the rows.
- What the worker holds: it checks with the code it loaded (some only at its first check) and with law files it read
  once and keeps (lru_caches over records files, a place's settings, files read as a module is imported), while a
  publish validates the files on disk now. So the worker re-validates only the certificates that are missing or stale
  against the files it started with. Once any of Gordium's files changes on disk after start() (every file under
  packages/ but the tests, under regulations/ and under docs/research/; what Python and the tools write there left
  out: compiled code, caches, the certificates, the publishing lock), or can't be read, it never publishes again and
  every law, current or not, is one needs-review item saying to restart (CHANGED): rules are never checked by a
  worker holding another version of the code or of the law. The look is every watched file's size and time (its
  bytes read only where one differs), at most once every LOOKED_S, and once a change is found it stands; before any
  publish every file is read again whatever its time (a copy that kept the old time and size); a file written after
  the process began (`start(since_ns)`), which its imports may have read before the snapshot, counts as changed; what
  an editor or Office writes beside an open file (Excel's "~$name") never counts.
- A law the last re-validation couldn't make current is said so with why (FAILED). Its rules refused, or nothing said
  of it, it stays so (its files can't change without the worker saying to restart); a publish that failed of itself
  (a write refused, the lock, a compile that crashed) is tried again after RETRY_S, then twice as long each time.
"""

import os
import sys
import threading
import time
from pathlib import Path

from . import published
from .rulebook import REPO, generated_name

RUNNING = "running"
FAILED = "failed"
CHANGED = "changed_since_start"
RETRY_S = 120.0                 # a publish that failed of itself (not the law's rules) is tried again after this, doubled
LOOKED_S = 2.0                  # a look at the files stands this long: one check asks for each law it runs
WATCHED = ("packages", "regulations", "docs/research")      # what the worker holds read: its code, the law, the reports
WRITTEN = (".pyc", ".pyo", ".tmp")                          # what Python and publish write beside them (never read)
# what an editor or Office writes beside a file it has open (never read): Excel's and Word's owner file "~$name", a
# backup "name~", an autosave "#name#" (the rules spreadsheet, regulations/.../ithaca_city_rules.xlsx, is opened to read)
OPEN_BESIDE = ("~$", "#")
UNREADABLE = "Gordium's files couldn't be read"
# the pane's words, the same for every law (design_checker/egress.py) and zoning's refusal (project_report/report.py)
RESTART_WORDS = "Gordium's files changed while Revit was open: close and reopen Revit to check with them"
UNREADABLE_WORDS = "Gordium couldn't read its own files while Revit was open: close and reopen Revit to check with them"
STOPPED = "Gordium's check of its files after publishing rules didn't finish"
STOPPED_WORDS = STOPPED + " while Revit was open: close and reopen Revit to check with them"

_now = time.monotonic
_lock = threading.Lock()
_state = {"on": False, "thread": None, "failed": {}, "files": None, "changed": None, "looked": None, "pending": set()}
# pending: the _key of every law while a re-validation runs (ensure() rewrites every book of a folder it publishes, and
# looks again under the lock, so any may get a new certificate): RUNNING even once its new certificate is in place
# (each is put in place as it finishes), until every watched file has been read again after the publish
JUST_PUBLISHED = "Gordium is publishing rules now, and checks its files again before these are used"
# failed: {_key of a law's rulebook: (why, when it may be tried again: inf for its rules refused, how many tries)};
# files: {repo path: (mtime_ns, size, sha256)} of WATCHED as start() found them; changed: those found changed since


class FilesChanged(ValueError):
    """A check refused because Gordium's files changed since this process started (CHANGED: zoning's refusal,
    project_report/report.py). The worker answers it with `"restart": CHANGED` beside its words, so a host restarts
    its worker and checks again on the files as they are now (the Revit add-in, GOD-189), never by reading the words."""


def restart_words(why: list) -> str:
    """The first words of a law dropped as CHANGED: its files changed, or couldn't be read."""
    first = str(why[0]) if why else ""
    return UNREADABLE_WORDS if first.startswith(UNREADABLE) else STOPPED_WORDS if first.startswith(STOPPED) \
        else RESTART_WORDS


def start(since_ns: int | None = None) -> None:
    """Turn re-validation on for this process, note the files it starts with, and publish whatever is missing or stale
    now (the worker, as it starts: in the background, never before it answers `hello`). `since_ns`: when the process
    began (time.time_ns(), before it imported any of Gordium): a file written since, read at import before this
    snapshot, may differ from what the process holds, so it is said changed; one whose time is later than the snapshot
    itself is not one written in that window (a zip's or a fast clock's time ahead), so it isn't (else every restart
    would say restart again). Never raises: files that can't be read are said changed (every law then says to
    restart)."""
    try:
        files = _files_now()
        taken = time.time_ns()
        later = sorted(f for f, (mtime, _, _) in files.items() if since_ns is not None and since_ns < mtime <= taken)
        changed = later or None
    except Exception as e:
        files, changed = {}, [f"{UNREADABLE} ({type(e).__name__}: {e})"]
        print(f"re-validation off: {changed[0]}", file=sys.stderr)
    with _lock:
        _state["on"] = True
        if _state["files"] is None:
            _state["files"], _state["changed"] = files, changed
        if not _state["changed"]:
            _begin()


def stop() -> None:
    """Turn it off again (tests); a re-validation under way finishes."""
    with _lock:
        _state["on"] = False


def wait(timeout: float | None = None) -> bool:
    """Wait for a re-validation under way (tests, and a host that asks): True once none is."""
    with _lock:
        thread = _state["thread"]
    if thread is not None:
        thread.join(timeout)
        return not thread.is_alive()
    return True


def status(folder, book, problems) -> dict | None:
    """For a law whose certificate frozen() gave `problems` (none: current): None where this process doesn't
    re-validate, or a current certificate with nothing to say; {"state": CHANGED, "why": [...]} for every law, current
    or not, once Gordium's files changed on disk since this process started (the caller drops it: its rules aren't
    used); {"state": FAILED, "why": [...]} where the last re-validation couldn't make it current (and it isn't time to
    try again); else {"state": RUNNING}, one re-validation started now if none is under way. Never raises: files that
    can't be looked at are said changed (never a current law used unchecked); any other status that can't be worked
    out is None for a law with problems (still one needs-review item)."""
    with _lock:
        if not _state["on"]:
            return None
    try:
        changed = changed_since_start()
    except Exception as e:
        changed = [f"{UNREADABLE} ({type(e).__name__}: {e})"]
        with _lock:
            _state["changed"] = changed
    if changed:
        return {"state": CHANGED, "why": changed}
    if not problems:
        try:
            with _lock:
                pending = _key(folder, book) in _state["pending"]
        except Exception:
            pending = True              # can't tell: never a just-published certificate used unchecked
        return {"state": RUNNING, "why": [JUST_PUBLISHED]} if pending else None
    try:
        key = _key(folder, book)
        with _lock:
            failed = _state["failed"].get(key)
            if failed is not None and _state["thread"] is None and _now() < failed[1]:
                return {"state": FAILED, "why": list(failed[0])}
            _begin()
        return {"state": RUNNING}
    except Exception:
        return None


def changed_since_start() -> list[str]:
    """Gordium's files changed on disk (edited, added, gone) since start(), by repo path; [] where none is, or this
    process never started. Raises where they can't be read (status: said changed)."""
    with _lock:
        files, changed, looked = _state["files"], _state["changed"], _state["looked"]
    if changed:                         # found, or set by start() or a re-validation that stopped: it stands
        return list(changed)
    if files is None:
        return []
    if looked is not None and _now() - looked < LOOKED_S:
        return []
    now = _files_now(files)
    found = sorted(set(files) ^ set(now) | {f for f in files if f in now and now[f][2] != files[f][2]})
    with _lock:
        if found:
            _state["changed"] = found
        _state["looked"] = _now()
    return found


def _begin() -> None:
    """Start the one re-validation thread if none is running (the caller holds _lock)."""
    if _state["thread"] is None:
        _state["thread"] = threading.Thread(target=_run, name="re-validate laws", daemon=True)
        _state["thread"].start()


def _run() -> None:
    with _lock:
        failed = dict(_state["failed"])
    checked = False                     # the files read again after a publish (else pending never clears to "used")
    try:
        try:
            moved = changed_since_start() or _rewritten()
        except Exception as e:          # can't be read: said so (status: every law), never a publish tried again
            with _lock:
                _state["changed"] = [f"{UNREADABLE} ({type(e).__name__}: {e})"]
            return
        if moved:
            return                      # never a certificate of files this process doesn't hold (status says why)
        memo, before = {}, []
        for folder, book in published.published_folders():
            if published.frozen(folder, book, memo=memo)["problems"]:
                before.append((folder, book))
        if not before:
            return                      # nothing stale: nothing published, no law held back
        every = {_key(folder, book) for folder, book in published.published_folders()}
        with _lock:                     # every law a check says RUNNING until the files are read again after it
            _state["pending"] = every
        try:
            notes = published.ensure()
        except Exception as e:          # the lock or the disk: every law still stale failed, with why
            notes = [f"publishing failed ({type(e).__name__}: {e})"]
        for note in notes:
            print(f"not published: {note}", file=sys.stderr)
        try:                            # and again after: a file rewritten during the publish (minutes) is said changed
            if _rewritten():
                return
            checked = True
        except Exception as e:
            with _lock:
                _state["changed"] = [f"{UNREADABLE} ({type(e).__name__}: {e})"]
            return
        memo = {}
        for folder, book in before:
            key = _key(folder, book)
            why = published.frozen(folder, book, memo=memo)["problems"]     # as a check reads it (status's input)
            if not why:
                failed.pop(key, None)
                continue
            refused = [n for n in notes if n.startswith(f"{published._shown(book)}:")]     # its rules (publish())
            broke = [n for n in notes if n.startswith((f"{published._shown(folder)}:", "publishing failed"))]
            if broke and not refused:   # the publish itself failed (ensure: a compile or a write): tried again later
                tries = (failed.get(key) or ((), 0.0, 0))[2] + 1
                failed[key] = (tuple(broke), _now() + RETRY_S * 2 ** (tries - 1), tries)
            else:                       # its rules refused, or still not current with nothing said: it stays so
                failed[key] = (tuple(refused or why), float("inf"), 0)
    except Exception as e:              # never a thread that dies with the state left running
        print(f"re-validating the law certificates failed ({type(e).__name__}: {e}): run {published.PUBLISH}",
              file=sys.stderr)
    finally:                            # CHANGED (if found) is set before pending clears: never a gap
        with _lock:
            if _state["pending"] and not checked and not _state["changed"]:     # stopped before the read after
                _state["changed"] = [STOPPED]
            _state["failed"] = failed
            _state["pending"] = set()
            _state["thread"] = None


def _rewritten() -> list[str]:
    """Before a publish, every watched file read again whatever its size and time (a copy that kept a file's old time
    and size, cp -p or an unzip, isn't seen by the quick look): any whose bytes differ from start()'s is said changed,
    so a publish never certifies files this process doesn't hold. Raises where they can't be read (_run: not
    published)."""
    with _lock:
        files = _state["files"]
    if files is None:
        return []
    now = _files_now()
    found = sorted(set(files) ^ set(now) | {f for f in files if f in now and now[f][2] != files[f][2]})
    if found:
        with _lock:
            _state["changed"] = found
    return found


def _key(folder, book) -> tuple[str, str]:
    """A law's rulebook, the one its certificate is of."""
    return str(Path(folder).resolve()), str(Path(book).resolve())


def _watched_files() -> list[Path]:
    """What the worker holds read: every file under WATCHED but the tests and what Python and the tools write there
    (compiled code, caches, build records, the certificates and the publishing lock: rulebook.generated_name, WRITTEN)."""
    out = []
    for top in WATCHED:
        for dirpath, dirs, names in os.walk(REPO / top):
            # never into a folder of what tools make (a __pycache__, .pytest_cache, the certificates) or the tests
            dirs[:] = [d for d in dirs if d != "tests" and not generated_name(d) and not d.endswith(".egg-info")]
            out += [Path(dirpath) / n for n in names if not generated_name(n) and not n.endswith(WRITTEN)
                    and not n.startswith(OPEN_BESIDE) and not n.endswith(("~", "#"))]
    return out


def _files_now(kept: dict | None = None) -> dict:
    """{repo path: (mtime_ns, size, sha256)} of the watched files now; a file whose time and size are as `kept` has
    them keeps its sha256 unread."""
    out = {}
    for f in _watched_files():
        name = f.relative_to(REPO).as_posix() if f.is_relative_to(REPO) else f.as_posix()
        try:
            s = os.stat(f)
        except FileNotFoundError:       # gone since the listing: absent (a change, if it was there before)
            continue
        was = (kept or {}).get(name)
        same = was is not None and was[0] == s.st_mtime_ns and was[1] == s.st_size
        out[name] = was if same else (s.st_mtime_ns, s.st_size, published._sha(f))
    return out
