"""Compile, then freeze (CLAUDE.md principle 1; docs/decisions/2026-11-23_laws_validation_speed.md): a state law's
validation (compile_law), and each of a place's zoning rulebooks' checks (compile_zoning), is worked out once, in a
fresh process, and frozen as a certificate beside it,
<state folder>/7_published_rulebooks/<book stem>.published.json, with the sha256 of everything it was worked out
from. While rules are draft (approval is deferred, principle 2) certificates are generated files, never committed
(.gitignore): built by `python -m rule_format publish` (CI before the tests, a session-wide pytest fixture, the
Revit add-in's install script, the goldens and permit-sheet commands when one is missing).

    python -m rule_format publish [folder ...]      # writes each rulebook's certificate (refused if it has problems)
    python -m rule_format publish --check [folder]  # a fresh compile must give the same bytes; names what changed

A certificate (FORMAT) is sorted-key JSON with no timestamps, so the same inputs give the same bytes on every
machine:

- `book`: the rulebook's path (from the repo) and sha256, and for a rulebook kept in files (rulebook.RULE_FILES) each
  of its files' path and sha256 in order (`rule_files`); `code_version`: each source's file and sha256 (sources.yaml);
- `inputs`: {path: sha256, or null for a file the compile tried to open that wasn't there}: every file the compile
  opened (recorded by an "open" audit hook in the fresh process, never a list kept by hand), with every file of the
  law folder (place_files, so a file that appears is caught), every file of each law folder its state.yaml `cites`
  (cross-law citation: docs/decisions/2026-11-29_cross_law_citation.md; the cited rulebook's chapter files too) and
  the shared files every check reads (shared_files); `code_version` names each cited source too;
- `listed`: {folder: sha256 of its entry names} of every repo folder the compile listed (the same audit hook's
  os.scandir and os.listdir), the walk of the repo's names left out (`repo_names` below), and every folder of the law
  folder, of each law it cites and of the shared files whatever the compile lists (it also asks whether a file exists, which no audit event
  shows): a name that appears or goes in any of them makes the certificate stale. Names tools make as they run, and
  what publish writes, are left out (rulebook.generated_name, the same rule the repo walk follows);
- `repo_names`: {name: whether a repo file has it} for each file name the compile asked about (a rule's notes may
  name a repo file: rulebook._in_repo), in place of listing every folder of the repo (its walk is left out of `listed`);
- `validator`: {path: sha256} of the repo's modules the compile imported (packages/);
- `outside_repo_reads`: files the compile opened outside the repo and outside Python's own installation (the code
  cache, say): must be empty, and publish refuses a certificate otherwise;
- `result`: compile_law's (a state law) or compile_zoning's (a place's district) {problems, kinds, documents}, typed (a date stays a date, a set a set: _encode), so a
  certificate read back equals a live compile by value. Publish refuses a certificate with problems.

stale() is the cheap recheck (no compile): every input and validator file hashed again and the folder globbed again.
Nothing here keeps state between calls.
"""

import datetime
import hashlib
import json
import os
import site
import subprocess
import sys
import sysconfig
import tempfile
import time
from pathlib import Path

from .rulebook import (PARSE_ONLY, PUBLISHED_SUFFIX, REPO, STATE_SETTINGS, Context, building_code_rulebook,
                       cited_folders, generated_name,
                       law_folders, load, read_rulebook, repo_file_names, rulebook_file_problems, rulebook_for, rulebook_paths,
                       rules_folder, term_file_problems)
from .state_law import state_settings_problems
from .watched import UNCERTIFIED_FOLDERS, uncertified_name   # what no certificate counts, nor the watch holds

FORMAT = "gordium.published_law/2"   # /2: repo_names (PR 4); a /1 certificate is refused, by its format
PUBLISHED = UNCERTIFIED_FOLDERS[0]           # "7_published_rulebooks": the one folder of the law no certificate counts
SUFFIX = PUBLISHED_SUFFIX
SOURCES = "1_source_documents/sources.yaml"
PUBLISH = "python -m rule_format publish"
LOCK = REPO / "regulations/jurisdictions/.publishing.lock"     # one publish at a time (pytest-xdist workers)
LOCK_STALE_S = 3600


class PublishError(Exception):
    """The fresh compile process itself failed (not a law's problem: compile_law never raises)."""


# ---- the compile (the costly part, frozen) --------------------------------------------------------------------------

def compile_law(folder: Path, book: Path) -> dict:
    """The costly part of reading one state law, and the part that is frozen: {"problems": everything wrong with its
    sources, its settings and its rulebook (empty: the rules pass every rule check), "documents": its sources.yaml
    entries, "kinds": the measures its rules may name beyond use and district}. Never raises: sources that can't be
    read are a problem, so the law gives no rules (needs review, never a row). Reads nothing from the code cache
    (use_cache=False), so the same files give the same answer on every machine."""
    out = {"problems": [], "documents": {}, "kinds": {}}
    try:          # never a crash (zoning's answer goes with it), never a rule used unchecked
        ctx = Context.for_jurisdiction(folder, use_cache=False)   # the same answer on every machine
        out["problems"] = ctx.problems + state_settings_problems(folder, ctx) + rulebook_file_problems(book, ctx)
        # and each document of a law it cites (state.yaml `cites`), marked with that law: how a quote of it is shown
        out["documents"] = ctx.sources | {n: {**e, "cited_from": ctx.cited[n]} for n, e in ctx.cited_sources.items()}
        out["kinds"] = {k: v for k, v in ctx.allowed().items() if k not in ("use", "district")}
    except Exception as e:
        out["problems"] = [unreadable(e)]
    return out


