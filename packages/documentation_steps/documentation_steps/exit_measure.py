"""Step 06's measuring, kept apart from its verdicts: one room's paths from Gordium's route code
(model_measurement/routes), and where that work runs.

    measure(job) -> dict        the paths of one room, in feet; {"problem": why} when the route code gives none
    have(job)                   what was measured before for exactly this plan (memory, then disk), else None
    get(job, deadline)          the same, measuring if need be: here and now, or (BACKGROUND) in one separate process

A job is plain data (the room, its doors, the corridors and their doors, the point), so the same plan always gives the
same answer and an answer can be kept by the job's hash. In the pane's checker (`python -m documentation_steps serve`
sets BACKGROUND) a room is measured in one child process, so an answer never waits on a slow room: a room not finished
reads "still measuring", a room that takes longer than ROOM_LIMIT is stopped and needs input, and what is measured is
kept on disk. The child ends when its parent's pipe closes. Nothing here changes a length: the figures are the route
code's own.

`python -m documentation_steps.exit_measure` is that child: a job a line in, its answer a line out.
"""
import atexit
import hashlib
import json
import os
import queue
import subprocess
import sys
import threading
import time
from pathlib import Path

BACKGROUND = False                # measure in the child process (the pane's checker); else here and now (tests, scripts)
CACHE_DIR: Path | None = None     # where measured rooms are kept between runs (None: memory only)
ROOM_LIMIT = 60.0                 # s: a room that takes longer is stopped and needs input
KEEP = 4000
IN = 12.0

_MEM: dict = {}
_ROUTES: dict = {}
_LOCK = threading.Condition()
_QUEUE: dict = {}                 # key -> job, in the order asked
_WANTED: set = set()
_CHILD = None
_PUMP = None
_ENGINE = None


def _hash(obj) -> str:
    return hashlib.sha1(json.dumps(obj, sort_keys=True, default=str).encode()).hexdigest()


def _engine() -> str:
    """A fingerprint of the measuring code, so a kept answer is never one an older version of the code gave."""
    global _ENGINE
    if _ENGINE is None:
        h = hashlib.sha1(Path(__file__).read_bytes())
        try:
            import importlib.util
            spec = importlib.util.find_spec("model_measurement.routes")
            for f in sorted(Path(next(iter(spec.submodule_search_locations))).glob("*.py")):
                h.update(f.name.encode() + f.read_bytes())
        except Exception:
            h.update(b"no route code")
        _ENGINE = h.hexdigest()[:12]
    return _ENGINE


def key(job: dict) -> str:
    return _hash([_engine(), job])


# ---- the measuring itself ----------------------------------------------------------------------------------------------

def _routes(desc):
    from model_measurement.routes import decision_point
    k = _hash(desc)
    if k not in _ROUTES:
        if len(_ROUTES) >= 48:
            _ROUTES.clear()
        _ROUTES[k] = decision_point.story_routes(desc)
    return _ROUTES[k]


def _line(path, start, names: dict, to: str) -> dict:
    ft = lambda p: [round(float(p[0]) / IN, 3), round(float(p[1]) / IN, 3)]
    said = [names.get(e, "a door") for e in path.exits]
    return {"from": ft(start), "line": [ft(p) for p in path.line], "stop": ft(path.stop) if path.stop else None,
            "ways": [[ft(p) for p in w] for w in path.ways], "to": to, "exits": sorted(map(str, path.exits)),
            "back_ft": None if getattr(path, "back", None) is None else round(path.back / IN, 3),
            "at": "Where the ways part: one to " + " and one to ".join(said) if len(said) == 2 else None}


def _one_way(path, names) -> dict:
    way = names.get(path.exits[0], "a door") if path.exits else None
    return {"problem": ("This floor's corridors reach one way out from here" + (f" ({way})" if way else " at most") +
                        ": a second is needed, or there is a door Gordium didn't read or that isn't confirmed as a way out."),
            "one_way": True}


