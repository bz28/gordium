"""How long a check takes, model by model: the before/after table every speed-up PR puts in its Test Plan
(docs/decisions/2026-12-06_check_speed.md).

    python -m design_checker.speed                         every model, 3 runs each, the table
    python -m design_checker.speed --runs 5 --only europa  some models (names start with the word given)
    python -m design_checker.speed --save <folder>         also writes each answer, byte for byte, to compare
                                                           with another branch's (cmp -r <folder1> <folder2>)

Each model runs in a Python of its own (a fresh worker, as Revit starts one), the way the Revit add-in asks it: the
recorded request, answered by the worker's own answer() (design_checker.__main__). Three times are taken there:

- **first**: the worker's first check (it reads the rulebooks then, parsing those no earlier worker kept on disk; a
  Revit session pays this once);
- **new model**: a check with the rulebooks kept but every answer about this model's geometry forgotten
  (forget(): the first check of a model in a warm worker);
- **again**: the same request once more, nothing forgotten (Check again with nothing changed; what a re-check
  after an edit costs for every part the edit left alone).

Each is the median of --runs runs (each run a fresh Python). The import time of the worker is shown on its own.
The times are wall-clock seconds on this computer; compare a before and an after on the same computer only."""

import argparse
import json
import os
import statistics
import subprocess
import sys
import time
from pathlib import Path

from rule_format.place import places
from rule_format.rulebook import REPO, utf8_console

# the place whose test sites hold the recorded apartments (the registry names it: rule_format/place.py)
SITES = next(p.test_sites for p in places() if (p.test_sites / "four_unit_apartment").is_dir())
PERMITS = REPO / "test_data" / "permit_models"

# name -> the request the Revit add-in sent (recorded in Revit; each one's folder says when and from what)
MODELS = {
    "four_unit": SITES / "four_unit_apartment" / "revit_check_site_request.json",
    "twelve_unit": SITES / "twelve_unit_apartment" / "revit_check_site_request.json",
    "europa_as_received": PERMITS / "365_connecticut" / "revit_request_as_received.json",
    "europa_after_setup": PERMITS / "365_connecticut" / "revit_request_after_setup.json",
    "288_linwood": PERMITS / "288_linwood_ave" / "revit_request_after_setup.json",
    "385_rhode_island": PERMITS / "385_rhode_island" / "revit_request_after_setup.json",
    "422_auburn": PERMITS / "422_auburn_ave" / "revit_request_after_setup.json",
}
# the goldens' own cases, timed as groups (design_checker.goldens.cases): the houses drawn in Rhino (106 Ithaca Rd),
# the deep-run lots, the hand-worked scenarios and the stress test's lots and random designs
GROUPS = ["106_ithaca_rd/", "deep_run/", "scenarios/", "stress/"]


# every answer kept across checks by a model's content (its geometry or its values): (module, its name for what is
# kept). Each speed-up PR that keeps something by a model's content adds its own here; test_speed.py fills each and
# checks forget() empties it, and finds every module-level cache in the checker's packages, each listed here or in
# its own list of caches kept by something else (a file, a call)
GEOMETRY_KEPT = [*{(f"model_measurement.places.{p.adapter('measurement')}.measure", "_ENCLOSED")  # closed solids
                   for p in places()},
                 ("model_measurement.routes.remote", "_H_SEEN"),                    # a triangle's own h
                 ("model_measurement.routes.remote", "_REACH"),                     # a ring set's reach answers
                 ("model_measurement.routes.paths", "_INDEX"),                      # a ring set's neighbours
                 ("design_checker.panel_data", "_WORKED"),                          # a row's asks, by its values
                 ("rule_format.parts", "_STOPS"),                                   # a rule's stop, by its values
                 ("design_checker.egress", "_ROUTES_KEPT"),                         # a model's routes
                 ("design_checker.blockers", "stop_of")]                            # an ask's why, the model's names in it