def unreadable(e: Exception) -> str:
    return f"its sources can't be read ({type(e).__name__}: {e})"


def compile_zoning(folder: Path, book: Path) -> dict:
    """The costly part of reading one of a place's zoning rulebooks (what project_report.tables checked at every
    check before it was frozen): {"problems": everything wrong with the place's sources and definitions and with the
    rulebook, "documents": its sources.yaml entries, "kinds": {"use": the uses its rules may name}}. Never raises.
    Reads nothing from the code cache (use_cache=False)."""
    out = {"problems": [], "documents": {}, "kinds": {}}
    try:
        ctx = Context.for_jurisdiction(folder, use_cache=False)
        out["problems"] = ctx.problems + [f"{p.name}: {x}" for p, found in term_file_problems(folder, ctx).items()
                                          for x in found] + rulebook_file_problems(book, ctx)
        out["documents"] = ctx.sources
        out["kinds"] = {"use": set(ctx.uses)}
    except Exception as e:
        out["problems"] = [unreadable(e)]
    return out


def compiled(folder: Path, book: Path) -> dict:
    """compile_law for a state law's rulebook, compile_zoning for a place's: what its certificate freezes."""
    return compile_law(folder, book) if (Path(folder) / STATE_SETTINGS).is_file() else compile_zoning(folder, book)


# ---- which files ----------------------------------------------------------------------------------------------------

def place_files(folder: Path) -> list[Path]:
    """Every file of a place's folder a check can read: its settings, rules, definitions, labels, extracted text,
    what isn't checked yet; of its source documents only sources.yaml (their fingerprints), not the PDFs; of the forms
    applicants fill in (forms/, which no check reads: the Excel export copies their layout) only forms.yaml."""
    return [f for f in Path(folder).rglob("*") if f.is_file()
            and not uncertified_name(f.name)                 # hidden, Excel's "~$name" and the like (GOD-191): watched.py
            and (f.parent.name != "1_source_documents" or f.name == "sources.yaml")
            and (f.parent.name != "forms" or f.name == "forms.yaml")]


def shared_files(repo: Path = REPO) -> list[Path]:
    """The files every check reads beside a place's own: under regulations/ outside any place's folder (the rule
    topics, document_extraction_guide/vocabulary.yaml, who may approve: reviewers.yaml) and the research reports under
    docs/research/ that definitions and rules cite."""
    regulations = Path(repo) / "regulations"
    shared = [f for f in regulations.rglob("*") if f.is_file() and "jurisdictions" not in f.relative_to(regulations).parts
              and not uncertified_name(f.name)]
    return shared + [f for f in (Path(repo) / "docs/research").rglob("*") if f.is_file() and not uncertified_name(f.name)]


def _folder_inputs(folder: Path, repo: Path, memo: dict | None = None) -> set[str]:
    """The law folder's files (its certificates left out: they are the output), every file of each law folder it
    cites (state.yaml `cites`: its sources, text, pieces, labels, second reading and every rule file, its chapter files
    too, whatever the compile happens to open: a cited law edited makes this certificate stale) and the shared ones,
    from the repo. `memo`: _read's, so a folder cited by several laws, and the shared files, are listed once for all
    the certificates checked together."""
    memo = {} if memo is None else memo

    def listed(key, work):
        return memo[key] if key in memo else memo.setdefault(key, work())
    own = [f for top in [Path(folder)] + [c for _, c in cited_folders(folder)]
           for f in listed(("files", Path(top)), lambda top=top: place_files(top))
           if not any(part in UNCERTIFIED_FOLDERS for part in f.relative_to(top).parts)]     # the certificates
    return {_rel(f, repo) for f in own + listed(("shared", Path(repo)), lambda: shared_files(repo))}


def _import_path(repo: Path) -> list[Path]:
    """The folders the fresh compile imports from, in order: every package folder of packages/."""
    return [p for p in sorted((Path(repo) / "packages").iterdir()) if p.is_dir() and not _left_out(p.name)]


def certificate_path(folder: Path, book: Path) -> Path:
    return Path(folder) / PUBLISHED / f"{Path(book).stem}{SUFFIX}"


def books_of(folder: Path) -> list[Path]:
    """The rulebooks a law folder's certificates are of, one certificate each: a state law's one rulebook; a place's
    rulebook for each zone (rulebook_for: the hand-drafted one where there is one, else the drafted)."""
    folder = Path(folder)
    if (folder / STATE_SETTINGS).is_file():
        return [b] if (b := building_code_rulebook(folder)) is not None else []
    zones = sorted({p.stem for p in rulebook_paths(rules_folder(folder))})
    return [b for z in zones if (b := rulebook_for(folder, z)) is not None]


def published_folders(repo: Path = REPO) -> list[tuple[Path, Path]]:
    """(law folder, rulebook) for every rulebook of every state law and place, in a stable order."""
    return [(f, b) for f in law_folders(repo) for b in books_of(f)]


def _rel(path: Path, repo: Path) -> str:
    return Path(path).relative_to(repo).as_posix()


