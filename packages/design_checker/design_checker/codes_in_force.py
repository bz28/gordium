"""Every code in force at a place's addresses, and which of them Gordium checks: the Setup form's "Codes" view (GOD-6,
Ben 2026-11-30: "after you click save, it should show all the relevant code books ... at this point just put down what
we have at the moment"). Plain code over the registry and the law's own lists, no AI; it decides no result.

    codes(jurisdiction) -> [{"key", "title", "by", "part", "covers", "gordium", "checks", "url", "edition",
                             "in_force", "scope", "runs_for", "short"}, ...]

`key`: what a check names the book by where Gordium checks it ("zoning" for the place's zoning code, a state law's
folder, "new_york/new_york_state_building"), the key the Setup form's code book choice is kept and sent by
(design_checker/code_books.py); None for a book Gordium doesn't check yet. A place with no zoning rulebook (a state-wide
place, rule_format/place.py) lists the state's books alone.

- The place's own law (its jurisdiction.yaml `law`): the city's zoning code, which Gordium checks in part (the rules
  of the lot's district and its zoning chart, the same law's tables). The place's other local laws aren't listed yet;
  the form says so.
- Each book of the state's law the place's state lists (<state>/<state>_state/codes_in_force.yaml: New York's Uniform
  Code and Energy Code, from 19 NYCRR 1219.1, 1219.2 and Part 1240), in the order of their Parts (1219.1's). A book is one Gordium
  checks when its `folder` is a state law folder the place inherits (jurisdiction.yaml `inherits`); then what Gordium
  checks of it is that law's results title ("Egress (NY State Residential Code 2025)"). Every other book is listed as
  one Gordium doesn't check yet, never left out.

`edition` and `in_force`: for a book Gordium checks, its rulebook's own source's edition (its year, as words) and when and
by what law it is in force (sources.yaml `edition`, `in_force`, one line), so the Setup form says which edition governs and
why without a word of its own (Ben, 2026-12-06: "show the edition with its basis ... never hard-coded in the pane"); None
where the source doesn't say, and for a book Gordium doesn't check. A second edition or state slots in as its data does.

`scope` and `runs_for`: for a state book Gordium checks, its law's own state.yaml words for which buildings a check runs
it for (`scope`: "residential_code" or "building_code", the code code_scope.decide picks; `runs_for`:
"existing_building_work", existing_work.runs), so the Setup form's code books screen ticks each book from the building's
facts by the same words the check reads (GOD-21); None for zoning, a book with neither, and one Gordium doesn't check.

`short`: the name the Setup form's code list and the results' coverage line say the book by (GOD-21, Ben 2026-12-19:
"Ithaca Zoning (Ch. 325)", "NY Building Code", "plumbing"): the zoning source's sources.yaml `short_title`, a state
book's codes_in_force.yaml `short`; None where the data names none (the form then says the title).

`gordium`: "checks_part" (a law Gordium checks some of: `checks` says which part), or "not_yet" ("checks", a law
checked whole, is a word the hosts read, given to none yet). Which of the Residential Code and the Building Code governs a building is decided at the check
(code_scope.decide); the view lists both with what each covers.
"""

from pathlib import Path

from rule_format.place import place
from rule_format.rulebook import STATE_SETTINGS, load

FILE = "codes_in_force.yaml"
STATUSES = ("checks", "checks_part", "not_yet")


class CodesProblem(ValueError):
    """The state's list of its books can't be read, or a book Gordium has isn't on it."""


def _state_folder(p) -> Path | None:
    """The state's own folder of law every place in it inherits (<state>/<state>_state, as CLAUDE.md lays it out),
    or None when the state has none."""
    state = p.folder.parent
    folder = state / f"{state.name}_state"
    return folder if (folder / STATE_SETTINGS).is_file() else None


def _source(folder: Path, file: str) -> dict:
    """A law folder's sources.yaml entry for `file` ({} when not listed)."""
    docs = (load(folder / "1_source_documents/sources.yaml") or {}).get("documents") or []
    return next((d for d in docs if isinstance(d, dict) and d.get("file") == file), {})


def _edition(src: dict) -> tuple[str | None, str | None]:
    """A source's edition (its year as words) and its in-force text on one line, each None where it says none."""
    edition = src.get("edition")
    in_force = src.get("in_force")
    return (str(edition) if edition is not None else None,
            " ".join(in_force.split()) if isinstance(in_force, str) and in_force.strip() else None)