def measure(job: dict) -> dict:
    """The room's paths, in feet: the farthest point's and, where one is set, the architect's."""
    try:
        from model_measurement.routes import common_path, decision_point, remote
        from model_measurement.routes.stops import Stop
    except ImportError as x:
        return {"problem": f"Gordium's route code isn't installed here ({x}): no path is measured.", "keep": False}
    room, doors, names, point = job["room"], job["doors"], job["ways"], job.get("point")
    net = lambda *more: decision_point.description([*job["rooms"], *[m for m in more if isinstance(m, dict) and "floor" in m]],
                                                   [*[m for m in more if isinstance(m, dict) and "plan" in m], *job["net_doors"]],
                                                   job["passages"])
    try:
        if job.get("direct"):                          # its own door is an exit: the walk to the nearest such door
            alone = _routes(decision_point.room_alone(room, doors))
            far = remote.farthest(alone)
            ids = [d["id"] for d in doors]

            def out_of(p):
                path = decision_point.to_decision_point(alone, p)
                return decision_point.Path(alone.travel(p, ids), path.line[-1] if path.line else None, (min(ids, key=lambda i: alone.travel(p, [i])),),
                                           path.line, [])
            line = lambda path, start: {**_line(path, start, names, "exit"), "at": "At " + names.get(path.exits[0], "its door")}
            first = out_of(far.at)
            got = {"far_ft": float(max(far.figure, first.length)) / IN, "far": line(first, far.at), "mine": None, "mine_note": None}
            if point is not None:
                p = (point[0] * IN, point[1] * IN)
                try:
                    mine = out_of(p)
                    got["mine"] = {**line(mine, p), "ft": float(mine.length) / IN}
                except Stop as s:
                    got["mine_note"] = f"From your point: {s.reason}. The farthest point is used."
            return got
        if job.get("through"):                         # a lobby: itself part of the way out, measured on the corridors' own routes
            whole = _routes(net())
            if len(whole.exits) < 2:
                return {"problem": "This floor's corridors reach one way out at most: a second is needed, or there is a door "
                                   "Gordium didn't read or that isn't confirmed as a way out.", "one_way": True}
            far = common_path.story_figure(whole, rooms=[room["id"]])
            path = decision_point.to_decision_point(whole, far.at)
            if path.stop is None:
                return _one_way(path, names)
            to = _hash([room["id"], *sorted(map(str, path.exits))])[:8]
            out_of = lambda p: decision_point.to_decision_point(whole, p)
            got = {"far_ft": float(far.figure) / IN, "far": _line(path, far.at, names, to), "mine": None, "mine_note": None}
        else:
            alone = _routes(decision_point.room_alone(room, doors))
            far = remote.farthest(alone)
            each = {d["id"]: _routes(net(room, d)) for d in doors}
            tails, ways = {}, []                       # each door's two ways: what the architect's tick is for
            for d in doors:                            # what each door adds beyond itself, the same from any point
                path = decision_point.to_decision_point(each[d["id"]], far.at)
                if path.stop is None:
                    return _one_way(path, names)
                tails[d["id"]] = max(0.0, path.length - alone.travel(far.at, [d["id"]]))
                ways.append([d["id"], *sorted(map(str, path.exits))])
            to = _hash(sorted(ways))[:8]

            def out_of(p):
                """From a point: the path out of the door nearest by the walk."""
                walks = {d["id"]: alone.travel(p, [d["id"]]) for d in doors}
                return decision_point.to_decision_point(each[min(walks, key=walks.get)], p)

            got = {"far_ft": float(far.figure + max(tails.values())) / IN, "far": _line(out_of(far.at), far.at, names, to),
                   "mine": None, "mine_note": None}
        if point is not None:
            p = (point[0] * IN, point[1] * IN)
            try:
                mine = out_of(p)
                got["mine"] = {**_line(mine, p, names, to), "ft": float(mine.length) / IN}
            except Stop as s:
                got["mine_note"] = ("Your point is within 1 ft of a corner or of something fixed: the farthest point is used."
                                    if s.key == "inside_ring" else "Your point isn't on the room's floor: the farthest point is used."
                                    if s.key == "not_on_floor" else f"From your point: {s.reason}. The farthest point is used.")
        return got
    except Stop as s:
        return {"problem": f"Gordium couldn't measure it: {s.reason}."}      # the route code's own reason: the same next time
    except Exception as x:                             # the route code failing is a room not measured, never a pass;
        return {"problem": f"Gordium couldn't measure it ({type(x).__name__}: {x}).", "keep": False}     # it may work next time


# ---- what was measured before ------------------------------------------------------------------------------------------

def _file(k: str) -> Path | None:
    return CACHE_DIR / f"{k}.json" if CACHE_DIR else None


def _store(k: str, got: dict, disk: bool = True, again: bool = False):
    """Keeps an answer. `disk` False: not between runs. `again`: a failure that may not happen next time (the measuring
    process died): it is given once, and measured again on the next check."""
    if len(_MEM) >= KEEP:
        _MEM.clear()
    keep = got.pop("keep", True)
    if again:
        got["again"] = True
    _MEM[k] = got
    f = _file(k)
    if f and disk and keep:
        try:
            f.parent.mkdir(parents=True, exist_ok=True)
            tmp = f.with_suffix(f".{os.getpid()}.tmp")
            tmp.write_text(json.dumps(got), encoding="utf-8")
            os.replace(tmp, f)
        except OSError:
            pass                                       # not kept: measured again next time