# Names never counted in a folder's listing (rulebook.generated_name): made by tools as they run, and what publish
# writes (the 7_published_rulebooks folders and the certificates). The one walk of the whole repo a compile makes
# (rulebook._in_repo: whether a name a rule's notes mention is a repo file) skips exactly these, so leaving them out
# never hides a name the compile could see, and publishing one law never changes another's listings.
_left_out = generated_name


def _generated(rel: Path) -> bool:
    return any(_left_out(part) for part in rel.parts)


def _always_listed(folder: Path, repo: Path) -> set[str]:
    """Every folder of the law folder (1_source_documents too) and of the shared files, listed whether or not the
    compile lists it: the compile also asks whether a file exists (a stat, which no audit event shows: a copy of a
    book kept outside the repo in 1_source_documents is a problem), so a name that appears or goes anywhere there
    must make the certificate stale."""
    tops = [Path(folder), *(c for _, c in cited_folders(folder)), Path(repo) / "docs/research"]   # and each cited law
    regulations = Path(repo) / "regulations"
    # and where the fresh process imports from (fresh(): every folder of packages/ on its path, before Python's own):
    # a package folder that appears could hold a module the compile imports in place of Python's (review round 4)
    packages = Path(repo) / "packages"
    out = {_rel(regulations, repo), _rel(packages, repo)}
    out |= {_rel(d, repo) for d in _import_path(repo)}
    tops += [d for d in regulations.iterdir() if d.is_dir() and d.name != "jurisdictions" and not _left_out(d.name)]
    for top in tops:
        for here, dirs, _ in os.walk(top):
            dirs[:] = [d for d in dirs if not _left_out(d)]
            out.add(_rel(Path(here), repo))
    return out


def _listing(folder: Path) -> str | None:
    """The sha256 of a folder's entry names (files and folders, each marked; generated names left out), or None when
    there is no folder there: a name that appears in, or goes from, a folder the compile listed changes it."""
    try:
        with os.scandir(folder) as entries:
            names = sorted(("d " if e.is_dir() else "f ") + e.name for e in entries if not _left_out(e.name))
    except (FileNotFoundError, NotADirectoryError):
        return None
    return hashlib.sha256("/".join(names).encode("utf-8")).hexdigest()   # "/" is never in a name


def _sha(path: Path) -> str | None:
    """A file's sha256, or None when there is no file there (a file that can't be read raises)."""
    path = Path(path)
    return hashlib.sha256(path.read_bytes()).hexdigest() if path.is_file() else None


def _book_now(book: Path, repo: Path) -> tuple[dict, dict | None]:
    """(the certificate's `book` entry for the rulebook as it is now, {file: bytes} of its files): every file read
    once (rulebook.read_rulebook), so the bytes handed on are the ones hashed. A rulebook that isn't there gives
    sha256 None; one whose files can't all be read gives an entry no certificate holds (`rule_files` says why) and no
    bytes: either way it differs from the certificate's, so the law gives no rules."""
    book = Path(book)
    if not book.is_file():
        return {"path": _rel(book, repo), "sha256": None}, None
    try:
        files = read_rulebook(book)
    except Exception as e:          # a rule file missing or unreadable: never a rule used unchecked
        return {"path": _rel(book, repo), "sha256": _sha(book), "rule_files": f"unreadable ({type(e).__name__}: {e})"}, None
    entry = {"path": _rel(book, repo), "sha256": hashlib.sha256(files[book]).hexdigest()}
    if len(files) > 1:
        entry["rule_files"] = [{"path": _rel(p, repo), "sha256": hashlib.sha256(b).hexdigest()}
                               for p, b in files.items() if p != book]
    return entry, files


# ---- the typed JSON (a certificate read back equals the live compile by value) --------------------------------------

def _encode(o):
    if isinstance(o, dict):
        if any(not isinstance(k, str) for k in o):
            raise TypeError(f"a key that isn't text: {next(k for k in o if not isinstance(k, str))!r}")
        if len(o) == 1 and next(iter(o)).startswith("$"):
            raise TypeError(f"a mapping whose only key starts with $ ({next(iter(o))}) reads as a typed value")
        return {k: _encode(v) for k, v in o.items()}
    if isinstance(o, list):
        return [_encode(v) for v in o]
    if isinstance(o, (set, frozenset)):
        return {"$set": sorted((_encode(v) for v in o), key=lambda v: json.dumps(v, sort_keys=True))}
    if isinstance(o, tuple):
        return {"$tuple": [_encode(v) for v in o]}
    if type(o) is datetime.date:
        return {"$date": o.isoformat()}
    if type(o) is datetime.datetime:
        return {"$datetime": o.isoformat()}
    if o is None or type(o) in (str, int, bool):
        return o
    if type(o) is float:
        if o != o or o in (float("inf"), float("-inf")):
            raise TypeError(f"a number JSON can't keep exactly: {o!r}")
        return o
    raise TypeError(f"a value of type {type(o).__name__} can't be frozen: {o!r}")


def _decode(o):
    if isinstance(o, dict):
        if len(o) == 1:
            (k, v), = o.items()
            if k == "$set":
                return {_decode(x) for x in v}
            if k == "$tuple":
                return tuple(_decode(x) for x in v)
            if k == "$date":
                return datetime.date.fromisoformat(v)
            if k == "$datetime":
                return datetime.datetime.fromisoformat(v)
        return {k: _decode(v) for k, v in o.items()}
    if isinstance(o, list):
        return [_decode(v) for v in o]
    return o