def books(state_folder: Path) -> list[dict]:
    """The state's books as its codes_in_force.yaml lists them, each checked for its fields."""
    data = load(state_folder / FILE) or {}
    listed = data.get("books") if isinstance(data, dict) else None
    if not isinstance(listed, list) or not listed:
        raise CodesProblem(f"{state_folder.name}/{FILE}: books must be a list of the state's codes")
    for i, b in enumerate(listed):
        if not (isinstance(b, dict) and set(b) <= {"title", "part", "covers", "folder", "short"}
                and all(isinstance(b.get(k), str) and b[k].strip() for k in ("title", "part", "covers"))
                and ("folder" not in b or isinstance(b["folder"], str))
                and ("short" not in b or isinstance(b["short"], str) and b["short"].strip())):
            raise CodesProblem(f"{state_folder.name}/{FILE}: books[{i}] needs a title, a part and covers (and a "
                               f"folder only for a book Gordium has), all words")
    titles = [b["title"] for b in listed]
    if len(set(titles)) != len(titles):
        raise CodesProblem(f"{state_folder.name}/{FILE}: a book is listed twice")
    return listed


def codes(jurisdiction: str) -> list[dict]:
    """Every code in force at the place's addresses, the place's own first, then the state's books in the order of
    their Parts; each saying whether Gordium checks it (module docstring). A state law folder the place inherits that the
    state's list doesn't name is a problem (CodesProblem), never a book quietly left out."""
    p = place(jurisdiction)
    out = []
    zoning = p.settings.get("law", {}).get("zoning_code")
    if zoning:
        src = _source(p.folder, zoning)
        title = src.get("title") or zoning
        edition, in_force = _edition(src)
        out.append({"key": "zoning", "title": title.removesuffix(" (full text)"), "by": p.name, "part": None,
                    "covers": f"Every lot in {p.name}: what may be built where, how big, how far from the lot lines",
                    "gordium": "checks_part", "checks": "Zoning: the rules of the lot's district and the zoning charts",
                    "url": src.get("url"), "edition": edition, "in_force": in_force, "scope": None, "runs_for": None,
                    "short": src.get("short_title")})
    inherited = {f"{f.parent.name}/{f.name}": f for f in p.inherits}
    state = _state_folder(p)
    listed = books(state) if state is not None else []
    named = {b.get("folder") for b in listed}
    missing = sorted(k for k in inherited if k not in named)
    if missing:
        raise CodesProblem(f"{p.name} inherits {', '.join(missing)}, which {FILE} names for no book")
    by = load(state / STATE_SETTINGS)["name"] if state is not None else None
    for b in listed:
        folder = inherited.get(b.get("folder") or "")
        if folder is None:
            out.append({"key": None, "title": b["title"], "by": by, "part": b["part"], "covers": b["covers"],
                        "gordium": "not_yet",
                        "checks": None, "url": None, "edition": None, "in_force": None, "scope": None, "runs_for": None,
                        "short": b.get("short")})
            continue
        settings = load(folder / STATE_SETTINGS) or {}
        law = settings.get("law") or {}
        src = _source(folder, next(iter(law.values()), ""))
        edition, in_force = _edition(src)
        out.append({"key": b["folder"], "title": b["title"], "by": by, "part": b["part"],
                    "covers": b["covers"], "gordium": "checks_part",
                    "checks": settings.get("results_title") or f"{settings.get('name')} building code",
                    "url": src.get("url"), "edition": edition, "in_force": in_force,
                    "scope": settings.get("scope"), "runs_for": settings.get("runs_for"), "short": b.get("short")})
    return out


def codes_answer(jurisdiction: str) -> dict:
    """What the options command adds when asked for the codes ("codes": true): {"codes": [...]}, or, when the list
    can't be made (a state's list unreadable, a law the place inherits that it doesn't name), {"codes": None,
    "codes_problem": why}: the form's districts and uses still come, and the Codes view says why it has no list."""
    try:
        return {"codes": codes(jurisdiction)}
    except Exception as e:                    # never the districts and uses lost for the list: said instead
        return {"codes": None, "codes_problem": f"{type(e).__name__}: {e}"}
