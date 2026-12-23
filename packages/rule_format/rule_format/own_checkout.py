"""A tool runs on its own checkout's code, or not at all (GOD-185).

Python imports Gordium from wherever it is installed. A worktree's tool run with the main clone's venv and no
PYTHONPATH imports the main clone's code (its editable install), so it reads that checkout's rules and law certificates
(rule_format.rulebook.REPO is where the imported code sits) and writes what they give as this checkout's answers,
with nothing saying so. Every recorder and generator calls `refuse_other_checkout` first; it stops with a plain
message where:

  - the tool's own file is in another Gordium checkout than the code it imported (a script under apps/), or
  - the folder it was run from is inside another Gordium checkout (`python -m ...` from a worktree), unless
    PYTHONPATH names the imported checkout's packages (the code chosen on purpose, as the installer does), or
  - one of Gordium's own packages is (or, imported now, would be) from outside the checkout rule_format came from
    (a mixed path), found without importing it, so a package a script imports later is asked too.

A folder outside every Gordium checkout (a temporary folder, CI's runner) says nothing about which code is meant, so
it is never refused. Plain code, no AI; never a rule or an outcome changed.
"""

from __future__ import annotations

import importlib.util
import os
import sys
from pathlib import Path

from rule_format import rulebook

STOPPED = ("Stopped, nothing written: {where}, but the Gordium code it imported (rule_format.rulebook.REPO) is from "
           "{repo}. It would read that checkout's rules and law certificates and record what they give as this "
           "checkout's. Run it with PYTHONPATH set to {mine}'s packages (each packages/<name> folder), or run "
           "{repo}'s own copy of the tool from that checkout.")


def _same(a: Path, b: Path) -> bool:
    return os.path.normcase(str(a)) == os.path.normcase(str(b))


def _inside(path: Path, root: Path) -> bool:
    p, r = os.path.normcase(str(path)), os.path.normcase(str(root)).rstrip("\\/")
    return p == r or p.startswith(r + os.sep) or p.startswith(r + "/")


def _of(path: Path, repo: Path) -> bool:
    """Whether `path` is the code of checkout `repo`: the checkout it is in is `repo` (a worktree nested inside
    `repo`'s folder is another checkout), or, in no checkout at all (a copy without .git), it sits inside `repo`."""
    root = checkout_of(path)
    return _same(root, repo) if root is not None else _inside(Path(path).resolve(), repo)


def checkout_of(path) -> Path | None:
    """The Gordium checkout a file or folder is in (the nearest folder above it with a .git, a file in a worktree, and
    packages/rule_format/rule_format/), or None."""
    p = Path(path).resolve()
    for d in (p, *p.parents):
        if (d / ".git").exists() and (d / "packages" / "rule_format" / "rule_format").is_dir():
            return d
    return None


def _own_packages(repo: Path) -> list[str]:
    """The import names of Gordium's own packages: each packages/<name>/<name>/ folder (a namespace package such as
    model_measurement has no __init__.py)."""
    return sorted(p.name for p in repo.glob("packages/*/*") if p.is_dir() and p.name == p.parent.name)


def _where_found(name: str, modules: dict) -> Path | None:
    """Where `name` is (or would be) imported from, without importing it: its module's file, or for a namespace
    package the first of its folders that exists (submodules are found there first); None when it can't be found."""
    module = modules.get(name)
    try:
        spec = getattr(module, "__spec__", None) if module is not None else importlib.util.find_spec(name)
    except (ImportError, ValueError):
        spec = None
    if module is not None and getattr(module, "__file__", None):
        return Path(module.__file__)
    if spec is not None and spec.origin and spec.origin not in ("namespace", "built-in", "frozen"):
        return Path(spec.origin)
    folders = list(getattr(module, "__path__", None) or (spec.submodule_search_locations if spec else None) or [])
    return next((Path(f) for f in folders if Path(f).is_dir()), None)     # an editable finder's hook isn't a folder


def other_checkouts(tool_file=None, cwd=None, repo: Path | None = None, modules: dict | None = None,
                    pythonpath: str | None = None) -> list[str]:
    """Each way this run's code isn't its own checkout's, in words ([] when it is). `tool_file`: the tool's own file
    (a script's __file__), `cwd`: the folder it was run from (default the current one), `repo`: the imported code's
    checkout (default rule_format.rulebook.REPO, read now), `modules`: sys.modules, `pythonpath`: the PYTHONPATH
    (default the environment's). The folder run from isn't asked where PYTHONPATH names this checkout's packages:
    the code was then chosen on purpose (an installer run from any folder), never picked up by accident."""
    repo = Path(rulebook.REPO if repo is None else repo).resolve()
    modules = sys.modules if modules is None else modules
    pythonpath = os.environ.get("PYTHONPATH", "") if pythonpath is None else pythonpath
    chosen = any(_of(Path(p), repo) and _inside(Path(p).resolve(), repo / "packages")
                 for p in pythonpath.split(os.pathsep) if p.strip())
    out = []
    for what, where in (("the tool {} is in {}", tool_file), ("it was run from {} in {}", None if chosen else
                                                                 cwd or os.getcwd())):
        if where is None:
            continue
        root = checkout_of(where)
        if root is not None and not _same(root, repo):
            out.append(what.format(Path(where).resolve(), root))
    own = _own_packages(repo)
    for name in own:              # each package, imported yet or not (a script imports design_checker later)
        found = _where_found(name, modules)
        if found is not None and not _of(found, repo):
            out.append(f"its {name} is imported from {found.resolve()}")
    for name, module in sorted(modules.items()):        # and every part of one already imported
        f = getattr(module, "__file__", None)
        if "." in name and name.split(".")[0] in own and f and not _of(Path(f), repo):
            out.append(f"its {name} is imported from {Path(f).resolve()}")
    return out


def refuse_other_checkout(tool_file=None, cwd=None, repo: Path | None = None, modules: dict | None = None,
                          pythonpath: str | None = None) -> None:
    """Stops the tool (SystemExit, exit status 1, the message on stderr) when its code isn't its own checkout's
    (other_checkouts); otherwise does nothing. Called first, before anything is read or written."""
    repo = Path(rulebook.REPO if repo is None else repo)
    found = other_checkouts(tool_file, cwd, repo, modules, pythonpath)
    if not found:
        return
    mine = next((checkout_of(w) for w in (tool_file, cwd or os.getcwd()) if w is not None and checkout_of(w)), None)
    raise SystemExit(STOPPED.format(where="; ".join(found), repo=Path(repo).resolve(),
                                    mine=mine if mine is not None and not _same(mine, Path(repo).resolve())
                                    else "the tool's checkout"))