def dumps(certificate: dict) -> bytes:
    """A certificate's bytes: sorted keys, one layout, UTF-8, no timestamps (the same inputs, the same bytes)."""
    return (json.dumps(certificate, sort_keys=True, indent=1, ensure_ascii=False, allow_nan=False) + "\n").encode("utf-8")


def result_of(certificate: dict) -> dict:
    """The frozen compile_law result, as compile_law returns it (dates, sets and all)."""
    return _decode(certificate["result"])


# ---- the fresh process ----------------------------------------------------------------------------------------------

# Runs in a fresh interpreter: the audit hook is set before anything of the repo is imported, so every file the
# import and the compile open is seen. Stdout is the certificate alone (anything the compile prints goes to stderr).
_CHILD = """
import hashlib, os, sys
repo = os.path.normcase(os.path.abspath(sys.argv[2])) + os.sep
on, seen, busy = [True], [], []
read, code, names = {}, {}, {}  # what the compile was worked out from, as read: review round 6 of PR 4
def _hook(event, args):
    if not on or busy:
        return
    if event == "compile" and isinstance(args[1], str) and isinstance(args[0], bytes):
        code[os.path.normcase(os.path.abspath(args[1]))] = hashlib.sha256(args[0]).hexdigest()   # the source run
    if event not in ("open", "os.scandir", "os.listdir"):
        return
    walk = sys.modules.get("rule_format.rulebook")       # the repo walk's own listings: its names_asked instead
    if event != "open" and walk is not None and getattr(walk, "WALKING", [False])[0]:
        return
    seen.append((event, args[0] if args else None))
    path = args[0]
    if event != "open" and (path is None or isinstance(path, (str, bytes))):
        full = os.path.normcase(os.path.abspath(os.fsdecode(path if path is not None else ".")))
        if full.startswith(repo) and full not in names:            # a folder's names as first listed
            busy.append(1)
            try:
                with os.scandir(full) as entries:
                    names[full] = sorted(("d " if e.is_dir() else "f ") + e.name for e in entries)
            except OSError:
                names[full] = None
            finally:
                busy.pop()
    if event == "open" and isinstance(path, (str, bytes)) and isinstance(args[1], str) and "r" in args[1]:
        full = os.path.normcase(os.path.abspath(os.fsdecode(path)))
        if full.startswith(repo):
            busy.append(1)
            try:
                with open(full, "rb") as f:
                    read.setdefault(full, set()).add(hashlib.sha256(f.read()).hexdigest())
            except OSError:
                read.setdefault(full, set()).add(None)
            finally:
                busy.pop()
sys.addaudithook(_hook)
out, sys.stdout = sys.stdout.buffer, sys.stderr
from rule_format import published
out.write(published._child(sys.argv[1], sys.argv[2], seen, on, read, code, names))
out.flush()
"""


def _child(folder: str, repo: str, seen: list, on: list, read: dict | None = None, code: dict | None = None,
           names: dict | None = None) -> bytes:
    """In the fresh process: compile each of the folder's rulebooks, then build their certificates from what was
    opened, listed and imported (by all of them: one compile process per folder): {rulebook: certificate}. `read`
    (each repo file opened: the sha256 of its bytes when opened) and `code` (each module: the sha256 of the source it
    was compiled from) are what the certificate records, never the files as they are once the compile is done: a file
    saved meanwhile is then a changed input, and the certificate is stale (review rounds 5 and 6 of PR 4)."""
    if Path(repo).resolve() != REPO:
        raise PublishError(f"the fresh process imported the code of {REPO}, not of {repo}")
    folder = Path(folder).resolve()
    books = books_of(folder)
    if not books:
        raise PublishError(f"no rulebook in {folder}")
    from . import rulebook
    results, asked = {}, {}
    # every folder of the law and of the shared files, and the law folder's files, taken before compiling: a name
    # that appears after the compile asked whether it exists (a stat: no audit event) must leave the certificate
    # stale, never current (review round 6 of PR 4). (The listing itself is recorded by the hook as it happens.)
    before = len(seen)
    folder_inputs, always = _folder_inputs(folder, REPO), _always_listed(folder, REPO)
    del seen[before:]                                   # these walks' own listings are none of the compile's
    for book in books:
        rulebook.names_asked = {}
        results[book] = compiled(folder, book)
        asked[book], rulebook.names_asked = rulebook.names_asked, None
    on.clear()                                          # nothing opened after this point is the compile's
    opened = list(seen)
    modules = sorted({Path(f).resolve() for m in list(sys.modules.values())
                      if isinstance(f := getattr(m, "__file__", None), str)})
    when_read = _as_read(read or {}, code or {})
    shared = _shared(folder, opened, modules, when_read, folder_inputs, always, names or {})
    certificates = {_rel(b, REPO): _certificate(shared, b, r, asked[b], when_read) for b, r in results.items()}
    return json.dumps(certificates, sort_keys=True).encode("utf-8")


def _as_read(read: dict, code: dict) -> dict:
    """{a file's normcased absolute path: the sha256 of its bytes as the compile read them}; a file read twice with
    different bytes (saved in between) refuses the publish, as its answer came from neither copy alone."""
    out = {}
    for path, shas in read.items():
        if len(shas) > 1:
            raise PublishError(f"{_shown(path)} changed while it was being compiled: publish again")
        out[path] = next(iter(shas))
    for path, sha in code.items():
        if out.get(path, sha) != sha:
            raise PublishError(f"{_shown(path)} changed while it was being compiled: publish again")
        out[path] = sha
    return out


