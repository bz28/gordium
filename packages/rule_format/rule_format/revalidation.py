"""The worker's re-validation (GOD-185 part 3): a law certificate found missing or out of date with its files is published
again in the background, and until that is done each check says so, the law's rules unused (needs review, never a
pass).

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
- The code: a publish compiles in a fresh process, from the code on disk, while the worker checks with the code it
  loaded (some of it only at its first check). So once any of Gordium's code (every file under packages/ but the tests,
  as start() found it) changes on disk, or can't be read, the worker never publishes again and every law, current or
  not, is one needs-review item saying to restart (CODE_CHANGED): rules are never validated, or published by another
  process, with one version of the code and checked by another. The check is the files' sizes and times, a file read
  only where one differs, and once a change is found it stands.
- A law the last re-validation couldn't make current is said so with why. Its rules refused (or the publish saying
  nothing of it), it isn't tried again until one of its files is edited, the same file again included (`_digest`);
  a publish that failed of itself (the disk, the lock, a compile that crashed) is tried again after RETRY_S.
"""

import hashlib
import os
import sys
import threading
import time
from pathlib import Path

from . import published
from .rulebook import REPO, cited_folders, generated_name

RUNNING = "running"
FAILED = "failed"
CODE_CHANGED = "code_changed"
RETRY_S = 120.0                 # a publish that failed of itself (not the law's rules) is tried again after this
LOOKED_S = 2.0                  # a look at the code stands this long: one check asks for each law it runs

_now = time.monotonic
_lock = threading.Lock()
_state = {"on": False, "thread": None, "failed": {}, "code": None, "changed": None, "looked": None}
# failed: {_key of a law's rulebook: (_digest of its law's files as the run began, or None for a publish that failed
# of itself, why, when it may be tried again)}; code: {file: (mtime_ns, size, sha256)} of Gordium's code as start()
# found it; changed: the files found changed since (it stands once found)


def start() -> None:
    """Turn re-validation on for this process, note the code it runs, and publish whatever is missing or stale now
    (the worker, as it starts: in the background, never before it answers `hello`)."""
    with _lock:
        _state["on"] = True
        if _state["code"] is None:
            _state["code"] = _code_now()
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
    re-validate, or a current certificate with nothing to say; {"state": CODE_CHANGED, "why": [...]} for every law,
    current or not, once Gordium's own code changed on disk since this process started (the caller drops it: its rules
    aren't used); {"state": FAILED, "why": [...]} where the last re-validation couldn't make it current and nothing it
    rests on has changed since; else {"state": RUNNING}, one re-validation started now if none is under way. Never
    raises: where the code can't be checked it is said changed (never a current law used unchecked); any other status
    that can't be worked out is None for a law with problems (still one needs-review item)."""
    with _lock:
        if not _state["on"]:
            return None
    try:
        changed = code_changed()
    except Exception as e:
        changed = [f"Gordium's code couldn't be read ({type(e).__name__}: {e})"]
    if changed:
        return {"state": CODE_CHANGED, "why": changed}
    if not problems:
        return None
    try:
        key = _key(folder, book)
        with _lock:
            failed = _state["failed"].get(key)
        if failed is not None:
            digest, why, until = failed
            if digest is None and _now() < until or digest is not None and digest == _digest(Path(folder)):
                with _lock:
                    if _state["thread"] is None:
                        return {"state": FAILED, "why": list(why)}
        with _lock:
            _begin()
        return {"state": RUNNING}
    except Exception:
        return None


