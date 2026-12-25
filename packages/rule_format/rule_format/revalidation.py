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
  packages/ but the tests, what Python and the tools write there left out (compiled code, caches); under regulations/
  and docs/research/ every file a certificate counts, and more: watched.py, UNCERTIFIED_FOLDERS), or can't be read,
  it never publishes again and every law, current or not, is one needs-review item saying to restart (CHANGED): rules are never checked by a
  worker holding another version of the code or of the law. The look is every watched file's size and time (its
  bytes read only where one differs), at most once every LOOKED_S, and once a change is found it stands; before any
  publish every file is read again whatever its time (a copy that kept the old time and size), and while one runs
  every law it may rewrite (every book of each folder with a stale one: GOD-212) is held back until they are read
  again after it; the worker takes its snapshot before it imports any of
  Gordium (`start(first=...)`: watched.py, loaded by its path), and a file written after the process began counts as
  changed; a current certificate is used only if every file it is of (frozen()'s `hashes`) has the bytes the worker
  started with, whoever published it. What an editor or Office writes beside an open file (Excel's "~$name.xlsx")
  never counts. Left: Python's compiled-code cache, which trusts a source's time to the second and its size (two
  same-size saves of one .py within a second); the source is what is watched.
- A law the last re-validation couldn't make current is said so with why (FAILED). Its rules refused, it stays so (its
  files can't change without the worker saying to restart); a publish that failed of itself (a write refused, the
  lock, a compile that crashed), or one that left it not current with nothing said, is tried again after RETRY_S, then
  twice as long each time; one a check finds stale but the run current (a rulebook named another way) after RETRY_S.
"""

import os
import sys
import threading
import time
from pathlib import Path

from . import published
from . import watched
from .rulebook import REPO
from .watched import OFFICE_SUFFIXES, WATCHED, WRITTEN, open_beside  # noqa: F401  (the watch: watched.py)

RUNNING = "running"
FAILED = "failed"
CHANGED = "changed_since_start"
RETRY_S = 120.0                 # a publish that failed of itself (not the law's rules) is tried again after this, doubled
LOOKED_S = 2.0                  # a look at the files stands this long: one check asks for each law it runs
UNREADABLE = "Gordium's files couldn't be read"
# the pane's words, the same for every law (design_checker/egress.py) and zoning's refusal (project_report/report.py)
# the words name no one host: the Rhino plugin runs the same worker (round 5 of #653)
RESTART_WORDS = "Gordium's files changed after it started: close and reopen Revit (or Rhino) to check with them"
UNREADABLE_WORDS = ("Gordium couldn't read its own files after it started: close and reopen Revit (or Rhino) to check "
                    "with them")
STOPPED = "Gordium's check of its files after publishing rules didn't finish"
STOPPED_WORDS = STOPPED + ": close and reopen Revit (or Rhino) to check with them"

_now = time.monotonic
_lock = threading.Lock()
_state = {"on": False, "thread": None, "failed": {}, "files": None, "changed": None, "looked": None, "pending": set(),
          "asked": {}, "held": None}
# held: what a certificate's files are held against where it isn't the start's snapshot (`files`; a test's own)
# asked: {_key: the problems a check saw} of each law a check found not current and was told RUNNING: one the next run
# finds current all the same (a rulebook named another way: its case, a "..") is failed with why, never RUNNING forever
# pending: the _key of every law a re-validation may rewrite while it runs, every book of each folder with a stale one
# (ensure() rewrites every book of a folder it publishes; a law of another folder gets a new certificate only if a file
# changed since start(), which status() says CHANGED: GOD-212): RUNNING even once its new certificate is in place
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


def start(since_ns: int | None = None, first=None) -> None:
    """Turn re-validation on for this process, note the files it starts with, and publish whatever is missing or stale
    now (the worker, as it starts: in the background, never before it answers `hello`). `since_ns`: when the process
    began (time.time_ns(), before it imported any of Gordium): a file written since, read at import before this
    snapshot, may differ from what the process holds, so it is said changed; one whose time is later than the snapshot
    itself is not one written in that window (a zip's or a fast clock's time ahead), so it isn't (else every restart
    would say restart again). Never raises: files that can't be read are said changed (every law then says to
    restart). `first`: the watched files as the process found them before it imported any of Gordium (the worker,
    design_checker/__main__.py: watched.files_now()): its snapshot, so what it read at import is what it looked at, or
    a change the next look finds; an Exception there: files that couldn't be read."""
    try:
        if isinstance(first, Exception):
            raise first
        if first is not None:           # and one written after the process began, read as it loaded (__main__.py)
            files = first
            changed = sorted(f for f, (mtime, _, _) in files.items()
                             if since_ns is not None and since_ns < mtime <= time.time_ns()) or None
        else:
            files = _files_now()
            taken = time.time_ns()
            later = sorted(f for f, (mtime, _, _) in files.items()
                           if since_ns is not None and since_ns < mtime <= taken)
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


