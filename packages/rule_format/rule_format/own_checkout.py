"""A tool runs on its own checkout's code, or not at all (GOD-185).

Python imports Gordium from wherever it is installed. A worktree's tool run with the main clone's venv and no
PYTHONPATH imports the main clone's code (its editable install), so it reads that checkout's rules and law certificates
(rule_format.rulebook.REPO is where the imported code sits) and writes what they give as this checkout's answers,
with nothing saying so. Every recorder and generator calls `refuse_other_checkout` first; it stops with a plain
message where:

  - the tool's own file is in another Gordium checkout than the code it imported (a script under apps/), or
  - the folder it was run from is inside another Gordium checkout (`python -m ...` from a worktree), or
  - one of Gordium's own packages was imported from outside the checkout rule_format came from (a mixed path).

A folder outside every Gordium checkout (a temporary folder, CI's runner) says nothing about which code is meant, so
it is never refused. Plain code, no AI; never a rule or an outcome changed.
"""

from __future__ import annotations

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


def checkout_of(path) -> Path | None:
    """The Gordium checkout a file or folder is in (the nearest folder above it with a .git, a file in a worktree, and
    packages/rule_format/rule_format/), or None."""
    p = Path(path).resolve()
    for d in (p, *p.parents):
        if (d / ".git").exists() and (d / "packages" / "rule_format" / "rule_format").is_dir():
            return d
    return None


def _own_packages(repo: Path) -> set[str]:
    """The import names of Gordium's own packages (packages/<folder>/<name>/__init__.py)."""
    return {p.parent.name for p in repo.glob("packages/*/*/__init__.py") if p.parent.name != "tests"}


def other_checkouts(tool_file=None, cwd=None, repo: Path | None = None, modules: dict | None = None) -> list[str]:
    """Each way this run's code isn't its own checkout's, in words ([] when it is). `tool_file`: the tool's own file
    (a script's __file__), `cwd`: the folder it was run from (default the current one), `repo`: the imported code's
    checkout (default rule_format.rulebook.REPO, read now), `modules`: sys.modules."""
    repo = Path(rulebook.REPO if repo is None else repo).resolve()
    out = []
    for what, where in (("the tool {} is in {}", tool_file), ("it was run from {} in {}", cwd or os.getcwd())):
        if where is None:
            continue
        root = checkout_of(where)
        if root is not None and not _same(root, repo):
            out.append(what.format(Path(where).resolve(), root))
    own = _own_packages(repo)
    for name, module in sorted((modules if modules is not None else sys.modules).items()):
        f = getattr(module, "__file__", None)
        if "." in name or name not in own or not f:
            continue
        if not _inside(Path(f).resolve(), repo):
            out.append(f"its {name} is imported from {Path(f).resolve().parent}")
    return out


def refuse_other_checkout(tool_file=None, cwd=None, repo: Path | None = None, modules: dict | None = None) -> None:
    """Stops the tool (SystemExit, exit status 1, the message on stderr) when its code isn't its own checkout's
    (other_checkouts); otherwise does nothing. Called first, before anything is read or written."""
    repo = Path(rulebook.REPO if repo is None else repo)
    found = other_checkouts(tool_file, cwd, repo, modules)
    if not found:
        return
    mine = next((checkout_of(w) for w in (tool_file, cwd or os.getcwd()) if w is not None and checkout_of(w)), None)
    raise SystemExit(STOPPED.format(where="; ".join(found), repo=Path(repo).resolve(),
                                    mine=mine if mine is not None and not _same(mine, Path(repo).resolve())
                                    else "the tool's checkout"))