def _hashed(p: Path, when_read: dict) -> str | None:
    """A file's sha256 as the compile read it, or (a file it didn't read: the law folder's others) as it is now."""
    key = os.path.normcase(os.path.abspath(str(p)))
    return when_read[key] if key in when_read else _sha(p)


def _python_roots() -> list[Path]:
    """Python's own installation (the interpreter, its standard library, installed packages): read by any import,
    never law. A root that holds the repo itself is left out, so nothing of the repo is ever taken for Python's."""
    paths = {sys.prefix, sys.base_prefix, sys.exec_prefix, sys.base_exec_prefix, *site.getsitepackages(),
             site.getusersitepackages(), *(sysconfig.get_paths().values())}
    if sys.pycache_prefix:                      # fresh()'s own empty cache folder: compiled from source, this run
        paths.add(sys.pycache_prefix)
    roots = []
    for p in sorted(paths):
        r = Path(p).resolve()
        if not (REPO == r or REPO.is_relative_to(r)):
            roots.append(r)
    return roots


def _shared(folder: Path, seen: list, modules: list[Path], when_read: dict | None = None,
            folder_inputs: set | None = None, always: set | None = None, names: dict | None = None) -> dict:
    """What every certificate of one compile process has the same: its inputs, listings, validator, outside reads and
    code version (worked out once per folder: a place has a certificate per district, review round 1 of PR 4)."""
    roots, packages = _python_roots(), REPO / "packages"
    inputs, listed, outside = set(), set(), set()
    for event, raw in seen:
        if isinstance(raw, int):                       # an open file descriptor: no path to say
            continue
        p = Path(os.path.abspath(os.fsdecode(raw if raw is not None else ".")))
        try:
            p = p.resolve()
        except OSError:
            pass
        if any(p.is_relative_to(r) for r in roots):    # Python's own installation (a venv inside the repo too)
            continue
        if not p.is_relative_to(REPO):
            outside.add(str(p))
            continue
        rel = p.relative_to(REPO)
        if event != "open":
            if not _generated(rel):
                listed.add(rel.as_posix())
        elif "__pycache__" in rel.parts or (p.suffix == ".py" and p.is_relative_to(packages)):
            continue                                   # code: counted below as the validator
        elif any(part in UNCERTIFIED_FOLDERS for part in rel.parts):
            continue                                   # what publish writes, never an input of its own
        else:
            inputs.add(rel.as_posix())
    inputs |= _folder_inputs(folder, REPO) if folder_inputs is None else folder_inputs
    listed |= _always_listed(folder, REPO) if always is None else always
    names = names or {}

    def listing(d: str) -> str | None:                 # as first listed in the compile's process, else as it is now
        key = os.path.normcase(os.path.abspath(str(REPO / d)))
        if key not in names:
            return _listing(REPO / d)
        if names[key] is None:
            return None
        kept = [n for n in names[key] if not _left_out(n[2:])]
        return hashlib.sha256("/".join(kept).encode("utf-8")).hexdigest()
    when_read = when_read or {}
    validator = {_rel(m, REPO): _hashed(m, when_read) for m in modules if m.is_relative_to(packages)}
    sources = [d for top in [folder] + [c for _, c in cited_folders(folder)]      # and each cited law's books
               for d in load(top / SOURCES).get("documents") or []]
    return {
        "format": FORMAT,
        "law": _rel(folder, REPO),
        "code_version": {d.get("file"): d.get("sha256") for d in sources if isinstance(d, dict)},
        "inputs": {p: _hashed(REPO / p, when_read) for p in sorted(inputs)},
        "listed": {d: listing(d) for d in sorted(listed)},
        "validator": dict(sorted(validator.items())),
        "outside_repo_reads": sorted(outside),
    }


def _book_as_read(book: Path, when_read: dict) -> dict:
    """The certificate's `book` entry: the rulebook's path and sha256 as the compile read it, and for a rulebook kept
    in files (rulebook.RULE_FILES) each of its files' path and sha256 as read, in order (`rule_files`): what
    _book_now gives for the files as they are when a check reads them, so any file changed since makes it stale."""
    entry = {"path": _rel(book, REPO), "sha256": _hashed(book, when_read)}
    try:
        files = list(read_rulebook(book))
    except Exception as e:          # its problems refuse the certificate; the entry says why, never a half list
        entry["rule_files"] = f"unreadable ({type(e).__name__}: {e})"
        return entry
    if len(files) > 1:
        entry["rule_files"] = [{"path": _rel(p, REPO), "sha256": _hashed(p, when_read)} for p in files if p != book]
    return entry


def _certificate(shared: dict, book: Path, result: dict, asked: dict, when_read: dict | None = None) -> dict:
    return {
        **shared,
        "book": _book_as_read(book, when_read or {}),
        "repo_names": dict(sorted(asked.items())),     # each name the compile asked is a repo file's, and the answer
        "result": _encode({"problems": result["problems"], "kinds": result["kinds"],
                           "documents": result["documents"]}),
    }