def status(folder, book, problems, hashes: dict | None = None) -> dict | None:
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
                if _state["changed"]:   # found since the look above (by a run's read after its publish): it stands
                    return {"state": CHANGED, "why": list(_state["changed"])}
                pending = _key(folder, book) in _state["pending"]
                files = _state["held"] if _state["held"] is not None else _state["files"]
                # a current certificate is of exactly the files this process started with, whoever published it and
                # whenever (frozen(): `hashes`), else every law says to restart: never one of files it doesn't hold
                # (but what Office or an editor writes beside an open file, which no check reads and the watch
                # leaves out: an Excel owner file a certificate's place folder counts until GOD-191, #656)
                other = sorted(n for n, h in (hashes or {}).items()
                               if files is not None and not open_beside(n.rsplit("/", 1)[-1])
                               and (files.get(n) or (None, None, None))[2] != h)
                if other and not pending:
                    _state["changed"] = other
                    return {"state": CHANGED, "why": list(other)}
        except Exception:
            pending = True              # can't tell: never a just-published certificate used unchecked
        return {"state": RUNNING, "why": [JUST_PUBLISHED]} if pending else None
    try:
        key = _key(folder, book)
        with _lock:
            failed = _state["failed"].get(key)
            if failed is not None and _state["thread"] is None and _now() < failed[1]:
                return {"state": FAILED, "why": list(failed[0])}
            if _state["thread"] is None:     # one asked during a run: its next check asks again once it is done
                _state["asked"][key] = list(problems)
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
    # against the start's times every look: a file touched since is read again each time (about 10 ms for all of them),
    # never trusted by an earlier look's time, which a same-size edit within one clock tick keeps (round 6 of #653)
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
        asked, _state["asked"] = _state["asked"], {}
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
        stale = {_key(folder, book) for folder, book in before}
        for key, why in asked.items():  # out of date to a check, current to this run: said why, tried again later
            if key not in stale:        # tried again after RETRY_S, never longer (it may be fine by then)
                failed[key] = (tuple(why) or ("its frozen copy reads as out of date",), _now() + RETRY_S, 1)
        if not before:
            return                      # nothing stale: nothing published, no law held back
        # the laws this run may rewrite: every book of each folder with a stale one (publish(folder) writes a folder's
        # books together; ensure() publishes only the folders stale() names, which frozen() problems always include),
        # each a check says RUNNING until the files are read again after it. A law of another folder isn't held
        # back: no certificate of it is written (GOD-212: a Maine rule file edited held New York's egress back)
        stale_folders = {_key(folder, folder)[0] for folder, _ in before}
        rewrites = {_key(folder, book) for folder, book in published.published_folders()
                    if _key(folder, folder)[0] in stale_folders}
        with _lock:
            _state["pending"] = rewrites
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
            if refused:                 # its rules refused: it stays so (its files can't change without restart)
                failed[key] = (tuple(refused), float("inf"), 0)
            else:                       # the publish failed of itself, or still not current with nothing said (a
                tries = (failed.get(key) or ((), 0.0, 0))[2] + 1     # file no watch counts changed): tried again
                failed[key] = (tuple(broke or why), _now() + RETRY_S * 2 ** (tries - 1), tries)
    except Exception as e:              # never a thread that dies with the state left running
        for key, why in asked.items():  # each a check asked about: said why, tried again later (never RUNNING forever)
            if key not in failed:
                failed[key] = (tuple(why) or (f"re-validating failed ({type(e).__name__}: {e})",), _now() + RETRY_S, 1)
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
    return watched.watched_files(REPO)


def _files_now(kept: dict | None = None) -> dict:
    """{repo path: (mtime_ns, size, sha256)} of the watched files now (watched.files_now)."""
    return watched.files_now(kept, REPO)