def have(job: dict) -> dict | None:
    k = key(job)
    if k in _MEM:
        return _MEM[k]
    f = _file(k)
    if f and f.is_file():
        try:
            got = json.loads(f.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            return None
        if isinstance(got, dict) and ("problem" in got or "far_ft" in got):
            _MEM[k] = got
            try:
                os.utime(f)                            # used today: not the next to be cleared
            except OSError:
                pass
            return got
    return None


def get(job: dict, deadline: float | None = None) -> dict | None:
    """The room's measurement; None while the child process is still at it (BACKGROUND, past the deadline)."""
    got = have(job)
    k = key(job)
    if got is not None:
        if got.get("again"):                           # said once; the next check measures it again
            with _LOCK:
                _MEM.pop(k, None)
        return got
    if not BACKGROUND:
        _store(k, measure(job))
        return _MEM[k]
    with _LOCK:
        _WANTED.add(k)
        _QUEUE.setdefault(k, job)
        _start()
        _LOCK.notify_all()
        while k not in _MEM:
            left = (deadline or 0) - time.monotonic()
            if left <= 0:
                return None
            _LOCK.wait(left)
        return _MEM.pop(k) if _MEM[k].get("again") else _MEM[k]


KEEP_DAYS, KEEP_FILES = 30, 20000


def tidy():
    """The answers kept on disk, cleared when the checker starts: those not used for KEEP_DAYS, and the oldest past
    KEEP_FILES."""
    if not CACHE_DIR or not CACHE_DIR.is_dir():
        return
    try:
        files = sorted(((f.stat().st_mtime, f) for f in CACHE_DIR.iterdir() if f.suffix in (".json", ".tmp")), reverse=True)
    except OSError:
        return
    old = time.time() - KEEP_DAYS * 86400
    for n, (when, f) in enumerate(files):
        if when < old or n >= KEEP_FILES or f.suffix == ".tmp":
            try:
                f.unlink()
            except OSError:
                pass


def begin():
    """A new check starts: what it doesn't ask for again is no longer waited on."""
    with _LOCK:
        _WANTED.clear()


def finish():
    with _LOCK:
        for k in [k for k in _QUEUE if k not in _WANTED]:
            del _QUEUE[k]


# ---- the one child process ---------------------------------------------------------------------------------------------

def _start():
    global _PUMP
    if _PUMP is None or not _PUMP.is_alive():
        _PUMP = threading.Thread(target=_pump, daemon=True)
        _PUMP.start()


def _child():
    """The measuring process, started when first needed; its answers arrive on a queue, None when it ends."""
    global _CHILD
    if _CHILD is None or _CHILD[0].poll() is not None:
        proc = subprocess.Popen([sys.executable, "-m", "documentation_steps.exit_measure"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                text=True, encoding="utf-8", creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        lines: queue.Queue = queue.Queue()

        def read():
            for line in proc.stdout:
                lines.put(line)
            lines.put(None)
        threading.Thread(target=read, daemon=True).start()
        _CHILD = (proc, lines)
    return _CHILD


def stop():
    global _CHILD
    if _CHILD is not None:
        try:
            _CHILD[0].kill()
        except OSError:
            pass
        _CHILD = None


atexit.register(stop)


def _pump():
    while True:
        with _LOCK:
            while not _QUEUE:
                _LOCK.wait()
            k, job = next(iter(_QUEUE.items()))
        got, disk, again = None, True, False
        try:
            proc, lines = _child()
            proc.stdin.write(json.dumps({"k": k, "job": job}) + "\n")
            proc.stdin.flush()
            until = time.monotonic() + ROOM_LIMIT
            while got is None:
                line = lines.get(timeout=max(0.01, until - time.monotonic()))
                if line is None:
                    got, disk, again = {"problem": "Gordium couldn't measure it: the measuring stopped unexpectedly. Check again."}, False, True
                    stop()
                else:
                    said = json.loads(line)
                    if said.get("k") == k:
                        got = said["got"]
        except queue.Empty:                            # one room never holds up the rest, or the checker
            stop()
            got, disk = {"problem": f"Too complex to measure: Gordium stopped after {ROOM_LIMIT:.0f} seconds on this room (many fixed "
                                    "things in it make the search long). A person's check."}, False
        except Exception as x:
            stop()
            got, disk, again = {"problem": f"Gordium couldn't measure it ({type(x).__name__}: {x})."}, False, True
        with _LOCK:
            _store(k, got, disk, again)
            _QUEUE.pop(k, None)
            _LOCK.notify_all()


def _serve():
    out = sys.stdout
    sys.stdout = sys.stderr                            # nothing but answers on the pipe
    try:                                               # loaded before anything waits on stdin: on Windows a library can't
        from model_measurement.routes import common_path, decision_point, remote   # noqa: F401  load while a thread reads it
    except ImportError:
        pass                                           # said room by room (measure)
    jobs: queue.Queue = queue.Queue()

    def read():
        for line in sys.stdin:
            jobs.put(line)
        os._exit(0)                                    # the checker is gone: stop, even in the middle of a room
    threading.Thread(target=read, daemon=True).start()
    while True:
        asked = json.loads(jobs.get())
        out.write(json.dumps({"k": asked["k"], "got": measure(asked["job"])}) + "\n")
        out.flush()


if __name__ == "__main__":
    _serve()