def fresh(folder: Path) -> dict[Path, bytes]:
    """A law folder's certificates ({rulebook: its certificate's bytes}), compiled now in a fresh Python process
    running this repo's code."""
    # this repo's packages alone: another entry (an empty one is the folder it runs in) would change what the import
    # lists, so the certificate would differ by machine; everything else comes from Python's own installation
    ours = [str(p) for p in _import_path(REPO)]
    # and never the repo's compiled caches (__pycache__): Python trusts one by its source's size and time to the
    # second, so a same-size edit could run the old code beside the new source's sha256 (review round 5). The child
    # compiles every module from its source, into an empty folder of its own, written nowhere
    with tempfile.TemporaryDirectory(prefix="gordium_publish_") as cache:
        # and never the YAML readings kept on disk (rulebook._parsed_on_disk): the compile parses each file itself,
        # so what it opens, and the certificate, never depend on what a cache holds (review round 2 of PR 2 of the
        # speed stack: the cache's files were recorded as the certificate's inputs)
        env = dict(os.environ, PYTHONPATH=os.pathsep.join(ours), PYTHONPYCACHEPREFIX=cache,
                   PYTHONDONTWRITEBYTECODE="1", **{PARSE_ONLY: "1"})
        done = subprocess.run([sys.executable, "-P", "-c", _CHILD, str(Path(folder).resolve()), str(REPO)],
                              capture_output=True, env=env, cwd=str(REPO))
    if done.returncode != 0:
        why = done.stderr.decode("utf-8", "replace").strip().splitlines()
        raise PublishError(f"the fresh compile of {_shown(folder)} failed: {why[-1] if why else done.returncode}")
    return {REPO / rel: dumps(cert) for rel, cert in json.loads(done.stdout).items()}


def refusals(certificate: dict) -> list[str]:
    """Why a certificate may not be published: the law's problems, and any read outside the repo."""
    out = [f"its law has a problem: {p}" for p in certificate["result"]["problems"]]
    out += [f"the compile read a file outside the repo ({p}): a check must give the same answer on every machine"
            for p in certificate["outside_repo_reads"]]
    return out


# ---- publish, check, stale ------------------------------------------------------------------------------------------

def publish(folder: Path) -> dict[Path, list[str]]:
    """Write a law folder's certificates from one fresh compile: {rulebook: [] when written, else why it was refused}
    (nothing is written for a refused one; an older certificate is left as it is, and stale() refuses it)."""
    folder = Path(folder).resolve()
    if not books_of(folder):
        return {}
    out = {}
    for book, data in fresh(folder).items():
        if why := refusals(_parsed(data)):
            out[book] = why
            continue
        path = certificate_path(folder, book)
        path.parent.mkdir(parents=True, exist_ok=True)
        temp = path.with_name(f".{path.name}.{os.getpid()}.tmp")      # a dot file: never one of the folder's inputs
        temp.write_bytes(data)
        try:
            _retried(lambda: os.replace(temp, path))    # Windows refuses it while a check reads the old one
        finally:
            temp.unlink(missing_ok=True)
        out[book] = []
    return out


def check(folder: Path) -> dict[Path, list[str]]:
    """{rulebook: [] when its certificate on disk is exactly what a fresh compile gives now, else what differs}."""
    folder = Path(folder).resolve()
    if not books_of(folder):
        return {}
    return {book: _check_one(certificate_path(folder, book), data) for book, data in fresh(folder).items()}


def _parsed(data: bytes) -> dict:
    """A certificate's bytes read back (one JSON document, not JSON lines)."""
    return json.loads(data)


def _check_one(path: Path, data: bytes) -> list[str]:
    new = _parsed(data)
    why = refusals(new)
    try:
        old_bytes = path.read_bytes()
    except FileNotFoundError:
        return why + [f"no certificate at {_shown(path)}: run {PUBLISH}"]
    if old_bytes == data:
        return why
    try:
        old = json.loads(old_bytes)
    except ValueError as e:
        return why + [f"{_shown(path)} isn't readable JSON ({e}): run {PUBLISH}"]
    return why + (differences(old, new) or [f"{_shown(path)} differs from a fresh compile in its bytes only "
                                            f"(edited by hand?): run {PUBLISH}"])


def differences(old: dict, new: dict) -> list[str]:
    """What changed between two certificates, by name: the format, the book, each source, input and validator file,
    the result."""
    if not isinstance(old, dict) or old.get("format") != FORMAT:
        return [f"its certificate's format is {old.get('format') if isinstance(old, dict) else None!r}, not "
                f"{FORMAT}: run {PUBLISH}"]
    out = []
    for key, what in (("book", "the rulebook"),):
        if old.get(key) != new.get(key):
            out.append(f"{what} changed: {new[key]['path']}")
    for key, what in (("code_version", "source"), ("inputs", "input"), ("validator", "validator file"),
                      ("listed", "folder listing"), ("repo_names", "repo file name")):
        a, b = old.get(key) or {}, new.get(key) or {}
        for name in sorted(set(a) | set(b)):
            if name not in a:
                out.append(f"new {what}: {name}" + (" (not there)" if b[name] is None else ""))
            elif name not in b:
                out.append(f"{what} no longer read: {name}")
            elif a[name] != b[name]:
                out.append(f"{what} " + ("appeared" if a[name] is None else "gone" if b[name] is None
                                         else "changed") + f": {name}")
    for key in ("law", "outside_repo_reads", "result"):
        if old.get(key) != new.get(key):
            out.append(f"its {key.replace('_', ' ')} differs")
    return out