def code_changed() -> list[str]:
    """Gordium's code files changed on disk (edited, added, gone) since start(), by repo path; [] where none is, or this
    process never started. Raises where they can't be read (status: said changed)."""
    with _lock:
        code, changed = _state["code"], _state["changed"]
    if code is None:
        return []
    if changed:
        return list(changed)
    with _lock:
        looked = _state["looked"]
    if looked is not None and _now() - looked < LOOKED_S:
        return []
    now = _code_now(code)
    found = sorted(set(code) ^ set(now) | {f for f in code if f in now and now[f][2] != code[f][2]})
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
    failed = {}
    try:
        if code_changed():
            return                      # never a certificate this process's code didn't validate (status says why)
        memo, before = {}, {}
        for folder, book in published.published_folders():
            if published.frozen(folder, book, memo=memo)["problems"]:
                before[_key(folder, book)] = (folder, book, _digest(folder))
        try:
            notes = published.ensure()
        except Exception as e:          # the lock or the disk: every law still stale failed, with why
            notes = [f"publishing failed ({type(e).__name__}: {e})"]
        for note in notes:
            print(f"not published: {note}", file=sys.stderr)
        memo = {}
        for key, (folder, book, digest) in before.items():
            why = published.frozen(folder, book, memo=memo)["problems"]     # as a check reads it (status's input)
            if not why:
                continue
            refused = [n for n in notes if n.startswith(f"{published._shown(book)}:")]     # its rules (publish())
            broke = [n for n in notes if n.startswith((f"{published._shown(folder)}:", "publishing failed"))]
            if broke and not refused:   # the publish itself failed (ensure: a compile or a write): tried again later
                failed[key] = (None, tuple(broke), _now() + RETRY_S)
            else:                       # keyed by its files as this run found them: a change during the run retries
                failed[key] = (digest, tuple(refused or why), 0.0)
    except Exception as e:              # never a thread that dies with the state left running
        print(f"re-validating the law certificates failed ({type(e).__name__}: {e}): run {published.PUBLISH}",
              file=sys.stderr)
    finally:
        with _lock:
            _state["failed"] = failed
            _state["thread"] = None


def _key(folder, book) -> tuple[str, str]:
    """A law's rulebook, the one its certificate is of."""
    return str(Path(folder).resolve()), str(Path(book).resolve())


def _digest(folder: Path) -> str:
    """sha256 over the name, size and time written of every file a law's certificate rests on (its folder's, each law
    it cites, the shared files), what publish writes left out: a file edited (even the same file again), added or
    removed changes it. Times and sizes, not contents: a law's folder holds its documents' whole extracted text, too
    much to read again at every check of a law left failed."""
    files = list(published.place_files(folder))
    for _, cited in cited_folders(folder):
        files += published.place_files(cited)
    files += published.shared_files(REPO)
    h = hashlib.sha256()
    for f in sorted(set(files)):
        rel = f.relative_to(REPO) if f.is_relative_to(REPO) else f
        if any(generated_name(part) for part in Path(rel).parts):
            continue
        try:
            s = os.stat(f)
            seen = f"{s.st_mtime_ns}:{s.st_size}"
        except FileNotFoundError:
            seen = "gone"
        h.update(Path(rel).as_posix().encode("utf-8") + b"\0" + seen.encode("ascii") + b"\0")
    return h.hexdigest()


def _code_files() -> list[Path]:
    """Gordium's code: every file under packages/ but the tests and what tools make there (caches, build records)."""
    root = REPO / "packages"
    return [f for f in root.rglob("*") if f.is_file() and not any(
        p == "tests" or generated_name(p) or p.endswith(".egg-info") for p in f.relative_to(root).parts)]


def _code_now(kept: dict | None = None) -> dict:
    """{repo path: (mtime_ns, size, sha256)} of Gordium's code now; a file whose time and size are as `kept` has them
    keeps its sha256 unread."""
    out = {}
    for f in _code_files():
        name = f.relative_to(REPO).as_posix() if f.is_relative_to(REPO) else f.as_posix()
        s = os.stat(f)
        was = (kept or {}).get(name)
        same = was is not None and was[0] == s.st_mtime_ns and was[1] == s.st_size
        out[name] = was if same else (s.st_mtime_ns, s.st_size, published._sha(f))
    return out
