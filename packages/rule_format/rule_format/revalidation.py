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
- The code: a publish compiles in a fresh process, from the code on disk, but the worker checks with the code it
  imported when it started. Once any of that code changes on disk (a pull or a merge while Revit is open), the worker
  never publishes again, and every law it would publish, or has published, is one needs-review item saying to restart
  (CODE_CHANGED): a law is never validated by one version of Gordium and checked by another.
- A law the last re-validation couldn't make current (its rules refused, its compile failed) is said so with why, and
  isn't tried again until one of its files changes (their contents, not their names: `_digest`), so never a publish
  started at every check for a law that can't be published, and never one left failed once its file is fixed.
"""

import hashlib
import sys
import threading
from pathlib import Path

from . import published
from .rulebook import REPO, cited_folders, generated_name

RUNNING = "running"
FAILED = "failed"
CODE_CHANGED = "code_changed"

_lock = threading.Lock()
_state = {"on": False, "thread": None, "failed": {}, "code": None, "touched": set()}
# failed: {_key of a law's rulebook: (_digest of its law's files as the run began, why)}; code: {module file: sha256} of the
# repo's code this process imported, as start() found it; touched: the _key of every law a run here set out to publish


def start() -> None:
    """Turn re-validation on for this process, note the code it runs, and publish whatever is missing or stale now
    (the worker, as it starts: in the background, never before it answers `hello`)."""
    with _lock:
        _state["on"] = True
        if _state["code"] is None:
            _state["code"] = _loaded_code()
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
    """For a law whose certificate frozen() gave `problems`: None where this process doesn't re-validate, or there is
    nothing to say (no problems, and a certificate this process never published); {"state": CODE_CHANGED, "why":
    [...]} where Gordium's own code changed on disk since this process started and the law is stale or was published
    here (its rules then aren't used, even with a current certificate: the caller drops the law); {"state": FAILED,
    "why": [...]} where the last re-validation couldn't make it current and none of its files has changed since; else
    {"state": RUNNING}, one re-validation started now if none is under way. Never raises: a status that can't be worked
    out is None, and a law with problems is still one needs-review item."""
    try:
        key = _key(folder, book)
        with _lock:
            if not _state["on"] or not (problems or key in _state["touched"]):
                return None
            code = _state["code"]
        if code is not None and (changed := _changed(code)):
            return {"state": CODE_CHANGED, "why": changed}
        if not problems:
            return None
        with _lock:
            failed = _state["failed"].get(key)
            if _state["thread"] is None and failed is not None and failed[0] == _digest(Path(folder)):
                return {"state": FAILED, "why": list(failed[1])}
            _begin()
            return {"state": RUNNING}
    except Exception:
        return None


def _begin() -> None:
    """Start the one re-validation thread if none is running (the caller holds _lock)."""
    if _state["thread"] is None:
        _state["thread"] = threading.Thread(target=_run, name="re-validate laws", daemon=True)
        _state["thread"].start()


def _run() -> None:
    failed = {}
    try:
        code = _state["code"]
        if code is not None and _changed(code):
            return                      # never a certificate this process's code didn't validate (status says why)
        memo, before = {}, {}
        for folder, book in published.published_folders():
            if published.frozen(folder, book, memo=memo)["problems"]:
                key = _key(folder, book)
                before[key] = (folder, book, _digest(folder))
        with _lock:
            _state["touched"] |= set(before)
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
            # still not current: said with the publish's own words for it where it gave any, else the problems
            mine = [n for n in notes if n.startswith((f"{published._shown(book)}:", f"{published._shown(folder)}:"))
                    or n.startswith("publishing failed")]
            # keyed by its files as this run found them: one changed during the run is tried again at the next check
            failed[key] = (digest, tuple(mine or why))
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
    """sha256 over the contents of every file a law's certificate rests on (its folder's, each law it cites, the shared
    files), what publish writes left out: a file edited (even to the same name), added or removed changes it."""
    files = list(published.place_files(folder))
    for _, cited in cited_folders(folder):
        files += published.place_files(cited)
    files += published.shared_files(REPO)
    h = hashlib.sha256()
    for f in sorted(set(files)):
        rel = f.relative_to(REPO) if f.is_relative_to(REPO) else f
        if any(generated_name(part) for part in Path(rel).parts):
            continue
        h.update(Path(rel).as_posix().encode("utf-8") + b"\0" + (published._sha(f) or "").encode("ascii") + b"\0")
    return h.hexdigest()


def _loaded_code() -> dict:
    """{file: sha256} of every module of the repo's packages this process has imported."""
    root = (REPO / "packages").resolve()
    out = {}
    for module in list(sys.modules.values()):
        name = getattr(module, "__file__", None)
        if not name:
            continue
        p = Path(name).resolve()
        if p.is_relative_to(root) and p.suffix == ".py":
            out[str(p)] = published._sha(p)
    return out


def _changed(code: dict) -> list[str]:
    """The modules of `code` whose file is no longer what this process imported (edited or gone), by repo path."""
    return [Path(f).relative_to(REPO.resolve()).as_posix() if Path(f).is_relative_to(REPO.resolve()) else f
            for f, sha in sorted(code.items()) if published._sha(Path(f)) != sha]