def stale(folder: Path, book: Path | None = None, repo: Path = REPO, memo: dict | None = None) -> list[str]:
    """[] when a law's certificate still matches its files, else why not, by name (no compile: every input and
    validator file hashed again, every folder listed again, and the law folder and shared files globbed again for a
    file that appeared)."""
    folder = Path(folder)
    book = book or building_code_rulebook(folder)
    if book is None:
        return []
    return _read(folder, book, repo, memo)[0]


def frozen(folder: Path, book: Path, repo: Path = REPO, memo: dict | None = None) -> dict:
    """compiled()'s answer for a rulebook (a state law's or a zoning district's), read from its certificate after checking it still matches every file it
    was worked out from (stale's checks): {"problems", "documents", "kinds"} as compile_law gives them, and "book":
    {file: bytes} of the rulebook's files (one, or the rulebook file then each of its rule files), exactly the ones
    whose sha256 the certificate holds (read once, so a rulebook saved between the check and its reading is never
    taken for the one checked; rulebook.joined_rulebook reads the rules from them). A certificate that is missing, stale, of an
    unknown format or unreadable gives a problem saying so and how to publish, no documents, no kinds and no book:
    the law gives no rules (needs review, never a row). There is no live compile to fall back on. Never raises.
    `memo`: as _read's, for the certificates one caller checks together (egress.laws: a place and the laws it
    inherits share the shared files and the repo's names); never kept past that call."""
    try:
        why, cert, book_files = _read(Path(folder), Path(book), Path(repo), memo)
        if not why:
            result = result_of(cert)
            if not (isinstance(result, dict) and result.get("problems") == [] and isinstance(result.get("documents"), dict)
                    and isinstance(result.get("kinds"), dict)):
                why = [f"{_shown(certificate_path(folder, book))} holds no usable result: run {PUBLISH}"]
    except Exception as e:      # never a crash (zoning's answer goes with it), never a rule used unchecked
        why = [f"{_shown(certificate_path(folder, book))} can't be checked ({type(e).__name__}: {e}): run {PUBLISH}"]
    if why:
        return {"problems": why, "documents": {}, "kinds": {}, "book": None}
    return {"problems": [], "documents": result["documents"], "kinds": result["kinds"], "book": book_files,
            "hashes": _hashes(cert)}


def _hashes(cert: dict) -> dict:
    """{repo path: sha256 (None: absent)} of every file a certificate is of: its inputs, its validator's files, its
    rulebook and rule files (the worker holds each against the files it started with: revalidation.status)."""
    out = {**cert["inputs"], **cert["validator"], cert["book"]["path"]: cert["book"]["sha256"]}
    for f in cert["book"].get("rule_files") or []:
        out[f["path"]] = f["sha256"]
    return out


def _read(folder: Path, book: Path, repo: Path, memo: dict | None = None) -> tuple[list[str], dict | None, dict | None]:
    """`memo`: within one ensure() call only, each file hashed and each folder listed once for all the certificates it
    checks (a place's districts share their inputs; review round 3 of PR 4). Never kept between calls."""
    memo = {} if memo is None else memo

    def sha(p):
        return memo[("sha", p)] if ("sha", p) in memo else memo.setdefault(("sha", p), _sha(p))

    def listing(p):
        return memo[("ls", p)] if ("ls", p) in memo else memo.setdefault(("ls", p), _listing(p))

    """(why the certificate doesn't match its files, or [], the certificate, {file: bytes} of the rulebook's files)."""
    path = certificate_path(folder, book)
    try:
        cert = json.loads(path.read_bytes())
    except FileNotFoundError:
        return [f"no certificate at {_shown(path)}: run {PUBLISH}"], None, None
    except ValueError as e:
        return [f"{_shown(path)} isn't readable JSON ({e}): run {PUBLISH}"], None, None
    if not isinstance(cert, dict) or cert.get("format") != FORMAT:
        return [f"{_shown(path)} isn't a {FORMAT} certificate: run {PUBLISH}"], None, None
    out = []
    try:
        now, book_files = _book_now(book, repo)
        if cert["law"] != _rel(folder, repo) or cert["book"] != now:
            out.append(f"the rulebook changed: {_rel(book, repo)}")
        for key, what in (("inputs", "input"), ("validator", "validator file")):
            for name, kept in cert[key].items():
                now = sha(Path(repo) / name)
                if now != kept:
                    out.append(f"{what} " + ("appeared" if kept is None else "gone" if now is None else "changed")
                               + f": {name}")
        for name, kept in cert["listed"].items():
            if listing(Path(repo) / name) != kept:
                out.append(f"a name appeared in or went from the folder {name}")
        if cert["repo_names"]:
            names = memo[("names",)] if ("names",) in memo else memo.setdefault(("names",), repo_file_names(repo))
            for name, found in cert["repo_names"].items():
                if (name in names) != found:
                    out.append(f"a file named {name} " + ("went from" if found else "appeared in") + " the repo")
        found = memo[("in", folder)] if ("in", folder) in memo else memo.setdefault(("in", folder), _folder_inputs(folder, Path(repo), memo))
        for name in sorted(found - set(cert["inputs"])):
            out.append(f"new file: {name}")
        out += refusals(cert)
    except (KeyError, TypeError, AttributeError, ValueError) as e:
        return ([f"{_shown(path)} can't be read as a {FORMAT} certificate ({type(e).__name__}: {e}): run {PUBLISH}"],
                None, None)
    return [f"{_shown(path)} is stale ({w}): run {PUBLISH}" for w in out], cert, book_files


