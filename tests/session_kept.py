"""Work a test session (one pytest-xdist worker) does once and hands out again: a deterministic computation the
tests repeat with the very same inputs (a test building's routes, measured in test after test), kept by the exact
inputs and handed out as a fresh copy each time. Tests only: no production code reads it.

    from session_kept import kept
    got = kept(measure, description)              # measure(description), worked out once per worker

What it never does, each pinned in tests/test_session_kept.py:
- **hand out a stale answer:** the key is the function's own name and the SHA-256 of its inputs pickled, so every
  number to the bit and every type is in it (as egress._routes_kept keys the routes); different inputs are worked
  out afresh.
- **let one test change another's:** what is kept is the answer pickled; each caller gets its own copy.
- **keep an answer worked out under a stand-in:** a test that may stand in for code (it asks for pytest's
  `monkeypatch`, or its module uses MonkeyPatch, mock or patch), or while any checker module's name or class
  attribute holds other than what the session started with (a fixture that assigned a stand-in or changed a
  setting), works it out afresh and keeps nothing.
- **skip a change to its inputs:** a working out that changes what it was given (as a caller could see) is never
  kept for those inputs.
- **(a limit, stated)** a checker module's dict or list changed in place by a test without `monkeypatch` is not
  seen (names are watched by identity); no test does so, and a kept answer is still set against a fresh one once.
- **hide a regression:** the first time a kept answer is handed out again, it is set against a fresh working out
  of the same inputs and must be identical (or equal), so a kept answer is never trusted unchecked; once per
  answer per worker.

The repo-root conftest.py tells it, test by test (its setup, its module's fixtures, its run), whether the test may
stand in for code (`starting`, `ending`), and takes the session's first look at the checker's packages once every
test module is imported (`baseline`).
"""

import hashlib
import inspect
import pickle
import re
import sys
from collections import OrderedDict

# the code a kept answer may run, watched for stand-ins: the routes (all of model_measurement), the part kinds they
# read (rule_format.parts) and the checker module that holds the measure (design_checker.egress). Only these: the
# rest of rule_format and design_checker fill and change their own module settings as they work (a rulebook check
# notes the repo's file names), which the routes never read
WATCHED = ("model_measurement", "rule_format.parts", "design_checker.egress")
# a name a module fills itself when first used (None until then): taken as the session's own only when it holds what
# the module's own filler gives
LAZY_FILLS = {("rule_format.parts", ("_REGISTRY",)): "load_registry"}
# a module whose source may stand in for code where the test's fixtures don't show it: pytest's MonkeyPatch outside
# its fixture (a context in a helper), unittest.mock (the `monkeypatch` fixture is seen per test, by its name)
STANDS_IN = re.compile(r"MonkeyPatch|\bmock\b|\bpatch\(|patch\.object")

_KEPT: "OrderedDict[tuple, bytes]" = OrderedDict()  # (function name, SHA-256 of the inputs pickled) -> answer pickled
# answers kept per worker, the least recently asked let go first: a test building's routes are a few MB, and the
# repeats are close together (the same layouts in one file's tests, or the next file's); 700 distinct routes are
# measured over the egress tests, so keeping them all could take GBs on a CI runner
KEPT_MOST = 16
_CHECKED: set = set()       # keys whose kept answer was set against a fresh one
_CHANGES_ITS_INPUTS: set = set()    # keys whose working out changed its own inputs: never kept
_GONE = object()
_SEEN: dict = {}            # (module, (name,) or (class, attribute)) -> what it held when first seen
_STATE = {"may_stand_in": True}     # until conftest says otherwise: nothing is kept
_MODULE_STANDS_IN: dict = {}        # a test module's file -> whether its source may stand in for code


def _watched():
    return [(n, m) for n, m in list(sys.modules.items())
            if m is not None and any(n == w or n.startswith(w + ".") for w in WATCHED)]