def forget() -> None:
    """Every answer kept about a model's geometry let go (GEOMETRY_KEPT), the rulebooks kept: what a warm worker
    holds before it first sees a model. One absent (a branch before the speed-up that keeps it) is passed over."""
    import importlib
    for module, name in GEOMETRY_KEPT:
        kept = getattr(importlib.import_module(module), name, None)
        if hasattr(kept, "cache_clear"):          # a function kept by functools.lru_cache
            kept.cache_clear()
        elif kept is not None:
            kept.clear()


def _one(name: str, save: str | None) -> dict:
    """In this Python: the import, then the three checks of one model (or one goldens group)."""
    start = time.perf_counter()
    from design_checker.__main__ import answer
    imported = time.perf_counter() - start
    if name in MODELS:
        request = json.loads(MODELS[name].read_text(encoding="utf-8"))

        def run():
            reply = answer(dict(request))
            if not reply.get("ok"):
                raise SystemExit(f"{name}: the checker refused: {reply.get('error')}")
            return json.dumps(reply)
    else:
        from design_checker import goldens
        cases = {k: v for k, v in goldens.cases().items() if k.startswith(name)}

        def one(fn):
            try:
                return fn()
            except Exception as e:                # noqa: BLE001  (an error is an answer, as the goldens keep it)
                return {"error": f"{type(e).__name__}: {e}"}

        def run():
            return json.dumps({k: one(fn) for k, fn in sorted(cases.items())}, sort_keys=True, default=repr)
    times = {}
    for kind in ("first", "new_model", "again"):
        if kind == "new_model":
            forget()
        begun = time.perf_counter()
        out = run()
        times[kind] = time.perf_counter() - begun
        if save and kind == "first":
            Path(save, name.strip("/").replace("/", "_") + ".json").write_text(out, encoding="utf-8")
        elif save:
            assert Path(save, name.strip("/").replace("/", "_") + ".json").read_text(encoding="utf-8") == out, \
                f"{name}: the {kind} answer differs from the first"
    return {"import": imported, **times}


def table(names: list[str], runs: int, save: str | None) -> list[dict]:
    rows = []
    for name in names:
        got = []
        for _ in range(runs):
            line = subprocess.run([sys.executable, "-m", "design_checker.speed", "--one", name]
                                  + (["--save", save] if save else []),
                                  capture_output=True, text=True, encoding="utf-8", cwd=REPO, env={**os.environ, "PYTHONHASHSEED": "0"})
            if line.returncode:
                raise SystemExit(f"{name}: {line.stderr[-2000:]}")
            got.append(json.loads(line.stdout.strip().splitlines()[-1]))
        rows.append({"model": name, **{k: statistics.median(g[k] for g in got) for k in got[0]}})
        print(f"| {name} | " + " | ".join(f"{rows[-1][k]:.1f}" for k in ("import", "first", "new_model", "again"))
              + " |", flush=True)
    return rows


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(prog="python -m design_checker.speed")
    parser.add_argument("--runs", type=int, default=3)
    parser.add_argument("--only", action="append", default=[])
    parser.add_argument("--save")
    parser.add_argument("--json")
    parser.add_argument("--one", help=argparse.SUPPRESS)
    args = parser.parse_args(argv)
    if args.one:
        print(json.dumps(_one(args.one, args.save)))
        return 0
    names = [n for n in [*MODELS, *GROUPS] if not args.only or any(n.startswith(o) for o in args.only)]
    if args.save:
        Path(args.save).mkdir(parents=True, exist_ok=True)
    print(f"median of {args.runs} runs, seconds\n\n| model | import | first | new model | again |\n|---|---|---|---|---|")
    rows = table(names, args.runs, args.save)
    if args.json:
        Path(args.json).write_text(json.dumps(rows, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    from rule_format.own_checkout import refuse_other_checkout
    refuse_other_checkout(__file__)      # this checkout's code and laws, never another's (GOD-185)
    utf8_console()
    sys.exit(main(sys.argv[1:]))