def ensure(missing_only: bool = False, repo: Path = REPO) -> list[str]:
    """Publish every state law whose certificate is missing (or, unless missing_only, stale), one publisher at a time
    across processes (pytest-xdist workers). Returns what couldn't be published, and with missing_only the
    certificates left stale; never raises for a law's problem."""
    def todo():
        out, memo = [], {}              # one memo per look: files changed by a publish are hashed again next time
        for folder, book in published_folders(repo):
            why = stale(folder, book, repo, memo)
            if why and (not missing_only or not certificate_path(folder, book).is_file()) and folder not in out:
                out.append(folder)
        return out
    if not todo():
        return _left_stale(repo) if missing_only else []
    with _lock():
        notes = []
        for folder in todo():
            try:
                notes += [f"{_shown(book)}: {w}" for book, why in publish(folder).items() for w in why]
            except (PublishError, OSError) as e:         # one folder that can't be written never stops the others
                notes.append(f"{_shown(folder)}: {e}")
    return notes + (_left_stale(repo) if missing_only else [])


def _left_stale(repo: Path) -> list[str]:
    memo = {}
    return [w for folder, book in published_folders(repo) for w in stale(folder, book, repo, memo)]


class _lock:
    """A lock file made only where there is none (open mode "x"), holding its owner's process id: one publisher at a
    time. A lock whose owner is gone (a worker the host killed mid-publish: review round 4 of PR 4) is taken at once;
    any lock older than LOCK_STALE_S is taken; only its owner frees a lock."""
    def __enter__(self):
        while True:
            try:
                with LOCK.open("xb") as f:             # made only if there is none (exclusive)
                    f.write(str(os.getpid()).encode("ascii"))
                return self
            except FileExistsError:
                try:
                    owner = LOCK.read_bytes().decode("ascii", "replace").strip()
                    old = time.time() - LOCK.stat().st_mtime > LOCK_STALE_S
                    # an owner that is gone loses its lock at once; any lock older than LOCK_STALE_S (an hour: a
                    # publish took 16 minutes on a busy laptop) is taken whoever owns it, as process ids are reused
                    if old or (owner.isdigit() and not _alive(int(owner))):
                        LOCK.unlink(missing_ok=True)
                except (FileNotFoundError, PermissionError):
                    pass
                time.sleep(0.2)

    def __exit__(self, *exc):
        try:                                            # only our own lock; Windows refuses while a waiter reads it
            if LOCK.read_bytes().decode("ascii", "replace").strip() == str(os.getpid()):
                _retried(lambda: LOCK.unlink(missing_ok=True))
        except OSError:                                 # still ours: once this process ends, it is taken at once
            pass


def _retried(act, seconds: float = 5.0):
    """act(), again after a PermissionError (Windows: another process has the file open for a moment) until `seconds`
    have passed; then the last error is raised."""
    end = time.time() + seconds
    while True:
        try:
            return act()
        except PermissionError:
            if time.time() > end:
                raise
            time.sleep(0.05)


def _alive(pid: int) -> bool:
    """Whether a process with this id is running (a lock's owner)."""
    if pid == os.getpid():
        return True
    if os.name == "nt":
        import ctypes
        kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        handle = kernel.OpenProcess(0x1000, False, pid)        # PROCESS_QUERY_LIMITED_INFORMATION
        if not handle:
            return ctypes.get_last_error() == 5             # ERROR_ACCESS_DENIED: there, and not ours to open
        try:
            code = ctypes.c_ulong()
            return bool(kernel.GetExitCodeProcess(handle, ctypes.byref(code))) and code.value == 259   # STILL_ACTIVE
        finally:
            kernel.CloseHandle(handle)
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    except PermissionError:
        return True
    return True


def _shown(path) -> str:
    p = Path(path)
    return p.relative_to(REPO).as_posix() if p.is_absolute() and p.is_relative_to(REPO) else str(p)


def folders_named(where: list[str]) -> list[Path]:
    """The law folders a command names: none named, every one with a rulebook; a state law folder, itself; a place,
    itself and the state law folders it inherits."""
    if not where:
        return list(dict.fromkeys(f for f, _ in published_folders()))
    from .place import folder_of, place
    out = []
    for w in where:
        folder = folder_of(w).resolve()
        out += [folder] if (folder / STATE_SETTINGS).is_file() else [folder, *place(folder).inherits]
    return list(dict.fromkeys(out))


def main(argv: list[str]) -> int:
    import argparse
    parser = argparse.ArgumentParser(prog=PUBLISH)
    parser.add_argument("folder", nargs="*", help="state law folders or places (default: every law with a rulebook)")
    parser.add_argument("--check", action="store_true", help="a fresh compile must give the same bytes")
    args = parser.parse_args(argv)
    failed = 0
    verb = "matches a fresh compile" if args.check else "written"
    for folder in folders_named(args.folder):
        try:
            found = check(folder) if args.check else publish(folder)
        except PublishError as e:
            found = {None: [str(e)]}
        if not found:
            print(f"- {_shown(folder)}: no rulebook")
        for book, why in found.items():
            shown = _shown(certificate_path(folder, book)) if book else _shown(folder)
            mark = "\u2717" if why else "\u2713"
            print(f"{mark} {shown}" + ("" if why else f": {verb}") + "".join(f"\n    {w}" for w in why))
            failed += bool(why)
    return 1 if failed else 0