def _names(module):
    """A module's every name (a function, a class, a constant, a setting, a module it imports) and each of its own
    classes' every attribute, with what it holds now."""
    try:
        items = list(vars(module).items())
    except TypeError:
        return []
    out = []
    for k, v in items:
        out.append(((k,), v))                   # a module it holds too: swapped for a fake one, seen
        if inspect.isclass(v) and v.__module__ == module.__name__:
            out += [((k, a), w) for a, w in list(vars(v).items())]
    return out


def _held(module, path):
    v = vars(module).get(path[0], _GONE)
    if len(path) == 2:
        v = vars(v).get(path[1], _GONE) if inspect.isclass(v) else _GONE
    return v


def _look():
    """Each checker module's names (and its classes' attributes) not seen before, as they hold now: the object itself
    is kept, so its id can't be reused by a stand-in made later."""
    for name, module in _watched():
        for path, v in _names(module):
            _SEEN.setdefault((name, path), v)


def baseline():
    """The first look: each checker module's functions and classes as the session holds them (conftest calls it once
    every test module is imported, before any fixture runs). A module first imported later is looked at when first
    seen."""
    _look()


def _as_started() -> bool:
    """Whether every checker module's every name, and its classes' every attribute, holds the very object the session
    first saw there (none stood in for by anything: a function, a class, a mock, a setting or constant changed)."""
    _look()
    for (name, path), first in _SEEN.items():
        module = sys.modules.get(name)
        if module is None:
            continue
        now = _held(module, path)
        if now is first:
            continue
        fill = LAZY_FILLS.get((name, path))
        if first is None and fill is not None and now == getattr(module, fill)():
            _SEEN[(name, path)] = now           # the module's own setting up when first used, nothing else
            continue
        return False
    return True


def module_may_stand_in(path) -> bool:
    if path not in _MODULE_STANDS_IN:
        try:
            text = open(path, encoding="utf-8").read()
        except OSError:
            text = "MonkeyPatch"            # can't tell: assume it may
        _MODULE_STANDS_IN[path] = bool(STANDS_IN.search(text))
    return _MODULE_STANDS_IN[path]


def starting(fixturenames, module_path):
    """conftest's per-test call: whether this test may stand in for code."""
    _STATE["may_stand_in"] = "monkeypatch" in fixturenames or module_may_stand_in(module_path)


def ending():
    _STATE["may_stand_in"] = True           # between tests (module and session fixtures): nothing is kept


def keeping() -> bool:
    return not _STATE["may_stand_in"] and _as_started()


def _same(a: bytes, b: bytes) -> bool:
    return a == b or pickle.loads(a) == pickle.loads(b)


def kept(fn, *args, **kwargs):
    """fn(*args, **kwargs), worked out once per worker for these exact inputs (see the module's docstring)."""
    if not keeping():
        return fn(*args, **kwargs)
    try:
        inputs = _pickled(args, kwargs)
        key = (f"{fn.__module__}.{fn.__qualname__}", hashlib.sha256(inputs).digest())
    except (pickle.PicklingError, TypeError, AttributeError, RecursionError, ValueError):
        return fn(*args, **kwargs)
    if key in _CHANGES_ITS_INPUTS:
        return fn(*args, **kwargs)
    if key not in _KEPT or key not in _CHECKED:
        got = fn(*args, **kwargs)
        if _pickled(args, kwargs) != inputs:        # it changed what it was given: a kept answer would skip that
            _CHANGES_ITS_INPUTS.add(key)
            return got
        fresh = pickle.dumps(got, protocol=pickle.HIGHEST_PROTOCOL)
        if key not in _KEPT:
            _KEPT[key] = fresh
            while len(_KEPT) > KEPT_MOST:
                gone = next(iter(_KEPT))
                del _KEPT[gone]
                _CHECKED.discard(gone)
            return pickle.loads(fresh)
        assert _same(fresh, _KEPT[key]), f"a kept {key[0]} differs from a fresh one for the same inputs"
        _CHECKED.add(key)
    _KEPT.move_to_end(key)
    return pickle.loads(_KEPT[key])


def _pickled(args, kwargs) -> bytes:
    return pickle.dumps((args, sorted(kwargs.items())), protocol=pickle.HIGHEST_PROTOCOL)
